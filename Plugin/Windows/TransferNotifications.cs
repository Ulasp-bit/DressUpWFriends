using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;

namespace DressUpWFriends.Plugin.Windows;

// Notificaciones propias, arriba a la derecha de la pantalla y con los colores del tema, mientras llegan
// o se envían mods de la pareja. Se ven aunque la ventana del plugin esté cerrada; un clic las esconde y,
// al terminar, se van solas a los pocos segundos. Se pueden apagar en los ajustes.
public sealed class TransferNotifications : IDisposable
{
    private readonly ToastLane receiving = new("Receiving mods from your partner", "Mods received.");
    private readonly ToastLane sending = new("Sending mods to your partner", "Mods sent.");

    // Se llama cada frame con lo que falta. Sin sesión o con el ajuste apagado, no se muestra nada.
    public void Update(bool show, int receiveFiles, long receiveBytes, int sendFiles)
    {
        if (!show)
        {
            receiving.Cancel();
            sending.Cancel();
            return;
        }
        var now = DateTime.UtcNow;
        receiving.Update(receiveFiles, receiveBytes, now);
        sending.Update(sendFiles, 0, now);
    }

    public void Draw()
    {
        if (!receiving.Visible && !sending.Visible) return;
        var scale = ImGuiHelpers.GlobalScale;
        var viewport = ImGui.GetMainViewport();
        var margin = 16 * scale;
        var y = viewport.WorkPos.Y + 90 * scale; // debajo de la barra de arriba del juego
        var pushed = Theme.Push();
        try
        {
            if (receiving.Visible) y = DrawToast(receiving, FontAwesomeIcon.Download, viewport, margin, y, scale);
            if (sending.Visible) DrawToast(sending, FontAwesomeIcon.Upload, viewport, margin, y, scale);
        }
        finally
        {
            Theme.Pop(pushed);
        }
    }

    private static float DrawToast(ToastLane lane, FontAwesomeIcon icon, ImGuiViewportPtr viewport, float margin, float y, float scale)
    {
        var width = 300 * scale;
        ImGui.SetNextWindowPos(new Vector2(viewport.WorkPos.X + viewport.WorkSize.X - margin, y), ImGuiCond.Always, new Vector2(1, 0));
        ImGui.SetNextWindowSizeConstraints(new Vector2(width, 0), new Vector2(width, float.MaxValue));
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(14, 10) * scale);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowRounding, 8 * scale);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, 1);
        ImGui.PushStyleColor(ImGuiCol.WindowBg, Theme.Panel);
        ImGui.PushStyleColor(ImGuiCol.Border, lane.Done ? Theme.Good : Theme.Violet);
        const ImGuiWindowFlags flags = ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoSavedSettings
            | ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoNav | ImGuiWindowFlags.NoDocking | ImGuiWindowFlags.NoMove;
        var height = 0f;
        if (ImGui.Begin($"##duwfToast{lane.Title}", flags))
        {
            var accent = lane.Done ? Theme.Good : Theme.Lilac;
            ImGui.PushFont(UiBuilder.IconFont);
            ImGui.TextColored(accent, (lane.Done ? FontAwesomeIcon.Check : icon).ToIconString());
            ImGui.PopFont();
            ImGui.SameLine();
            ImGui.TextColored(Theme.Text, lane.Title);
            ImGui.TextColored(Theme.TextSoft, lane.Text);

            ImGui.PushStyleColor(ImGuiCol.PlotHistogram, lane.Done ? Theme.Good : Theme.Violet);
            ImGui.PushStyleColor(ImGuiCol.FrameBg, Theme.Background);
            ImGui.ProgressBar(lane.Progress, new Vector2(-1, 6 * scale), "");
            ImGui.PopStyleColor(2);

            if (ImGui.IsWindowHovered())
            {
                ImGui.SetTooltip("Click to hide.");
                if (ImGui.IsMouseClicked(ImGuiMouseButton.Left)) lane.Dismiss();
            }
            height = ImGui.GetWindowHeight();
        }
        ImGui.End();
        ImGui.PopStyleColor(2);
        ImGui.PopStyleVar(3);
        return y + height + 8 * scale;
    }

    public void Dispose()
    {
        receiving.Cancel();
        sending.Cancel();
    }
}
