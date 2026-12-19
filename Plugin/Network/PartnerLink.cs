using Dalamud.Plugin.Services;
using DressUpWFriends.Plugin.Dressing;
using DressUpWFriends.Plugin.Ipc;
using DressUpWFriends.Plugin.Mods;
using Penumbra.Api.Enums;
using Newtonsoft.Json.Linq;

namespace DressUpWFriends.Plugin.Network;

// Un jugador cercano (solo se usa en tu PC, para encontrar a tu pareja).
public readonly record struct NearbyPlayer(int Index, nint Address, string Name, ushort WorldId);

// Lo que tu pareja lleva puesto, según ella (lo que se refleja en tu pantalla).
public sealed record PartnerLook(string? Glamour, string? Body, IReadOnlyCollection<string> ActiveMods, bool HasChanges,
    IReadOnlyList<ModPack> Packs)
{
    public const int MaxPacks = 32;
    public static PartnerLook Empty { get; } = new(null, null, [], false, []);
}

// Todo lo de la sesión con la pareja, en el hilo del juego (se llama a Tick cada frame).
// Orden de las cosas:
// 1. Se emparejan con el código y el canal queda cifrado (PartnerSession).
// 2. Con el canal cifrado listo, cada lado se confirma solo (ya no se comparan códigos a mano: el
// código de unión es secreto entre los dos y el relay es nuestro). Hasta entonces no se manda
// nada sobre ti (ni tu etiqueta de identidad, ni tu look) y no se aceptan órdenes.
// 3. Con los dos confirmados: cada uno manda su etiqueta (para que el otro lo encuentre cerca sin
// saber su nombre), sus permisos y su look. Cada uno refleja al otro en su pantalla.
// 4. Las órdenes de la pareja se ejecutan solo si tus permisos lo permiten.
// Al terminar, se quita el reflejo de tu pantalla.
public sealed class PartnerLink : IDisposable
{
    private static readonly TimeSpan LookInterval = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan SearchInterval = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan BodyInterval = TimeSpan.FromMilliseconds(100);
    private static readonly TimeSpan RetryFilesInterval = TimeSpan.FromSeconds(5);

    private readonly Configuration config;
    private readonly Action saveConfig;
    private readonly GlamourerIpc glamourer;
    private readonly CustomizePlusIpc customizePlus;
    private readonly Dresser dresser;
    private readonly PenumbraIpc penumbra;
    private FileStore files;

    // Mensaje para cuando todavía no se eligió la carpeta de los archivos de mods.
    public const string NoCacheFolder = "Choose the plugin cache folder first (at the top of the main window).";

    // Se eligió (o cambió) la carpeta de los archivos de mods. Lo que estaba en curso se corta.
    public void UseFileStore(FileStore store)
    {
        if (transfers is not null) CancelTransfers();
        transfers?.Dispose();
        transfers = null; // se vuelve a crear con la carpeta nueva
        files = store;
    }
    private readonly IPluginLog log;
    private readonly Func<NearbyPlayer?> localPlayer;
    private readonly Func<IEnumerable<NearbyPlayer>> nearbyPlayers;
    private readonly Func<string, PartnerSession> newSession;

    private PartnerSession? session;
    private bool wasConnected;
    private bool partnerConfirmed;
    private string? partnerTag;
    private NearbyPlayer? partner;          // dónde está tu pareja en tu pantalla
    private string? lastSentLook;
    private DateTime nextLook, nextSearch, nextBody;

    // Mods recién montados: a los 2 s se revisa en el log qué archivo carga el juego de verdad.
    private BodyOp? pendingBody;
    private bool mirrorDirty;
    private (int Index, nint Address, string Name)? mirroredOn;
    private Guid? mirroredBody;
    private string? mirroredBodyJson;
    private bool mirroredScaled; // el reflejo cambió el tamaño general (C+ no lo devuelve solo)
    private readonly Queue<(string Text, bool IsError, bool IsWarning)> results = new();

    // Mods con archivos (fase 3)
    private FileTransfers? transfers;
    private volatile bool fileArrived;
    private bool packsDirty;
    private DateTime nextFileRetry;
    // Mandar un mod: la primera vez va entero (se instala en el Penumbra de tu pareja); después, solo la orden.
    // Carpeta → lista calculándose, la última orden y las opciones con que se armó la vista previa.
    private readonly Dictionary<string, (Task<Prepared> Task, ModOp Op, IReadOnlyDictionary<string, IReadOnlyList<string>> PreviewOptions)> preparing = [];
    private readonly HashSet<string> sentBundles = [];                          // mods que tu pareja ya recibió en esta sesión
    // Recibir un mod: carpeta de tu pareja → lo que va llegando; y → cómo quedó instalado en tu Penumbra.
    private readonly Dictionary<string, Incoming> incoming = [];
    private readonly Dictionary<string, string> installedFromPartner = [];
    private readonly TemporaryMods temporaryMods;
    // Penumbra ubica un mod nuevo en su lista un momento después de agregarlo: hasta entonces no se puede mover.
    private readonly List<(string Directory, string Path, DateTime GiveUp)> pendingSorts = [];
    private DateTime nextSort;
    private readonly Dictionary<string, Task<ModPack>> ownPacks = [];           // tus mods puestos, ya calculados
    private readonly Dictionary<string, (Guid Collection, string Signature)> mirroredPacks = [];

    public PartnerLink(Configuration config, Action saveConfig, GlamourerIpc glamourer, CustomizePlusIpc customizePlus,
        Dresser dresser, PenumbraIpc penumbra, FileStore files, TemporaryMods temporaryMods, IPluginLog log, Func<NearbyPlayer?> localPlayer, Func<IEnumerable<NearbyPlayer>> nearbyPlayers,
        Func<string, PartnerSession>? newSession = null)
    {
        this.config = config;
        this.saveConfig = saveConfig;
        this.glamourer = glamourer;
        this.customizePlus = customizePlus;
        this.dresser = dresser;
        this.penumbra = penumbra;
        this.files = files;
        this.temporaryMods = temporaryMods;
        this.log = log;
        this.localPlayer = localPlayer;
        this.nearbyPlayers = nearbyPlayers;
        this.newSession = newSession ?? (address => new PartnerSession(new SignalRRelayTransport(new Uri(address))));
    }

    public SessionState State => session?.State ?? SessionState.Offline;
    public string? Code => session?.Code;
    public string? VerificationCode => session?.VerificationCode;
    public string? Notice => session?.Notice ?? setupError;
    private string? setupError;

    // Tú confirmaste que los códigos coinciden.
    public bool Confirmed { get; private set; }

    // Los dos confirmaron: ya se puede vestir.
    public bool Ready => State == SessionState.Connected && Confirmed && partnerConfirmed;

    // Qué te deja cambiarle tu pareja.
    public Permissions PartnerAllows { get; private set; } = Permissions.None;

    // Lo que tu pareja lleva puesto, según ella.
    public PartnerLook PartnerLook { get; private set; } = PartnerLook.Empty;

