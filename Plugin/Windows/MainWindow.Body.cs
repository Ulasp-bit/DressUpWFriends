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
    /// <summary>
    /// El cuerpo con Customize+: uno de tus perfiles (o el tuyo) y el tamaño general, como perfil
    /// temporal. Tus perfiles guardados nunca se cambian; "Revert all changes" lo quita.
    /// </summary>
    private void DrawBodyEditor(int index)
    {
        ImGui.TextUnformatted("Customize+:");
        ImGui.SameLine();
        ImGui.TextColored(Grey, "temporary, your saved profiles are never changed");

        if (bodyProfiles is null) ReloadBodyProfiles();
        if (bodyProfiles is null)
        {
            ImGui.TextColored(Red, "Customize+ isn't available. Check the Status tab.");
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

        var editing = bodyEditorOpen;
        if (editing) ImGui.PushStyleColor(ImGuiCol.Button, ImGui.GetColorU32(ImGuiCol.ButtonActive));
        if (ImGui.Button(bodyEditorOpen ? "Edit bones <<" : "Edit bones >>")) bodyEditorOpen = !bodyEditorOpen;
        if (editing) ImGui.PopStyleColor();
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Edit every bone live, like in Customize+.");
        if (bodyEditorOpen) sideBody = index;
        ImGui.SameLine();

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

    /// <summary>
    /// El editor de huesos, pegado a la derecha de la ventana principal. Cada cambio se ve al momento
    /// (se manda a C+ como perfil temporal, a lo sumo cada 33 ms y al soltar).
    /// </summary>
    private void DrawSideBody()
    {
        if (sideBody is not { } index) return;
        var pos = ImGui.GetWindowPos();
        var size = ImGui.GetWindowSize();
        ImGui.SetNextWindowPos(pos with { X = pos.X + size.X });
        ImGui.SetNextWindowSize(new Vector2(470, size.Y));
        var open = true;
        const ImGuiWindowFlags flags = ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoCollapse
            | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoDocking;
        if (ImGui.Begin("Body editor (Customize+)###DressUpWFriendsBodyEditor", ref open, flags))
        {
            if (skeletonBones is null || DateTime.UtcNow > skeletonReadAt)
            {
                skeletonBones = GameSkeleton.BoneNames(objectAddress(index));
                skeletonReadAt = DateTime.UtcNow.AddSeconds(2);
            }

            ImGui.Checkbox("Mirror left/right", ref boneMirror);
            if (ImGui.IsItemHovered()) ImGui.SetTooltip("Changing a left bone also changes the right one (and the other way around).");
            ImGui.SameLine();
            ImGui.Checkbox("Only changed", ref bonesOnlyChanged);

            if (ImGui.BeginTabBar("##boneTabs"))
            {
                if (ImGui.BeginTabItem("Quick"))
                {
                    DrawQuickBones();
                    ImGui.EndTabItem();
                }
                if (ImGui.BeginTabItem("All bones"))
                {
                    DrawAllBones();
                    ImGui.EndTabItem();
                }
                ImGui.EndTabBar();
            }
            FlushBone(index);
        }
        ImGui.End();
        if (!open) bodyEditorOpen = false;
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

    private void DrawAllBones()
    {
        SearchBoxInline("##boneSearch", "Search bones...", ref boneSearch);
        if (!ImGui.BeginChild("##bones", Vector2.Zero, false)) { ImGui.EndChild(); return; }

        var codes = skeletonBones ?? BoneCatalog.All.Select(b => b.Code).ToList();
        var groups = codes.Select(BoneCatalog.Get)
            .Where(b => boneSearch.Length == 0
                || b.DisplayName.Contains(boneSearch, StringComparison.OrdinalIgnoreCase)
                || b.Code.Contains(boneSearch, StringComparison.OrdinalIgnoreCase))
            .Where(b => !bonesOnlyChanged || dresser.IsBoneChanged(b.Code))
            .GroupBy(b => b.Family)
            .OrderBy(g => BoneCatalog.IsEquipment(g.Key) || g.Key == BoneFamily.Other ? 1 : 0)
            .ThenBy(g => g.Key);

        foreach (var group in groups)
        {
            var title = BoneCatalog.IsEquipment(group.Key) ? $"{group.Key} (gear)" : group.Key.ToString();
            if (boneSearch.Length > 0 || bonesOnlyChanged) ImGui.SetNextItemOpen(true, ImGuiCond.Always);
            if (!ImGui.CollapsingHeader($"{title} ({group.Count()})###fam{group.Key}")) continue;
            foreach (var bone in group) DrawBone(bone);
        }
        ImGui.EndChild();
    }

    private void DrawBone(BoneInfo bone)
    {
        ImGui.PushID(bone.Code);
        var changed = dresser.IsBoneChanged(bone.Code);
        if (changed) ImGui.PushStyleColor(ImGuiCol.Text, Green);
        var open = ImGui.TreeNodeEx($"{bone.DisplayName}###node", ImGuiTreeNodeFlags.SpanAvailWidth);
        if (changed) ImGui.PopStyleColor();
        if (ImGui.IsItemHovered()) ImGui.SetTooltip(bone.Code);
        if (open)
        {
            var value = ShownBone(bone.Code);
            var t = value.Translation;
            var r = value.Rotation;
            var s = value.Scaling;
            var width = ImGui.GetContentRegionAvail().X - ImGui.GetFrameHeight() - ImGui.GetStyle().ItemSpacing.X;
            var edited = false;
            ImGui.SetNextItemWidth(width);
            edited |= ImGui.DragFloat3("##t", ref t, 0.001f, -10f, 10f, "%.3f");
            if (ImGui.IsItemHovered()) ImGui.SetTooltip("Position (X, Y, Z)");
            ImGui.SetNextItemWidth(width);
            edited |= ImGui.DragFloat3("##r", ref r, 0.1f, -180f, 180f, "%.1f°");
            if (ImGui.IsItemHovered()) ImGui.SetTooltip("Rotation in degrees (X, Y, Z)");
            ImGui.SetNextItemWidth(width);
            edited |= ImGui.DragFloat3("##s", ref s, 0.001f, 0.01f, 10f, "%.3f");
            if (ImGui.IsItemHovered()) ImGui.SetTooltip("Scale (X, Y, Z)");
            ImGui.SameLine();
            DrawBoneReset(bone.Code, changed, boneMirror);
            if (edited) QueueBone(bone.Code, new BoneTransform(t, r, s), boneMirror);
            ImGui.TreePop();
        }
        ImGui.PopID();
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

    /// <summary>Manda el hueso pendiente a C+: a lo sumo cada 33 ms mientras se arrastra, y siempre al soltar.</summary>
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

    /// <summary>Buscador fuera de un combobox (no roba el foco).</summary>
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
