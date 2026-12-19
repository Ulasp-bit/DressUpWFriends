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
    // La ventana de tintes avanzados: aparece pegada al lado derecho de la principal y de su misma altura;
    // después se puede mover a donde quieras (al cerrarla y abrirla vuelve a salir pegada).
    // Se llama desde Draw (dentro de la ventana principal, para saber su posición y tamaño).
    private float dyeTableRight; // hasta dónde llega el último botón de las filas (desde el borde de la ventana)

    private void DrawSideDyes()
    {
        if (sideDyes is not { } side) return;
        var pos = ImGui.GetWindowPos();
        var size = ImGui.GetWindowSize();
        ImGui.SetNextWindowPos(pos with { X = pos.X + size.X }, ImGuiCond.Appearing);
        // Ancho según lo que midió la tabla el cuadro anterior (con la escala de la interfaz, nada se corta).
        var style = ImGui.GetStyle();
        var width = Math.Max(420 * Scale, dyeTableRight + style.WindowPadding.X + style.ScrollbarSize + 4 * Scale);
        ImGui.SetNextWindowSize(new Vector2(width, size.Y));
        var open = true;
        const ImGuiWindowFlags flags = ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoCollapse
            | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoDocking;
        if (ImGui.Begin($"Advanced dyes - {selectedSlot.DisplayName()}###DressUpWFriendsAdvancedDyes", ref open, flags))
            DrawAdvancedDyes(side.Index, side.Item);
        ImGui.End();
        if (!open) advancedDyes = false;
    }

    // ---------------------------------------------------------------- Body (Customize+)

    // Tintes avanzados, como la tabla de Glamourer: pestañas de material, filas con sus colores reales
    // (leídos de la tarjeta gráfica), roughness/metalness, copiar/pegar/reiniciar y una "mirilla" que
    // resalta la parte de la prenda a la que afecta la fila mientras el mouse está encima.
    private void DrawAdvancedDyes(int index, CatalogItem? currentItem)
    {
        if (currentItem is null)
        {
            ImGui.TextColored(Grey, "Wear something in this slot first.");
            return;
        }

        RefreshLiveTables(index);
        var tables = liveTables;
        if (tables is null || tables.All(t => t is null))
        {
            ImGui.TextColored(Grey, "This item has no color tables, so it can't use advanced dyes.");
            return;
        }
        if (tables[dyeMaterial] is null) dyeMaterial = (byte)Array.FindIndex(tables, t => t is not null);

        // Pestañas de material: solo las que existen en esta prenda.
        if (ImGui.BeginTabBar("##materials"))
        {
            for (byte m = 0; m < tables.Length; m++)
            {
                if (tables[m] is null) continue;
                var edited = materials.Keys.Any(k => k.Slot == selectedSlot && k.Material == m);
                if (ImGui.BeginTabItem($"Mat {(char)('A' + m)}{(edited ? "*" : "")}###mat{m}"))
                {
                    dyeMaterial = m;
                    ImGui.EndTabItem();
                }
            }
            ImGui.EndTabBar();
        }

        var table = tables[dyeMaterial]!;
        int first = 0, count = table.Rows.Count;
        if (!table.IsLegacy && ImGui.BeginTabBar("##rowPages"))
        {
            if (ImGui.BeginTabItem("Row Pairs 1-8")) { rowPage = 0; ImGui.EndTabItem(); }
            if (ImGui.BeginTabItem("Row Pairs 9-16")) { rowPage = 1; ImGui.EndTabItem(); }
            ImGui.EndTabBar();
            first = rowPage * 16;
            count = 16;
        }

        // Columnas: mirilla, fila, D, S, E, [Rg, Mt,] botones. Mismo ancho de antes, pero filas más altas.
        var columns = table.IsLegacy ? 6 : 8;
        ImGui.PushStyleVar(ImGuiStyleVar.CellPadding, new Vector2(3, 4));
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(3, 4));
        ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, new Vector2(4, 4));
        if (ImGui.BeginTable("##dyeRows", columns, ImGuiTableFlags.SizingFixedFit | ImGuiTableFlags.RowBg | ImGuiTableFlags.NoPadOuterX))
        {
            for (var r = first; r < first + count; r++)
                DrawDyeRow(index, new MaterialRow(selectedSlot, dyeMaterial, (byte)r), table);
            DrawAllRowsLine(index, table, columns);
            ImGui.EndTable();
        }
        ImGui.PopStyleVar(3);

        ApplyPendingDye(index);
    }

    private void DrawDyeRow(int index, MaterialRow row, ColorTable table)
    {
        var values = DisplayValues(row, table);
        ImGui.PushID(row.Row);

        ImGui.TableNextColumn();
        ImGuiComponents.IconButton(FontAwesomeIcon.Crosshairs);
        if (ImGui.IsItemHovered())
        {
            hoveredRow = (row, values, table.IsLegacy);
            ImGui.SetTooltip("Highlight the part of the item this row affects.");
        }

        ImGui.TableNextColumn();
        var changedInGlamourer = materials.ContainsKey(row);
        ImGui.AlignTextToFramePadding();
        if (changedInGlamourer) ImGui.TextColored(Green, $"Row {MaterialRow.RowName(row.Row),3}");
        else ImGui.TextUnformatted($"Row {MaterialRow.RowName(row.Row),3}");
        if (changedInGlamourer && ImGui.IsItemHovered()) ImGui.SetTooltip("This row has an advanced dye.");

        var d = values.Diffuse;
        var s = values.Specular;
        var e = values.Emissive;
        const ImGuiColorEditFlags swatch = ImGuiColorEditFlags.NoInputs | ImGuiColorEditFlags.NoLabel | ImGuiColorEditFlags.Float | ImGuiColorEditFlags.Hdr;
        var changed = false;
        ImGui.TableNextColumn();
        changed |= ImGui.ColorEdit3("##d", ref d, swatch);
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Diffuse (base color)");
        ImGui.TableNextColumn();
        changed |= ImGui.ColorEdit3("##s", ref s, swatch);
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Specular (shine color)");
        ImGui.TableNextColumn();
        changed |= ImGui.ColorEdit3("##e", ref e, swatch);
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Emissive (glow color)");

        var roughness = values.Roughness;
        var metalness = values.Metalness;
        if (!table.IsLegacy)
        {
            changed |= DrawPercent("##rg", "Rg", "Roughness: higher is more matte.", ref roughness);
            changed |= DrawPercent("##mt", "Mt", "Metalness: higher looks more like metal.", ref metalness);
        }
        if (changed) QueueDye(row, new RowValues(d, s, e, roughness, metalness), table.IsLegacy);

        ImGui.TableNextColumn();
        if (ImGuiComponents.IconButton(FontAwesomeIcon.Clipboard)) rowClipboard = values;
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Copy this row.");
        ImGui.SameLine();
        ImGui.BeginDisabled(rowClipboard is null);
        if (ImGuiComponents.IconButton(FontAwesomeIcon.Paste) && rowClipboard is { } copied)
            DyeAction(dresser.SetAdvancedDyes(index, new Dictionary<MaterialRow, RowValues> { [row] = copied }, table.IsLegacy), [(row, copied)]);
        ImGui.EndDisabled();
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) ImGui.SetTooltip("Paste the copied row here.");
        ImGui.SameLine();
        ImGui.BeginDisabled(!changedInGlamourer);
        if (ImGuiComponents.IconButton(FontAwesomeIcon.UndoAlt))
            DyeAction(dresser.ResetAdvancedDyes(index, [row]), []);
        ImGui.EndDisabled();
        dyeTableRight = Math.Max(dyeTableRight, ImGui.GetItemRectMax().X - ImGui.GetWindowPos().X + ImGui.GetScrollX());
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) ImGui.SetTooltip("Reset this row to the item's own colors.");

        ImGui.PopID();
    }

    // La última fila: copiar, pegar o reiniciar el material completo.
    private void DrawAllRowsLine(int index, ColorTable table, int columns)
    {
        ImGui.TableNextRow();
        ImGui.TableNextColumn();
        ImGui.TableNextColumn();
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted("All rows");
        for (var c = 2; c < columns - 1; c++) ImGui.TableNextColumn();
        ImGui.TableNextColumn();

        var rows = Enumerable.Range(0, table.Rows.Count)
            .Select(r => new MaterialRow(selectedSlot, dyeMaterial, (byte)r)).ToList();

        ImGui.PushID("all");
        if (ImGuiComponents.IconButton(FontAwesomeIcon.Clipboard))
            tableClipboard = rows.Select(r => DisplayValues(r, table)).ToArray();
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Copy every row of this material.");
        ImGui.SameLine();
        ImGui.BeginDisabled(tableClipboard is null || tableClipboard.Length != rows.Count);
        if (ImGuiComponents.IconButton(FontAwesomeIcon.Paste) && tableClipboard is { } copied && copied.Length == rows.Count)
        {
            var pasted = rows.Zip(copied).ToDictionary(p => p.First, p => p.Second);
            DyeAction(dresser.SetAdvancedDyes(index, pasted, table.IsLegacy), pasted.Select(p => (p.Key, p.Value)));
        }
        ImGui.EndDisabled();
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) ImGui.SetTooltip("Paste a copied material here (same size only).");
        ImGui.SameLine();
        var edited = rows.Where(materials.ContainsKey).ToList();
        ImGui.BeginDisabled(edited.Count == 0);
        if (ImGuiComponents.IconButton(FontAwesomeIcon.UndoAlt))
            DyeAction(dresser.ResetAdvancedDyes(index, edited), []);
        ImGui.EndDisabled();
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) ImGui.SetTooltip("Reset every row of this material.");
        ImGui.PopID();
    }

    private static bool DrawPercent(string id, string suffix, string tooltip, ref float value)
    {
        ImGui.TableNextColumn();
        var percent = float.IsNaN(value) ? 0f : value * 100f;
        ImGui.SetNextItemWidth(68);
        var changed = ImGui.DragFloat(id, ref percent, 0.5f, 0f, 100f, $"%.0f%% {suffix}");
        if (ImGui.IsItemHovered()) ImGui.SetTooltip(tooltip);
        if (changed) value = Math.Clamp(percent, 0f, 100f) / 100f;
        return changed;
    }

    // Lo que se muestra de una fila: lo que acabamos de cambiar o, si no, lo que tiene el juego.
    private RowValues DisplayValues(MaterialRow row, ColorTable table)
    {
        if (pendingDye is { } p && p.Row == row) return p.Values;
        return localEdits.TryGetValue(row, out var edited) ? edited : table.Rows[row.Row];
    }

    // Mientras se arrastra un color, el cambio se pinta al momento directo en la tabla de la GPU (como la
    // mirilla), sin pasar por Glamourer, así la ropa no parpadea. A Glamourer se le manda una sola vez,
    // cuando se suelta el mouse (ver ApplyPendingDye).
    private void QueueDye(MaterialRow row, RowValues values, bool legacy)
    {
        var index = TargetIndex() ?? -1;
        if (pendingDye is { } previous && previous.Row != row) ApplyPendingDye(index, force: true);
        pendingDye = (row, values, legacy);
        lastDyeEdit = DateTime.UtcNow;
        if (index < 0) return;

        var address = objectAddress(index);
        if (dyePreview is not { } preview || preview.Address != address || preview.Slot != row.Slot || preview.Material != row.Material)
        {
            var raw = GameColorTables.ReadRaw(address, row.Slot, row.Material);
            if (raw is null) return;
            preview = (address, row.Slot, row.Material, raw);
        }
        var painted = preview.Table with { Data = ColorTable.WithRow(preview.Table.Data, preview.Table.Width, row.Row, values, legacy) };
        dyePreview = preview with { Table = painted };
        GameColorTables.Replace(address, row.Slot, row.Material, painted);
    }

    // Manda el color pendiente a Glamourer cuando ya no se está arrastrando nada (o si se fuerza).
    private void ApplyPendingDye(int index, bool force = false)
    {
        if (pendingDye is not { } p || index < 0) return;
        if (!force && (ImGui.IsAnyItemActive() || DateTime.UtcNow - lastDyeEdit < TimeSpan.FromMilliseconds(250))) return;
        pendingDye = null;
        dyePreview = null;
        var result = dresser.SetAdvancedDyes(index, new Dictionary<MaterialRow, RowValues> { [p.Row] = p.Values }, p.Legacy);
        lastResult = (result.Message, result.IsError, null, false);
        if (result.IsError) return;
        localEdits[p.Row] = p.Values;
        materials[p.Row] = p.Values;
        liveTablesRefreshAt = DateTime.UtcNow.AddMilliseconds(300);
    }

    // Tras pegar o reiniciar: mostrar el resultado y volver a leer el estado.
    private void DyeAction(ActionResult result, IEnumerable<(MaterialRow Row, RowValues Values)> applied)
    {
        lastResult = (result.Message, result.IsError, null, false);
        if (result.IsError) return;
        foreach (var (row, values) in applied) localEdits[row] = values;
        RefreshWorn();
        liveTablesRefreshAt = DateTime.UtcNow.AddMilliseconds(300);
    }

    // Lee las tablas de colores del juego, como mucho una vez por segundo (y nunca mientras resaltamos).
    private void RefreshLiveTables(int index)
    {
        if (highlighted is not null && liveTables is not null) return;
        var now = DateTime.UtcNow;
        if (liveTables is not null && liveTablesSlot == selectedSlot && now < liveTablesRefreshAt) return;

        liveTables = GameColorTables.Read(objectAddress(index), selectedSlot);
        liveTablesSlot = selectedSlot;
        liveTablesRefreshAt = now.AddSeconds(1);
        if (pendingDye is null) localEdits.Clear(); // ya vienen en la tabla
    }

    // La mirilla: mientras el mouse está encima, la fila cambia de color en arcoíris. Se pinta directo en
    // la tabla de colores de la GPU (como Glamourer), sin tocar el estado de Glamourer, así que la ropa
    // no parpadea. Al salir, se vuelve a poner la tabla original. Se llama al final de cada Draw.
    private void UpdateHighlight()
    {
        var index = TargetIndex();
        if (highlighted is { } current && (index is null || hoveredRow is null || hoveredRow.Value.Row != current.Row))
            StopHighlight();

        if (hoveredRow is not { } hover || index is not { } i) return;
        if (highlighted is null)
        {
            var address = objectAddress(i);
            var original = GameColorTables.ReadRaw(address, hover.Row.Slot, hover.Row.Material);
            if (original is null) return;
            highlighted = (hover.Row, address, original);
        }

        var h = highlighted.Value;
        var rainbow = Rainbow(DateTime.UtcNow);
        var painted = ColorTable.WithRowColors(h.Original.Data, h.Original.Width, h.Row.Row, rainbow, rainbow / 8);
        GameColorTables.Replace(h.Address, h.Row.Slot, h.Row.Material, h.Original with { Data = painted });
    }

    private void StopHighlight()
    {
        if (highlighted is not { } h) return;
        highlighted = null;
        // Solo si el personaje sigue siendo el mismo (no cambió de zona ni se volvió a cargar).
        if (TargetIndex() is { } index && objectAddress(index) == h.Address)
            GameColorTables.Replace(h.Address, h.Row.Slot, h.Row.Material, h.Original);
        liveTablesRefreshAt = DateTime.UtcNow.AddMilliseconds(300);
    }

    private static Vector3 Rainbow(DateTime now)
    {
        var hue = (float)(now.TimeOfDay.TotalMilliseconds % 2000 / 2000 * 6);
        var x = 1 - MathF.Abs(hue % 2 - 1);
        return (int)hue switch
        {
            0 => new Vector3(1, x, 0),
            1 => new Vector3(x, 1, 0),
            2 => new Vector3(0, 1, x),
            3 => new Vector3(0, x, 1),
            4 => new Vector3(x, 0, 1),
            _ => new Vector3(1, 0, x),
        };
    }
}
