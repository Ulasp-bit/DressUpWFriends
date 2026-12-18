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
    // El cuerpo con Customize+: uno de tus perfiles (o el tuyo) y el tamaño general, como perfil
    // temporal. Tus perfiles guardados nunca se cambian; "Revert all changes" lo quita.
    private void DrawBodyEditor(int index)
    {
        Theme.Heading("Profile");
        Wrapped(Grey, "Temporary: your saved Customize+ profiles are never changed.");

        if (bodyProfiles is null) ReloadBodyProfiles();
        if (bodyProfiles is null)
        {
            ImGui.TextColored(Red, "Customize+ isn't available. Check the Plugins chip at the top.");
            if (ImGui.Button("Try again")) ReloadBodyProfiles();
            return;
        }

        // Perfil: combobox con buscador.
        var reloadWidth = ImGui.CalcTextSize("Reload").X + ImGui.GetStyle().FramePadding.X * 2 + ImGui.GetStyle().ItemSpacing.X;
        var chosen = dresser.BodyProfileId;
        var preview = chosen is { } current ? bodyProfiles.FirstOrDefault(p => p.Id == current).Name ?? "Profile" : "New template";
        ImGui.SetNextItemWidth(-reloadWidth);
        if (ImGui.BeginCombo("##bodyProfile", preview, ImGuiComboFlags.HeightLarge))
        {
            SearchBox("##bodySearch", "Search profiles...", ref bodySearch);
            if (ImGui.Selectable("New template###bodyOwn", chosen is null))
                Report(dresser.SetBody(index, null, dresser.BodyScale));
            if (ImGui.IsItemHovered()) ImGui.SetTooltip("Start from the body you have now and change bones or size.");
            foreach (var (id, name) in bodyProfiles)
            {
                if (bodySearch.Length > 0 && !name.Contains(bodySearch, StringComparison.OrdinalIgnoreCase)) continue;
                if (ImGui.Selectable($"{name}###body{id}", chosen == id))
                    Report(dresser.SetBody(index, id, dresser.BodyScale));
            }
            if (bodyProfiles.Count == 0) ImGui.TextColored(Grey, "You don't have Customize+ profiles yet.");
            ImGui.EndCombo();
        }
        ImGui.SameLine();
        if (ImGui.Button("Reload##bodyReload")) ReloadBodyProfiles();
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Read your Customize+ profiles again.");

        // Tamaño general: se aplica mientras se arrastra (a lo sumo cada 50 ms) y al soltar.
        var percent = (bodyScaleDrag ?? dresser.BodyScale) * 100f;
        ImGui.SetNextItemWidth(-reloadWidth);
        var changed = ImGui.SliderFloat("##bodyScale", ref percent, BodyProfile.MinScale * 100f, BodyProfile.MaxScale * 100f, "Overall size %.0f%%");
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Scales the whole character. Ctrl+click to type a number.\nWhile it isn't 100%, SimpleHeels can't move this character.");
        if (changed) bodyScaleDrag = percent / 100f;
        var released = ImGui.IsItemDeactivatedAfterEdit();
        if (bodyScaleDrag is { } scale && (released || DateTime.UtcNow - lastBodyApply > TimeSpan.FromMilliseconds(50)))
        {
            lastBodyApply = DateTime.UtcNow;
            var result = dresser.SetBody(index, dresser.BodyProfileId, scale);
            if (released || result.IsError) Report(result);
        }
        if (released || !ImGui.IsItemActive()) bodyScaleDrag = null;
        ImGui.SameLine();
        if (ImGui.Button("100%##bodyScaleReset")) Report(dresser.SetBody(index, dresser.BodyProfileId, 1f));

        ImGui.Spacing();
        ImGui.BeginDisabled(!dresser.HasBodyChanges);
        if (ImGui.Button("Reset body")) Report(dresser.ResetBody());
        ImGui.EndDisabled();
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) ImGui.SetTooltip("Go back to your own Customize+ profile.");
    }

    // Atajos: lo más usado, con un solo deslizador de escala. Los de dos lados se cambian juntos.
    private static readonly (string Label, string Bone)[] QuickBones =
    [
        ("Head", "j_kao"), ("Neck", "j_kubi"), ("Shoulders", "n_hkata_l"), ("Upper body", "j_sebo_b"),
        ("Breasts", "j_mune_l"), ("Waist", "j_kosi"), ("Arms", "j_ude_a_l"), ("Forearms", "j_ude_b_l"),
        ("Hands", "j_te_l"), ("Legs", "j_asi_a_l"), ("Calves", "j_asi_c_l"), ("Feet", "j_asi_d_l"),
        ("Tail", "n_sippo_a"), ("Ears", "j_mimi_l"),
    ];

    // El editor de huesos, pegado a la derecha de la ventana principal. Cada cambio se ve al momento
    // (se manda a C+ como perfil temporal, a lo sumo cada 33 ms y al soltar).
    // Los huesos, dentro de la página de Customize+ (antes era una ventana aparte).
    private enum BoneMode { Position, Rotation, Scale }   // mismo orden que BoneAttribute
    private BoneMode boneMode = BoneMode.Scale;
    private BoneAttribute BoneAttr => (BoneAttribute)boneMode;

    // Los huesos, como en Customize+: modo (Position / Rotation / Scale), una tabla con X, Y, Z (y All para
    // escala) en columnas de color y el nombre del hueso a la derecha, agrupados por familia.
    private void DrawBonesPanel(int index)
    {
        if (skeletonBones is null || DateTime.UtcNow > skeletonReadAt)
        {
            skeletonBones = GameSkeleton.BoneNames(objectAddress(index));
            skeletonReadAt = DateTime.UtcNow.AddSeconds(2);
        }

        if (ImGui.BeginTabBar("##boneTabs"))
        {
            if (ImGui.BeginTabItem("Bones"))
            {
                DrawBoneToolbar();
                DrawAllBones();
                ImGui.EndTabItem();
            }
            if (ImGui.BeginTabItem("Quick"))
            {
                ImGui.Checkbox("Only changed", ref bonesOnlyChanged);
                DrawQuickBones();
                ImGui.EndTabItem();
            }
            ImGui.EndTabBar();
        }
        FlushBone(index);
    }

    // Modo de edición, espejo, solo cambiados y buscador, en una línea.
    private void DrawBoneToolbar()
    {
        foreach (var mode in Enum.GetValues<BoneMode>())
        {
            var on = boneMode == mode;
            ImGui.PushStyleColor(ImGuiCol.Button, on ? Theme.PanelActive : Theme.Panel);
            ImGui.PushStyleColor(ImGuiCol.Text, on ? Theme.Text : Theme.TextSoft);
            if (ImGui.Button($"{mode}##boneMode")) boneMode = mode;
            ImGui.PopStyleColor(2);
            ImGui.SameLine();
        }
        ImGui.SameLine(0, 20 * Scale);
        ImGui.Checkbox("Mirror", ref boneMirror);
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Changing a left bone also changes the right one (and the other way around).");
        ImGui.SameLine();
        ImGui.Checkbox("Only changed", ref bonesOnlyChanged);
        ImGui.SameLine();
        SearchBoxInline("##boneSearch", "Search bones...", ref boneSearch);
    }
    private bool BoneExists(string bone) => skeletonBones is null || skeletonBones.Contains(bone);

    private BoneTransform ShownBone(string bone) =>
        pendingBone is { } p && (p.Bone == bone || (p.Mirror && BoneCatalog.Get(p.Bone).Mirror == bone))
            ? (p.Bone == bone ? p.Value : p.Value.Reflected())
            : dresser.GetBone(bone);

    private void DrawQuickBones()
    {
        if (!ImGui.BeginTable("##quick", 3, ImGuiTableFlags.SizingStretchProp)) return;
        ImGui.TableSetupColumn("name", ImGuiTableColumnFlags.WidthFixed, 90);
        ImGui.TableSetupColumn("value", ImGuiTableColumnFlags.WidthStretch);
        ImGui.TableSetupColumn("reset", ImGuiTableColumnFlags.WidthFixed, ImGui.GetFrameHeight());
        foreach (var (label, bone) in QuickBones)
        {
            if (!BoneExists(bone)) continue;
            var changed = dresser.IsBoneChanged(bone);
            if (bonesOnlyChanged && !changed) continue;
            ImGui.PushID(bone);
            ImGui.TableNextColumn();
            ImGui.AlignTextToFramePadding();
            if (changed) ImGui.TextColored(Green, label); else ImGui.TextUnformatted(label);

            ImGui.TableNextColumn();
            var value = ShownBone(bone);
            var percent = value.Scaling.Y * 100f;
            ImGui.SetNextItemWidth(-1);
            if (ImGui.SliderFloat("##s", ref percent, 10f, 300f, "%.0f%%"))
                QueueBone(bone, value with { Scaling = new Vector3(percent / 100f) }, mirror: true);
            if (ImGui.IsItemHovered()) ImGui.SetTooltip("Size. Ctrl+click to type. For X/Y/Z separately, use All bones.");

            ImGui.TableNextColumn();
            DrawBoneReset(bone, changed, mirror: true);
            ImGui.PopID();
        }
        ImGui.EndTable();
    }

    private static readonly Vector4 AxisX = Theme.Hex(0xF7768E, 0.22f);
    private static readonly Vector4 AxisY = Theme.Hex(0x63C599, 0.22f);
    private static readonly Vector4 AxisZ = Theme.Hex(0x7AA2F7, 0.22f);
    private static readonly Vector4 AxisAll = Theme.Hex(0x9D4EDD, 0.28f);

    private void DrawAllBones()
    {
        if (!ImGui.BeginChild("##boneList", Vector2.Zero, false)) { ImGui.EndChild(); return; }

        var codes = skeletonBones ?? BoneCatalog.All.Select(b => b.Code).ToList();
        var groups = codes.Select(BoneCatalog.Get)
            .Where(b => boneSearch.Length == 0
                || b.DisplayName.Contains(boneSearch, StringComparison.OrdinalIgnoreCase)
                || b.Code.Contains(boneSearch, StringComparison.OrdinalIgnoreCase))
            .Where(b => !bonesOnlyChanged || dresser.IsBoneChanged(b.Code))
            .GroupBy(b => b.Family)
            .OrderBy(g => BoneCatalog.IsEquipment(g.Key) || g.Key == BoneFamily.Other ? 1 : 0)
            .ThenBy(g => g.Key);

        // Favoritos (la estrella) arriba de todo, además de en su familia.
        var favorites = groups.SelectMany(g => g).Where(b => config.FavoriteBones.Contains(b.Code)).ToList();
        if (favorites.Count > 0)
        {
            ImGui.SetNextItemOpen(true, ImGuiCond.FirstUseEver);
            if (ImGui.CollapsingHeader($"Favorites ({favorites.Count})###famFavorites")) DrawBoneTable("Favorites", favorites);
        }

        foreach (var group in groups)
        {
            var title = BoneCatalog.IsEquipment(group.Key) ? $"{group.Key} (gear)" : group.Key.ToString();
            if (boneSearch.Length > 0 || bonesOnlyChanged) ImGui.SetNextItemOpen(true, ImGuiCond.Always);
            if (!ImGui.CollapsingHeader($"{title} ({group.Count()})###fam{group.Key}")) continue;
            DrawBoneTable(group.Key.ToString(), group);
        }
        ImGui.EndChild();
    }

    private void DrawBoneTable(string id, IEnumerable<BoneInfo> bones)
    {
        var columns = boneMode == BoneMode.Scale ? 6 : 5;
        if (!ImGui.BeginTable($"##boneTable{id}", columns, ImGuiTableFlags.SizingFixedFit | ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInnerV))
            return;
        var style = ImGui.GetStyle();
        ImGui.TableSetupColumn("actions", ImGuiTableColumnFlags.WidthFixed, ImGui.GetFrameHeight() * 4 + style.ItemSpacing.X * 3);
        ImGui.TableSetupColumn("X", ImGuiTableColumnFlags.WidthStretch);
        ImGui.TableSetupColumn("Y", ImGuiTableColumnFlags.WidthStretch);
        ImGui.TableSetupColumn("Z", ImGuiTableColumnFlags.WidthStretch);
        if (boneMode == BoneMode.Scale) ImGui.TableSetupColumn("All", ImGuiTableColumnFlags.WidthStretch);
        ImGui.TableSetupColumn("Bone", ImGuiTableColumnFlags.WidthFixed, 150 * Scale);   // nombre a la derecha, como en Customize+
        foreach (var bone in bones) DrawBone(bone);
        ImGui.EndTable();
    }

    // Una fila: reiniciar, X, Y, Z (y All en escala) y el nombre del hueso.
    private void DrawBone(BoneInfo bone)
    {
        ImGui.PushID(bone.Code);
        var changed = dresser.IsBoneChanged(bone.Code);
        var value = ShownBone(bone.Code);
        var (vector, speed, min, max, format) = boneMode switch
        {
            BoneMode.Position => (value.Translation, 0.001f, -10f, 10f, "%.3f"),
            BoneMode.Rotation => (value.Rotation, 0.1f, -180f, 180f, "%.1f°"),
            _ => (value.Scaling, 0.001f, 0.01f, 10f, "%.3f"),
        };

        ImGui.TableNextRow();
        ImGui.TableNextColumn();
        DrawBoneActions(bone, value);

        var edited = false;
        var x = vector.X; var y = vector.Y; var z = vector.Z;
        edited |= AxisCell("##x", AxisX, ref x, speed, min, max, format);
        edited |= AxisCell("##y", AxisY, ref y, speed, min, max, format);
        edited |= AxisCell("##z", AxisZ, ref z, speed, min, max, format);
        var result = new Vector3(x, y, z);
        if (boneMode == BoneMode.Scale)
        {
            // All: cambia los tres a la vez, en proporción (como el de Customize+).
            var all = vector.Y;
            if (AxisCell("##all", AxisAll, ref all, speed, min, max, format) && vector.Y != 0)
            {
                result = vector * (all / vector.Y);
                edited = true;
            }
        }

        ImGui.TableNextColumn();
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(changed ? Theme.Good : Theme.Text, Fit(bone.DisplayName, ImGui.GetContentRegionAvail().X));
        if (ImGui.IsItemHovered()) ImGui.SetTooltip($"{bone.DisplayName}\n{bone.Code}");

        if (edited)
        {
            var updated = boneMode switch
            {
                BoneMode.Position => value with { Translation = result },
                BoneMode.Rotation => value with { Rotation = result },
                _ => value with { Scaling = result },
            };
            QueueBone(bone.Code, updated, boneMirror);
        }
        ImGui.PopID();
    }

    // Celda de un eje: campo arrastrable teñido del color del eje (rojo X, verde Y, azul Z, violeta All).
    private static bool AxisCell(string id, Vector4 tint, ref float value, float speed, float min, float max, string format)
    {
        ImGui.TableNextColumn();
        ImGui.SetNextItemWidth(-1);
        ImGui.PushStyleColor(ImGuiCol.FrameBg, tint);
        ImGui.PushStyleColor(ImGuiCol.FrameBgHovered, tint with { W = tint.W + 0.12f });
        ImGui.PushStyleColor(ImGuiCol.FrameBgActive, tint with { W = tint.W + 0.22f });
        var edited = ImGui.DragFloat(id, ref value, speed, min, max, format);
        ImGui.PopStyleColor(3);
        return edited;
    }
    // Los cuatro botones de Customize+, para el modo elegido (posición, rotación o escala):
    // a neutro, a como estaba, propagar a los hijos y favorito.
    private void DrawBoneActions(BoneInfo bone, BoneTransform value)
    {
        var attribute = BoneAttr;
        var what = boneMode.ToString().ToLowerInvariant();
        var neutral = value.WithAttribute(attribute, BoneTransform.Identity);
        var original = value.WithAttribute(attribute, dresser.OriginalBone(bone.Code));

        ImGui.BeginDisabled(neutral == value);
        if (ImGuiComponents.IconButton("##default", FontAwesomeIcon.Recycle))
        {
            pendingBone = null;
            QueueBone(bone.Code, neutral, boneMirror);
        }
        ImGui.EndDisabled();
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) ImGui.SetTooltip($"Reset {bone.DisplayName} to the default {what}.");

        ImGui.SameLine();
        ImGui.BeginDisabled(original == value);
        if (ImGuiComponents.IconButton("##revert", FontAwesomeIcon.ArrowCircleLeft))
        {
            pendingBone = null;
            QueueBone(bone.Code, original, boneMirror);
        }
        ImGui.EndDisabled();
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) ImGui.SetTooltip($"Revert the {what} of {bone.DisplayName} to how it was before your changes.");

        ImGui.SameLine();
        var propagates = dresser.BonePropagates(bone.Code, attribute);
        if (propagates) ImGui.PushStyleColor(ImGuiCol.Text, Theme.Lilac);
        var clicked = ImGuiComponents.IconButton("##propagate", FontAwesomeIcon.Link);
        if (propagates) ImGui.PopStyleColor();
        if (clicked && TargetIndex() is { } index)
        {
            if (pendingBone is not null) FlushBone(index, force: true);
            Report(dresser.SetBonePropagate(index, bone.Code, attribute, !propagates, boneMirror));
        }
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip(propagates ? $"The {what} of {bone.DisplayName} also changes its child bones. Click to stop."
                                        : $"Make the {what} of {bone.DisplayName} also change its child bones.");

        ImGui.SameLine();
        var favorite = config.FavoriteBones.Contains(bone.Code);
        if (favorite) ImGui.PushStyleColor(ImGuiCol.Text, Theme.Warn);
        var starred = ImGuiComponents.IconButton("##favorite", FontAwesomeIcon.Star);
        if (favorite) ImGui.PopStyleColor();
        if (starred)
        {
            if (!config.FavoriteBones.Remove(bone.Code)) config.FavoriteBones.Add(bone.Code);
            saveConfig();
        }
        if (ImGui.IsItemHovered()) ImGui.SetTooltip(favorite ? "Remove from Favorites." : "Add to Favorites (shown at the top).");
    }

    private void DrawBoneReset(string bone, bool changed, bool mirror)
    {
        ImGui.BeginDisabled(!changed);
        if (ImGuiComponents.IconButton(FontAwesomeIcon.UndoAlt) && TargetIndex() is { } index)
        {
            pendingBone = null;
            Report(dresser.ResetBone(index, bone, mirror));
        }
        ImGui.EndDisabled();
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) ImGui.SetTooltip("Reset this bone.");
    }

    private void QueueBone(string bone, BoneTransform value, bool mirror)
    {
        if (pendingBone is { } p && p.Bone != bone && TargetIndex() is { } index) FlushBone(index, force: true);
        pendingBone = (bone, value, mirror);
    }

    // Manda el hueso pendiente a C+: a lo sumo cada 33 ms mientras se arrastra, y siempre al soltar.
    private void FlushBone(int index, bool force = false)
    {
        if (pendingBone is not { } p) return;
        if (!force && ImGui.IsAnyItemActive() && DateTime.UtcNow - lastBoneApply < TimeSpan.FromMilliseconds(33)) return;
        lastBoneApply = DateTime.UtcNow;
        var result = dresser.SetBone(index, p.Bone, p.Value, p.Mirror);
        if (!ImGui.IsAnyItemActive() || result.IsError)
        {
            pendingBone = null;
            Report(result);
        }
    }

    // Buscador fuera de un combobox (no roba el foco).
    private static void SearchBoxInline(string id, string hint, ref string text)
    {
        ImGui.SetNextItemWidth(-1);
        ImGui.InputTextWithHint(id, hint, ref text, 100);
    }

    private void ReloadBodyProfiles()
    {
        try { bodyProfiles = customizePlus.GetProfiles(); }
        catch (Exception) { bodyProfiles = null; }
    }
}
