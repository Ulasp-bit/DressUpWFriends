using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Components;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Utility;
using DressUpWFriends.Plugin.Dressing;
using DressUpWFriends.Plugin.Network;

namespace DressUpWFriends.Plugin.Windows;

// Marco de la ventana: barra de arriba con las tres páginas (Glamour, Customize+, Partner), a quién
// vistes y los chips de sesión y plugins. Debajo, la página elegida.
public sealed partial class MainWindow
{
    private enum Page { Glamour, Body, Partner }

    private Page page = Page.Glamour;
    private bool statusShownThisOpen;   // el detalle de plugins se abre solo una vez por apertura si falta algo

    // En la página de Customize+ se edita el cuerpo; en las demás, la ropa.
    private bool bodySelected => page == Page.Body;

    private static float Scale => ImGuiHelpers.GlobalScale;

    private void DrawHeader()
    {
        var topY = ImGui.GetCursorPosY();
        var (sessionText, sessionColor) = SessionChip();
        var (allOk, summary) = UiText.StatusSummary(statuses);
        var pluginText = allOk ? "Plugins" : "Plugins missing";
        var gearWidth = ImGui.GetFrameHeight();
        var spacing = ImGui.GetStyle().ItemSpacing.X;
        var pillWidth = Theme.SegmentedWidth("Yourself", "Partner");
        var showTarget = link.Ready && page != Page.Partner;

        // En ventanas angostas: primero las páginas quedan solo con su icono y, si aún no cabe, los chips
        // quedan solo con su punto de color (el texto sale al pasar el ratón).
        var room = ImGui.GetContentRegionAvail().X;
        var target = showTarget ? pillWidth + 2 * spacing : 0;
        var compactNav = NavWidths(false) + target + ChipsWidth(sessionText, pluginText, false) + spacing > room;
        var compactChips = compactNav && NavWidths(true) + target + ChipsWidth(sessionText, pluginText, false) + spacing > room;

        // Las tres páginas, como botones grandes.
        NavButton(Page.Glamour, FontAwesomeIcon.Tshirt, "Glamour", compactNav);
        ImGui.SameLine();
        NavButton(Page.Body, FontAwesomeIcon.Child, "Customize+", compactNav);
        ImGui.SameLine();
        NavButton(Page.Partner, FontAwesomeIcon.UserFriends, "Partner", compactNav);
        var navEnd = ImGui.GetItemRectMax().X - ImGui.GetWindowPos().X + ImGui.GetScrollX();

        // Chips a la derecha: estado de la sesión y de los plugins.
        var chipsWidth = ChipsWidth(sessionText, pluginText, compactChips);
        var chipY = topY + (NavHeight - ImGui.GetFrameHeight()) / 2;   // centrados con los botones

        // A quién vistes (solo con sesión): centrado entre los botones de página y los chips.
        var chipsX = Math.Max(navEnd + spacing + (showTarget ? pillWidth + 2 * spacing : 0), ImGui.GetContentRegionMax().X - chipsWidth);
        if (showTarget)
        {
            ImGui.SameLine(navEnd + Math.Max(spacing, (chipsX - navEnd - pillWidth) / 2));
            ImGui.SetCursorPosY(topY);   // misma altura que los botones de página
            var partner = dressPartner;
            Theme.Segmented("##target", ref partner, "Yourself", "Partner", NavHeight);
            if (partner != dressPartner) SetTarget(partner);
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip($"Who you are dressing.\nYour partner allows you to change: {UiText.Allows(link.PartnerAllows)}.");
        }

        ImGui.SameLine(chipsX);
        ImGui.SetCursorPosY(chipY);
        if (Theme.Chip(compactChips ? "" : sessionText, sessionColor, "sessionChip")) page = Page.Partner;
        if (ImGui.IsItemHovered()) ImGui.SetTooltip(compactChips ? $"{sessionText}\nOpen the partner page." : "Open the partner page.");
        ImGui.SameLine();
        ImGui.SetCursorPosY(chipY);
        if (Theme.Chip(compactChips ? "" : pluginText, allOk ? Theme.Good : Theme.Bad, "pluginChip")) ImGui.OpenPopup("###pluginStatus");
        if (ImGui.IsItemHovered()) ImGui.SetTooltip(summary);
        ImGui.SameLine();
        ImGui.SetCursorPosY(chipY);
        if (ImGuiComponents.IconButton("##settings", FontAwesomeIcon.Cog, new Vector2(gearWidth))) openSettings();
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Settings");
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
    }

