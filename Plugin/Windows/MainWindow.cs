using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Components;
using Dalamud.Interface.Windowing;
using DressUpWFriends.Plugin.Dressing;
using DressUpWFriends.Plugin.Network;
using DressUpWFriends.Plugin.Interop;
using DressUpWFriends.Plugin.Ipc;
using DressUpWFriends.Plugin.Mods;
using Glamourer.Api.Enums;

namespace DressUpWFriends.Plugin.Windows;

// Ventana principal. ImGui la dibuja en cada frame, así que aquí solo se dibuja: las llamadas a
// Glamourer (más caras) se hacen al abrir, al pulsar botones o tras un cambio, nunca en cada frame.
public sealed partial class MainWindow : Window
{
    private static Vector4 Green => Theme.Good;
    private static Vector4 Red => Theme.Bad;
    private static Vector4 Grey => Theme.TextSoft;   // sigue al tema elegido
    private static Vector4 Yellow => Theme.Warn;

    // La paleta violeta se pone antes de abrir la ventana (así también pinta la barra de título) y se quita al cerrarla.
    private (int Colors, int Vars) themePushed;
    public override void PreDraw() => themePushed = Theme.Push();
    public override void PostDraw() => Theme.Pop(themePushed);

    private readonly Func<IReadOnlyList<IpcStatus>> checkAll;
    private readonly GlamourerIpc glamourer;
    private readonly PenumbraIpc penumbra;
    private readonly CustomizePlusIpc customizePlus;

    // Cuerpo (Customize+)
    private IReadOnlyList<(Guid Id, string Name)>? bodyProfiles;
    private string bodySearch = "";
    private float? bodyScaleDrag;     // tamaño mientras se arrastra (null = mostrar el del Dresser)
    private DateTime lastBodyApply;
    private bool boneMirror = true;
    private bool bonesOnlyChanged;
    private string boneSearch = "";
    private IReadOnlyList<string>? skeletonBones;
    private DateTime skeletonReadAt;
    private (string Bone, BoneTransform Value, bool Mirror)? pendingBone;
    private DateTime lastBoneApply;
    private readonly Dresser localDresser;
    private readonly RemoteDresser remoteDresser;
    private readonly PartnerLink link;

    // A quién se viste: a ti (se aplica al momento) o a tu pareja (se le manda como orden).
    private bool dressPartner;
    private IDresser dresser => dressPartner ? remoteDresser : localDresser;
    private DateTime nextPartnerRefresh;
    private string joinCode = "";
    private readonly Func<Catalogs?> catalogs;
    private readonly Func<ModCatalog?> mods;
    private readonly Action reloadMods;
    private readonly Func<int?> localPlayerIndex;
    private readonly Func<int, nint> objectAddress;

    private IReadOnlyList<IpcStatus> statuses = [];
    private Dictionary<EquipSlot, WornItem> worn = [];
    private EquipSlot selectedSlot = EquipSlot.Body;
    private string itemSearch = "";
    private string modSearch = "";
    private EditorView view = EditorView.GameItems;
    private bool advancedDyes;
    private ModRef? openMod;
    private uint openModItem;
    // Lo que el usuario dejó en cada espacio (vista, mod abierto, búsquedas), para volver donde estaba.
    private readonly Dictionary<EquipSlot, (EditorView View, ModRef? Mod, uint ModItem, string ItemSearch, string ModSearch)> slotViews = [];
    private (int Index, CatalogItem? Item)? sideDyes; // si este frame toca dibujar la ventana de tintes avanzados
    private readonly Dictionary<string, ModOptionSelection?> modOptions = [];
    private Dictionary<MaterialRow, RowValues> materials = [];
    // Tintes avanzados (tabla como la de Glamourer)
    private byte dyeMaterial;
    private int rowPage;
    private ColorTable?[]? liveTables;            // lo que el juego tiene ahora en la tarjeta gráfica
    private EquipSlot liveTablesSlot;
    private DateTime liveTablesRefreshAt;
    private readonly Dictionary<MaterialRow, RowValues> localEdits = [];  // lo que acabamos de cambiar (hasta releer)
    private (MaterialRow Row, RowValues Values, bool Legacy)? pendingDye;
    private DateTime lastDyeEdit;
    private (nint Address, EquipSlot Slot, byte Material, GameColorTables.RawTable Table)? dyePreview; // tabla pintada mientras se arrastra
    private (MaterialRow Row, RowValues Values, bool Legacy)? hoveredRow; // mirilla bajo el mouse en este frame
    private (MaterialRow Row, nint Address, GameColorTables.RawTable Original)? highlighted; // fila resaltada y su tabla original
    private RowValues? rowClipboard;
    private RowValues[]? tableClipboard;
    private string dyeSearch = "";
    private byte dye1;
    private byte dye2;
    private (string Text, bool IsError, DateTime? Shown, bool IsWarning)? lastResult;   // Shown: cuándo se vio por primera vez

