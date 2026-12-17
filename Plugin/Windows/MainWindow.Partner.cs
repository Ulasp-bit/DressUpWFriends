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

public sealed partial class MainWindow
{
    /// <summary>Cosas de la pareja que pasan cada frame: sus respuestas, refrescar su look y volver a "tú" si se cortó.</summary>
    private void PartnerFrame()
    {
        while (link.TryTakeResult(out var result)) lastResult = (result.Text, result.IsError, DateTime.UtcNow);

        if (dressPartner && !link.Ready)
        {
            SetTarget(partner: false);
            remoteDresser.ForgetBody();
        }
        // Con sesión, los cambios llegan solos (los de tu pareja en ti, o su look en tu pantalla): releer cada segundo.
        if (link.Ready && DateTime.UtcNow >= nextPartnerRefresh)
        {
            nextPartnerRefresh = DateTime.UtcNow.AddSeconds(1);
            RefreshWorn();
        }
    }

    private void DrawPartner()
    {
        if (Theme.Section("Session", "secSession"))
        {
            switch (link.State)
            {
                case SessionState.Offline:
                    DrawPartnerOffline();
                    break;
                case SessionState.Connecting:
                    ImGui.TextColored(Grey, "Connecting to the relay...");
                    break;
                case SessionState.WaitingForPartner:
                    DrawWaitingCode();
                    break;
                case SessionState.Securing:
                    ImGui.TextColored(Grey, "Setting up encryption...");
                    break;
                case SessionState.Connected:
                    DrawPartnerConnected();
                    break;
            }

            if (link.Notice is { } notice && link.State == SessionState.Offline)
                ImGui.TextColored(Red, notice);
        }

        ImGui.Spacing();
        if (Theme.Section("What your partner can change on you", "secPermissions")) DrawMyPermissions();
    }

    /// <summary>Recuadro con borde (las "tarjetas" de la página). Su alto se da en líneas de controles.</summary>
    private static bool BeginCard(string id, float lines)
    {
        var height = ImGui.GetFrameHeightWithSpacing() * lines + ImGui.GetStyle().WindowPadding.Y * 2;
        ImGui.PushStyleColor(ImGuiCol.ChildBg, Theme.Panel);
        var open = ImGui.BeginChild(id, new Vector2(0, height), true, ImGuiWindowFlags.NoScrollbar);
        ImGui.PopStyleColor();
        return open;
    }

    private void DrawPartnerOffline()
    {
        ImGui.TextColored(Grey, "Pair with a friend to dress each other.");
        if (Theme.PrimaryButton("Create a code")) link.Host();
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Get a code to give to your friend.");
        ImGui.SameLine();
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(Grey, "or join:");
        ImGui.SameLine();
        ImGui.SetNextItemWidth(110);
        var enter = ImGui.InputTextWithHint("##joinCode", "ABC123", ref joinCode, 12, ImGuiInputTextFlags.CharsUppercase | ImGuiInputTextFlags.EnterReturnsTrue);
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Your friend's code.");
        ImGui.SameLine();
        ImGui.BeginDisabled(joinCode.Trim().Length == 0);
        if (ImGui.Button("Join") || (enter && joinCode.Trim().Length > 0))
        {
            link.Join(joinCode);
            joinCode = "";
        }
        ImGui.EndDisabled();
        ImGui.PushFont(UiBuilder.IconFont);
        ImGui.TextColored(Grey, FontAwesomeIcon.Lock.ToIconString());
        ImGui.PopFont();
        ImGui.SameLine();
        ImGui.PushStyleColor(ImGuiCol.Text, Grey);
        ImGui.TextWrapped("End-to-end encrypted: the relay never sees your name, world, location or look.");
        ImGui.PopStyleColor();

        ImGui.Spacing();
        if (ImGui.TreeNode("Advanced###relayAdvanced"))
        {
            relayEdit ??= link.RelayAddress;
            ImGui.TextUnformatted("Relay");
            ImGui.SetNextItemWidth(-ImGui.CalcTextSize("Default").X - ImGui.GetStyle().FramePadding.X * 2 - ImGui.GetStyle().ItemSpacing.X);
            ImGui.InputText("##relay", ref relayEdit, 200);
            if (ImGui.IsItemDeactivatedAfterEdit()) link.RelayAddress = relayEdit.Trim();
            ImGui.SameLine();
            if (ImGui.Button("Default")) link.RelayAddress = relayEdit = Configuration.DefaultRelay;
            ImGui.TextColored(Grey, "Both of you must use the same relay.");
            ImGui.TreePop();
        }
    }

