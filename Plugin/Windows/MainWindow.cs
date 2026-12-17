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

/// <summary>
/// Ventana principal. ImGui la dibuja en cada frame, así que aquí solo se dibuja: las llamadas a
/// Glamourer (más caras) se hacen al abrir, al pulsar botones o tras un cambio, nunca en cada frame.
/// </summary>
public sealed partial class MainWindow : Window
{
    private static readonly Vector4 Green = Theme.Good;
    private static readonly Vector4 Red = Theme.Bad;
    private static Vector4 Grey => Theme.TextSoft;   // sigue al tema elegido
    private static readonly Vector4 Yellow = Theme.Warn;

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
    private (string Text, bool IsError, DateTime? Shown)? lastResult;   // Shown: cuándo se vio por primera vez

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
        Configuration config) : base("DressUpWFriends###DressUpWFriendsMain")
    {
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
        // Ya no compacta: más espacio para la lista con iconos y el editor de huesos.
        SizeConstraints = new WindowSizeConstraints { MinimumSize = new Vector2(860, 560), MaximumSize = new Vector2(1800, 1300) };
        Size = new Vector2(980, 640);
        SizeCondition = ImGuiCond.FirstUseEver;
    }

    public override void OnOpen()
    {
        statuses = checkAll();
        statusShownThisOpen = false;
        RefreshWorn();
    }

    public override void OnClose() => StopHighlight();

    /// <summary>Al descargar el plugin: no dejar ninguna fila resaltada.</summary>
    public void Shutdown() => StopHighlight();

    /// <summary>Para el log: qué acción hubo en el último cuadro lento (sin datos personales).</summary>
    private string? lastAction;

    public override void Draw()
    {
        var watch = frameWatch = System.Diagnostics.Stopwatch.StartNew();
        lastAction = null;
        try { DrawWindow(watch); }
        finally
        {
            // Un cuadro de más de 100 ms se nota en el juego: dejar en el log qué parte tardó.
            if (watch.ElapsedMilliseconds > 100)
                log.Information($"Slow window frame: {watch.ElapsedMilliseconds} ms ({string.Join(", ", frameParts.Select(p => $"{p.Name} {p.Ms} ms"))})" +
                                (lastAction is null ? "." : $", after: {lastAction}"));
            frameParts.Clear();
        }
    }

    private readonly List<(string Name, long Ms)> frameParts = [];
    private System.Diagnostics.Stopwatch frameWatch = new();

    /// <summary>Partes dentro de una pestaña (para saber qué tardó).</summary>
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

    private void DrawWindow(System.Diagnostics.Stopwatch watch)
    {
        hoveredRow = null;
        PartnerFrame();
        sideDyes = null;
        // Con aire: más separación entre controles que el estilo por defecto.
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(8, 6));
        ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, new Vector2(8, 5));
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(10, 10));
        try
        {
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

    /// <summary>Barra de páginas arriba y, debajo, la página elegida.</summary>
    private void DrawPages()
    {
        DrawHeader();
        ImGui.SetCursorPosY(ImGui.GetCursorPosY() - ImGui.GetStyle().ItemSpacing.Y + PageGap);   // contenido pegado a los botones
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

    /// <summary>Caja de búsqueda dentro de un combobox; recibe el foco al abrirse para escribir directo.</summary>
    private static void SearchBox(string id, string hint, ref string text)
    {
        if (ImGui.IsWindowAppearing()) ImGui.SetKeyboardFocusHere();
        ImGui.SetNextItemWidth(-1);
        ImGui.InputTextWithHint(id, hint, ref text, 100);
    }

    /// <summary>
    /// Dos botones pegados que funcionan como interruptor (ocupa menos que dos radio buttons).
    /// El activo se ve resaltado. <paramref name="second"/> = true si está elegido el segundo.
    /// </summary>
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
            lastResult = ("Could not read your current outfit from Glamourer.", true, null);
        }
    }

    private void Report(ActionResult result)
    {
        lastAction = result.Message;
        lastResult = (result.Message, result.IsError, null);
        RefreshWorn();
    }

    // ---------------------------------------------------------------- Partner

    /// <summary>El personaje que se está vistiendo, en tu pantalla: tú o tu pareja (si está cerca).</summary>
    private int? TargetIndex() => dressPartner ? link.PartnerIndex : localPlayerIndex();

}

/// <summary>Qué se muestra a la derecha de la lista de espacios.</summary>
internal enum EditorView
{
    GameItems,
    Mods,
}

/// <summary>Los catálogos del juego, que se cargan juntos en segundo plano.</summary>
public sealed record Catalogs(ItemCatalog Items, DyeCatalog Dyes);
