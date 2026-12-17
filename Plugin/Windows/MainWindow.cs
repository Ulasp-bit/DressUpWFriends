using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Components;
using Dalamud.Interface.Windowing;
using DressUpWFriends.Plugin.Dressing;
using DressUpWFriends.Plugin.Network;
using DressUpWFriends.Plugin.Interop;
using DressUpWFriends.Plugin.Ipc;
using Glamourer.Api.Enums;

namespace DressUpWFriends.Plugin.Windows;

/// <summary>
/// Ventana principal. ImGui la dibuja en cada frame, así que aquí solo se dibuja: las llamadas a
/// Glamourer (más caras) se hacen al abrir, al pulsar botones o tras un cambio, nunca en cada frame.
/// </summary>
public sealed class MainWindow : Window
{
    private static readonly Vector4 Green = new(0.4f, 0.9f, 0.4f, 1f);
    private static readonly Vector4 Red = new(1f, 0.45f, 0.45f, 1f);
    private static readonly Vector4 Grey = new(0.6f, 0.6f, 0.6f, 1f);

    private readonly Func<IReadOnlyList<IpcStatus>> checkAll;
    private readonly GlamourerIpc glamourer;
    private readonly PenumbraIpc penumbra;
    private readonly CustomizePlusIpc customizePlus;

    // Cuerpo (Customize+)
    private bool bodySelected;
    private IReadOnlyList<(Guid Id, string Name)>? bodyProfiles;
    private string bodySearch = "";
    private float? bodyScaleDrag;     // tamaño mientras se arrastra (null = mostrar el del Dresser)
    private DateTime lastBodyApply;
    private bool bodyEditorOpen;       // ventana de huesos abierta
    private int? sideBody;             // si este frame toca dibujarla (índice del personaje)
    private bool boneMirror = true;
    private bool bonesOnlyChanged;
    private string boneSearch = "";
    private IReadOnlyList<string>? skeletonBones;
    private DateTime skeletonReadAt;
    private (string Bone, BoneTransform Value, bool Mirror)? pendingBone;
    private DateTime lastBoneApply;
    private readonly Dresser localDresser;
    private readonly RemoteDresser remoteDresser;
    private readonly PartnerLink link;

    // A quién se viste: a ti (se aplica al momento) o a tu pareja (se le manda como orden).
    private bool dressPartner;
    private IDresser dresser => dressPartner ? remoteDresser : localDresser;
    private DateTime nextPartnerRefresh;
    private string joinCode = "";
    private string? relayEdit;
    private readonly Func<Catalogs?> catalogs;
    private readonly Func<ModCatalog?> mods;
    private readonly Action reloadMods;
    private readonly Func<int?> localPlayerIndex;
    private readonly Func<int, nint> objectAddress;

    private IReadOnlyList<IpcStatus> statuses = [];
    private Dictionary<EquipSlot, WornItem> worn = [];
    private EquipSlot selectedSlot = EquipSlot.Body;
    private string itemSearch = "";
    private string modSearch = "";
    private EditorView view = EditorView.GameItems;
    private bool advancedDyes;
    private ModRef? openMod;
    private uint openModItem;
    // Lo que el usuario dejó en cada espacio (vista, mod abierto, búsquedas), para volver donde estaba.
    private readonly Dictionary<EquipSlot, (EditorView View, ModRef? Mod, uint ModItem, string ItemSearch, string ModSearch)> slotViews = [];
    private (int Index, CatalogItem? Item)? sideDyes; // si este frame toca dibujar la ventana de tintes avanzados
    private readonly Dictionary<string, ModOptionSelection?> modOptions = [];
    private Dictionary<MaterialRow, RowValues> materials = [];
    // Tintes avanzados (tabla como la de Glamourer)
    private byte dyeMaterial;
    private int rowPage;
    private ColorTable?[]? liveTables;            // lo que el juego tiene ahora en la tarjeta gráfica
    private EquipSlot liveTablesSlot;
    private DateTime liveTablesRefreshAt;
    private readonly Dictionary<MaterialRow, RowValues> localEdits = [];  // lo que acabamos de cambiar (hasta releer)
    private (MaterialRow Row, RowValues Values, bool Legacy)? pendingDye;
    private DateTime lastDyeEdit;
    private (nint Address, EquipSlot Slot, byte Material, GameColorTables.RawTable Table)? dyePreview; // tabla pintada mientras se arrastra
    private (MaterialRow Row, RowValues Values, bool Legacy)? hoveredRow; // mirilla bajo el mouse en este frame
    private (MaterialRow Row, nint Address, GameColorTables.RawTable Original)? highlighted; // fila resaltada y su tabla original
    private RowValues? rowClipboard;
    private RowValues[]? tableClipboard;
    private string dyeSearch = "";
    private byte dye1;
    private byte dye2;
    private (string Text, bool IsError)? lastResult;