    // Huellas de los mods de tu pareja, para resaltar en tu lista los que tienen los dos (nunca sus nombres).
    public ModFingerprints PartnerMods { get; private set; } = ModFingerprints.Empty;
    private readonly Dictionary<string, bool> partnerHas = [];
    private volatile bool modListSent;
    private bool sharedModList;

    // ¿Tu pareja tiene un mod con ese nombre (o esa carpeta)? Se guarda la respuesta: se pregunta en cada cuadro.
    public bool PartnerHasMod(string directory, string name)
    {
        if (PartnerMods.Count == 0) return false;
        if (!partnerHas.TryGetValue(directory, out var has))
            partnerHas[directory] = has = PartnerMods.Has(name) || PartnerMods.Has(directory);
        return has;
    }

    // Tu lista de mods cambió (o el ajuste): se manda otra vez a tu pareja.
    public void ResendModList() => modListSent = false;

    private void SendModList()
    {
        modListSent = true;
        sharedModList = config.ShareModMatches;
        var data = new JObject();
        if (sharedModList)
        {
            try
            {
                var names = penumbra.ModNames()
                    .Where(m => !temporaryMods.IsTemporary(m.Key))
                    .SelectMany(m => new[] { m.Key, m.Value })
                    .Distinct(StringComparer.OrdinalIgnoreCase);
                data = ModFingerprints.Make(names).ToJson();
            }
            catch (Exception e) { log.Warning(e, "Could not read your mod list for your partner."); }
        }
        Send("have", data);
    }

    // Tu pareja en tu pantalla (índice en la tabla de objetos), o null si no está cerca.
    public int? PartnerIndex => partner?.Index;

    public Permissions MyPermissions => config.AllowPartner;

    // Dirección del relay (se guarda en la configuración).
    // El relay propio del jugador; vacío si usa el del plugin.
    public string CustomRelay
    {
        get => RelayChoice.Custom(config.RelayAddress);
        set
        {
            config.RelayAddress = RelayChoice.Custom(value);
            saveConfig();
        }
    }

    // Carpeta de Penumbra para los mods que te mandan (limpia, se guarda en la configuración).
    public string PenumbraFolder
    {
        get => Mods.PenumbraFolder.Clean(config.PenumbraFolder);
        set
        {
            config.PenumbraFolder = Mods.PenumbraFolder.Clean(value);
            saveConfig();
        }
    }

    public void Host() => Start(s => s.HostAsync());
    public void Join(string code) => Start(s => s.JoinAsync(code));

    // Salir tú: la sesión se suelta en el acto. Si siguiera aquí mientras se desconecta, el siguiente cuadro
    // la vería "cortada" como si tu pareja se hubiera ido y volvería a ofrecer guardar el look.
    // declinedSave: elegiste no guardar el look; entonces se vuelve a tu look sí o sí.
    public void Leave(bool declinedSave = false)
    {
        var current = session;
        session = null;
        OfferSave = false;
        if (current is not null) RevertMyLook(declinedSave);
        EndPartner();
        if (current is not null) _ = Run(async () =>
        {
            try
            {
                await current.LeaveAsync();
                await current.Transport.DisconnectAsync();
            }
            finally
            {
                current.Dispose();
                if (current.Transport is IAsyncDisposable disposable) await disposable.DisposeAsync();
            }
        });
    }

    // Te anuncias a tu pareja (se llama solo en cuanto el canal cifrado está listo).
    private void Confirm()
    {
        if (State != SessionState.Connected || Confirmed || localPlayer() is not { } me) return;
        if (session!.IdentityTag(me.Name, me.WorldId) is not { } tag) return;
        Confirmed = true;
        Send("ready", new JObject { ["tag"] = tag, ["allow"] = config.AllowPartner.ToJson() });
        lastSentLook = null; // mandar el look en cuanto el otro también confirme
    }

    public void SetPermissions(Permissions permissions)
    {
        config.AllowPartner = permissions;
        saveConfig();
        if (Confirmed && State == SessionState.Connected) Send("allow", permissions.ToJson());
    }

    // Manda una orden a la pareja (el RemoteDresser la arma). Los cambios de cuerpo se agrupan.
    public ActionResult SendOp(PartnerOp op)
    {
        if (!Ready) return new ActionResult("You're not connected to your partner.", true);
        var name = PartnerOpCodec.OpName(op);
        if (!PartnerAllows.Allows(name)) return new ActionResult("Your partner doesn't allow that.", true);
        if (op is BodyOp { ProfileJson: not null } body)
        {
            pendingBody = body; // al arrastrar un hueso llegan muchos: se manda el último cada 100 ms
            return new ActionResult("Sent to your partner.", false);
        }
        pendingBody = null;
        Send("op", PartnerOpCodec.Encode(op));
        return new ActionResult("Sent to your partner.", false);
    }

    // Manda un mod tuyo a la pareja. La primera vez en la sesión va entero: se calcula (en otro hilo) la
    // lista de sus archivos, la orden sale con ella y tu pareja lo instala en su Penumbra. Después, como ya
    // lo tiene, solo viaja la orden (prenda y opciones).
    public ActionResult SendMod(ModOp op)
    {
        if (!Ready) return new ActionResult("You're not connected to your partner.", true);
        if (!PartnerAllows.Allows(PartnerOpCodec.OpName(op))) return new ActionResult("Your partner doesn't allow that.", true);
        if (!files.IsReady) return new ActionResult(NoCacheFolder, true);
        string root;
        IReadOnlyDictionary<string, IReadOnlyList<string>> options;
        try
        {
            root = penumbra.ModRoot();
            options = op.Options ?? MyCurrentOptions(op.Directory);
        }
        catch (Exception)
        {
            return new ActionResult("Penumbra isn't available.", true);
        }
        op = op with { Options = options };

        if (sentBundles.Contains(op.Directory))
        {
            Send("op", PartnerOpCodec.Encode(op));
            return new ActionResult($"Sent \"{op.Name}\" to your partner.", false);
        }
        // Si ya se está calculando, solo cambia qué se pide (lo último que elegiste).
        if (preparing.TryGetValue(op.Directory, out var running)) preparing[op.Directory] = (running.Task, op, running.PreviewOptions);
        else
        {
            var (directory, name) = (op.Directory, op.Name);
            preparing[directory] = (Task.Run(() => Prepare(root, directory, name, options)), op, options);
        }
        return new ActionResult($"Preparing \"{op.Name}\" for your partner...", false);
    }

    // Lo que falta por recibir y lo que se está mandando, para mostrarlo.
    public (int Files, long Bytes, int Sending, DownloadBlock Blocked) TransferStatus =>
        transfers is { } t ? (t.Pending.Files, t.Pending.Bytes, t.Uploading, t.Blocked) : (0, 0, 0, DownloadBlock.None);

    public const long Gigabyte = 1024L * 1024 * 1024;

    // Lo que queda libre en el disco donde caen los archivos (la caché y la carpeta de Penumbra; el menor).
    private long FreeBytes()
    {
        var free = long.MaxValue;
        foreach (var folder in new[] { files.CacheDir, penumbra.ModRoot() }.OfType<string>())
        {
            try
            {
                if (Path.GetPathRoot(Path.GetFullPath(folder)) is { Length: > 0 } drive) free = Math.Min(free, new DriveInfo(drive).AvailableFreeSpace);
            }
            catch (Exception) { /* sin acceso a ese disco: no se limita por él */ }
        }
        return free;
    }

