using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;
using DressUpWFriends.Plugin.Mods;
using DressUpWFriends.Plugin.Network;

namespace DressUpWFriends.Plugin.Windows;

/// <summary>
/// Ventana de ajustes: la carpeta de Penumbra donde quedan los mods que te mandan y el relay.
/// Usa el mismo tema violeta que la ventana principal.
/// </summary>
public sealed class SettingsWindow : Window
{
    private readonly PartnerLink link;
    private string? folderEdit;
    private string? relayEdit;
    private (int Colors, int Vars) themePushed;

    public SettingsWindow(PartnerLink link) : base("DressUpWFriends settings###DressUpWFriendsSettings")
    {
        this.link = link;
        SizeConstraints = new WindowSizeConstraints { MinimumSize = new Vector2(480, 300), MaximumSize = new Vector2(1000, 900) };
        Size = new Vector2(540, 340);
        SizeCondition = ImGuiCond.FirstUseEver;
    }

    public override void PreDraw() => themePushed = Theme.Push();
    public override void PostDraw() => Theme.Pop(themePushed);

    public override void OnOpen()
    {
        folderEdit = null;
        relayEdit = null;
    }

    public override void Draw()
    {
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(8, 6));
        ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, new Vector2(8, 5));
        try
        {
            DrawFolder();
            ImGui.Spacing();
            DrawRelay();
        }
        finally
        {
            ImGui.PopStyleVar(2);
        }
    }

    private void DrawFolder()
    {
        Theme.Heading("Penumbra folder");
        Wrapped(Theme.TextSoft, "Mods your partner sends you are added to this folder of your Penumbra mod list. "
            + "Use / for a subfolder (for example Friends/DressUp).");

        folderEdit ??= link.PenumbraFolder;
        ImGui.SetNextItemWidth(-ButtonWidth("Default"));
        ImGui.InputTextWithHint("##folder", PenumbraFolder.Default, ref folderEdit, 128);
        if (ImGui.IsItemDeactivatedAfterEdit())
        {
            link.PenumbraFolder = folderEdit;
            folderEdit = link.PenumbraFolder;   // muestra el nombre ya limpio
        }
        ImGui.SameLine();
        if (ImGui.Button("Default##folderDefault")) link.PenumbraFolder = folderEdit = PenumbraFolder.Default;
        Wrapped(Theme.TextSoft, "Only new mods go to the new folder; mods already received stay where they are.");
    }

    private void DrawRelay()
    {
        Theme.Heading("Relay");
        Wrapped(Theme.TextSoft, "The server that connects you with your partner. Both of you must use the same one. "
            + "It only passes encrypted messages: it never sees your name, world, location or look.");

        relayEdit ??= link.RelayAddress;
        ImGui.BeginDisabled(link.State != SessionState.Offline);
        ImGui.SetNextItemWidth(-ButtonWidth("Default"));
        ImGui.InputText("##relay", ref relayEdit, 200);
        if (ImGui.IsItemDeactivatedAfterEdit()) link.RelayAddress = relayEdit.Trim();
        ImGui.SameLine();
        if (ImGui.Button("Default##relayDefault")) link.RelayAddress = relayEdit = Configuration.DefaultRelay;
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