    public MainWindow(
        Func<IReadOnlyList<IpcStatus>> checkAll,
        GlamourerIpc glamourer,
        PenumbraIpc penumbra,
        CustomizePlusIpc customizePlus,
        Dresser dresser,
        PartnerLink link,
        RemoteDresser remoteDresser,
        Func<Catalogs?> catalogs,
        Func<ModCatalog?> mods,
        Action reloadMods,
        Func<int?> localPlayerIndex,
        Func<int, nint> objectAddress) : base("DressUpWFriends###DressUpWFriendsMain")
    {
        this.checkAll = checkAll;
        this.glamourer = glamourer;
        this.penumbra = penumbra;
        this.customizePlus = customizePlus;
        localDresser = dresser;
        this.link = link;
        this.remoteDresser = remoteDresser;
        this.catalogs = catalogs;
        this.mods = mods;
        this.reloadMods = reloadMods;
        this.localPlayerIndex = localPlayerIndex;
        this.objectAddress = objectAddress;
        SizeConstraints = new WindowSizeConstraints { MinimumSize = new Vector2(640, 420), MaximumSize = new Vector2(1600, 1200) };
    }

    public override void OnOpen()
    {
        statuses = checkAll();
        RefreshWorn();
    }

    public override void OnClose() => StopHighlight();

    /// <summary>Al descargar el plugin: no dejar ninguna fila resaltada.</summary>
    public void Shutdown() => StopHighlight();