    // Por qué no se pudo descargar un mod, para decírtelo.
    private string BlockedMessage(string modName) => transfers?.Blocked switch
    {
        DownloadBlock.DiskSpace => $"\"{modName}\" wasn't downloaded: your disk would have less than {FileTransfers.MinFreeBytes / Gigabyte} GB free.",
        _ => $"\"{modName}\" wasn't downloaded: this session reached your download limit ({config.MaxDownloadGb} GB). You can raise it in Settings.",
    };

    // Se cancelaron las transferencias (tú o tu pareja).
    public event Action? TransfersCancelled;

    // Cancela todo lo que va y viene (lo que se descarga, lo que se envía y los mods por llegar) y se lo
    // dice a tu pareja para que haga lo mismo. fromPartner: lo pidió tu pareja (no se le vuelve a avisar).
    public void CancelTransfers(bool fromPartner = false)
    {
        if (transfers is null && incoming.Count == 0 && preparing.Count == 0) return;
        transfers?.CancelDownloads();
        transfers?.CancelUploads();
        foreach (var (directory, pending) in incoming)
        {
            RemovePreview(directory, pending, redraw: true);
            if (pending is { Install: { } install, TempFolder: { } temp }) abandonedInstalls.Add((install, temp));
        }
        incoming.Clear();
        preparing.Clear();
        sentBundles.Clear(); // la próxima vez se manda la lista del mod otra vez
        TransfersCancelled?.Invoke();
        if (fromPartner) Tell("Your partner cancelled the mod transfers.", false, warning: true);
        else
        {
            Send("cancel", new JObject());
            Tell("Cancelled the mod transfers.", false, warning: true);
        }
    }

    private IReadOnlyDictionary<string, IReadOnlyList<string>> MyCurrentOptions(string directory) =>
        localPlayer() is { } me && penumbra.GetOptions(me.Index, directory) is { } selection
            ? selection.ToSettings()
            : new Dictionary<string, IReadOnlyList<string>>();

    // Lo que respondió la pareja a tus órdenes, para mostrarlo.
    public bool TryTakeResult(out (string Text, bool IsError, bool IsWarning) result) => results.TryDequeue(out result);

    public void Tick()
    {
        TickAbandonedInstalls();
        if (session is null) return;
        if (session.State != SessionState.Connected)
        {
            if (wasConnected)
            {
                // La pareja se fue o se cortó: quitar el reflejo y cerrar la conexión con el relay.
                // Si llevas cosas suyas, primero se ofrece guardar el look.
                var offer = config.AskToSaveOnEnd && HasSomethingToSave;
                // Si se va a ofrecer guardar, se espera a la respuesta (FinishPartnerLeft) para revertir.
                if (!offer) RevertMyLook(declinedSave: false);
                EndPartner(keepPartnerMods: offer);
                OfferSave = offer;
                var ended = session;
                _ = Run(() => ended.Transport.DisconnectAsync());
            }
            return;
        }
        wasConnected = true;

        while (session.TryReceive(out var message)) Handle(message);
        if (State == SessionState.Connected && !Confirmed) Confirm();
        if (!Ready) return;

        if (transfers is null && files.IsReady && session.Transport is IBlobTransport blobs)
        {
            var current = session;
            transfers = new FileTransfers(blobs, current.SendAsync, files, (e, m) => log.Warning(e, m),
                maxSessionBytes: () => Math.Max(1, config.MaxDownloadGb) * Gigabyte, freeBytes: FreeBytes);
            transfers.FileArrived += () => fileArrived = true;
        }
        TickFiles();
        if (!modListSent || sharedModList != config.ShareModMatches) SendModList();

        var now = DateTime.UtcNow;
        if (now >= nextSearch) { nextSearch = now + SearchInterval; FindPartner(); }
        if (now >= nextLook) { nextLook = now + LookInterval; SendLookIfChanged(); }
        if (pendingBody is { } body && now >= nextBody)
        {
            nextBody = now + BodyInterval;
            pendingBody = null;
            Send("op", PartnerOpCodec.Encode(body));
        }
        SortNewMods(now);
        if (mirrorDirty) ApplyMirror();
        else if (packsDirty && partner is { } p && mirroredOn is not null)
        {
            packsDirty = false;
            MirrorPacks(p);
        }
    }

