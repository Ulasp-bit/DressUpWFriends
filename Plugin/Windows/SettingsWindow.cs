using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Windowing;
using DressUpWFriends.Plugin.Mods;
using DressUpWFriends.Plugin.Network;

namespace DressUpWFriends.Plugin.Windows;

// Ventana de ajustes: tema de colores, comportamiento de la sesión, carpeta de Penumbra y relay.
// Usa el mismo tema que la ventana principal.
public sealed class SettingsWindow : Window
{
    private readonly PartnerLink link;
    private readonly Configuration config;
    private readonly Action save;
    private string? folderEdit;
    private string? relayEdit;
    private (int Colors, int Vars) themePushed;

    private readonly Mods.CacheSettings cache;
    private readonly CacheFolderPicker cacheFolder;

    public SettingsWindow(PartnerLink link, Configuration config, Action save, Mods.CacheSettings cache)
        : base("DressUpWFriends settings###DressUpWFriendsSettings")
    {
        this.cache = cache;
        cacheFolder = new CacheFolderPicker(cache);
        this.link = link;
        this.config = config;
        this.save = save;
        SizeConstraints = new WindowSizeConstraints { MinimumSize = new Vector2(520, 420), MaximumSize = new Vector2(1100, 1200) };
        // Cada vez que se abre, con el tamaño justo para que se vea todo (luego se puede cambiar).
        Size = new Vector2(OpenWidth, 720);
        SizeCondition = ImGuiCond.Appearing;
    }

    public override void PreDraw() => themePushed = Theme.Push();
    public override void PostDraw() => Theme.Pop(themePushed);

    private const float OpenWidth = 610;
    private float? contentHeight;   // alto que ocupó todo el contenido la última vez (sin escalar)

    public override void OnOpen()
    {
        folderEdit = null;
        relayEdit = null;
        if (contentHeight is { } h) Size = new Vector2(OpenWidth, h);
    }