    public override void Draw()
    {
        hoveredRow = null;
        PartnerFrame();
        sideDyes = null;
        sideBody = null;
        // Toda la ventana más apretada, al estilo de Glamourer.
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(4, 3));
        ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, new Vector2(4, 2));
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(6, 6));
        try
        {
            DrawTabs();
            DrawSideDyes();
            DrawSideBody();
        }
        finally
        {
            ImGui.PopStyleVar(3);
            if (TargetIndex() is { } player) ApplyPendingDye(player);
            UpdateHighlight();
        }
    }

    private void DrawTabs()
    {
        if (!ImGui.BeginTabBar("##tabs")) return;
        if (ImGui.BeginTabItem("Dress up"))
        {
            DrawDressUp();
            ImGui.EndTabItem();
        }
        if (ImGui.BeginTabItem("Partner"))
        {
            DrawPartner();
            ImGui.EndTabItem();
        }
        if (ImGui.BeginTabItem("Status"))
        {
            DrawStatus();
            ImGui.EndTabItem();
        }
        ImGui.EndTabBar();
    }

    // ---------------------------------------------------------------- Dress up

    private void DrawDressUp()
    {
        var data = catalogs();
        if (data is null)
        {
            ImGui.TextColored(Grey, "Loading game data...");
            return;
        }
        DrawTargetPicker();
        if (TargetIndex() is not { } index)
        {
            ImGui.TextColored(Grey, dressPartner
                ? "Your partner isn't nearby. Stand close to each other to dress them."
                : "Log in to a character first.");
            return;
        }

        var footer = ImGui.GetFrameHeightWithSpacing();
        if (ImGui.BeginChild("##slots", new Vector2(250, -footer), true))
        {
            // Una línea por espacio: nombre del espacio y, en gris, lo que lleva puesto.
            foreach (var slot in EquipSlots.DisplayOrder)
            {
                var current = worn.TryGetValue(slot, out var w) ? data.Items.Get((uint)w.ItemId)?.Name : null;
                var start = ImGui.GetCursorPos();
                if (ImGui.Selectable($"{slot.DisplayName()}###slot{slot}", !bodySelected && selectedSlot == slot))
                    SelectSlot(slot);
                if (current is not null && ImGui.IsItemHovered()) ImGui.SetTooltip(current);
                ImGui.SetCursorPos(start with { X = start.X + 78 });
                ImGui.TextColored(Grey, current ?? "-");
            }

            // El cuerpo (Customize+), debajo de las prendas.
            ImGui.Separator();
            var bodyStart = ImGui.GetCursorPos();
            if (ImGui.Selectable("Customize+###bodyShape", bodySelected))
            {
                if (TargetIndex() is { } player) ApplyPendingDye(player, force: true);
                bodySelected = true;
            }
            ImGui.SetCursorPos(bodyStart with { X = bodyStart.X + 78 });
            ImGui.TextColored(Grey, BodySummary());
        }
        ImGui.EndChild();

        ImGui.SameLine();
        if (ImGui.BeginChild("##editor", new Vector2(0, -footer), true))
        {
            if (bodySelected) DrawBodyEditor(index);
            else DrawSlotEditor(data, index);
        }
        ImGui.EndChild();

        ImGui.BeginDisabled(!dresser.HasChanges);
        if (ImGui.Button("Revert all changes"))
            Report(dresser.RevertAll(index));
        ImGui.EndDisabled();
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            ImGui.SetTooltip("Go back to exactly how you looked before your first change here.\nMods are only enabled temporarily.");
        ImGui.SameLine();
        if (ImGui.Button("Refresh")) RefreshWorn();
        if (lastResult is { } r)
        {
            ImGui.SameLine();
            ImGui.TextColored(r.IsError ? Red : Green, r.Text);
        }
    }

    /// <summary>
    /// Editor del espacio elegido, de arriba a abajo: cabecera, qué ponerse (combobox con buscador de
    /// prendas del juego o de mods) y, debajo, los tintes. Como la elección es un combobox, abrir los
    /// tintes avanzados no queda empujado hacia abajo por una lista larga.
    /// </summary>
    private void DrawSlotEditor(Catalogs data, int index)
    {
        var currentWorn = worn.GetValueOrDefault(selectedSlot);
        var currentItem = data.Items.Get((uint)currentWorn.ItemId);

        ImGui.TextUnformatted($"{selectedSlot.DisplayName()}:");
        ImGui.SameLine();
        ImGui.TextColored(Grey, currentItem?.Name ?? "-");

        // Tintes arriba. Los avanzados se abren en una ventana aparte, pegada a la derecha.
        // Si ya lleva algo, se re-aplica al cambiar el tinte; si no, se usan al ponerse una prenda.
        var dyeCount = currentItem?.DyeCount ?? 2;
        if (DrawDyeCombo("Dye 1", data.Dyes, ref dye1, enabled: dyeCount >= 1) && currentItem is not null)
            ChangeVanillaDye(index, currentWorn.ItemId);
        ImGui.SameLine();
        if (DrawDyeCombo("Dye 2", data.Dyes, ref dye2, enabled: dyeCount >= 2) && currentItem is not null)
            ChangeVanillaDye(index, currentWorn.ItemId);
        ImGui.SameLine();
        var wasOpen = advancedDyes;
        if (wasOpen) ImGui.PushStyleColor(ImGuiCol.Button, ImGui.GetColorU32(ImGuiCol.ButtonActive));
        if (ImGui.Button(advancedDyes ? "Advanced dyes <<" : "Advanced dyes >>")) advancedDyes = !advancedDyes;
        if (wasOpen) ImGui.PopStyleColor();
        if (advancedDyes) sideDyes = (index, currentItem);

        // Qué ponerse: las dos pestañas y, debajo, el combobox.
        ImGui.Separator();
        var showMods = view == EditorView.Mods;
        DrawToggle("##itemKind", ref showMods, "Game items", "Penumbra mods");
        view = showMods ? EditorView.Mods : EditorView.GameItems;
        if (view == EditorView.Mods) DrawModPicker(index, currentItem);
        else DrawItemPicker(data, index, currentItem);
    }

    /// <summary>
    /// Tinte del juego en la prenda que ya lleva. Si esa prenda tiene tintes avanzados, se quitan antes:
    /// si no, el tinte nuevo queda mezclado con los colores avanzados y se ve raro.
    /// </summary>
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

    /// <summary>
    /// La ventana de tintes avanzados, pegada al lado derecho de la principal y de su misma altura.
    /// Se llama desde Draw (dentro de la ventana principal, para saber su posición y tamaño).
    /// </summary>
    private void DrawSideDyes()
    {
        if (sideDyes is not { } side) return;
        var pos = ImGui.GetWindowPos();
        var size = ImGui.GetWindowSize();
        ImGui.SetNextWindowPos(pos with { X = pos.X + size.X });
        ImGui.SetNextWindowSize(new Vector2(420, size.Y));
        var open = true;
        const ImGuiWindowFlags flags = ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoCollapse
            | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoDocking;
        if (ImGui.Begin($"Advanced dyes - {selectedSlot.DisplayName()}###DressUpWFriendsAdvancedDyes", ref open, flags))
            DrawAdvancedDyes(side.Index, side.Item);
        ImGui.End();
        if (!open) advancedDyes = false;
    }

    // ---------------------------------------------------------------- Body (Customize+)

    private string BodySummary()
    {
        if (!dresser.HasBodyChanges) return "Your body";
        var name = dresser.BodyProfileId is { } id ? bodyProfiles?.FirstOrDefault(p => p.Id == id).Name ?? "Profile" : "Your body";
        return Math.Abs(dresser.BodyScale - 1f) < 0.001f ? name : $"{name}, {dresser.BodyScale * 100:0}%";
    }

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
        var preview = chosen is { } current ? bodyProfiles.FirstOrDefault(p => p.Id == current).Name ?? "Profile" : "Your own body";
        ImGui.SetNextItemWidth(-reloadWidth);
        if (ImGui.BeginCombo("##bodyProfile", preview, ImGuiComboFlags.HeightLarge))
        {
            SearchBox("##bodySearch", "Search profiles...", ref bodySearch);
            if (ImGui.Selectable("Your own body###bodyOwn", chosen is null))
                Report(dresser.SetBody(index, null, dresser.BodyScale));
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

    /// <summary>Combobox con buscador de prendas del juego. Elegir una la pone al momento.</summary>
    private void DrawItemPicker(Catalogs data, int index, CatalogItem? currentItem)
    {
        ImGui.SetNextItemWidth(-1);
        if (!ImGui.BeginCombo("##itemCombo", currentItem?.Name ?? "Choose an item...", ImGuiComboFlags.HeightLarge)) return;

        SearchBox("##itemSearch", $"Search {selectedSlot.DisplayName().ToLowerInvariant()} items...", ref itemSearch);
        var results = data.Items.Search(selectedSlot, itemSearch);
        foreach (var item in results)
        {
            if (ImGui.Selectable($"{item.Name}###item{item.Id}", item.Id == currentItem?.Id))
                Report(dresser.Dress(index, selectedSlot, item.Id, dye1, dye2));
        }
        if (results.Count == 0) ImGui.TextColored(Grey, "No items found.");
        else if (results.Count >= 200) ImGui.TextColored(Grey, "Showing the first 200. Type to narrow down.");
        ImGui.EndCombo();
    }

    /// <summary>
    /// Combobox con buscador de mods de Penumbra que cambian este espacio. Al elegir uno aparecen, debajo,
    /// su prenda (otro combobox), el botón Equip y sus opciones.
    /// </summary>
    private void DrawModPicker(int index, CatalogItem? currentItem)
    {
        var catalog = mods();
        var reloadWidth = ImGui.CalcTextSize("Reload").X + ImGui.GetStyle().FramePadding.X * 2 + ImGui.GetStyle().ItemSpacing.X;
        ImGui.SetNextItemWidth(-reloadWidth);
        var preview = openMod is { } open ? open.Name + (dresser.IsModActive(open.Directory) ? "  (on)" : "") : "Choose a mod...";
        if (ImGui.BeginCombo("##modCombo", preview, ImGuiComboFlags.HeightLarge))
        {
            SearchBox("##modSearch", "Search by mod or item name...", ref modSearch);
            if (catalog is null)
            {
                ImGui.TextColored(Grey, "Reading your Penumbra mods...");
            }
            else
            {
                var results = catalog.Search(selectedSlot, modSearch);
                foreach (var match in results)
                {
                    var active = dresser.IsModActive(match.Mod.Directory);
                    var items = match.Items.Count == 1 ? match.Items[0].Name : $"{match.Items.Count} items";
                    if (ImGui.Selectable($"{match.Mod.Name}{(active ? "  (on)" : "")}###mod{match.Mod.Directory}", openMod == match.Mod))
                        OpenMod(match.Mod, match.Items);
                    ImGui.SameLine();
                    ImGui.TextColored(Grey, $"  {items}");
                }
                if (results.Count == 0)
                    ImGui.TextColored(Grey, catalog.Count == 0 ? "No Penumbra mods that change gear were found." : "No mods found for this slot.");
            }
            ImGui.EndCombo();
        }
        ImGui.SameLine();
        if (ImGui.Button("Reload"))
        {
            modOptions.Clear();
            reloadMods();
        }
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Read the mod list from Penumbra again (after installing or changing mods).");

        if (openMod is { } mod) DrawModDetail(index, mod, currentItem);
    }

    /// <summary>El mod elegido: su prenda para este espacio, el botón para equipar y sus opciones.</summary>
    private void DrawModDetail(int index, ModRef mod, CatalogItem? currentItem)
    {
        var items = mods()?.Search(selectedSlot, "").FirstOrDefault(m => m.Mod.Directory == mod.Directory)?.Items ?? [];
        if (items.Count == 0)
        {
            ImGui.TextColored(Grey, "This mod doesn't change anything in this slot.");
            return;
        }

        // Prenda (si solo hay una, se elige sola) y el botón Equip en la misma línea.
        if (items.All(i => i.Id != openModItem)) openModItem = items[0].Id;
        var chosen = items.First(i => i.Id == openModItem);
        var active = dresser.IsModActive(mod.Directory);
        var wearingIt = active && currentItem?.Id == openModItem;
        var equipLabel = wearingIt ? "Apply again" : "Equip";
        var equipWidth = ImGui.CalcTextSize(equipLabel).X + ImGui.GetStyle().FramePadding.X * 2 + ImGui.GetStyle().ItemSpacing.X;

        ImGui.SetNextItemWidth(-equipWidth);
        ImGui.BeginDisabled(items.Count == 1);
        if (ImGui.BeginCombo("##modItem", chosen.Name))
        {
            foreach (var item in items)
                if (ImGui.Selectable($"{item.Name}###mi{item.Id}", openModItem == item.Id)) openModItem = item.Id;
            ImGui.EndCombo();
        }
        ImGui.EndDisabled();

        ImGui.SameLine();
        if (ImGui.Button(equipLabel))
            Report(dresser.DressWithMod(index, selectedSlot, mod, openModItem, dye1, dye2, modOptions.GetValueOrDefault(mod.Directory)));
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip($"The mod is enabled only temporarily, with priority {PenumbraIpc.TemporaryPriority:N0} so it wins over your other mods.");

        // Opciones, siempre a la vista.
        ImGui.Separator();
        ImGui.TextUnformatted("Options");
        ImGui.SameLine();
        ImGui.TextColored(Grey, active ? "(changes show right away)" : "(applied when you press Equip)");
        if (ImGui.BeginChild("##modOptions", Vector2.Zero, false))
            DrawModOptions(index, mod, applyNow: active);
        ImGui.EndChild();
    }

    /// <summary>Caja de búsqueda dentro de un combobox; recibe el foco al abrirse para escribir directo.</summary>
    private static void SearchBox(string id, string hint, ref string text)
    {
        if (ImGui.IsWindowAppearing()) ImGui.SetKeyboardFocusHere();
        ImGui.SetNextItemWidth(-1);
        ImGui.InputTextWithHint(id, hint, ref text, 100);
    }

    private void OpenMod(ModRef mod, IReadOnlyList<CatalogItem> items)
    {
        openMod = mod;
        var currentId = worn.GetValueOrDefault(selectedSlot).ItemId;
        openModItem = items.FirstOrDefault(i => i.Id == currentId)?.Id ?? items[0].Id;
    }

    /// <summary>
    /// Opciones del mod (como en Penumbra): listas para los grupos de "elige uno" y casillas para los de
    /// varias. Se leen de Penumbra la primera vez. Si el mod ya está puesto, cada cambio se aplica al momento.
    /// </summary>
    private void DrawModOptions(int index, ModRef mod, bool applyNow)
    {
        if (!modOptions.TryGetValue(mod.Directory, out var selection))
        {
            try { selection = penumbra.GetOptions(index, mod.Directory); }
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
                ImGui.SetNextItemWidth(260);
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


    /// <summary>
    /// Tintes avanzados, como la tabla de Glamourer: pestañas de material, filas con sus colores reales
    /// (leídos de la tarjeta gráfica), roughness/metalness, copiar/pegar/reiniciar y una "mirilla" que
    /// resalta la parte de la prenda a la que afecta la fila mientras el mouse está encima.
    /// </summary>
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

        // Columnas: mirilla, fila, D, S, E, [Rg, Mt,] botones. Compacta, como la de Glamourer.
        var columns = table.IsLegacy ? 6 : 8;
        ImGui.PushStyleVar(ImGuiStyleVar.CellPadding, new Vector2(3, 1));
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(3, 2));
        ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, new Vector2(4, 1));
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
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) ImGui.SetTooltip("Reset this row to the item's own colors.");

        ImGui.PopID();
    }

    /// <summary>La última fila: copiar, pegar o reiniciar el material completo.</summary>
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

    /// <summary>Lo que se muestra de una fila: lo que acabamos de cambiar o, si no, lo que tiene el juego.</summary>
    private RowValues DisplayValues(MaterialRow row, ColorTable table)
    {
        if (pendingDye is { } p && p.Row == row) return p.Values;
        return localEdits.TryGetValue(row, out var edited) ? edited : table.Rows[row.Row];
    }

    /// <summary>
    /// Mientras se arrastra un color, el cambio se pinta al momento directo en la tabla de la GPU (como la
    /// mirilla), sin pasar por Glamourer, así la ropa no parpadea. A Glamourer se le manda una sola vez,
    /// cuando se suelta el mouse (ver <see cref="ApplyPendingDye"/>).
    /// </summary>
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

    /// <summary>Manda el color pendiente a Glamourer cuando ya no se está arrastrando nada (o si se fuerza).</summary>
    private void ApplyPendingDye(int index, bool force = false)
    {
        if (pendingDye is not { } p || index < 0) return;
        if (!force && (ImGui.IsAnyItemActive() || DateTime.UtcNow - lastDyeEdit < TimeSpan.FromMilliseconds(250))) return;
        pendingDye = null;
        dyePreview = null;
        var result = dresser.SetAdvancedDyes(index, new Dictionary<MaterialRow, RowValues> { [p.Row] = p.Values }, p.Legacy);
        lastResult = (result.Message, result.IsError);
        if (result.IsError) return;
        localEdits[p.Row] = p.Values;
        materials[p.Row] = p.Values;
        liveTablesRefreshAt = DateTime.UtcNow.AddMilliseconds(300);
    }

    /// <summary>Tras pegar o reiniciar: mostrar el resultado y volver a leer el estado.</summary>
    private void DyeAction(ActionResult result, IEnumerable<(MaterialRow Row, RowValues Values)> applied)
    {
        lastResult = (result.Message, result.IsError);
        if (result.IsError) return;
        foreach (var (row, values) in applied) localEdits[row] = values;
        RefreshWorn();
        liveTablesRefreshAt = DateTime.UtcNow.AddMilliseconds(300);
    }

    /// <summary>Lee las tablas de colores del juego, como mucho una vez por segundo (y nunca mientras resaltamos).</summary>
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

    /// <summary>
    /// La mirilla: mientras el mouse está encima, la fila cambia de color en arcoíris. Se pinta directo en
    /// la tabla de colores de la GPU (como Glamourer), sin tocar el estado de Glamourer, así que la ropa
    /// no parpadea. Al salir, se vuelve a poner la tabla original. Se llama al final de cada Draw.
    /// </summary>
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

    /// <summary>
    /// Dos botones pegados que funcionan como interruptor (ocupa menos que dos radio buttons).
    /// El activo se ve resaltado. <paramref name="second"/> = true si está elegido el segundo.
    /// </summary>
    private static void DrawToggle(string id, ref bool second, string firstLabel, string secondLabel)
    {
        ImGui.PushID(id);
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(0, ImGui.GetStyle().ItemSpacing.Y));
        for (var i = 0; i < 2; i++)
        {
            var isSecond = i == 1;
            var on = isSecond == second;
            if (on) ImGui.PushStyleColor(ImGuiCol.Button, ImGui.GetColorU32(ImGuiCol.ButtonActive));
            if (ImGui.Button(isSecond ? secondLabel : firstLabel)) second = isSecond;
            if (on) ImGui.PopStyleColor();
            if (!isSecond) ImGui.SameLine();
        }
        ImGui.PopStyleVar();
        ImGui.PopID();
    }

    /// <summary>Selector de tinte con muestra de color y buscador. Devuelve true si cambió.</summary>
    private bool DrawDyeCombo(string label, DyeCatalog dyes, ref byte dyeId, bool enabled)
    {
        var current = dyes.Get(dyeId);
        var changed = false;

        ImGui.BeginDisabled(!enabled);
        ImGui.ColorButton($"##{label}swatch", current.Id == 0 ? Vector4.Zero : current.Color, ImGuiColorEditFlags.NoTooltip, new Vector2(ImGui.GetFrameHeight()));
        ImGui.SameLine();
        ImGui.SetNextItemWidth(170);
        if (ImGui.BeginCombo($"{label}##combo", current.Name))
        {
            ImGui.SetNextItemWidth(-1);
            ImGui.InputTextWithHint("##dyeSearch", "Search dyes...", ref dyeSearch, 50);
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

    private void SelectSlot(EquipSlot slot)
    {
        if (TargetIndex() is { } player) ApplyPendingDye(player, force: true);
        bodySelected = false;
        // Guardar dónde quedó el espacio que dejamos y recuperar el del nuevo.
        slotViews[selectedSlot] = (view, openMod, openModItem, itemSearch, modSearch);
        (view, openMod, openModItem, itemSearch, modSearch) =
            slotViews.TryGetValue(slot, out var saved) ? saved : (view, null, 0u, "", "");
        selectedSlot = slot;
        liveTables = null;
        localEdits.Clear();
        SyncDyes();
    }

    /// <summary>Los selectores de tinte muestran los que ya lleva la prenda del espacio elegido.</summary>
    private void SyncDyes()
    {
        var w = worn.GetValueOrDefault(selectedSlot);
        dye1 = w.Dye1;
        dye2 = w.Dye2;
    }

    private void RefreshWorn()
    {
        if (TargetIndex() is not { } index) return;
        try
        {
            // Solo actualiza los datos: no cambia de vista (antes cerraba el panel de Customize+).
            if (dressPartner)
            {
                // Lo que lleva tu pareja, según su propio juego (en tu PC su Glamourer puede estar bloqueado por Mare).
                var state = GlamourerShare.Decode(link.PartnerLook.Glamour);
                (worn, materials) = (GlamourerStateReader.ReadEquipment(state), AdvancedDyeJson.Read(state));
            }
            else
            {
                (worn, materials) = glamourer.GetOutfit(index);
            }
            SyncDyes();
            liveTablesRefreshAt = DateTime.UtcNow.AddMilliseconds(300); // por si cambió la prenda
        }
        catch (Exception)
        {
            worn = [];
            materials = [];
            lastResult = ("Could not read your current outfit from Glamourer.", true);
        }
    }

    private void Report(ActionResult result)
    {
        lastResult = (result.Message, result.IsError);
        RefreshWorn();
    }

    // ---------------------------------------------------------------- Partner

    /// <summary>El personaje que se está vistiendo, en tu pantalla: tú o tu pareja (si está cerca).</summary>
    private int? TargetIndex() => dressPartner ? link.PartnerIndex : localPlayerIndex();

    /// <summary>Cosas de la pareja que pasan cada frame: sus respuestas, refrescar su look y volver a "tú" si se cortó.</summary>
    private void PartnerFrame()
    {
        while (link.TryTakeResult(out var result)) lastResult = (result.Text, result.IsError);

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

    private void DrawTargetPicker()
    {
        if (!link.Ready) return;
        ImGui.TextUnformatted("Dressing:");
        ImGui.SameLine();
        var partner = dressPartner;
        DrawToggle("##target", ref partner, "Yourself", "Your partner");
        if (partner != dressPartner) SetTarget(partner);
        if (dressPartner)
        {
            ImGui.SameLine();
            var allows = link.PartnerAllows;
            var list = new[] { ("gear", allows.Gear), ("dyes", allows.Dyes), ("mods", allows.Mods), ("body", allows.Body) }
                .Where(p => p.Item2).Select(p => p.Item1).ToList();
            ImGui.TextColored(Grey, list.Count == 0 ? "(they don't allow any changes)" : $"(they allow: {string.Join(", ", list)})");
        }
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
        ImGui.TextUnformatted("Verification code:");
        ImGui.SetWindowFontScale(2f);
        ImGui.TextUnformatted(link.VerificationCode ?? "");
        ImGui.SetWindowFontScale(1f);

        if (!link.Confirmed)
        {
            ImGui.TextWrapped("Ask your friend which code they see (in game chat or voice). If it's the same, nobody is in the middle and you can continue.");
            if (ImGui.Button("Codes match")) link.Confirm();
            ImGui.SameLine();
            if (ImGui.Button("They don't match")) link.Leave();
            return;
        }
        if (!link.Ready)
        {
            ImGui.TextColored(Grey, "Waiting for your friend to confirm the code...");
            if (ImGui.Button("Leave")) link.Leave();
            return;
        }

        ImGui.TextColored(Green, "Connected. You can dress each other from the Dress up tab.");
        ImGui.TextColored(link.PartnerIndex is null ? Red : Green, link.PartnerIndex is null
            ? "Your partner isn't nearby: stand close to each other to see their look."
            : "Your partner is nearby.");
        var (waiting, bytes, sending, limit) = link.TransferStatus;
        if (limit) ImGui.TextColored(Red, "Your partner's mods passed the 2 GB limit for this session; some won't show.");
        if (waiting > 0) ImGui.TextColored(Grey, $"Receiving mod files: {waiting} left ({bytes / (1024.0 * 1024):0.#} MB).");
        if (sending > 0) ImGui.TextColored(Grey, $"Sending {sending} mod file(s) to your partner...");
        if (ImGui.Button("Leave the session")) link.Leave();
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Ends the session. What your partner put on you stays until you revert it.");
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
        ImGui.SameLine();
        changed |= ImGui.Checkbox("Body (Customize+)", ref body);
        if (changed) link.SetPermissions(new Permissions { Gear = gear, Dyes = dyes, Mods = mods, Body = body });
        ImGui.TextColored(Grey, "Everything is temporary: \"Revert all changes\" always takes you back.");
    }

    // ---------------------------------------------------------------- Status

    private void DrawStatus()
    {
        ImGui.TextUnformatted("Required plugins");
        ImGui.Separator();

        if (ImGui.BeginTable("##ipc", 3, ImGuiTableFlags.SizingStretchProp))
        {
            ImGui.TableSetupColumn("Plugin");
            ImGui.TableSetupColumn("API");
            ImGui.TableSetupColumn("Status");
            ImGui.TableHeadersRow();
            foreach (var status in statuses)
            {
                ImGui.TableNextRow();
                ImGui.TableNextColumn();
                ImGui.TextUnformatted(status.Plugin);
                ImGui.TableNextColumn();
                ImGui.TextUnformatted(status.Version);
                ImGui.TableNextColumn();
                ImGui.TextColored(status.Available ? Green : Red, status.Available ? "OK" : status.Problem ?? "Unavailable");
            }
            ImGui.EndTable();
        }

        ImGui.Spacing();
        if (ImGui.Button("Check again")) statuses = checkAll();
    }
}

/// <summary>Qué se muestra a la derecha de la lista de espacios.</summary>
internal enum EditorView
{
    GameItems,
    Mods,
}

/// <summary>Los catálogos del juego, que se cargan juntos en segundo plano.</summary>
public sealed record Catalogs(ItemCatalog Items, DyeCatalog Dyes);