    private static float NavHeight => 36 * Scale;

    // Ancho de un botón de página (con o sin su nombre) y de los tres juntos.
    private static float NavWidth(FontAwesomeIcon icon, string label, bool iconOnly) =>
        iconOnly ? IconWidth(icon) + 28 * Scale : IconWidth(icon) + ImGui.CalcTextSize(label).X + 40 * Scale;

    private static float NavWidths(bool iconOnly) =>
        NavWidth(FontAwesomeIcon.Tshirt, "Glamour", iconOnly) + NavWidth(FontAwesomeIcon.Child, "Customize+", iconOnly)
        + NavWidth(FontAwesomeIcon.UserFriends, "Partner", iconOnly) + 2 * ImGui.GetStyle().ItemSpacing.X;

    // Los dos chips y el engranaje; compactos = solo el punto de color.
    private static float ChipsWidth(string sessionText, string pluginText, bool compact) =>
        ChipWidth(compact ? "" : sessionText) + ChipWidth(compact ? "" : pluginText) + ImGui.GetFrameHeight() + 2 * ImGui.GetStyle().ItemSpacing.X;

    // Botón de página: icono + nombre (o solo el icono si la ventana es angosta); el elegido va en
    // violeta con una línea debajo.
    private void NavButton(Page target, FontAwesomeIcon icon, string label, bool iconOnly)
    {
        var selected = page == target;
        var iconWidth = IconWidth(icon);
        var width = NavWidth(icon, label, iconOnly);
        ImGui.PushStyleColor(ImGuiCol.Button, selected ? Theme.PanelActive : Theme.Panel);
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, selected ? Theme.PanelActive : Theme.PanelHover);
        var start = ImGui.GetCursorPos();
        var clicked = ImGui.Button($"###nav{target}", new Vector2(width, NavHeight));
        ImGui.PopStyleColor(2);
        var min = ImGui.GetItemRectMin();
        var max = ImGui.GetItemRectMax();
        if (selected)
            ImGui.GetWindowDrawList().AddRectFilled(min with { Y = max.Y - 3 * Scale }, max, ImGui.GetColorU32(Theme.Violet));

        // Icono y texto centrados dentro del botón.
        var end = ImGui.GetCursorPos();
        var textY = start.Y + (NavHeight - ImGui.GetTextLineHeight()) / 2;
        ImGui.SetCursorPos(new Vector2(start.X + (iconOnly ? (width - iconWidth) / 2 : 14 * Scale), textY));
        ImGui.PushFont(UiBuilder.IconFont);
        ImGui.TextColored(selected ? Theme.Lilac : Theme.TextSoft, icon.ToIconString());
        ImGui.PopFont();
        if (!iconOnly)
        {
            ImGui.SetCursorPos(new Vector2(start.X + 14 * Scale + iconWidth + 8 * Scale, textY));
            ImGui.TextColored(selected ? Theme.Text : Theme.TextSoft, label);
        }
        ImGui.SetCursorPos(end);
        // Deja el "último elemento" en el botón, para que SameLine siga después de él.
        ImGui.SetCursorScreenPos(min);
        ImGui.Dummy(max - min);
        if (iconOnly && ImGui.IsItemHovered()) ImGui.SetTooltip(label);