    // "Save look": el mismo cuadro para el botón, al salir de la sesión y cuando tu pareja se va.
    private enum SaveMode { Normal, Leaving, PartnerLeft }
    private readonly LookSaver saver;
    private readonly Dalamud.Plugin.Services.ITextureProvider textures;
    private readonly Action openSettings;
    private readonly Configuration config;
    private readonly Dalamud.Plugin.Services.IPluginLog log;
    private SaveMode saveMode;
    private bool openSave;
    private string saveName = "";
    private bool saveMods = true;
    private string? saveError;
    private long transferPeak;

    public MainWindow(
        Func<IReadOnlyList<IpcStatus>> checkAll,
        GlamourerIpc glamourer,
        PenumbraIpc penumbra,
        CustomizePlusIpc customizePlus,
        Dresser dresser,
        PartnerLink link,
        RemoteDresser remoteDresser,
        Func<Catalogs?> catalogs,
        Func<ModCatalog?> mods,
        Action reloadMods,
        Func<int?> localPlayerIndex,
        Func<int, nint> objectAddress,
        LookSaver saver,
        Dalamud.Plugin.Services.IPluginLog log,
        Dalamud.Plugin.Services.ITextureProvider textures,
        Action openSettings,
        Configuration config,
        Mods.CacheSettings cache) : base("DressUpWFriends###DressUpWFriendsMain")
    {
        this.cache = cache;
        cacheFolder = new CacheFolderPicker(cache);
        this.checkAll = checkAll;
        this.glamourer = glamourer;
        this.penumbra = penumbra;
        this.customizePlus = customizePlus;
        localDresser = dresser;
        this.link = link;
        this.remoteDresser = remoteDresser;
        this.catalogs = catalogs;
        this.mods = mods;
        this.reloadMods = reloadMods;
        this.localPlayerIndex = localPlayerIndex;
        this.objectAddress = objectAddress;
        this.saver = saver;
        this.log = log;
        this.textures = textures;
        this.openSettings = openSettings;
        this.config = config;
        // Mínimo pensado para pantallas de 1280x720: en ventanas angostas las partes se encogen
        // (páginas solo con icono, listas más angostas, botones que bajan de línea).
        SizeConstraints = new WindowSizeConstraints { MinimumSize = new Vector2(620, 440), MaximumSize = new Vector2(1800, 1300) };
        Size = new Vector2(980, 640);
        SizeCondition = ImGuiCond.FirstUseEver;
    }

    public override void OnOpen()
    {
        statuses = checkAll();
        statusShownThisOpen = false;
        RefreshWorn();
    }

    public override void OnClose()
    {
        StopHighlight();
        arrowCombo = null;
    }

    // Al descargar el plugin: no dejar ninguna fila resaltada.
    public void Shutdown() => StopHighlight();

    // Para el log: qué acción hubo en el último cuadro lento (sin datos personales).
    private string? lastAction;
    private readonly LogThrottle slowFrames = new(TimeSpan.FromSeconds(30));

    public override void Draw()
    {
        var watch = frameWatch = System.Diagnostics.Stopwatch.StartNew();
        lastAction = null;
        try { DrawWindow(watch); }
        finally
        {
            // Un cuadro de más de 100 ms se nota en el juego: dejar en el log qué parte tardó.
            if (watch.ElapsedMilliseconds > 100 && slowFrames.ShouldLog(DateTime.UtcNow, out _))
                log.Information($"Slow window frame: {watch.ElapsedMilliseconds} ms ({string.Join(", ", frameParts.Select(p => $"{p.Name} {p.Ms} ms"))})" +
                                (lastAction is null ? "." : $", after: {lastAction}"));
            frameParts.Clear();
        }
    }

    private readonly List<(string Name, long Ms)> frameParts = [];
    private System.Diagnostics.Stopwatch frameWatch = new();