    private void DrawWaitingCode()
    {
        if (BeginCard("##codeCard", 3.2f))
        {
            Theme.Label("Give this code to your friend");
            ImGui.SetWindowFontScale(2f);
            ImGui.TextColored(Theme.Lilac, link.Code ?? "");
            ImGui.SetWindowFontScale(1f);
            if (ImGuiComponents.IconButton("##copyCode", FontAwesomeIcon.Copy)) ImGui.SetClipboardText(link.Code ?? "");
            if (ImGui.IsItemHovered()) ImGui.SetTooltip("Copy code");
            ImGui.SameLine();
            if (ImGui.Button("Cancel")) link.Leave();
            ImGui.SameLine();
            ImGui.AlignTextToFramePadding();
            ImGui.TextColored(Grey, "It works once and expires in 5 minutes.");
        }
        ImGui.EndChild();
    }

    private void DrawPartnerConnected()
    {
        if (!link.Ready)
        {
            ImGui.TextColored(Grey, "Connecting to your friend...");
            if (ImGui.Button("Leave")) LeaveSession();
            return;
        }

        var (waiting, bytes, sending, limit) = link.TransferStatus;
        var lines = 2f + (waiting > 0 ? 1 : 0) + (sending > 0 ? 1 : 0) + (limit ? 1 : 0);
        if (BeginCard("##partnerCard", lines))
        {
            var near = link.PartnerIndex is not null;
            ImGui.PushFont(UiBuilder.IconFont);
            ImGui.TextColored(near ? Green : Yellow, FontAwesomeIcon.UserFriends.ToIconString());
            ImGui.PopFont();
            ImGui.SameLine();
            ImGui.TextUnformatted(near ? "Your partner is nearby." : "Your partner isn't nearby.");
            if (!near && ImGui.IsItemHovered()) ImGui.SetTooltip("Stand close to each other to see and change their look.");

            // Leave, siempre a mano, a la derecha de la tarjeta.
            var leaveWidth = ImGui.CalcTextSize("Leave the session").X + ImGui.GetStyle().FramePadding.X * 2;
            ImGui.SameLine(ImGui.GetContentRegionMax().X - leaveWidth);
            if (ImGui.Button("Leave the session")) LeaveSession();
            if (ImGui.IsItemHovered()) ImGui.SetTooltip("Ends the session. What your partner put on you stays until you revert it.");

            ImGui.TextColored(Grey, $"They allow: {UiText.Allows(link.PartnerAllows)}");
            if (limit) ImGui.TextColored(Red, "Your partner's mods passed the 2 GB limit for this session; some won't show.");
            // Barra de lo que falta por llegar (respecto al máximo pendiente de esta tanda).
            transferPeak = waiting > 0 ? Math.Max(transferPeak, bytes) : 0;
            if (waiting > 0)
            {
                ImGui.PushStyleColor(ImGuiCol.PlotHistogram, Theme.Violet);
                ImGui.ProgressBar(transferPeak > 0 ? 1f - (float)bytes / transferPeak : 0f, new Vector2(-1, 0),
                    $"Receiving mod files: {waiting} left ({bytes / (1024.0 * 1024):0.#} MB)");
                ImGui.PopStyleColor();
            }
            if (sending > 0) ImGui.TextColored(Grey, $"Sending {sending} mod file(s) to your partner...");
        }
        ImGui.EndChild();
    }
    private void LeaveSession()
    {
        if (link.HasSomethingToSave) AskToSave(SaveMode.Leaving);
        else link.Leave();
    }

    private void DrawMyPermissions()
    {
        var p = link.MyPermissions;
        var gear = p.Gear;
        var dyes = p.Dyes;
        var mods = p.Mods;
        var body = p.Body;
        var changed = false;
        if (ImGui.BeginTable("##permissions", 4, ImGuiTableFlags.SizingStretchProp))
        {
            changed |= PermissionCell("Gear", ref gear, null);
            changed |= PermissionCell("Dyes", ref dyes, null);
            ImGui.TableNextRow();
            changed |= PermissionCell("Penumbra mods", ref mods,
                "Mods your partner sends are added to your Penumbra (in a DressUpWFriends folder)\nand removed when the session ends, unless you save the look.");
            changed |= PermissionCell("Body (Customize+)", ref body, null);
            ImGui.EndTable();
        }
        if (changed) link.SetPermissions(new Permissions { Gear = gear, Dyes = dyes, Mods = mods, Body = body });
        ImGui.TextColored(Grey, "Everything is temporary: \"Revert all changes\" always takes you back.");
    }

    /// <summary>Un permiso: su nombre y el interruptor Off/On. Devuelve true si cambió.</summary>
    private static bool PermissionCell(string label, ref bool on, string? tooltip)
    {
        ImGui.TableNextColumn();
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted(label);
        if (tooltip is not null && ImGui.IsItemHovered()) ImGui.SetTooltip(tooltip);
        ImGui.TableNextColumn();
        var before = on;
        Theme.Pill($"##perm{label}", ref on, "Off", "On");
        return on != before;
    }
    // ---------------------------------------------------------------- Status
}
