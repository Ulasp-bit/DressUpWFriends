using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using DressUpWFriends.Plugin.Dressing;
using DressUpWFriends.Plugin.Network;

namespace DressUpWFriends.Plugin.Windows;

/// <summary>
/// Marco de la ventana: cabecera (título + chips de sesión y plugins) y barra lateral
/// (navegación y, en Dress up, la lista de espacios). El contenido va a la derecha.
/// </summary>
public sealed partial class MainWindow
{
    private enum Page { DressUp, Partner }

    private static float SidebarWidth => 190 * ImGuiHelpers.GlobalScale;
    private Page page = Page.DressUp;
    private bool statusShownThisOpen;   // el detalle de plugins se abre solo una vez por apertura si falta algo

    private void DrawHeader()
    {
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(Theme.Lilac, "DRESS UP WITH FRIENDS");

        // Chips a la derecha: estado de la sesión y de los plugins.
        var (sessionText, sessionColor) = SessionChip();
        var (allOk, summary) = UiText.StatusSummary(statuses);
        var pluginText = allOk ? "Plugins" : "Plugins missing";
        var style = ImGui.GetStyle();
        var chipsWidth = ChipWidth(sessionText) + style.ItemSpacing.X + ChipWidth(pluginText);
        ImGui.SameLine(Math.Max(ImGui.GetCursorPosX(), ImGui.GetContentRegionMax().X - chipsWidth));
        if (Theme.Chip(sessionText, sessionColor, "sessionChip")) page = Page.Partner;
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Open the partner page.");
        ImGui.SameLine();
        if (Theme.Chip(pluginText, allOk ? Theme.Good : Theme.Bad, "pluginChip")) ImGui.OpenPopup("###pluginStatus");
        if (ImGui.IsItemHovered()) ImGui.SetTooltip(summary);
        if (!allOk && !statusShownThisOpen)
        {
            statusShownThisOpen = true;
            ImGui.OpenPopup("###pluginStatus");
        }
        if (ImGui.BeginPopup("###pluginStatus"))
        {
            DrawStatus();
            ImGui.EndPopup();
        }
        ImGui.Spacing();
    }

    /// <summary>Texto de color que se ajusta al ancho (para que nada se corte a 640 px).</summary>
    private static void Wrapped(Vector4 color, string text)
    {
        ImGui.PushStyleColor(ImGuiCol.Text, color);
        ImGui.TextWrapped(text);
        ImGui.PopStyleColor();
    }

    private static float ChipWidth(string text) =>
        ImGui.CalcTextSize($"     {text}").X + ImGui.GetStyle().FramePadding.X * 2;

    private (string Text, Vector4 Color) SessionChip() => link.State switch
    {
        SessionState.Offline => ("Not connected", Theme.TextSoft),
        SessionState.Connected when link.Ready && link.PartnerIndex is null => ("Partner not nearby", Theme.Warn),
        SessionState.Connected when link.Ready => ("With your partner", Theme.Good),
        _ => ("Connecting...", Theme.Warn),
    };

    /// <summary>Barra lateral: navegación arriba; en Dress up, a quién vistes y los espacios.</summary>
    private void DrawSidebar()
    {
        if (!ImGui.BeginChild("##sidebar", new Vector2(SidebarWidth, 0), true))
        {
            ImGui.EndChild();
            return;
        }
        if (SidebarRow("navDressUp", FontAwesomeIcon.Tshirt, "Dress up", null, page == Page.DressUp)) page = Page.DressUp;
        if (SidebarRow("navPartner", FontAwesomeIcon.UserFriends, "Partner", null, page == Page.Partner)) page = Page.Partner;

        if (page == Page.DressUp)
        {
            ImGui.Spacing();
            if (link.Ready)
            {
                var partner = dressPartner;
                Theme.Pill("##target", ref partner, "Yourself", "Partner");
                if (partner != dressPartner) SetTarget(partner);
                if (ImGui.IsItemHovered())
                    ImGui.SetTooltip($"Your partner allows you to change: {UiText.Allows(link.PartnerAllows)}.");
            }
            DrawSlotList();
        }
        ImGui.EndChild();
    }