    // Partes dentro de una pestaña (para saber qué tardó).
    private T Timed<T>(string name, Func<T> work)
    {
        var start = frameWatch.ElapsedMilliseconds;
        var result = work();
        frameParts.Add((name, frameWatch.ElapsedMilliseconds - start));
        return result;
    }

    private void Timed(string name, Action work) => Timed(name, () => { work(); return 0; });

    private void Timed(string name, System.Diagnostics.Stopwatch watch, Action draw)
    {
        var start = watch.ElapsedMilliseconds;
        draw();
        frameParts.Add((name, watch.ElapsedMilliseconds - start));
    }

    // Al cambiar de clase, el juego tarda un momento en poner el equipo nuevo: se lee medio segundo después.
    // También cuando Glamourer termina de cambiarte (por ejemplo, la automatización que llega después).
    private DateTime? refreshAfterClassChange;

    public void GlamourChanged()
    {
        var soon = DateTime.UtcNow.AddMilliseconds(100);
        if (refreshAfterClassChange is not { } due || due < soon) refreshAfterClassChange = soon;
    }

    public void ClassJobChanged()
    {
        refreshAfterClassChange = DateTime.UtcNow.AddMilliseconds(500);
        // Lo elegido en las armas era de la otra clase.
        slotViews.Remove(EquipSlot.MainHand);
        slotViews.Remove(EquipSlot.OffHand);
        if (selectedSlot.IsWeapon()) { openMod = null; openModItem = 0; }
    }