    public override void Draw()
    {
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(8, 6));
        ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, new Vector2(8, 5));
        try
        {
            DrawThemes();
            ImGui.Spacing();
            DrawSession();
            ImGui.Spacing();
            DrawCacheFolder();
            ImGui.Spacing();
            DrawFolder();
            ImGui.Spacing();
            DrawRelay();
            // Lo que ocupó todo, más la barra de título y el margen: así se abre la próxima vez.
            var style = ImGui.GetStyle();
            var total = ImGui.GetCursorPosY() + style.WindowPadding.Y + ImGui.GetFrameHeight();
            contentHeight = total / ImGuiHelpers.GlobalScale;
        }
        finally
        {
            ImGui.PopStyleVar(2);
        }
    }

    // ---------------------------------------------------------------- Tema

    private void DrawThemes()
    {
        Theme.Heading("Color theme");
        var scale = ImGuiHelpers.GlobalScale;
        var cardSize = new Vector2(170 * scale, 58 * scale);
        var perRow = Math.Max(1, (int)((ImGui.GetContentRegionAvail().X + ImGui.GetStyle().ItemSpacing.X) / (cardSize.X + ImGui.GetStyle().ItemSpacing.X)));
        for (var i = 0; i < ThemePresets.All.Count; i++)
        {
            if (i % perRow != 0) ImGui.SameLine();
            if (ThemeCard(ThemePresets.All[i], cardSize))
            {
                Theme.Current = ThemePresets.All[i];
                config.ThemeName = Theme.Current.Name;
                save();
            }
        }
    }

    // Tarjeta de un tema: su fondo, su nombre y tres muestras de color; la elegida lleva borde de acento.
    private static bool ThemeCard(ThemePalette palette, Vector2 size)
    {
        var selected = Theme.Current == palette;
        var min = ImGui.GetCursorScreenPos();
        var clicked = ImGui.InvisibleButton($"##theme{palette.Name}", size);
        var hovered = ImGui.IsItemHovered();
        var max = min + size;
        var draw = ImGui.GetWindowDrawList();
        var scale = ImGuiHelpers.GlobalScale;
        var rounding = 6 * scale;

        draw.AddRectFilled(min, max, ImGui.GetColorU32(hovered ? palette.PanelHover : palette.Background), rounding);
        draw.AddRect(min, max, ImGui.GetColorU32(selected ? palette.Accent : palette.Border), rounding, ImDrawFlags.None,
            (selected ? 2.5f : 1f) * scale);
        draw.AddText(min + new Vector2(10, 8) * scale, ImGui.GetColorU32(palette.Text), palette.Name);

        // Muestras: acento, acento claro y panel.
        var dot = 14 * scale;
        var y = max.Y - dot - 9 * scale;
        var x = min.X + 10 * scale;
        foreach (var color in new[] { palette.Accent, palette.AccentLight, palette.PanelActive, palette.Text })
        {
            draw.AddRectFilled(new Vector2(x, y), new Vector2(x + dot, y + dot), ImGui.GetColorU32(color), 3 * scale);
            x += dot + 5 * scale;
        }
        if (selected)
            draw.AddText(new Vector2(max.X - ImGui.CalcTextSize("In use").X - 10 * scale, y), ImGui.GetColorU32(palette.AccentLight), "In use");
        return clicked;
    }

    // ---------------------------------------------------------------- Sesión

    private void DrawSession()
    {
        Theme.Heading("Session");

        var openOnJoin = config.OpenOnPartnerJoin;
        if (ImGui.Checkbox("Open the window when your partner connects", ref openOnJoin))
        {
            config.OpenOnPartnerJoin = openOnJoin;
            save();
        }

        var ask = config.AskToSaveOnEnd;
        if (ImGui.Checkbox("Offer to save the look when the session ends", ref ask))
        {
            config.AskToSaveOnEnd = ask;
            save();
        }
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("If this is off, mods your partner sent are removed when the session ends,\nunless you saved the look before.");

        var revert = config.RevertOnSessionEnd;
        if (ImGui.Checkbox("Go back to your own look when the session ends", ref revert))
        {
            config.RevertOnSessionEnd = revert;
            save();
        }
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Off: you keep the outfit after the session.\nIf you choose not to save the look, you always go back to your own look.");

        var maxGb = config.MaxDownloadGb;
        ImGui.SetNextItemWidth(200 * ImGuiHelpers.GlobalScale);
        if (ImGui.SliderInt("Max download per session", ref maxGb, 1, 50, "%d GB")) config.MaxDownloadGb = Math.Clamp(maxGb, 1, 50);
        if (ImGui.IsItemDeactivatedAfterEdit()) save(); // al soltar, no en cada cuadro mientras se arrastra
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("The most mod files your partner can send you in one session.\nWhatever you choose, nothing is downloaded if your disk would have less than 5 GB free.");

        var share = config.ShareModMatches;
        if (ImGui.Checkbox("Show your partner which mods you both have", ref share))
        {
            config.ShareModMatches = share;
            save();
        }
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Your partner sees the mods you both have highlighted in their list.\nYour mod names are never sent: they can only check names of mods they have themselves.");

        var bringBack = config.BringBackModsOnRevert;
        if (ImGui.Checkbox("Restore Glamourer's temporary mods on revert", ref bringBack))
        {
            config.BringBackModsOnRevert = bringBack;
            save();
        }
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("If someone changes your glamour in Glamourer during the session, Glamourer turns off\nthe mods of your old look. With this on, \"Revert all changes\" turns them back on,\nwith the same options. Off: only your glamour comes back.");

        var notify = config.ShowTransferNotifications;
        if (ImGui.Checkbox("Show notifications while mods are received or sent", ref notify))
        {
            config.ShowTransferNotifications = notify;
            save();
        }
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("A small notification at the top right of the screen with a progress bar.\nIt shows even when this window is closed.");
    }

    // ---------------------------------------------------------------- Carpeta de los archivos de mods

    private string? cacheMessage;

    private void DrawCacheFolder()
    {
        Theme.Heading("Plugin cache folder");
        Wrapped(Theme.TextSoft, "Where the plugin keeps its cache: mod files your partner sends you and the mods you send. "
            + "You create this folder; the plugin only deletes its own cache files in it and leaves anything else alone.");
        cacheFolder.Draw("Settings");
        if (!cache.IsReady) return;

        const double gb = 1024.0 * 1024 * 1024;
        var size = cache.Size;
        ImGui.TextColored(Theme.TextSoft, size is { } bytes
            ? $"Using {bytes / gb:0.##} GB. Past {Mods.FileStore.DefaultMaxCacheBytes / gb:0} GB, the oldest files are deleted when a session ends."
            : "Measuring...");
        var ctrl = ImGui.GetIO().KeyCtrl;
        ImGui.BeginDisabled(!ctrl || cache.Locked);
        if (ImGui.Button("Clear")) cacheMessage = cache.Clear();
        ImGui.EndDisabled();
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            ImGui.SetTooltip(cache.Locked ? "Leave the session first." : "Hold Ctrl and click to empty the plugin cache.\nAnything you need again is downloaded again.");

        // La caché de antes (en la carpeta de configuración del plugin, en el disco del sistema): solo se borra si se pide.
        if (cache.OldSize > 0)
        {
            ImGui.SameLine();
            ImGui.BeginDisabled(!ctrl);
            if (ImGui.Button("Delete old files")) cacheMessage = cache.DeleteOldCache();
            ImGui.EndDisabled();
            if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                ImGui.SetTooltip("Hold Ctrl and click to delete the old cache that older versions kept in the plugin's settings folder.");
            Wrapped(Theme.Warn, $"Older versions of the plugin kept their cache in its settings folder, on your system drive: {cache.OldSize / gb:0.##} GB. You can delete it.");
        }
        if (cacheMessage is not null) ImGui.TextColored(Theme.Good, cacheMessage);
    }

    // ---------------------------------------------------------------- Carpeta de Penumbra

    private void DrawFolder()
    {
        Theme.Heading("Penumbra folder");
        Wrapped(Theme.TextSoft, "Mods your partner sends you are added to this folder of your Penumbra mod list. "
            + "Use / for a subfolder (for example Friends/DressUp).");

        folderEdit ??= link.PenumbraFolder;
        ImGui.SetNextItemWidth(-ButtonWidth("Default"));
        Theme.Input("##folder", PenumbraFolder.Default, ref folderEdit, 128);
        if (ImGui.IsItemDeactivatedAfterEdit())
        {
            link.PenumbraFolder = folderEdit;
            folderEdit = link.PenumbraFolder;   // muestra el nombre ya limpio
        }
        ImGui.SameLine();
        if (ImGui.Button("Default##folderDefault")) link.PenumbraFolder = folderEdit = PenumbraFolder.Default;
        Wrapped(Theme.TextSoft, "Only new mods go to the new folder; mods already received stay where they are.");
    }

    // ---------------------------------------------------------------- Relay

    private void DrawRelay()
    {
        Theme.Heading("Relay");
        Wrapped(Theme.TextSoft, "The server that connects you with your partner. Both of you must use the same one. "
            + "It only passes encrypted messages: it never sees your name, world, location or look.");

        // Vacío = el relay del plugin; si el jugador escribe uno, se usa el suyo.
        relayEdit ??= link.CustomRelay;
        ImGui.BeginDisabled(link.State != SessionState.Offline);
        ImGui.SetNextItemWidth(-ButtonWidth("Default"));
        Theme.Input("##relay", "Using default (type https://... to use your own)", ref relayEdit, 200);
        if (ImGui.IsItemDeactivatedAfterEdit())
        {
            link.CustomRelay = relayEdit;
            relayEdit = link.CustomRelay;
        }
        ImGui.SameLine();
        if (ImGui.Button("Default##relayDefault")) link.CustomRelay = relayEdit = "";
        ImGui.EndDisabled();
        if (link.State != SessionState.Offline) Wrapped(Theme.Warn, "Leave the session to change the relay.");
    }

    private static float ButtonWidth(string label) =>
        ImGui.CalcTextSize(label).X + ImGui.GetStyle().FramePadding.X * 2 + ImGui.GetStyle().ItemSpacing.X;

    private static void Wrapped(Vector4 color, string text)
    {
        ImGui.PushStyleColor(ImGuiCol.Text, color);
        ImGui.TextWrapped(text);
        ImGui.PopStyleColor();
    }
}