        if (clicked && page != target)
        {
            if (TargetIndex() is { } player) ApplyPendingDye(player, force: true);
            page = target;
        }
    }

    private static float IconWidth(FontAwesomeIcon icon)
    {
        ImGui.PushFont(UiBuilder.IconFont);
        var width = ImGui.CalcTextSize(icon.ToIconString()).X;
        ImGui.PopFont();
        return width;
    }

    // Texto de color que se ajusta al ancho (para que nada se corte).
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

    // ---------------------------------------------------------------- Lista de espacios (como en Glamourer)

    private static float SlotIconSize => 44 * Scale;
    // La lista de espacios se encoge en ventanas angostas (los nombres largos se recortan con "...").
    private static float SlotListWidth => Math.Clamp(ImGui.GetContentRegionAvail().X * 0.34f, 190 * Scale, 300 * Scale);

    private void DrawSlotList(Catalogs data, int index)
    {
        foreach (var slot in EquipSlots.DisplayOrder)
        {
            var hasWorn = worn.TryGetValue(slot, out var w);
            var item = hasWorn ? data.Items.Get((uint)w.ItemId) : null;
            if (SlotRow(slot, item, w, data.Dyes, !bodySelected && selectedSlot == slot, out var rightClicked)) SelectSlot(slot);
            // Clic derecho: quitarse esa prenda (las armas no se pueden quitar).
            if (rightClicked && item is not null && slot.NothingId() is { } nothing)
                Report(dresser.Dress(index, slot, nothing, 0, 0));
        }
    }

    // Una fila por espacio: el icono de la prenda (el del juego), su nombre y, debajo, el espacio y
    // los tintes. Sin prenda, un cuadro con el icono del espacio.
    private bool SlotRow(EquipSlot slot, CatalogItem? item, WornItem worn, DyeCatalog dyes, bool selected, out bool rightClicked)
    {
        var size = SlotIconSize;
        var start = ImGui.GetCursorPos();
        var clicked = ImGui.Selectable($"###slot{slot}", selected, ImGuiSelectableFlags.None, new Vector2(0, size));
        var hovered = ImGui.IsItemHovered();
        rightClicked = ImGui.IsItemClicked(ImGuiMouseButton.Right);
        var end = ImGui.GetCursorPos();

        ImGui.SetCursorPos(start);
        DrawItemIcon(item, slot, size);

        var textX = start.X + size + 10 * Scale;
        var room = ImGui.GetContentRegionMax().X - textX;
        var line = ImGui.GetTextLineHeight();
        ImGui.SetCursorPos(new Vector2(textX, start.Y + size / 2 - line - 1));
        ImGui.TextColored(item is null ? Theme.TextSoft : Theme.Text, Fit(item?.Name ?? "Nothing", room));
        ImGui.SetCursorPos(new Vector2(textX, start.Y + size / 2 + 1));
        ImGui.TextColored(selected ? Theme.Lilac : Theme.TextSoft, slot.DisplayName());

        // Tintes como cuadritos, junto al nombre del espacio.
        if (item is not null)
        {
            var swatch = line - 4 * Scale;
            var x = textX + ImGui.CalcTextSize(slot.DisplayName()).X + 8 * Scale;
            foreach (var dyeId in new[] { worn.Dye1, worn.Dye2 }.Take(item.DyeCount))
            {
                if (dyeId == 0) continue;
                var min = ImGui.GetWindowPos() + new Vector2(x, start.Y + size / 2 + 3 * Scale) - new Vector2(ImGui.GetScrollX(), ImGui.GetScrollY());
                var draw = ImGui.GetWindowDrawList();
                draw.AddRectFilled(min, min + new Vector2(swatch), ImGui.GetColorU32(dyes.Get(dyeId).Color), 3 * Scale);
                draw.AddRect(min, min + new Vector2(swatch), ImGui.GetColorU32(Theme.Border), 3 * Scale);
                x += swatch + 4 * Scale;
            }
        }
        ImGui.SetCursorPos(end);

        if (hovered && item is not null)
        {
            var dyeNames = new[] { worn.Dye1, worn.Dye2 }.Take(item.DyeCount).Where(d => d != 0).Select(d => dyes.Get(d).Name).ToList();
            var text = dyeNames.Count == 0 ? item.Name : $"{item.Name}\n{string.Join(", ", dyeNames)}";
            ImGui.SetTooltip(slot.NothingId() is null ? text : text + "\nRight-click to take it off.");
        }
        return clicked;
    }

    // El icono de la prenda tal como lo muestra el juego; si no hay, el icono del espacio en un cuadro.
    private void DrawItemIcon(CatalogItem? item, EquipSlot slot, float size)
    {
        if (item is { Icon: > 0 } && textures.GetFromGameIcon(new GameIconLookup(item.Icon)).TryGetWrap(out var wrap, out _))
        {
            ImGui.Image(wrap.Handle, new Vector2(size));
            return;
        }
        // Espacio vacío: cuadro con borde y el icono del espacio en medio.
        var min = ImGui.GetCursorScreenPos();
        var draw = ImGui.GetWindowDrawList();
        draw.AddRectFilled(min, min + new Vector2(size), ImGui.GetColorU32(Theme.Panel), 4 * Scale);
        draw.AddRect(min, min + new Vector2(size), ImGui.GetColorU32(Theme.Border), 4 * Scale);
        ImGui.PushFont(UiBuilder.IconFont);
        var icon = SlotIcon(slot).ToIconString();
        var iconSize = ImGui.CalcTextSize(icon);
        draw.AddText(min + (new Vector2(size) - iconSize) / 2, ImGui.GetColorU32(Theme.Border), icon);
        ImGui.PopFont();
        ImGui.Dummy(new Vector2(size));
    }

    // Recorta un texto con "..." para que quepa en el ancho dado.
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
