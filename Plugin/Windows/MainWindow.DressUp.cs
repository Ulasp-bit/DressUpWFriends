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
    private void DrawDressUp()
    {
        var data = catalogs();
        if (data is null)
        {
            ImGui.TextColored(Grey, "Loading game data...");
            return;
        }
        if (TargetIndex() is not { } index)
        {
            Wrapped(Grey, dressPartner
                ? "Your partner isn't nearby. Stand close to each other to dress them."
                : "Log in to a character first.");
            return;
        }

        var conflicts = Timed("conflicts", () => ModConflictsNow(index));
        // Contenido más pegado a la barra de abajo: solo PageGap de separación.
        var footer = BarHeight + PageGap + ConflictBoxSpace(conflicts.Count);
        if (page == Page.Glamour)
        {
            // Glamour: la lista de espacios con iconos a la izquierda y el editor del espacio a la derecha.
            if (ImGui.BeginChild("##slots", new Vector2(SlotListWidth, -footer), true)) Timed("slots", () => DrawSlotList(data, index));
            ImGui.EndChild();
            ImGui.SameLine();
            if (ImGui.BeginChild("##editor", new Vector2(0, -footer), true)) Timed("slot editor", () => DrawSlotEditor(data, index));
            ImGui.EndChild();
        }
        else
        {
            // Customize+: perfil y tamaño a la izquierda, todos los huesos a la derecha.
            var profileWidth = Math.Clamp(ImGui.GetContentRegionAvail().X * 0.3f, 200 * Scale, 290 * Scale);
            if (ImGui.BeginChild("##bodyProfile", new Vector2(profileWidth, -footer), true)) Timed("body editor", () => DrawBodyEditor(index));
            ImGui.EndChild();
            ImGui.SameLine();
            if (ImGui.BeginChild("##bones", new Vector2(0, -footer), true)) Timed("bones", () => DrawBonesPanel(index));
            ImGui.EndChild();
        }

        ImGui.SetCursorPosY(ImGui.GetCursorPosY() - ImGui.GetStyle().ItemSpacing.Y + PageGap);
        DrawConflicts(index, conflicts);
        DrawBottomBar(index);
    }

    // Barra de abajo: Revert y Refresh a la izquierda, el último mensaje (se desvanece) en medio
    // y Save look, el único botón violeta, a la derecha.
    private static float PageGap => 3 * Scale;

    private static float BarHeight => ImGui.GetFrameHeight() + 8 * Scale;

    // Barra de abajo, todo a la misma altura: Revert solo a la izquierda, el último mensaje en medio
    // (se desvanece) y, a la derecha y separados de Revert, Refresh y Save look (el único botón violeta).
    private void DrawBottomBar(int index)
    {
        var h = BarHeight;
        var style = ImGui.GetStyle();
        var rowY = ImGui.GetCursorPosY();

        var saveWidth = ImGui.CalcTextSize("Save look").X + style.FramePadding.X * 2 + 32 * Scale;
        // En ventanas angostas el botón se acorta para que quepa el mensaje.
        var narrow = ImGui.GetContentRegionAvail().X < ImGui.CalcTextSize("Revert all changes").X + saveWidth + h + 300 * Scale;
        ImGui.BeginDisabled(!dresser.HasChanges);
        if (ImGui.Button(narrow ? "Revert###revertAll" : "Revert all changes###revertAll", new Vector2(0, h)))
            Report(dresser.RevertAll(index));
        ImGui.EndDisabled();
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            ImGui.SetTooltip("Go back to exactly how you looked before your first change here.\nMods are only enabled temporarily.");

        var saveX = ImGui.GetContentRegionMax().X - saveWidth;
        var refreshX = saveX - h - 12 * Scale;

        // El último mensaje, con su icono, centrado en la fila; se desvanece a los pocos segundos.
        if (lastResult is { Shown: null } fresh) lastResult = fresh with { Shown = DateTime.UtcNow };
        if (lastResult is { } r && UiText.MessageAlpha(r.Shown, DateTime.UtcNow) is var alpha and > 0)
        {
            var color = Theme.WithAlpha(r.IsError ? Red : Green, alpha);
            // ImGui baja el texto que va en la misma línea que un botón (el relleno del botón): se descuenta.
            var textY = rowY + (h - ImGui.GetTextLineHeight()) / 2 - style.FramePadding.Y;
            ImGui.SameLine(0, 16 * Scale);
            ImGui.SetCursorPosY(textY);
            ImGui.PushFont(UiBuilder.IconFont);
            ImGui.TextColored(color, (r.IsError ? FontAwesomeIcon.Times : FontAwesomeIcon.Check).ToIconString());
            ImGui.PopFont();
            ImGui.SameLine();
            ImGui.SetCursorPosY(textY);
            var room = refreshX - ImGui.GetCursorPosX() - 16 * Scale;
            ImGui.TextColored(color, Fit(r.Text, room));
            if (ImGui.IsItemHovered()) ImGui.SetTooltip(r.Text);
        }

        ImGui.SameLine(refreshX);
        ImGui.SetCursorPosY(rowY);
        if (ImGuiComponents.IconButton("##refresh", FontAwesomeIcon.SyncAlt, new Vector2(h, h))) RefreshWorn();
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Refresh: read what you're wearing again.");

        ImGui.SameLine(saveX);
        ImGui.SetCursorPosY(rowY);
        ImGui.BeginDisabled(dressPartner);
        if (Theme.PrimaryButton("Save look", new Vector2(saveWidth, h))) AskToSave(SaveMode.Normal);
        ImGui.EndDisabled();
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            ImGui.SetTooltip(dressPartner
                ? "Your partner saves their own look."
                : "Save what you're wearing as a Glamourer design, with its mods and their options.");
    }
    // Editor del espacio elegido, de arriba a abajo: cabecera, qué ponerse (combobox con buscador de
    // prendas del juego o de mods) y, debajo, los tintes. Como la elección es un combobox, abrir los
    // tintes avanzados no queda empujado hacia abajo por una lista larga.
    private void DrawSlotEditor(Catalogs data, int index)
    {
        var currentWorn = worn.GetValueOrDefault(selectedSlot);
        var currentItem = data.Items.Get((uint)currentWorn.ItemId);

        // Siempre dentro del mismo hijo: así el margen es igual con Game items y con Penumbra mods.
        if (ImGui.BeginChild("##editorBody", Vector2.Zero, false)) DrawSlotEditorBody(data, index, currentWorn, currentItem);
        ImGui.EndChild();
    }

    private void DrawSlotEditorBody(Catalogs data, int index, WornItem currentWorn, CatalogItem? currentItem)
    {
        ImGui.PushFont(UiBuilder.IconFont);
        ImGui.TextColored(Theme.Violet, SlotIcon(selectedSlot).ToIconString());
        ImGui.PopFont();
        ImGui.SameLine();
        ImGui.TextColored(Theme.Lilac, selectedSlot.DisplayName().ToUpperInvariant());
        ImGui.SameLine();
        ImGui.TextColored(Grey, currentItem?.Name ?? "Nothing");

        // Revertir solo esta pieza, a la derecha del título.
        var size = ImGui.GetFrameHeight();
        ImGui.SameLine(ImGui.GetContentRegionMax().X - size);
        ImGui.SetCursorPosY(ImGui.GetCursorPosY() - ImGui.GetStyle().FramePadding.Y);
        ImGui.BeginDisabled(!dresser.HasChanges);
        if (ImGuiComponents.IconButton("##revertSlot", FontAwesomeIcon.UndoAlt, new Vector2(size, size)))
        {
            Report(dresser.RevertSlot(index, selectedSlot));
            RefreshWorn();
        }
        ImGui.EndDisabled();
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            ImGui.SetTooltip($"Revert only the {selectedSlot.DisplayName().ToLowerInvariant()}: back to how it was before your first change.");
        ImGui.Spacing();

        // Secciones plegables, en el mismo orden de siempre: tintes, prenda y, si hay mod, sus opciones.
        if (Theme.Section("Dyes", "secDyes")) DrawSlotDyes(data, index, currentWorn, currentItem);
        if (Theme.Section("Item", "secItem"))
        {
            var showMods = view == EditorView.Mods;
            DrawToggle("##itemKind", ref showMods, "Game items", "Penumbra mods");
            view = showMods ? EditorView.Mods : EditorView.GameItems;
            if (view == EditorView.Mods) DrawModButtons(index, currentItem);
            if (view == EditorView.Mods) DrawModPicker(index, currentItem);
            else DrawItemPicker(data, index, currentItem);
        }
    }

    private void DrawSlotDyes(Catalogs data, int index, WornItem currentWorn, CatalogItem? currentItem)
    {
        // Tintes arriba. Los avanzados se abren en una ventana aparte, pegada a la derecha.
        // Si ya lleva algo, se re-aplica al cambiar el tinte; si no, se usan al ponerse una prenda.
        var dyeCount = currentItem?.DyeCount ?? 2;
        // Los dos selectores se angostan si la ventana es chica (hasta 100, como mucho 170).
        var style = ImGui.GetStyle();
        var perDye = ImGui.GetFrameHeight() + style.ItemSpacing.X + style.ItemInnerSpacing.X + ImGui.CalcTextSize("Dye 1").X;
        var comboWidth = Math.Clamp((ImGui.GetContentRegionAvail().X - 2 * perDye - style.ItemSpacing.X) / 2, 100 * Scale, 170 * Scale);
        if (DrawDyeCombo("Dye 1", data.Dyes, ref dye1, enabled: dyeCount >= 1, comboWidth) && currentItem is not null)
            ChangeVanillaDye(index, currentWorn.ItemId);
        ImGui.SameLine();
        if (DrawDyeCombo("Dye 2", data.Dyes, ref dye2, enabled: dyeCount >= 2, comboWidth) && currentItem is not null)
            ChangeVanillaDye(index, currentWorn.ItemId);
        // A la derecha, alineado con Equip; si no cabe en la línea, baja a la siguiente.
        var advancedLabel = advancedDyes ? "Advanced dyes <<" : "Advanced dyes >>";
        var advancedWidth = ImGui.CalcTextSize(advancedLabel).X + style.FramePadding.X * 2;
        SameLineAtRight(advancedWidth);
        var wasOpen = advancedDyes;
        if (wasOpen) ImGui.PushStyleColor(ImGuiCol.Button, ImGui.GetColorU32(ImGuiCol.ButtonActive));
        if (ImGui.Button(advancedDyes ? "Advanced dyes <<" : "Advanced dyes >>")) advancedDyes = !advancedDyes;
        if (wasOpen) ImGui.PopStyleColor();
        if (advancedDyes) sideDyes = (index, currentItem);
    }

    // Tinte del juego en la prenda que ya lleva. Si esa prenda tiene tintes avanzados, se quitan antes:
    // si no, el tinte nuevo queda mezclado con los colores avanzados y se ve raro.
    private void ChangeVanillaDye(int index, ulong itemId)
    {
        if (pendingDye is { } p && p.Row.Slot == selectedSlot) { pendingDye = null; dyePreview = null; }
        var advanced = materials.Keys.Where(r => r.Slot == selectedSlot).ToList();
        if (advanced.Count > 0)
        {
            var reset = dresser.ResetAdvancedDyes(index, advanced);
            if (reset.IsError) { Report(reset); return; }
            foreach (var row in advanced) materials.Remove(row);
            localEdits.Clear();
            liveTablesRefreshAt = DateTime.UtcNow.AddMilliseconds(300);
        }
        Report(dresser.Dye(index, selectedSlot, itemId, dye1, dye2));
    }

    // Combobox con buscador de prendas del juego. Elegir una la pone al momento.
    private void DrawItemPicker(Catalogs data, int index, CatalogItem? currentItem)
    {
        ImGui.SetNextItemWidth(-1);
        var nothing = selectedSlot.NothingId();
        var wearsNothing = nothing is not null && currentItem is null;
        var open = ImGui.BeginCombo("##itemCombo", currentItem?.Name ?? (wearsNothing ? "None" : "Choose an item..."), ImGuiComboFlags.HeightLarge);
        if (ComboArrows("items", open) is var step and not 0) StepItem(data, index, currentItem, wearsNothing, step);
        if (!open) return;

        SearchBox("##itemSearch", $"Search {selectedSlot.DisplayName().ToLowerInvariant()} items...", ref itemSearch);
        // "None" (quitarse la prenda) siempre arriba; las armas no pueden quedar vacías.
        var noneRow = nothing is not null && (itemSearch.Length == 0 || "none".Contains(itemSearch.Trim(), StringComparison.OrdinalIgnoreCase));
        var results = data.Items.Search(selectedSlot, itemSearch, int.MaxValue, WeaponType(currentItem));
        var count = results.Count + (noneRow ? 1 : 0);
        if (count == 0) ImGui.TextColored(Grey, WeaponType(currentItem) == NoWeaponType ? "Your weapon uses both hands: nothing goes here." : "No items found.");
        else if (BeginComboList("##itemList", count))
        {
            // Al abrir, la lista empieza en la prenda que llevas (centrada).
            int SelectedRow()
            {
                if (wearsNothing && noneRow) return 0;
                for (var i = 0; i < results.Count; i++)
                    if (results[i].Id == currentItem?.Id) return i + (noneRow ? 1 : 0);
                return -1;
            }
            // Son miles de prendas: solo se dibujan las filas que se ven (todas miden lo mismo).
            foreach (var row in VisibleComboRows(count, SelectedRow))
            {
                if (noneRow && row == 0)
                {
                    if (ImGui.Selectable("None###itemNone", wearsNothing))
                        ComboChosen(dresser.Dress(index, selectedSlot, nothing!.Value, 0, 0));
                    continue;
                }
                var item = results[row - (noneRow ? 1 : 0)];
                if (ImGui.Selectable($"{item.Name}###item{item.Id}", item.Id == currentItem?.Id))
                    ComboChosen(dresser.Dress(index, selectedSlot, item.Id, dye1, dye2));
            }
        }
        if (count > 0) ImGui.EndChild();
        ImGui.EndCombo();
    }

    // En main hand y off hand, solo armas del tipo que lleva el personaje (las de otras clases no se pueden
    // probar). En los demás espacios no filtra. Con un arma a dos manos la mano secundaria va vacía: ahí
    // no hay nada que probar (sin filtro saldrían todos los escudos y herramientas).
    private ushort WeaponType(CatalogItem? currentItem)
    {
        if (selectedSlot == EquipSlot.OffHand && currentItem is null && worn.TryGetValue(EquipSlot.MainHand, out var main) && main.ItemId != 0)
            return NoWeaponType;
        return ItemCatalog.SameTypeAs(selectedSlot, currentItem);
    }

    private const ushort NoWeaponType = ushort.MaxValue;   // ninguna prenda tiene esta categoría

    // La lista de un combobox con buscador: el buscador queda fijo arriba y solo la lista se desplaza
    // (hasta 15 filas a la vista). Siempre hay que cerrarla con ImGui.EndChild().
    private static bool BeginComboList(string id, int rows) =>
        ImGui.BeginChild(id, new Vector2(0, ImGui.GetTextLineHeightWithSpacing() * Math.Clamp(rows, 1, 15)), false);

    // Filas que se ven en una lista larga de filas iguales (dentro de BeginComboList): las demás no se
    // dibujan, solo ocupan su lugar. Al abrir, se desplaza para dejar centrada la fila elegida.
    private static IEnumerable<int> VisibleComboRows(int count, Func<int> selectedRow)
    {
        var rowHeight = ImGui.GetTextLineHeightWithSpacing();
        var height = ImGui.GetWindowHeight();
        if (ImGui.IsWindowAppearing() && selectedRow() is var selected and >= 0)
            ImGui.SetScrollY(Math.Max(0, selected * rowHeight - (height - rowHeight) / 2));
        var top = ImGui.GetCursorPosY();
        var first = Math.Max(0, (int)(ImGui.GetScrollY() / rowHeight) - 1);
        var last = Math.Min(count, first + (int)(height / rowHeight) + 3);
        for (var row = first; row < last; row++)
        {
            ImGui.SetCursorPosY(top + row * rowHeight);
            yield return row;
        }
        // Lo que no se dibujó también cuenta para el largo de la lista (y su barra de desplazamiento).
        ImGui.SetCursorPosY(top + count * rowHeight - ImGui.GetStyle().ItemSpacing.Y);
        ImGui.Dummy(new Vector2(1, 0));
    }

    // Se eligió algo en la lista (que está dentro de una ventana hija): se informa y se cierra el combobox.
    private void ComboChosen(ActionResult result)
    {
        Report(result);
        ImGui.CloseCurrentPopup();
    }

    // Flechas en el combobox de prendas: se pone la anterior o la siguiente de la lista (con la búsqueda
    // que haya escrita), igual que al hacer clic. "None" va primero, como en la lista.
    private sealed record ItemChoice(uint Id);

    private void StepItem(Catalogs data, int index, CatalogItem? currentItem, bool wearsNothing, int step)
    {
        var nothing = selectedSlot.NothingId();
        var choices = new List<ItemChoice>();
        if (nothing is { } none && (itemSearch.Length == 0 || "none".Contains(itemSearch.Trim(), StringComparison.OrdinalIgnoreCase)))
            choices.Add(new ItemChoice((uint)none));
        choices.AddRange(data.Items.Search(selectedSlot, itemSearch, int.MaxValue, WeaponType(currentItem)).Select(i => new ItemChoice(i.Id)));
        var current = wearsNothing && nothing is { } n ? (uint)n : currentItem?.Id;
        if (ListStep.Next(choices, c => c.Id == current, step) is not { } next) return;
        Report(next.Id == nothing ? dresser.Dress(index, selectedSlot, next.Id, 0, 0) : dresser.Dress(index, selectedSlot, next.Id, dye1, dye2));
    }

    // Tras hacer clic en un combobox (aunque ya esté cerrado), ↑/↓ eligen el anterior o el siguiente sin
    // abrirlo. Deja de responder al hacer clic fuera de él o al cerrar la ventana. Mientras responde, el
    // combobox tiene un borde violeta.
    // Las teclas se leen del juego (Dalamud) en cada tick y se le quitan, para que no gire la cámara ni
    // mueva al personaje: ImGui no siempre recibe las flechas.
    private string? arrowCombo;
    private bool arrowComboOpen;
    private DateTime arrowComboSeen, nextArrowStep;
    private int pendingArrow;

    // Mientras sea true, el plugin le quita al juego las flechas ↑/↓ y se las pasa a QueueArrow.
    public bool ArrowsCaptured => arrowCombo is not null && DateTime.UtcNow - arrowComboSeen < TimeSpan.FromMilliseconds(250);

    // Una flecha que el juego vio pulsada (mantenerla pulsada repite, pero no más rápido que esto;
    // al vestir a tu pareja, más lento para no mandarle muchas órdenes).
    public void QueueArrow(int direction)
    {
        if (arrowComboOpen) return;   // con la lista abierta las flechas no hacen nada
        var now = DateTime.UtcNow;
        if (now < nextArrowStep) return;
        nextArrowStep = now + TimeSpan.FromMilliseconds(dressPartner ? 400 : 120);
        pendingArrow = Math.Sign(direction);
    }

    // Se llama justo después de BeginCombo. Devuelve -1, +1 o 0 (si hay que cambiar la elección).
    private int ComboArrows(string id, bool open)
    {
        // Si el combobox dejó de dibujarse un rato (otra página u otro espacio), ya no responde.
        if (arrowCombo == id && !ArrowsCaptured) arrowCombo = null;
        if (open)
        {
            // Abierto: alguien hizo clic en él. Sus flechas quedan para cuando se cierre.
            arrowCombo = id;
            arrowComboOpen = true;
            arrowComboSeen = DateTime.UtcNow;
            pendingArrow = 0;
            return 0;
        }

        // Cerrado: el último elemento es el propio combobox.
        var (min, max) = (ImGui.GetItemRectMin(), ImGui.GetItemRectMax());
        if (arrowCombo == id)
        {
            arrowComboOpen = false;
            // Un clic fuera (el clic con el que se cierra la lista cae encima del combobox: ese no cuenta).
            var mouse = ImGui.GetMousePos();
            var onCombo = mouse.X >= min.X && mouse.X <= max.X && mouse.Y >= min.Y && mouse.Y <= max.Y;
            if (ImGui.IsMouseClicked(ImGuiMouseButton.Left) && !onCombo) arrowCombo = null;
        }
        if (arrowCombo != id) return 0;

        arrowComboSeen = DateTime.UtcNow;
        ImGui.GetWindowDrawList().AddRect(min, max, ImGui.GetColorU32(Theme.Violet), ImGui.GetStyle().FrameRounding, ImDrawFlags.None, 1.5f * Scale);
        var step = pendingArrow;
        pendingArrow = 0;
        return ImGui.GetIO().WantTextInput ? 0 : step;
    }
    // Combobox con buscador de mods de Penumbra que cambian este espacio. Al elegir uno aparecen, debajo,
    // su prenda (otro combobox), el botón Equip y sus opciones.
    private void DrawModPicker(int index, CatalogItem? currentItem)
    {
        var catalog = mods();
        ImGui.SetNextItemWidth(-1);
        var preview = openMod is { } open ? open.Name + (dresser.IsModActive(open.Directory) ? "  (on)" : "") : "Choose a mod...";
        var listOpen = ImGui.BeginCombo("##modCombo", preview, ImGuiComboFlags.HeightLarge);
        // Con las flechas solo se elige el mod (se ven sus opciones); ponérselo sigue siendo con Equip.
        if (ComboArrows("mods", listOpen) is var step and not 0 && catalog is not null
            && ListStep.Next(catalog.Search(selectedSlot, modSearch, WeaponType(currentItem)), m => m.Mod == openMod, step) is { } next)
            OpenMod(next.Mod, next.Items);
        if (listOpen)
        {
            SearchBox("##modSearch", "Search by mod or item name...", ref modSearch);
            if (catalog is null)
            {
                ImGui.TextColored(Grey, "Reading your Penumbra mods...");
            }
            else
            {
                var results = catalog.Search(selectedSlot, modSearch, WeaponType(currentItem));
                if (results.Count == 0)
                    ImGui.TextColored(Grey, catalog.Count == 0 ? "No Penumbra mods that change gear were found." : "No mods found for this slot.");
                else if (BeginComboList("##modList", results.Count))
                {
                    foreach (var match in results)
                    {
                        var active = dresser.IsModActive(match.Mod.Directory);
                        var items = match.Items.Count == 1 ? match.Items[0].Name : $"{match.Items.Count} items";
                        // Dressing your partner: the mods they have too stand out (they won't need to download them).
                        var both = dressPartner && link.PartnerHasMod(match.Mod.Directory, match.Mod.Name);
                        var chosen = openMod == match.Mod;
                        if (both) ImGui.PushStyleColor(ImGuiCol.Text, Theme.Good);
                        if (ImGui.Selectable($"{match.Mod.Name}{(active ? "  (on)" : "")}###mod{match.Mod.Directory}", chosen))
                        {
                            OpenMod(match.Mod, match.Items);
                            ImGui.CloseCurrentPopup();
                        }
                        // Al abrir, la lista empieza en el mod elegido (centrado).
                        if (chosen && ImGui.IsWindowAppearing()) ImGui.SetScrollHereY(0.5f);
                        if (both)
                        {
                            ImGui.PopStyleColor();
                            if (ImGui.IsItemHovered()) ImGui.SetTooltip("Your partner has this mod too.\nIf it's the same version, nothing needs to be sent.");
                        }
                        ImGui.SameLine();
                        ImGui.TextColored(Grey, $"  {items}");
                    }
                }
                if (results.Count > 0) ImGui.EndChild();
            }
            ImGui.EndCombo();
        }
        if (openMod is { } mod) DrawModDetail(index, mod, currentItem);
    }

    // El mod elegido: su prenda para este espacio, el botón para equipar y sus opciones.
    private void DrawModDetail(int index, ModRef mod, CatalogItem? currentItem)
    {
        var items = mods()?.Search(selectedSlot, "", WeaponType(currentItem)).FirstOrDefault(m => m.Mod.Directory == mod.Directory)?.Items ?? [];
        if (items.Count == 0)
        {
            ImGui.TextColored(Grey, "This mod doesn't change anything in this slot.");
            return;
        }

        // Prenda (si solo hay una, se elige sola). Equip está abajo del todo.
        if (items.All(i => i.Id != openModItem)) openModItem = items[0].Id;
        var chosen = items.First(i => i.Id == openModItem);
        var active = dresser.IsModActive(mod.Directory);

        ImGui.SetNextItemWidth(-1);
        ImGui.BeginDisabled(items.Count == 1);
        if (ImGui.BeginCombo("##modItem", chosen.Name))
        {
            foreach (var item in items)
                if (ImGui.Selectable($"{item.Name}###mi{item.Id}", openModItem == item.Id)) openModItem = item.Id;
            ImGui.EndCombo();
        }
        ImGui.EndDisabled();

        // Opciones, siempre a la vista (en su propia sección).
        ImGui.Spacing();
        if (!Theme.Section("Mod options", "secOptions")) return;
        ImGui.TextColored(Grey, active ? "Changes show right away." : "Applied when you press Equip.");
        if (ImGui.BeginChild("##modOptions", Vector2.Zero, false))
            DrawModOptions(index, mod, applyNow: active);
        ImGui.EndChild();
    }

    // Reload mods y Equip, a la derecha de la fila de "Game items / Penumbra mods".
    private void DrawModButtons(int index, CatalogItem? currentItem)
    {
        var style = ImGui.GetStyle();
        var mod = openMod;
        var hasItem = mod is not null && (mods()?.Search(selectedSlot, "", WeaponType(currentItem)).FirstOrDefault(m => m.Mod.Directory == mod.Directory)?.Items.Count ?? 0) > 0;
        var wearingIt = mod is not null && dresser.IsModActive(mod.Directory) && currentItem?.Id == openModItem;
        var label = wearingIt ? "Apply again" : "Equip";
        var width = Math.Max(90 * Scale, ImGui.CalcTextSize(label).X + style.FramePadding.X * 2);
        var reloadWidth = ImGui.CalcTextSize("Reload mods").X + style.FramePadding.X * 2;

        SameLineAtRight(width + style.ItemSpacing.X + reloadWidth);
        if (ImGui.Button("Reload mods"))
        {
            modOptions.Clear();
            reloadMods();
        }
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Read the mod list from Penumbra again (after installing or changing mods).");
        ImGui.SameLine();
        ImGui.BeginDisabled(!hasItem);
        if (ImGui.Button(label, new Vector2(width, 0)) && mod is not null)
            Report(dresser.DressWithMod(index, selectedSlot, mod, openModItem, dye1, dye2, modOptions.GetValueOrDefault(mod.Directory)));
        ImGui.EndDisabled();
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            ImGui.SetTooltip(hasItem
                ? $"The mod is enabled only temporarily, with priority {PenumbraIpc.TemporaryPriority:N0} so it wins over your other mods."
                : "Choose a mod first.");
    }

    // Sigue en la misma línea pegado a la derecha si cabe algo de este ancho; si no, en la línea siguiente
    // (también a la derecha). Para que nada se salga en ventanas angostas.
    private static void SameLineAtRight(float width)
    {
        var x = ImGui.GetContentRegionMax().X - width;
        ImGui.SameLine();
        if (ImGui.GetCursorPosX() > x) ImGui.NewLine();
        ImGui.SetCursorPosX(Math.Max(ImGui.GetCursorPosX(), x));
    }

    private void OpenMod(ModRef mod, IReadOnlyList<CatalogItem> items)
    {
        openMod = mod;
        var currentId = worn.GetValueOrDefault(selectedSlot).ItemId;
        openModItem = items.FirstOrDefault(i => i.Id == currentId)?.Id ?? items[0].Id;
    }

    // Opciones del mod (como en Penumbra): listas para los grupos de "elige uno" y casillas para los de
    // varias. Se leen de Penumbra la primera vez. Si el mod ya está puesto, cada cambio se aplica al momento.
    private void DrawModOptions(int index, ModRef mod, bool applyNow)
    {
        if (!modOptions.TryGetValue(mod.Directory, out var selection))
        {
            // Las opciones salen de TU Penumbra (como tienes el mod configurado), también al vestir a tu
            // pareja: en tu pantalla su colección es otra y ahí el mod suele estar apagado.
            var source = dressPartner ? localPlayerIndex() ?? index : index;
            try { selection = penumbra.GetOptions(source, mod.Directory); }
            catch (Exception) { selection = null; }
            modOptions[mod.Directory] = selection;
        }

        if (selection is null || selection.Groups.Count == 0)
        {
            ImGui.TextColored(Grey, "This mod has no options.");
            return;
        }

        var changed = false;
        foreach (var group in selection.Groups)
        {
            if (group.IsSingle)
            {
                var labelRoom = ImGui.CalcTextSize(group.Name).X + ImGui.GetStyle().ItemInnerSpacing.X;
                ImGui.SetNextItemWidth(Math.Clamp(ImGui.GetContentRegionAvail().X - labelRoom, 120 * Scale, 260 * Scale));
                var current = selection.Selected(group.Name).FirstOrDefault() ?? "";
                if (ImGui.BeginCombo($"{group.Name}###grp{mod.Directory}{group.Name}", current))
                {
                    foreach (var option in group.Options)
                    {
                        if (ImGui.Selectable($"{option}###o{option}", option == current) && option != current)
                        {
                            selection.Select(group.Name, option);
                            changed = true;
                        }
                    }
                    ImGui.EndCombo();
                }
            }
            else
            {
                ImGui.TextColored(Grey, group.Name);
                // Las casillas una al lado de otra, saltando de línea cuando ya no caben.
                var right = ImGui.GetCursorScreenPos().X + ImGui.GetContentRegionAvail().X;
                var first = true;
                foreach (var option in group.Options)
                {
                    var width = ImGui.GetFrameHeight() + ImGui.GetStyle().ItemInnerSpacing.X + ImGui.CalcTextSize(option).X;
                    if (!first)
                    {
                        ImGui.SameLine(0, 12);
                        if (ImGui.GetCursorScreenPos().X + width > right) ImGui.NewLine();
                    }
                    first = false;

                    var on = selection.Selected(group.Name).Contains(option);
                    if (ImGui.Checkbox($"{option}###chk{mod.Directory}{group.Name}{option}", ref on))
                    {
                        selection.Toggle(group.Name, option, on);
                        changed = true;
                    }
                }
            }
        }
        if (changed && applyNow) Report(dresser.ChangeModOptions(index, mod, selection));
    }


    private void SelectSlot(EquipSlot slot)
    {
        if (TargetIndex() is { } player) ApplyPendingDye(player, force: true);
        // Guardar dónde quedó el espacio que dejamos y recuperar el del nuevo.
        slotViews[selectedSlot] = (view, openMod, openModItem, itemSearch, modSearch);
        (view, openMod, openModItem, itemSearch, modSearch) =
            slotViews.TryGetValue(slot, out var saved) ? saved : (view, null, 0u, "", "");
        selectedSlot = slot;
        liveTables = null;
        localEdits.Clear();
        SyncDyes();
    }

    // Los selectores de tinte muestran los que ya lleva la prenda del espacio elegido.
    private void SyncDyes()
    {
        var w = worn.GetValueOrDefault(selectedSlot);
        dye1 = w.Dye1;
        dye2 = w.Dye2;
    }

    private void SetTarget(bool partner)
    {
        if (TargetIndex() is { } current) ApplyPendingDye(current, force: true);
        StopHighlight();
        dressPartner = partner;
        slotViews.Clear();
        openMod = null;
        liveTables = null;
        localEdits.Clear();
        skeletonBones = null;
        pendingBone = null;
        RefreshWorn();
    }

    // Selector de tinte con muestra de color y buscador. Devuelve true si cambió.
    private bool DrawDyeCombo(string label, DyeCatalog dyes, ref byte dyeId, bool enabled, float width)
    {
        var current = dyes.Get(dyeId);
        var changed = false;

        ImGui.BeginDisabled(!enabled);
        ImGui.ColorButton($"##{label}swatch", current.Id == 0 ? Vector4.Zero : current.Color, ImGuiColorEditFlags.NoTooltip, new Vector2(ImGui.GetFrameHeight()));
        ImGui.SameLine();
        ImGui.SetNextItemWidth(width);
        if (ImGui.BeginCombo($"{label}##combo", current.Name))
        {
            ImGui.SetNextItemWidth(-1);
            Theme.Input("##dyeSearch", "Search dyes...", ref dyeSearch, 50);
            foreach (var dye in dyes.Search(dyeSearch))
            {
                ImGui.ColorButton($"##sw{dye.Id}", dye.Id == 0 ? Vector4.Zero : dye.Color, ImGuiColorEditFlags.NoTooltip, new Vector2(ImGui.GetTextLineHeight()));
                ImGui.SameLine();
                if (ImGui.Selectable($"{dye.Name}###dye{dye.Id}", dye.Id == dyeId))
                {
                    dyeId = dye.Id;
                    changed = true;
                }
            }
            ImGui.EndCombo();
        }
        ImGui.EndDisabled();
        return changed;
    }

    // Archivos que cambia cada mod con sus opciones (se leen en segundo plano y se guardan por mod+opciones).
    private readonly Dictionary<string, Task<IReadOnlySet<string>>> modPaths = [];
    private string? conflictKey;
    private IReadOnlyList<ModConflict> conflictsShown = [];

    // Los choques entre los mods puestos (vacío mientras se calculan).
    private IReadOnlyList<ModConflict> ModConflictsNow(int index)
    {
        IReadOnlyList<WornMod> worn;
        try { worn = dresser.WornMods; }
        catch (Exception) { return []; }
        if (worn.Count < 2) return conflictsShown = [];

        // Las opciones "null" son las que tienes tú en Penumbra (también al vestir a tu pareja: son tus mods).
        var key = string.Join("|", worn.Select(w => $"{w.Mod.Directory}:{w.Priority}:{OptionsKey(w.Options)}"));
        if (key != conflictKey)
        {
            conflictKey = key;
            conflictsShown = [];
            string modRoot;
            try { modRoot = penumbra.ModRoot(); }
            catch (Exception) { return []; }
            var own = localPlayerIndex() ?? index;
            foreach (var w in worn)
            {
                var pathsKey = $"{w.Mod.Directory}:{OptionsKey(w.Options)}";
                if (modPaths.ContainsKey(pathsKey)) continue;
                IReadOnlyDictionary<string, IReadOnlyList<string>> options;
                try { options = w.Options ?? penumbra.GetOptions(own, w.Mod.Directory)?.ToSettings() ?? new Dictionary<string, IReadOnlyList<string>>(); }
                catch (Exception) { options = new Dictionary<string, IReadOnlyList<string>>(); }
                var directory = w.Mod.Directory;
                modPaths[pathsKey] = Task.Run(() => ModConflicts.ChangedPaths(modRoot, directory, options));
            }
            pendingConflicts = worn;
        }
        if (pendingConflicts is { } pending)
        {
            var tasks = pending.Select(w => modPaths[$"{w.Mod.Directory}:{OptionsKey(w.Options)}"]).ToList();
            if (tasks.All(t => t.IsCompleted))
            {
                pendingConflicts = null;
                conflictsShown = ModConflicts.Find(pending.Zip(tasks, (w, t) =>
                    new WornModFiles(w.Mod, w.Priority, t.IsCompletedSuccessfully ? t.Result : new HashSet<string>())).ToList());
            }
        }
        return conflictsShown;
    }

    private IReadOnlyList<WornMod>? pendingConflicts;

    private static string OptionsKey(IReadOnlyDictionary<string, IReadOnlyList<string>>? options) =>
        options is null ? "own" : string.Join(";", options.OrderBy(g => g.Key, StringComparer.Ordinal).Select(g => $"{g.Key}={string.Join(",", g.Value)}"));

    // Un aviso por choque, con un botón por mod para elegir cuál se ve.
    private float conflictBoxHeight;   // alto real del recuadro de choques en el frame anterior

    // Lo que ocupa el recuadro de choques (0 si no hay), para dejarle sitio debajo del editor.
    private float ConflictBoxSpace(int count)
    {
        if (count == 0) return 0;
        var guess = ImGui.GetFrameHeightWithSpacing() * 2 * count + ImGui.GetStyle().WindowPadding.Y * 2;
        return (conflictBoxHeight > 0 ? conflictBoxHeight : guess) + ImGui.GetStyle().ItemSpacing.Y;
    }

    // Recuadro con borde amarillo: cada choque en texto que se ajusta al ancho y, debajo, los dos botones
    // para elegir qué mod se ve. Su alto se mide cada frame para que no corte ni sobre espacio.
    private void DrawConflicts(int index, IReadOnlyList<ModConflict> conflicts)
    {
        if (conflicts.Count == 0)
        {
            conflictBoxHeight = 0;
            return;
        }
        var height = ConflictBoxSpace(conflicts.Count) - ImGui.GetStyle().ItemSpacing.Y;
        ImGui.PushStyleColor(ImGuiCol.Border, Theme.Warn);
        if (ImGui.BeginChild("##conflicts", new Vector2(0, height), true))
        {
            foreach (var (conflict, i) in conflicts.Select((c, i) => (c, i)))
            {
                var shows = conflict.Winner is { } w ? $"\"{Short(w.Name)}\" shows." : "Only one of them shows.";
                ImGui.PushStyleColor(ImGuiCol.Text, Yellow);
                ImGui.TextWrapped($"\"{Short(conflict.First.Name)}\" and \"{Short(conflict.Second.Name)}\" both change {string.Join(", ", conflict.Parts)}. {shows}");
                ImGui.PopStyleColor();
                if (ImGui.IsItemHovered())
                    ImGui.SetTooltip("Both mods replace the same game files, so only one can show there.\nChoose which one; it goes above the other in Penumbra.");
                var first = true;
                foreach (var mod in new[] { conflict.First, conflict.Second })
                {
                    if (!first) ImGui.SameLine();
                    first = false;
                    ImGui.BeginDisabled(conflict.Winner == mod);
                    if (ImGui.SmallButton($"Use {Short(mod.Name)}###prefer{i}{mod.Directory}")) Report(dresser.PreferMod(index, mod));
                    ImGui.EndDisabled();
                }
            }
            var style = ImGui.GetStyle();
            conflictBoxHeight = Math.Min(ImGui.GetCursorPosY() - style.ItemSpacing.Y + style.WindowPadding.Y, 180);
        }
        ImGui.EndChild();
        ImGui.PopStyleColor();
    }

    private static string Short(string name) => name.Length <= 28 ? name : name[..25] + "...";
}