    private void Start(Func<PartnerSession, Task> action)
    {
        if (State != SessionState.Offline) return;
        var watch = System.Diagnostics.Stopwatch.StartNew();
        EndPartner();
        if (session is { } old)
        {
            old.Dispose();
            if (old.Transport is IAsyncDisposable disposable) _ = Run(() => disposable.DisposeAsync().AsTask());
        }
        setupError = null;
        if (!Uri.TryCreate(RelayChoice.Address(config.RelayAddress), UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
        {
            session = null;
            setupError = "The relay address must start with https://.";
            return;
        }
        session = newSession(uri.ToString());
        // Conectar (cargar la red, TLS...) va en segundo plano: en el hilo del juego congelaba la pantalla.
        var started = session;
        _ = Task.Run(() => Run(() => action(started)));
        if (watch.ElapsedMilliseconds > 50) log.Information($"Starting the session took {watch.ElapsedMilliseconds} ms on the game thread.");
    }

    private void Handle(SessionMessage message)
    {
        switch (message.Type)
        {
            case "ready":
                partnerTag = message.Data["tag"]?.Value<string>();
                PartnerAllows = Permissions.FromJson(message.Data["allow"] as JObject);
                partnerConfirmed = partnerTag is not null;
                lastSentLook = null;
                modListSent = false; // tu pareja (re)entró: necesita tu lista
                nextSearch = DateTime.MinValue;
                break;
            case "allow" when partnerConfirmed:
                PartnerAllows = Permissions.FromJson(message.Data);
                break;
            case "have" when partnerConfirmed:
                PartnerMods = ModFingerprints.FromJson(message.Data) ?? ModFingerprints.Empty;
                partnerHas.Clear();
                break;
            case "cancel" when Ready:
                CancelTransfers(fromPartner: true);
                break;
            case "look" when Ready:
                PartnerLook = ReadLook(message.Data);
                mirrorDirty = true;
                break;
            case "op" when Ready:
                RunOp(message.Data);
                break;
            case "need" when Ready:
                transfers?.OnNeed(message.Data);
                break;
            case "file" when Ready:
                transfers?.OnFile(message.Data);
                break;
            case "result" when Ready:
                Tell(message.Data["text"]?.Value<string>() ?? "", message.Data["error"]?.Value<bool>() ?? false);
                break;
            // Antes de confirmar (o tipos desconocidos): se ignora.
        }
    }

    // Una orden de la pareja: se valida, se comprueba el permiso y se aplica en ti.
    private void RunOp(JObject data)
    {
        var op = PartnerOpCodec.Decode(data);
        if (op is null)
        {
            Reply("Your partner's game couldn't read that change. Do you both have the latest version?", true);
            return;
        }
        if (!config.AllowPartner.Allows(PartnerOpCodec.OpName(op)))
        {
            Reply("Your partner doesn't allow that.", true);
            return;
        }
        if (localPlayer() is not { } me)
        {
            Reply("Your partner isn't in the game right now.", true);
            return;
        }

        var index = me.Index;
        if (op is ModOp mod)
        {
            // Mientras llega ese mod, cada orden nueva solo cambia qué ponerse cuando termine.
            if (incoming.TryGetValue(mod.Directory, out var pending))
            {
                pending.Op = mod with { Bundle = pending.Ref, Preview = null };
                return;
            }
            if (mod.Bundle is { } bundleRef && !installedFromPartner.ContainsKey(mod.Directory))
            {
                if (!files.IsReady)
                {
                    Tell($"Your partner sent you \"{mod.Name}\", but you haven't chosen the plugin cache folder yet (at the top of the main window).", true);
                    Reply($"Your partner hasn't chosen the plugin cache folder yet, so \"{mod.Name}\" can't be sent.", true);
                    return;
                }
                var arriving = incoming[mod.Directory] = new Incoming(mod with { Preview = null }, bundleRef) { Preview = mod.OptionsOnly ? null : mod.Preview };
                // Primero los archivos de la vista previa (se piden antes, así se mandan antes).
                if (arriving.Preview is { } preview) transfers?.Request(files.Missing(preview));
                transfers?.Request([(bundleRef.Hash, bundleRef.Size, ".json")]);
                Tell($"Receiving \"{mod.Name}\" from your partner...", false);
                Reply($"Sending \"{mod.Name}\" to your partner...", false);
                return;
            }
            // Se usaba tu propia copia y tu pareja eligió otras opciones: ¿la tuya sigue sirviendo? Si no,
            // se descarga la suya (la tuya se deja de usar cuando llegue).
            if (yourCopies.TryGetValue(mod.Directory, out var yours) && !PartnerOpCodec.SameOptions(mod.Options, yours.Options))
            {
                yourCopies.Remove(mod.Directory);
                installedFromPartner.Remove(mod.Directory, out var local);
                var again = incoming[mod.Directory] = new Incoming(mod with { Bundle = yours.Ref, Preview = null }, yours.Ref)
                {
                    Bundle = yours.Bundle,
                    LocalCandidates = local is null ? [] : [local],
                    ReplacesLocal = local,
                };
                StartCheck(again);
                return;
            }
            // Ya instalado: se usa tu copia (puede tener otro nombre de carpeta, p. ej. "(from partner)").
            if (installedFromPartner.TryGetValue(mod.Directory, out var mine)) op = mod with { Directory = mine };
        }
        if (op is PreferModOp prefer && installedFromPartner.TryGetValue(prefer.Directory, out var mineToo))
            op = prefer with { Directory = mineToo };

        var result = op switch
        {
            DressOp d => d.DyeOnly ? dresser.Dye(index, d.Slot, d.ItemId, d.Dye1, d.Dye2) : dresser.Dress(index, d.Slot, d.ItemId, d.Dye1, d.Dye2),
            ModOp { OptionsOnly: true } m => dresser.ChangeModOptions(index, new ModRef(m.Directory, m.Name), m.Options ?? new Dictionary<string, IReadOnlyList<string>>()),
            ModOp m => dresser.DressWithMod(index, m.Slot, new ModRef(m.Directory, m.Name), m.ItemId, m.Dye1, m.Dye2, m.Options),
            AdvancedDyesOp a => dresser.SetAdvancedDyes(index, a.Rows, a.Legacy),
            ResetDyesOp r => dresser.ResetAdvancedDyes(index, r.Rows),
            BodyOp { ProfileJson: { } json } => dresser.SetBodyFromPartner(index, json),
            BodyOp => dresser.ResetBody(),
            RevertOp => dresser.RevertAll(index),
            RevertSlotOp s => dresser.RevertSlot(index, s.Slot),
            PreferModOp p => dresser.PreferMod(index, new ModRef(p.Directory, p.Name)),
            _ => new ActionResult("Unknown change.", true),
        };
        Done(result, op switch
        {
            DressOp { DyeOnly: true } => "Dyed your partner's gear.",
            DressOp => "Your partner is wearing it now.",
            ModOp { OptionsOnly: true } m => $"Changed the options of \"{m.Name}\" on your partner.",
            ModOp m => $"Your partner is wearing \"{m.Name}\" now.",
            AdvancedDyesOp or ResetDyesOp => "Updated your partner's advanced dyes.",
            BodyOp { ProfileJson: not null } => "Updated your partner's body.",
            BodyOp => "Your partner is back to their own body.",
            RevertOp => "Your partner is back to how they were.",
            RevertSlotOp s => $"Your partner's {s.Slot.DisplayName().ToLowerInvariant()} is back to how it was.",
            PreferModOp p => $"\"{p.Name}\" shows on your partner now.",
            _ => result.Message,
        });
        nextLook = DateTime.MinValue; // que vea el cambio cuanto antes
    }

    // Un cambio de tu pareja ya hecho: tú ves el mensaje tal cual ("... from your partner") y tu pareja
    // uno escrito para ella. Los errores le llegan con el aviso de que pasaron de tu lado.
    private void Done(ActionResult result, string forPartner)
    {
        Tell(result.Message, result.IsError);
        if (result.IsError) Reply($"On your partner's side: {result.Message}", true);
        else if (result.Message == "Nothing to revert.") Reply(result.Message, false);
        else Reply(forPartner, false);
    }

    // Un mensaje para tu propia ventana.
    private void Tell(string text, bool error, bool warning = false)
    {
        results.Enqueue((text, error, warning));
        while (results.Count > 20) results.Dequeue();
    }

    private void Reply(string text, bool error) => Send("result", new JObject { ["text"] = text, ["error"] = error });

    // Le manda a la pareja cómo te ves ahora (solo si cambió).
    private void SendLookIfChanged()
    {
        if (localPlayer() is not { } me) return;
        string? glamour;
        string? body;
        try
        {
            glamour = glamourer.CaptureState(me.Index);
            body = dresser.CurrentBodyJson ?? customizePlus.GetActiveProfileJson(me.Index);
        }
        catch (Exception)
        {
            return; // Glamourer o C+ no disponibles por ahora
        }

        var look = new JObject
        {
            ["glamour"] = glamour,
            ["body"] = body,
            // Con los nombres de carpeta de tu pareja (tu copia puede llamarse "X (from partner)").
            ["mods"] = new JArray(dresser.ActiveMods.Select(d => installedFromPartner.FirstOrDefault(m => m.Value == d).Key ?? d)),
            ["packs"] = new JArray(MyPacks().Select(p => p.ToJson())),
            ["changes"] = dresser.HasChanges,
        };
        var text = look.ToString();
        if (text == lastSentLook) return;
        lastSentLook = text;
        Send("look", look);
    }

    private static PartnerLook ReadLook(JObject data)
    {
        static string? Text(JToken? t, int max) => t?.Type == JTokenType.String && t.Value<string>() is { } s && s.Length <= max ? s : null;
        var mods = data["mods"] is JArray list
            ? list.Where(m => m.Type == JTokenType.String).Select(m => m.Value<string>()!).Take(256).ToList()
            : [];
        var packs = data["packs"] is JArray packList
            ? packList.Take(PartnerLook.MaxPacks).Select(ModPack.FromJson).OfType<ModPack>().DistinctBy(p => p.Directory).ToList()
            : [];
        return new PartnerLook(
            Text(data["glamour"], 64 * 1024),
            Text(data["body"], PartnerOpCodec.MaxProfileChars),
            mods,
            data["changes"]?.Type == JTokenType.Boolean && data["changes"]!.Value<bool>(),
            packs);
    }

    // Busca a la pareja entre los jugadores cercanos comparando etiquetas (nunca nombres por la red).
    private void FindPartner()
    {
        if (partnerTag is null || session is null) return;
        NearbyPlayer? found = null;
        foreach (var player in nearbyPlayers())
        {
            if (session.IdentityTag(player.Name, player.WorldId) == partnerTag)
            {
                found = player;
                break;
            }
        }
        if (found?.Address != partner?.Address) mirrorDirty = true;
        partner = found;
    }

    // En tu pantalla, pone en tu pareja el look que ella ve.
    private void ApplyMirror()
    {
        mirrorDirty = false;
        if (partner is not { } p) return;
        if (mirroredOn is { } old && old.Address != p.Address) RemoveMirror();

        try
        {
            if (PartnerLook.Glamour is { } state) glamourer.ApplyMirror(p.Index, state);
            if (PartnerLook.Body is { } body)
            {
                if (body != mirroredBodyJson || mirroredOn?.Address != p.Address)
                {
                    var (code, id) = customizePlus.SetTemporaryProfileWithId(p.Index, body);
                    if (code == CustomizePlusIpc.Success)
                    {
                        (mirroredBody, mirroredBodyJson) = (id, body);
                        var scaled = BodyProfile.ScalesWholeBody(body);
                        if (mirroredScaled && !scaled) RedrawPartner(p.Index);
                        mirroredScaled = scaled;
                    }
                }
            }
            else if (mirroredBody is { } bodyId)
            {
                if (customizePlus.DeleteTemporaryProfile(bodyId) != CustomizePlusIpc.Success)
                    customizePlus.DeleteTemporaryProfile(p.Index);
                (mirroredBody, mirroredBodyJson) = (null, null);
                if (mirroredScaled) RedrawPartner(p.Index);
                mirroredScaled = false;
            }
            mirroredOn = (p.Index, p.Address, p.Name);
            MirrorPacks(p);
        }
        catch (Exception e)
        {
            log.Warning(e, "Could not show your partner's look.");
        }
    }

    private void RemoveMirror()
    {
        try
        {
            if (mirroredOn is { } m)
            {
                // Si sigue en el mismo lugar, por índice; si no, por nombre (solo en tu PC).
                if (partner?.Address == m.Address) glamourer.RemoveMirror(m.Index);
                else glamourer.RemoveMirror(m.Name);
            }
            if (mirroredBody is { } id) customizePlus.DeleteTemporaryProfile(id);
            if (mirroredScaled && mirroredOn is { } shown && partner?.Address == shown.Address) RedrawPartner(shown.Index);
        }
        catch (Exception) { /* Glamourer o C+ descargados: ya no hay reflejo */ }
        foreach (var (directory, mounted) in mirroredPacks)
            try { penumbra.RemoveFiles(MirrorTag(directory), mounted.Collection); } catch (Exception) { }
        mirroredPacks.Clear();
        mirroredOn = null;
        mirroredBody = null;
        mirroredBodyJson = null;
        mirroredScaled = false;
    }

    // C+ deja puesto el último tamaño general en tu pantalla: redibujar a tu pareja lo devuelve.
    private void RedrawPartner(int index)
    {
        try { penumbra.Redraw(index); }
        catch (Exception) { /* sin Penumbra: se arregla al cambiar de zona */ }
    }

    // Termina todo lo de la pareja: quita el reflejo y olvida lo que se sabía de ella.
    // Tu pareja se fue (o se cortó) y llevas cosas suyas: antes de borrar sus mods, la ventana te ofrece
    // guardar el look. Responde con DiscardPartnerMods (después de guardar o no).
    public bool OfferSave { get; private set; }

    // ¿Hay algo que guardar? (cambios tuyos o mods que te mandó tu pareja.)
    // Si al terminar la sesión se pregunta por guardar el look (ajuste).
    public bool AskToSaveOnEnd => config.AskToSaveOnEnd;

    public bool HasSomethingToSave => dresser.HasChanges || temporaryMods.HasAny;

    // Respuesta al "tu pareja se fue, ¿guardas el look?": primero tu look (según el ajuste, o sí o sí si no
    // guardaste) y después se borran los mods suyos que no guardaste.
    public void FinishPartnerLeft(bool saved)
    {
        RevertMyLook(declinedSave: !saved);
        DiscardPartnerMods();
    }

    // Vuelve a como estabas antes de los cambios de esta sesión, si toca (ver SessionEnd).
    private void RevertMyLook(bool declinedSave)
    {
        if (!SessionEnd.ShouldRevert(config.RevertOnSessionEnd, declinedSave) || !dresser.HasChanges) return;
        if (localPlayer() is not { } me) return;
        try
        {
            var result = dresser.RevertAll(me.Index);
            Tell(result.IsError ? result.Message : "The session ended: you are back to your own look.", result.IsError);
        }
        catch (Exception e)
        {
            log.Warning(e, "Could not revert your look when the session ended.");
        }
    }

    // Borra los mods que te mandó tu pareja y no guardaste.
    public void DiscardPartnerMods()
    {
        OfferSave = false;
        // Las copias que siguen en curso se borran cuando terminen (borrarlas a medias choca con la copia).
        var copying = incoming.Values.Where(m => m.Install is { IsCompleted: false }).Select(m => m.TempFolder)
            .Concat(abandonedInstalls.Select(a => a.TempFolder)).OfType<string>().ToHashSet();
        try { temporaryMods.RemoveAll(copying); }
        catch (Exception e) { log.Warning(e, "Could not remove the mods from your partner."); }
    }

    private void EndPartner(bool keepPartnerMods = false)
    {
        RemoveMirror();
        wasConnected = false;
        Confirmed = false;
        partnerConfirmed = false;
        partnerTag = null;
        partner = null;
        PartnerAllows = Permissions.None;
        PartnerLook = PartnerLook.Empty;
        lastSentLook = null;
        pendingBody = null;
        results.Clear();
        transfers?.Dispose();
        transfers = null;
        fileArrived = false;
        // Los mods que te mandó tu pareja eran solo para esta sesión (salvo que esperen a que decidas guardar).
        pendingSorts.Clear();
        if (!keepPartnerMods) DiscardPartnerMods();
        // La caché no pasa del tope: lo más viejo se borra (solo archivos del plugin).
        var store = files;
        _ = Task.Run(() =>
        {
            try { store.Trim(FileStore.DefaultMaxCacheBytes); }
            catch (Exception e) { log.Warning(e, "Could not trim the mod file cache."); }
        });
        preparing.Clear();
        sentBundles.Clear();
        // Si un mod se estaba copiando a Penumbra, se vigila hasta que termine para borrarlo.
        foreach (var (directory, pending) in incoming)
        {
            RemovePreview(directory, pending, redraw: true);
            if (pending is { Install: { } install, TempFolder: { } temp }) abandonedInstalls.Add((install, temp));
        }
        incoming.Clear();
        installedFromPartner.Clear();
        yourCopies.Clear();
        PartnerMods = ModFingerprints.Empty;
        partnerHas.Clear();
        modListSent = false;
    }

    // ---------------------------------------------------------------- Archivos de mods

    private void TickFiles()
    {
        // Tus mods: cuando la lista está calculada, sale la orden con ella.
        foreach (var (directory, (task, op, previewOptions)) in preparing.ToList())
        {
            if (!task.IsCompleted) continue;
            preparing.Remove(directory);
            if (task.IsCompletedSuccessfully)
            {
                // La vista previa solo sirve si sigue siendo lo que elegiste (pudiste cambiar opciones mientras).
                var preview = !op.OptionsOnly && PartnerOpCodec.SameOptions(op.Options, previewOptions) ? task.Result.Preview : null;
                Send("op", PartnerOpCodec.Encode(op with { Bundle = task.Result.Ref, Preview = preview }));
                sentBundles.Add(directory);
                Tell($"Sending \"{op.Name}\" to your partner ({Megabytes(task.Result.Bundle.TotalBytes)} if they don't have it).", false);
            }
            else
            {
                var reason = task.Exception?.InnerException;
                if (reason is not InvalidDataException) log.Warning(reason ?? task.Exception!, "Could not prepare a mod for your partner.");
                Tell(reason is InvalidDataException ? reason.Message : $"Couldn't read the files of \"{op.Name}\".", true);
            }
        }

        var retry = DateTime.UtcNow >= nextFileRetry;
        if (retry) nextFileRetry = DateTime.UtcNow + RetryFilesInterval;
        var arrived = fileArrived;
        fileArrived = false;
        foreach (var (directory, mod) in incoming.ToList()) TickIncoming(directory, mod, arrived, retry);
        if (arrived) packsDirty = true;
    }

    // Un mod que te está mandando tu pareja, por pasos: lista → ¿ya lo tienes? → descargar → instalar.
    private sealed class Incoming(ModOp op, BundleRef reference)
    {
        public ModOp Op = op;                 // lo último que pidió tu pareja con ese mod
        public readonly BundleRef Ref = reference;
        public ModBundle? Bundle;
        public Task<(string? Directory, bool Yours)>? Check; // ¿ya está instalado, o tienes uno igual? (calcular hashes tarda)
        public IReadOnlyDictionary<string, IReadOnlyList<string>>? CheckedOptions;
        public string[] LocalCandidates = [];  // tus mods con el mismo nombre (o carpeta)
        public bool WaitingSettings;           // esperando los .json de tu pareja para comparar
        public bool Downloading;
        public Task<(string Directory, bool Created)>? Install;
        public string? TempFolder;            // donde se arma (anotada como temporal mientras se copia)
        public ModPack? Preview;              // solo las opciones elegidas, para verlo antes de que llegue todo
        public bool PreviewChecked;
        public Guid? PreviewShownIn;          // colección donde está montada la vista previa
        public string? ReplacesLocal;          // tu copia que se usaba antes (se deja de usar si llega la de tu pareja)
    }

    // Mods de tu pareja para los que se usa tu propia copia (porque se ve igual): la lista de su mod y las
    // opciones con que se comparó, por si elige otras.
    private readonly Dictionary<string, (BundleRef Ref, ModBundle Bundle, IReadOnlyDictionary<string, IReadOnlyList<string>>? Options)> yourCopies = [];

    // Tus mods que se llaman igual que el de tu pareja (o con la misma carpeta). Los que te mandó tu pareja
    // no cuentan: esos ya los revisa FindInstalled.
    private string[] LocalCandidates(ModBundle bundle)
    {
        try
        {
            var name = bundle.Name.Trim();
            return penumbra.ModNames()
                .Where(m => !temporaryMods.IsTemporary(m.Key)
                    && (string.Equals(m.Value.Trim(), name, StringComparison.OrdinalIgnoreCase)
                        || string.Equals(m.Key, bundle.Directory, StringComparison.OrdinalIgnoreCase)))
                .Select(m => m.Key)
                .Take(5)
                .ToArray();
        }
        catch (Exception) { return []; }
    }

    // En otro hilo: ¿ya está instalado tal cual? Si no, ¿tienes uno que se ve igual con esas opciones?
    private void StartCheck(Incoming mod)
    {
        var root = penumbra.ModRoot();
        var bundle = mod.Bundle!;
        var options = mod.CheckedOptions = mod.Op.Options;
        var candidates = mod.LocalCandidates;
        mod.Check = Task.Run(() =>
        {
            if (files.FindInstalled(root, bundle) is { } same) return ((string?)same, false);
            if (candidates.Length > 0
                && files.FindSameLocal(root, bundle, options ?? new Dictionary<string, IReadOnlyList<string>>(), candidates) is { } local)
                return (local, true);
            return ((string?)null, false);
        });
    }

    private sealed record Prepared(ModBundle Bundle, BundleRef Ref, ModPack? Preview);

    // Lo más que puede ocupar la vista previa dentro de la orden (el relay acepta mensajes de 1 MB).
    private const int MaxPreviewChars = 256 * 1024;

    // En otro hilo: la lista del mod entero y, aparte, solo lo de las opciones elegidas (la vista previa).
    private Prepared Prepare(string root, string directory, string name, IReadOnlyDictionary<string, IReadOnlyList<string>> options)
    {
        var (bundle, reference) = files.BuildBundle(root, directory, name);
        ModPack? preview = null;
        try
        {
            preview = files.BuildPack(root, directory, name, options);
            if (preview.IsEmpty || preview.ToJson().ToString(Newtonsoft.Json.Formatting.None).Length > MaxPreviewChars) preview = null;
        }
        catch (Exception e)
        {
            log.Debug($"No preview for \"{name}\": {e.Message}");
        }
        return new Prepared(bundle, reference, preview);
    }

    private static string PreviewTag(string directory) => $"DressUpWFriends preview: {directory}";

    // Cuando ya llegaron los archivos de la vista previa: se montan como mod temporal en tu colección y te
    // pones la prenda. El mod entero sigue bajando y, al instalarse, reemplaza a la vista previa.
    private void TryShowPreview(string directory, Incoming mod, bool retry)
    {
        if (mod.Preview is not { } preview || mod.PreviewShownIn is not null || mod.Install is not null) return;
        if (files.Redirections(preview) is not { } redirections)
        {
            if (retry) transfers?.Request(files.Missing(preview));
            return;
        }
        if (localPlayer() is not { } me) return;
        Guid? collection;
        try { collection = penumbra.CollectionOf(me.Index); }
        catch (Exception) { return; }
        if (collection is not { } target) return;

        var ec = penumbra.AddFiles(PreviewTag(directory), target, redirections, preview.Manipulations);
        if (ec is not (PenumbraApiEc.Success or PenumbraApiEc.NothingChanged))
        {
            log.Debug($"Penumbra didn't take the preview of \"{preview.Name}\": {ec}.");
            mod.Preview = null; // se espera al mod entero, como antes
            return;
        }
        mod.PreviewShownIn = target;
        var op = mod.Op;
        var result = dresser.Dress(me.Index, op.Slot, op.ItemId, op.Dye1, op.Dye2);
        penumbra.Redraw(me.Index);
        if (result.IsError)
        {
            Tell(result.Message, true);
            return;
        }
        Tell($"Wearing \"{op.Name}\" while the rest of the mod downloads...", false);
        Reply($"Your partner is wearing \"{op.Name}\" now (the rest of the mod is still on its way).", false);
        nextLook = DateTime.MinValue;
    }

    private void RemovePreview(string directory, Incoming mod, bool redraw)
    {
        if (mod.PreviewShownIn is not { } collection) return;
        mod.PreviewShownIn = null;
        try { penumbra.RemoveFiles(PreviewTag(directory), collection); } catch (Exception) { }
        if (redraw && localPlayer() is { } me)
            try { penumbra.Redraw(me.Index); } catch (Exception) { }
    }

    // Copias a Penumbra que seguían en curso cuando terminó la sesión: al acabar, se borran (nadie las
    // pidió guardar). Se revisan aunque ya no haya sesión.
    private readonly List<(Task<(string Directory, bool Created)> Install, string TempFolder)> abandonedInstalls = [];

    private void TickAbandonedInstalls()
    {
        for (var i = abandonedInstalls.Count - 1; i >= 0; i--)
        {
            var (install, temp) = abandonedInstalls[i];
            if (!install.IsCompleted) continue;
            abandonedInstalls.RemoveAt(i);
            try
            {
                if (install.IsCompletedSuccessfully && install.Result.Created)
                {
                    temporaryMods.Add(install.Result.Directory);
                    temporaryMods.RemoveOne(install.Result.Directory);
                }
                temporaryMods.RemoveOne(temp);
            }
            catch (Exception e) { log.Warning(e, "Could not remove a mod that arrived after the session ended."); }
        }
    }

    private void TickIncoming(string directory, Incoming mod, bool arrived, bool retry)
    {
        try
        {
            if (mod.PreviewShownIn is not null && !dresser.HasChanges)
            {
                // Lo revertiste (o tu pareja): la vista previa se quita; el mod se pone al terminar de llegar.
                RemovePreview(directory, mod, redraw: true);
                mod.Preview = null;
            }
            else if (mod.Preview is not null && (arrived || retry || !mod.PreviewChecked))
            {
                mod.PreviewChecked = true;
                TryShowPreview(directory, mod, retry);
            }
            if (mod.Bundle is null)
            {
                if (!files.Has(mod.Ref.Hash))
                {
                    if (retry) transfers?.Request([(mod.Ref.Hash, mod.Ref.Size, ".json")]);
                    return;
                }
                if (files.ReadBundle(mod.Ref) is not { } bundle || bundle.Directory != directory)
                {
                    FailIncoming(directory, mod, "The list of files of that mod couldn't be read.");
                    return;
                }
                mod.Bundle = bundle;
                mod.LocalCandidates = LocalCandidates(bundle);
                var settings = mod.LocalCandidates.Length > 0 ? files.MissingSettings(bundle) : [];
                if (settings.Count > 0)
                {
                    mod.WaitingSettings = true;
                    transfers?.Request(settings);
                    return;
                }
                StartCheck(mod);
                return;
            }
            if (mod.WaitingSettings)
            {
                if (!arrived && !retry) return;
                var settings = files.MissingSettings(mod.Bundle);
                if (settings.Count > 0)
                {
                    if (retry) transfers?.Request(settings);
                    return;
                }
                mod.WaitingSettings = false;
                StartCheck(mod);
                return;
            }
            if (mod.Check is { } check)
            {
                if (!check.IsCompleted) return;
                mod.Check = null;
                // Tu pareja cambió de opciones mientras se comparaba: se vuelve a comparar con las nuevas.
                if (!PartnerOpCodec.SameOptions(mod.CheckedOptions, mod.Op.Options))
                {
                    StartCheck(mod);
                    return;
                }
                if (check.Result.Directory is { } already)
                {
                    FinishIncoming(directory, mod, already, isNew: false, yours: check.Result.Yours);
                    return;
                }
                var missing = files.Missing(mod.Bundle);
                mod.Downloading = true;
                if (missing.Count == 0) arrived = true; // ya estaba todo en la caché: a instalar
                else
                {
                    if (transfers?.Request(missing) == false)
                    {
                        FailIncoming(directory, mod, BlockedMessage(mod.Bundle.Name));
                        return;
                    }
                    Tell($"Downloading \"{mod.Bundle.Name}\" ({Megabytes(missing.Sum(m => m.Size))})...", false);
                    return;
                }
            }
            if (mod.Downloading)
            {
                if (!arrived && !retry) return;
                var missing = files.Missing(mod.Bundle);
                if (missing.Count > 0)
                {
                    if (retry && transfers?.Request(missing) == false) // por si algo falló, se vuelve a pedir
                        FailIncoming(directory, mod, BlockedMessage(mod.Bundle.Name));
                    return;
                }
                mod.Downloading = false;
                var root = penumbra.ModRoot();
                var bundle = mod.Bundle;
                var temp = mod.TempFolder = FileStore.DownloadFolderName(mod.Ref);
                temporaryMods.Add(temp);
                mod.Install = Task.Run(() => files.Install(root, bundle, temp));
                return;
            }
            if (mod.Install is { IsCompleted: true } install)
            {
                // Ya se movió (o falló): la carpeta de armado ya no debe quedar.
                if (mod.TempFolder is { } temp) temporaryMods.RemoveOne(temp);
                if (install.IsCompletedSuccessfully) FinishIncoming(directory, mod, install.Result.Directory, isNew: install.Result.Created);
                else
                {
                    log.Warning(install.Exception!, "Could not install a mod from your partner.");
                    FailIncoming(directory, mod, $"\"{mod.Bundle.Name}\" couldn't be saved in your Penumbra folder.");
                }
            }
        }
        catch (Exception e)
        {
            log.Warning(e, "Could not receive a mod from your partner.");
            FailIncoming(directory, mod, "Penumbra isn't available.");
        }
    }

    private void FailIncoming(string directory, Incoming mod, string message)
    {
        incoming.Remove(directory);
        RemovePreview(directory, mod, redraw: true);
        Tell(message, true);
        Reply($"On your partner's side: {message}", true);
    }

    // El mod ya está en tu carpeta de Penumbra: se registra (en la carpeta DressUpWFriends) y te lo pones.
    private void FinishIncoming(string directory, Incoming mod, string installedAs, bool isNew, bool yours = false)
    {
        incoming.Remove(directory);
        RemovePreview(directory, mod, redraw: false); // DressWithMod vuelve a dibujar al personaje
        // Aunque la carpeta ya estuviera, puede que Penumbra no la tenga cargada; agregarla de nuevo no hace daño.
        var ec = penumbra.AddInstalledMod(installedAs);
        if (ec is not (PenumbraApiEc.Success or PenumbraApiEc.NothingChanged))
        {
            log.Warning($"Penumbra didn't add the mod from your partner: {ec}.");
            FailIncoming(directory, mod, PenumbraIpc.Describe(ec));
            return;
        }
        if (isNew)
        {
            temporaryMods.Add(installedAs);
            pendingSorts.Add((installedAs, $"{SortFolder}/{mod.Bundle!.Name.Replace('/', '-')}", DateTime.UtcNow.AddSeconds(15)));
            Tell($"Added \"{mod.Bundle.Name}\" to your Penumbra for this session (folder {SortFolder}).", false);
        }
        installedFromPartner[directory] = installedAs;
        if (yours)
        {
            yourCopies[directory] = (mod.Ref, mod.Bundle!, mod.Op.Options);
            Tell($"You already have \"{mod.Bundle!.Name}\": using yours, nothing to download.", false);
            Reply($"Your partner already has \"{mod.Bundle.Name}\": nothing to send.", false);
        }

        if (localPlayer() is not { } me) return;
        // Tu copia ya no sirve con estas opciones: se deja de usar para que no choque con la de tu pareja.
        if (mod.ReplacesLocal is { } old && old != installedAs) dresser.DropMod(me.Index, old);
        var op = mod.Op with { Directory = installedAs, Bundle = null };
        var result = op.OptionsOnly
            ? dresser.ChangeModOptions(me.Index, new ModRef(op.Directory, op.Name), op.Options ?? new Dictionary<string, IReadOnlyList<string>>())
            : dresser.DressWithMod(me.Index, op.Slot, new ModRef(op.Directory, op.Name), op.ItemId, op.Dye1, op.Dye2, op.Options);
        Done(result, $"Your partner is wearing \"{op.Name}\" now.");
        nextLook = DateTime.MinValue;
    }

    // Mueve los mods recién instalados a la carpeta DressUpWFriends de la lista de Penumbra (reintenta).
    private void SortNewMods(DateTime now)
    {
        if (pendingSorts.Count == 0 || now < nextSort) return;
        nextSort = now.AddSeconds(1);
        for (var i = pendingSorts.Count - 1; i >= 0; i--)
        {
            var (directory, path, giveUp) = pendingSorts[i];
            PenumbraApiEc ec;
            try { ec = penumbra.SortInto(directory, path); }
            catch (Exception) { ec = PenumbraApiEc.SystemDisposed; }
            if (ec == PenumbraApiEc.Success) pendingSorts.RemoveAt(i);
            else if (now >= giveUp)
            {
                pendingSorts.RemoveAt(i);
                log.Information($"Couldn't move \"{directory}\" into the {SortFolder} folder of Penumbra: {ec}.");
            }
        }
    }

    // La carpeta de la lista de Penumbra donde quedan los mods que te mandan (de los ajustes).
    private string SortFolder => PenumbraFolder;

    // Los mods que llevas puestos con nuestro plugin, como paquetes (para que tu pareja los vea).
    private IEnumerable<ModPack> MyPacks()
    {
        var packs = new Dictionary<string, ModPack>();
        string? root = null;
        foreach (var (mod, options) in dresser.OwnMods)
        {
            IReadOnlyDictionary<string, IReadOnlyList<string>> chosen;
            try
            {
                root ??= penumbra.ModRoot();
                chosen = options ?? MyCurrentOptions(mod.Directory);
            }
            catch (Exception)
            {
                continue;
            }
            var key = mod.Directory + "\n" + new JObject(chosen.Select(g => new JProperty(g.Key, new JArray(g.Value)))).ToString(Newtonsoft.Json.Formatting.None);
            if (!ownPacks.TryGetValue(key, out var task))
            {
                var modRoot = root;
                ownPacks[key] = task = Task.Run(() => files.BuildPack(modRoot, mod.Directory, mod.Name, chosen));
            }
            if (task.IsCompletedSuccessfully) packs[mod.Directory] = task.Result;
        }
        // Lo que llevas en vista previa (mientras llega el mod entero) también se le muestra a tu pareja.
        foreach (var mod in incoming.Values)
            if (mod is { PreviewShownIn: not null, Preview: { } preview }) packs.TryAdd(preview.Directory, preview);
        return packs.Values.Take(PartnerLook.MaxPacks);
    }

    private static string MirrorTag(string directory) => $"DressUpWFriends partner: {directory}";

    // En tu pantalla, monta en tu pareja los archivos de los mods que lleva (pide los que falten).
    private void MirrorPacks(NearbyPlayer p)
    {
        Guid? collection;
        try { collection = penumbra.OwnCollectionOf(p.Index); }
        catch (Exception) { return; }
        if (collection is not { } target) return;

        var wanted = PartnerLook.Packs.ToDictionary(pack => pack.Directory);
        var changed = false;
        foreach (var (directory, mounted) in mirroredPacks.ToList())
        {
            if (wanted.TryGetValue(directory, out var pack) && Signature(pack) == mounted.Signature && mounted.Collection == target) continue;
            try { penumbra.RemoveFiles(MirrorTag(directory), mounted.Collection); } catch (Exception) { }
            mirroredPacks.Remove(directory);
            changed = true;
        }
        foreach (var pack in wanted.Values)
        {
            if (mirroredPacks.ContainsKey(pack.Directory)) continue;
            if (files.Redirections(pack) is not { } redirections)
            {
                transfers?.Request(files.Missing(pack));
                continue;
            }
            var ec = penumbra.AddFiles(MirrorTag(pack.Directory), target, redirections, pack.Manipulations);
            log.Debug($"Showing \"{pack.Name}\" on your partner: Penumbra says {ec}.");
            if (ec is PenumbraApiEc.Success or PenumbraApiEc.NothingChanged)
            {
                mirroredPacks[pack.Directory] = (target, Signature(pack));
                changed = true;
            }
        }
        if (changed) penumbra.Redraw(p.Index);
    }

    private static string Signature(ModPack pack) => pack.ToJson().ToString(Newtonsoft.Json.Formatting.None);

    private static string Megabytes(long bytes) => bytes < 1024 * 1024 ? $"{Math.Max(1, bytes / 1024)} KB" : $"{bytes / (1024.0 * 1024):0.#} MB";

    private void Send(string type, JObject data)
    {
        var current = session;
        if (current is null) return;
        _ = Run(() => current.SendAsync(type, data));
    }

    private async Task Run(Func<Task> action)
    {
        try { await action(); }
        catch (Exception e) { log.Debug(e, "Relay call failed."); }
    }

    public void Dispose()
    {
        Leave();
        session?.Dispose();
    }
}
