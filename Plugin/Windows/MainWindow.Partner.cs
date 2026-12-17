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
        ImGui.TextColored(Grey, "Pair with a friend to dress each other. Everything is end-to-end encrypted:");
        ImGui.TextColored(Grey, "the relay never sees your name, world, location or what you wear.");
        ImGui.Separator();

        switch (link.State)
        {
            case SessionState.Offline:
                DrawPartnerOffline();
                break;
            case SessionState.Connecting:
                ImGui.TextUnformatted("Connecting to the relay...");
                break;
            case SessionState.WaitingForPartner:
                ImGui.TextUnformatted("Give this code to your friend:");
                ImGui.SetWindowFontScale(2f);
                ImGui.TextUnformatted(link.Code ?? "");
                ImGui.SetWindowFontScale(1f);
                if (ImGui.Button("Copy code")) ImGui.SetClipboardText(link.Code ?? "");
                ImGui.SameLine();
                if (ImGui.Button("Cancel")) link.Leave();
                ImGui.TextColored(Grey, "It works once and expires in 5 minutes.");
                break;
            case SessionState.Securing:
                ImGui.TextUnformatted("Setting up encryption...");
                break;
            case SessionState.Connected:
                DrawPartnerConnected();
                break;
        }

        if (link.Notice is { } notice && link.State == SessionState.Offline)
            ImGui.TextColored(Red, notice);

        ImGui.Separator();
        DrawMyPermissions();
    }

    private void DrawPartnerOffline()
    {
        if (ImGui.Button("Create a code")) link.Host();
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Get a code to give to your friend.");

        ImGui.TextUnformatted("Or enter your friend's code:");
        ImGui.SetNextItemWidth(120);
        var enter = ImGui.InputTextWithHint("##joinCode", "ABC123", ref joinCode, 12, ImGuiInputTextFlags.CharsUppercase | ImGuiInputTextFlags.EnterReturnsTrue);
        ImGui.SameLine();
        ImGui.BeginDisabled(joinCode.Trim().Length == 0);
        if (ImGui.Button("Join") || (enter && joinCode.Trim().Length > 0))
        {
            link.Join(joinCode);
            joinCode = "";
        }
        ImGui.EndDisabled();

        if (ImGui.CollapsingHeader("Relay"))
        {
            relayEdit ??= link.RelayAddress;
            ImGui.SetNextItemWidth(-ImGui.CalcTextSize("Default").X - ImGui.GetStyle().FramePadding.X * 2 - ImGui.GetStyle().ItemSpacing.X);
            ImGui.InputText("##relay", ref relayEdit, 200);
            if (ImGui.IsItemDeactivatedAfterEdit()) link.RelayAddress = relayEdit.Trim();
            ImGui.SameLine();
            if (ImGui.Button("Default")) link.RelayAddress = relayEdit = Configuration.DefaultRelay;
            ImGui.TextColored(Grey, "Both of you must use the same relay.");
        }
    }

    private void DrawPartnerConnected()
    {
        if (!link.Ready)
        {
            ImGui.TextColored(Grey, "Connecting to your friend...");
            if (ImGui.Button("Leave")) LeaveSession();
            return;
        }

        ImGui.TextColored(Green, "Connected. You can dress each other from the Dress up tab.");
        ImGui.TextColored(link.PartnerIndex is null ? Red : Green, link.PartnerIndex is null
            ? "Your partner isn't nearby: stand close to each other to see their look."
            : "Your partner is nearby.");
        var (waiting, bytes, sending, limit) = link.TransferStatus;
        if (limit) ImGui.TextColored(Red, "Your partner's mods passed the 2 GB limit for this session; some won't show.");
        // Barra de lo que falta por llegar (respecto al máximo pendiente de esta tanda).
        transferPeak = waiting > 0 ? Math.Max(transferPeak, bytes) : 0;
        if (waiting > 0)
        {
            ImGui.ProgressBar(transferPeak > 0 ? 1f - (float)bytes / transferPeak : 0f, new Vector2(-1, 0),
                $"Receiving mod files: {waiting} left ({bytes / (1024.0 * 1024):0.#} MB)");
        }
        if (sending > 0) ImGui.TextColored(Grey, $"Sending {sending} mod file(s) to your partner...");
        if (ImGui.Button("Leave the session")) LeaveSession();
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Ends the session. What your partner put on you stays until you revert it.");
    }

    private void LeaveSession()
    {
        if (link.HasSomethingToSave) AskToSave(SaveMode.Leaving);
        else link.Leave();
    }

    private void DrawMyPermissions()
    {
        ImGui.TextUnformatted("What your partner can change on you:");
        var p = link.MyPermissions;
        var gear = p.Gear;
        var dyes = p.Dyes;
        var mods = p.Mods;
        var body = p.Body;
        var changed = ImGui.Checkbox("Gear", ref gear);
        ImGui.SameLine();
        changed |= ImGui.Checkbox("Dyes", ref dyes);
        ImGui.SameLine();
        changed |= ImGui.Checkbox("Penumbra mods", ref mods);
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Mods your partner sends are added to your Penumbra (in a DressUpWFriends folder)\nand removed when the session ends, unless you save the look.");
        ImGui.SameLine();
        changed |= ImGui.Checkbox("Body (Customize+)", ref body);
        if (changed) link.SetPermissions(new Permissions { Gear = gear, Dyes = dyes, Mods = mods, Body = body });
        ImGui.TextColored(Grey, "Everything is temporary: \"Revert all changes\" always takes you back.");
    }

    // ---------------------------------------------------------------- Status
}