    private void DrawWindow(System.Diagnostics.Stopwatch watch)
    {
        hoveredRow = null;
        if (refreshAfterClassChange is { } due && DateTime.UtcNow >= due)
        {
            refreshAfterClassChange = null;
            if (!dressPartner) RefreshWorn();
        }
        PartnerFrame();
        sideDyes = null;
        // Con aire: más separación entre controles que el estilo por defecto.
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(8, 6));
        ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, new Vector2(8, 5));
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(10, 10));
        try
        {
            if (!cache.IsReady) Timed("cache folder", watch, DrawCacheFolderPrompt);
            Timed("pages", watch, DrawPages);
            Timed("side dyes", watch, DrawSideDyes);
            Timed("save", watch, DrawSaveLook);
        }
        finally
        {
            ImGui.PopStyleVar(3);
            Timed("dyes", watch, () => { if (TargetIndex() is { } player) ApplyPendingDye(player); });
            Timed("highlight", watch, UpdateHighlight);
        }
    }

    private readonly Mods.CacheSettings cache;
    private readonly CacheFolderPicker cacheFolder;

    // Arriba de todo mientras no se haya elegido la carpeta de los archivos de mods (el plugin no la crea
    // por su cuenta). Sin ella no se pueden recibir ni enviar mods; lo demás funciona igual.
    private void DrawCacheFolderPrompt()
    {
        // Un recuadro con borde del color de error: se dibuja el contenido con margen y luego el marco alrededor.
        var pad = 12 * Scale;
        var drawList = ImGui.GetWindowDrawList();
        var start = ImGui.GetCursorScreenPos();
        var width = ImGui.GetContentRegionAvail().X;
        drawList.ChannelsSplit(2);
        drawList.ChannelsSetCurrent(1);
        ImGui.SetCursorScreenPos(start + new Vector2(pad, pad));
        ImGui.BeginGroup();
        ImGui.PushItemWidth(width - pad * 2);
        ImGui.PushFont(UiBuilder.IconFont);
        ImGui.TextColored(Theme.Bad, FontAwesomeIcon.FolderOpen.ToIconString());
        ImGui.PopFont();
        ImGui.SameLine();
        ImGui.TextColored(Theme.Text, "Plugin cache folder");
        ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + width - pad * 2);
        ImGui.TextColored(Theme.TextSoft, "Choose where the plugin keeps its cache: the mod files your partner sends you are downloaded there, and the mods you send are prepared there. "
            + "Create an empty folder on a drive with enough free space (next to your Penumbra mod folder is fine, but not inside it), "
            + "choose it and press Apply. Until then you can't send or receive mods. You can change it later in Settings.");
        ImGui.PopTextWrapPos();
        // El selector usa el ancho que queda: que no pase del margen derecho.
        ImGui.BeginChild("##cacheFolderPromptRow", new Vector2(width - pad * 2, ImGui.GetFrameHeightWithSpacing() + ImGui.GetTextLineHeightWithSpacing()), false,
            ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse | ImGuiWindowFlags.NoBackground);
        cacheFolder.Draw("Main");
        ImGui.EndChild();
        ImGui.PopItemWidth();
        ImGui.EndGroup();
        var end = new Vector2(start.X + width, ImGui.GetItemRectMax().Y + pad);
        drawList.ChannelsSetCurrent(0);
        drawList.AddRectFilled(start, end, ImGui.GetColorU32(Theme.Panel), 6 * Scale);
        drawList.AddRect(start, end, ImGui.GetColorU32(Theme.Bad), 6 * Scale, ImDrawFlags.None, 1.5f * Scale);
        drawList.ChannelsMerge();
        ImGui.SetCursorScreenPos(new Vector2(start.X, end.Y + 8 * Scale));
        ImGui.Dummy(Vector2.Zero);
    }
    // Barra de páginas arriba y, debajo, la página elegida.
    private void DrawPages()
    {
        DrawHeader();
        // Un respiro entre los botones de arriba (y el interruptor Yourself/Partner) y el contenido.
        ImGui.SetCursorPosY(ImGui.GetCursorPosY() - ImGui.GetStyle().ItemSpacing.Y + 8 * Scale);
        if (page == Page.Partner)
        {
            if (ImGui.BeginChild("##partnerPage", Vector2.Zero, true)) DrawPartner();
            ImGui.EndChild();
        }
        else
        {
            DrawDressUp();
        }
    }

    // ---------------------------------------------------------------- Dress up

    // Caja de búsqueda dentro de un combobox; recibe el foco al abrirse para escribir directo.
    private static void SearchBox(string id, string hint, ref string text)
    {
        if (ImGui.IsWindowAppearing()) ImGui.SetKeyboardFocusHere();
        ImGui.SetNextItemWidth(-1);
        Theme.Input(id, hint, ref text, 100);
    }

    // Dos botones pegados que funcionan como interruptor (ocupa menos que dos radio buttons).
    // El activo se ve resaltado. second = true si está elegido el segundo.
    private static void DrawToggle(string id, ref bool second, string firstLabel, string secondLabel)
    {
        ImGui.PushID(id);
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(0, ImGui.GetStyle().ItemSpacing.Y));
        for (var i = 0; i < 2; i++)
        {
            var isSecond = i == 1;
            var on = isSecond == second;
            if (on) ImGui.PushStyleColor(ImGuiCol.Button, ImGui.GetColorU32(ImGuiCol.ButtonActive));
            if (ImGui.Button(isSecond ? secondLabel : firstLabel)) second = isSecond;
            if (on) ImGui.PopStyleColor();
            if (!isSecond) ImGui.SameLine();
        }
        ImGui.PopStyleVar();
        ImGui.PopID();
    }

    private void RefreshWorn()
    {
        if (TargetIndex() is not { } index) return;
        try
        {
            // Solo actualiza los datos: no cambia de vista (antes cerraba el panel de Customize+).
            if (dressPartner)
            {
                // Lo que lleva tu pareja, según su propio juego (en tu PC su Glamourer puede estar bloqueado por Mare).
                var state = GlamourerShare.Decode(link.PartnerLook.Glamour);
                (worn, materials) = (GlamourerStateReader.ReadEquipment(state), AdvancedDyeJson.Read(state));
            }
            else
            {
                (worn, materials) = glamourer.GetOutfit(index);
            }
            SyncDyes();
            liveTablesRefreshAt = DateTime.UtcNow.AddMilliseconds(300); // por si cambió la prenda
        }
        catch (Exception)
        {
            worn = [];
            materials = [];
            lastResult = ("Could not read your current outfit from Glamourer.", true, null, false);
        }
    }

    private void Report(ActionResult result)
    {
        lastAction = result.Message;
        lastResult = (result.Message, result.IsError, null, false);
        RefreshWorn();
    }

    // ---------------------------------------------------------------- Partner

    // El personaje que se está vistiendo, en tu pantalla: tú o tu pareja (si está cerca).
    private int? TargetIndex() => dressPartner ? link.PartnerIndex : localPlayerIndex();

}

// Qué se muestra a la derecha de la lista de espacios.
internal enum EditorView
{
    GameItems,
    Mods,
}

// Los catálogos del juego, que se cargan juntos en segundo plano.
public sealed record Catalogs(ItemCatalog Items, DyeCatalog Dyes);