    private void DrawSlotList()
    {
        var data = catalogs();
        if (data is null) return;
        foreach (var slot in EquipSlots.DisplayOrder)
        {
            var current = worn.TryGetValue(slot, out var w) ? data.Items.Get((uint)w.ItemId)?.Name : null;
            if (SidebarRow($"slot{slot}", SlotIcon(slot), slot.DisplayName(), current ?? "-", !bodySelected && selectedSlot == slot))
                SelectSlot(slot);
            if (current is not null && ImGui.IsItemHovered()) ImGui.SetTooltip(current);
        }
        ImGui.Separator();
        if (SidebarRow("bodyShape", FontAwesomeIcon.Child, "Customize+", null, bodySelected))
        {
            if (TargetIndex() is { } player) ApplyPendingDye(player, force: true);
            bodySelected = true;
        }
    }

    /// <summary>Una fila de la barra lateral: icono, nombre y (opcional) un detalle en gris recortado.</summary>
    private static bool SidebarRow(string id, FontAwesomeIcon icon, string label, string? detail, bool selected)
    {
        var labelX = 24 * ImGuiHelpers.GlobalScale;
        var detailX = labelX + SlotNameWidth() + ImGui.GetStyle().ItemSpacing.X * 2;
        var start = ImGui.GetCursorPos();
        var clicked = ImGui.Selectable($"###{id}", selected);
        var end = ImGui.GetCursorPos();

        ImGui.SetCursorPos(start with { X = start.X + 2 });
        ImGui.PushFont(UiBuilder.IconFont);
        ImGui.TextColored(selected ? Theme.Violet : Theme.TextSoft, icon.ToIconString());
        ImGui.PopFont();
        ImGui.SetCursorPos(start with { X = start.X + labelX });
        ImGui.TextColored(Theme.Text, label);
        if (detail is not null)
        {
            ImGui.SetCursorPos(start with { X = start.X + detailX });
            var room = ImGui.GetContentRegionMax().X - (start.X + detailX);
            ImGui.TextColored(Theme.TextSoft, Fit(detail, room));
        }
        ImGui.SetCursorPos(end);
        return clicked;
    }

    private static float slotNameWidth;
    private static float slotNameFont;

    /// <summary>Ancho del nombre de espacio más largo ("Right ring"), recalculado solo si cambia la fuente.</summary>
    private static float SlotNameWidth()
    {
        if (slotNameFont != ImGui.GetFontSize())
        {
            slotNameFont = ImGui.GetFontSize();
            slotNameWidth = EquipSlots.DisplayOrder.Max(s => ImGui.CalcTextSize(s.DisplayName()).X);
        }
        return slotNameWidth;
    }

    /// <summary>Recorta un texto con "..." para que quepa en el ancho dado.</summary>
    private static string Fit(string text, float width)
    {
        if (ImGui.CalcTextSize(text).X <= width) return text;
        for (var n = text.Length - 1; n > 0; n--)
        {
            var cut = text[..n].TrimEnd() + "...";
            if (ImGui.CalcTextSize(cut).X <= width) return cut;
        }
        return "...";
    }

    private static FontAwesomeIcon SlotIcon(EquipSlot slot) => slot switch
    {
        EquipSlot.MainHand => FontAwesomeIcon.WandMagicSparkles,
        EquipSlot.OffHand => FontAwesomeIcon.Shield,
        EquipSlot.Head => FontAwesomeIcon.HatWizard,
        EquipSlot.Body => FontAwesomeIcon.Tshirt,
        EquipSlot.Hands => FontAwesomeIcon.Mitten,
        EquipSlot.Legs => FontAwesomeIcon.Walking,
        EquipSlot.Feet => FontAwesomeIcon.ShoePrints,
        EquipSlot.Ears => FontAwesomeIcon.Star,
        EquipSlot.Neck => FontAwesomeIcon.Gem,
        EquipSlot.Wrists => FontAwesomeIcon.Clock,
        EquipSlot.RightRing or EquipSlot.LeftRing => FontAwesomeIcon.Ring,
        _ => FontAwesomeIcon.Circle,
    };
}
