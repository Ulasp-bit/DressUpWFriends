using DressUpWFriends.Plugin.Ipc;
using DressUpWFriends.Plugin.Mods;
using Glamourer.Api.Enums;
using Penumbra.Api.Enums;

namespace DressUpWFriends.Plugin.Dressing;

// Resultado de una acción, listo para mostrar al jugador (en inglés).
public readonly record struct ActionResult(string Message, bool IsError);

// Viste a un personaje con Glamourer (y mods de Penumbra activados temporalmente), recordando cómo
// estaba antes del primer cambio para poder volver exactamente a ese estado.
public sealed class Dresser(GlamourerIpc glamourer, PenumbraIpc penumbra, CustomizePlusIpc customizePlus) : IDresser
{
    private readonly OutfitSnapshot snapshot = new();
    // Cambiaste de clase después de la foto: sus armas son de la otra clase y ya no se pueden poner.
    private bool classChanged;

    // El juego avisa que cambiaste de clase (o de set de equipo con otra clase).
    public void ClassChanged()
    {
        if (snapshot.HasChanges) classChanged = true;
    }

    // Colecciones de Penumbra donde activamos mods temporales (para quitarlos luego).
    private readonly HashSet<Guid> modCollections = [];

    // Mods que activamos (por carpeta), para mostrarlos como puestos.
    private readonly HashSet<string> activeMods = [];

    public bool IsModActive(string modDirectory) => activeMods.Contains(modDirectory);

    // Tus mods que activamos, con las opciones (null = las que ya tenías): para mandarlos a la pareja.
    private readonly Dictionary<string, (ModRef Mod, IReadOnlyDictionary<string, IReadOnlyList<string>>? Options)> ownMods = [];


    public IReadOnlyCollection<(ModRef Mod, IReadOnlyDictionary<string, IReadOnlyList<string>>? Options)> OwnMods => ownMods.Values;

    // Los mods que forman parte del look ahora (para "Save look"): sin los que ya reemplazaste.
    public IReadOnlyList<(ModRef Mod, IReadOnlyDictionary<string, IReadOnlyList<string>>? Options)> LookMods =>
        ownMods.Values.Where(m => !slotMods.IsReplaced(m.Mod.Directory)).ToList();

    // Prioridad de cada mod que activamos. Empiezan todos igual; cuando el jugador elige cuál se ve en un
    // choque, ese sube por encima de los demás.
    private readonly Dictionary<string, int> priorities = [];

    public int ModPriority(string modDirectory) =>
        priorities.TryGetValue(modDirectory, out var p) ? p : PenumbraIpc.TemporaryPriority;

    public IReadOnlyList<WornMod> WornMods =>
        ownMods.Values.Select(m => new WornMod(m.Mod, m.Options, ModPriority(m.Mod.Directory))).ToList();

    // Deja de usar un mod que pusimos (por ejemplo, tu copia de un mod de tu pareja que ya no sirve).
    public void DropMod(int objectIndex, string modDirectory)
    {
        if (!ownMods.Remove(modDirectory)) return;
        activeMods.Remove(modDirectory);
        priorities.Remove(modDirectory);
        slotMods.Drop(modDirectory);
        try { penumbra.RemoveOurTemporaryMod(objectIndex, modDirectory); }
        catch (Exception) { /* Penumbra descargado: sus ajustes temporales ya no existen. */ }
    }

    // En un choque entre mods puestos, que este se vea: sube su prioridad por encima de los demás.
    public ActionResult PreferMod(int objectIndex, ModRef mod)
    {
        if (!ownMods.TryGetValue(mod.Directory, out var worn))
            return new ActionResult($"\"{mod.Name}\" isn't on right now.", true);
        var top = ownMods.Keys.Where(d => d != mod.Directory).Select(ModPriority).DefaultIfEmpty(PenumbraIpc.TemporaryPriority).Max();
        if (ModPriority(mod.Directory) > top) return new ActionResult($"\"{worn.Mod.Name}\" already shows.", false);
        priorities[mod.Directory] = top + 1;
        if (EnableMod(objectIndex, worn.Mod, worn.Options) is { } error) return error;
        penumbra.Redraw(objectIndex);
        return new ActionResult($"\"{worn.Mod.Name}\" shows now.", false);
    }

    // Filas de tinte avanzado que cambiamos (al revertir, se devuelven al valor del juego).
    private readonly HashSet<MaterialRow> touchedRows = [];

    // Sobre qué prenda se puso cada tinte avanzado (para no guardar los de una prenda que ya no llevas).
    private readonly Dictionary<MaterialRow, ulong> dyedOn = [];

    // Para guardar el look: qué llevabas antes y sobre qué prenda se puso cada tinte avanzado.
    public LookDesign.DyeHistory DyeHistory()
    {
        Dictionary<EquipSlot, ulong>? before = null;
        if (snapshot.Original is { } original)
        {
            try
            {
                before = GlamourerStateReader.ReadEquipment(GlamourerShare.Decode(original)).ToDictionary(e => e.Key, e => e.Value.ItemId);
                // Tras cambiar de clase, las armas de antes ya no cuentan.
                if (classChanged) { before.Remove(EquipSlot.MainHand); before.Remove(EquipSlot.OffHand); }
            }
            catch (Exception) { before = null; }
        }
        return new LookDesign.DyeHistory(before, new Dictionary<MaterialRow, ulong>(dyedOn));
    }

    // Perfil temporal de Customize+ que pusimos (en qué personaje), o null si no hay.
    private int? bodyIndex;
    // Id del perfil temporal que pusimos en C+: se borra por id (borrar "por personaje" no siempre lo quita).
    private Guid? bodyProfileTempId;
    // ¿Nuestro perfil cambió el tamaño general? C+ no lo devuelve al quitarlo: hay que redibujar.
    private bool bodyScaled;

    // El perfil que tenía el personaje antes del primer cambio de cuerpo (null = ninguno).
    private string? bodyOriginal;

    // El cuerpo que se está editando (perfil elegido + huesos cambiados), o null si no hay.
    private BodyEdit? body;

    // El cuerpo actual lo armó la pareja: se aplica tal cual aunque no tenga "cambios" propios.
    private bool bodyFromPartner;

    // Perfil de C+ elegido (null = tu propio look) y tamaño general, para mostrarlos en la UI.
    public Guid? BodyProfileId { get; private set; }
    public float BodyScale { get; private set; } = 1f;
    public bool HasBodyChanges => bodyIndex is not null;

    public bool HasChanges => snapshot.HasChanges || modCollections.Count > 0 || touchedRows.Count > 0 || bodyIndex is not null;

    public ActionResult Dress(int objectIndex, EquipSlot slot, ulong itemId, byte dye1, byte dye2)
    {
        if (!Before(objectIndex))
            return new ActionResult("Could not save your current look, so nothing was changed.", true);

        var ec = glamourer.Dress(objectIndex, slot, itemId, dye1, dye2);
        var ok = ec is GlamourerApiEc.Success or GlamourerApiEc.NothingDone;
        if (ok) slotMods.Dressed(slot, itemId);
        return new ActionResult(GlamourerIpc.Describe(ec), !ok);
    }

    public ActionResult Dye(int objectIndex, EquipSlot slot, ulong itemId, byte dye1, byte dye2) =>
        Dress(objectIndex, slot, itemId, dye1, dye2);

    // Activa el mod temporalmente (con las opciones dadas, o las del jugador) y pone la prenda que ese mod cambia.
    public ActionResult DressWithMod(int objectIndex, EquipSlot slot, ModRef mod, ulong itemId, byte dye1, byte dye2,
        ModOptionSelection? options = null) =>
        DressWithMod(objectIndex, slot, mod, itemId, dye1, dye2, options?.ToSettings());

    // Igual, con las opciones como datos (así llegan las de la pareja). null = las del jugador.
    public ActionResult DressWithMod(int objectIndex, EquipSlot slot, ModRef mod, ulong itemId, byte dye1, byte dye2,
        IReadOnlyDictionary<string, IReadOnlyList<string>>? options)
    {
        if (!Before(objectIndex))
            return new ActionResult("Could not save your current look, so nothing was changed.", true);

        if (EnableMod(objectIndex, mod, options) is { } error) return error;

        var result = Dress(objectIndex, slot, itemId, dye1, dye2);
        if (!result.IsError) slotMods.Put(slot, mod.Directory, itemId);
        // Si la prenda ya estaba puesta, Glamourer no redibuja: hay que hacerlo para cargar los archivos del mod.
        penumbra.Redraw(objectIndex);
        return result.IsError ? result : new ActionResult($"Wearing it with \"{mod.Name}\".", false);
    }

    // Qué mod se puso con cada pieza (para dejar de usarlo si esa pieza se revierte, y para guardar el look).
    private readonly SlotMods slotMods = new();

    // Vuelve una sola pieza a como estaba antes del primer cambio: la prenda, sus tintes, sus tintes
    // avanzados y, si se puso con un mod que ninguna otra pieza usa, deja de usar ese mod.
    public ActionResult RevertSlot(int objectIndex, EquipSlot slot)
    {
        if (snapshot.Original is not { } original) return new ActionResult("This piece hasn't changed.", false);
        if (classChanged && slot.IsWeapon())
            return new ActionResult("You changed class, so your weapon can't go back to the one from before.", false);
        Newtonsoft.Json.Linq.JObject? state;
        try { state = GlamourerShare.Decode(original); }
        catch (Exception) { state = null; }
        if (state is null || !GlamourerStateReader.ReadEquipment(state).TryGetValue(slot, out var before))
            return new ActionResult("Could not read how this piece was.", true);

        var ours = touchedRows.Where(r => r.Slot == slot).ToList();
        if (ours.Count > 0)
        {
            glamourer.ApplyMaterials(objectIndex, AdvancedDyeJson.Revert(ours));
            foreach (var row in ours)
            {
                touchedRows.Remove(row);
                dyedOn.Remove(row);
            }
        }
        var ec = glamourer.Dress(objectIndex, slot, before.ItemId, before.Dye1, before.Dye2);
        // Los tintes avanzados que ya tenía esa pieza (por ejemplo, de un diseño de Glamourer).
        var theirs = AdvancedDyeJson.Read(state).Where(r => r.Key.Slot == slot).ToDictionary(r => r.Key, r => r.Value);
        if (theirs.Count > 0) glamourer.ApplyMaterials(objectIndex, AdvancedDyeJson.Apply(theirs));

        if (slotMods.ModToDrop(slot) is { } mod)
        {
            DropMod(objectIndex, mod);
            penumbra.Redraw(objectIndex);
        }
        slotMods.Remove(slot);

        if (ec is not (GlamourerApiEc.Success or GlamourerApiEc.NothingDone)) return new ActionResult(GlamourerIpc.Describe(ec), true);
        return new ActionResult($"{slot.DisplayName()} is back to how it was.", false);
    }

    public ActionResult RevertAll(int objectIndex)
    {
        var hadBody = ResetBodyProfile();
        var hadMods = RemoveTemporaryMods();
        // Primero quitamos nuestros tintes avanzados; luego la foto vuelve a poner los que ya tenías.
        var hadDyes = RevertTouchedRows(objectIndex);
        var restored = snapshot.Restore(state => RestoreOutfit(objectIndex, state));
        if (restored != RestoreResult.Failed) classChanged = false;
        var hadLost = restored == RestoreResult.Restored && RestoreLostMods(objectIndex);
        modsBefore = null;
        if (hadMods || hadLost) penumbra.Redraw(objectIndex);

        return restored switch
        {
            RestoreResult.Failed => new ActionResult("Could not revert your outfit. Try again.", true),
            RestoreResult.NothingToRestore when !hadMods && !hadDyes && !hadBody => new ActionResult("Nothing to revert.", false),
            _ => new ActionResult("Back to how you were.", false),
        };
    }

    // Quita nuestros mods temporales y olvida la foto. Para cerrar sesión o descargar el plugin:
    // los ajustes temporales de Penumbra duran hasta reiniciar el juego si no se quitan.
    public void Cleanup()
    {
        ResetBodyProfile();
        RemoveTemporaryMods();
        foreach (var collection in restoredIn)
        {
            try { penumbra.RemoveOurTemporaryMods(collection); }
            catch (Exception) { }
        }
        restoredIn.Clear();
        modsBefore = null;
        touchedRows.Clear();
        dyedOn.Clear();
        snapshot.Forget();
        classChanged = false;
    }

    // Cambia las opciones de un mod (lo activa temporalmente si no lo estaba) y redibuja.
    public ActionResult ChangeModOptions(int objectIndex, ModRef mod, ModOptionSelection options) =>
        ChangeModOptions(objectIndex, mod, options.ToSettings());

    public ActionResult ChangeModOptions(int objectIndex, ModRef mod, IReadOnlyDictionary<string, IReadOnlyList<string>> options)
    {
        if (!Before(objectIndex))
            return new ActionResult("Could not save your current look, so nothing was changed.", true);
        if (EnableMod(objectIndex, mod, options) is { } error) return error;
        penumbra.Redraw(objectIndex);
        return new ActionResult($"Updated \"{mod.Name}\" options.", false);
    }

    // Cambia una o varias filas de tinte avanzado (varias = pegar un material entero).
    public ActionResult SetAdvancedDyes(int objectIndex, IReadOnlyDictionary<MaterialRow, RowValues> rows, bool legacy)
    {
        if (rows.Count == 0) return new ActionResult("Nothing to change.", false);
        if (!Before(objectIndex))
            return new ActionResult("Could not save your current look, so nothing was changed.", true);

        var ec = glamourer.ApplyMaterials(objectIndex, AdvancedDyeJson.Apply(rows, legacy));
        if (ec is not (GlamourerApiEc.Success or GlamourerApiEc.NothingDone))
            return new ActionResult(GlamourerIpc.Describe(ec), true);
        touchedRows.UnionWith(rows.Keys);
        try
        {
            var worn = glamourer.GetOutfit(objectIndex).Equipment;
            foreach (var row in rows.Keys)
                if (worn.TryGetValue(row.Slot, out var item)) dyedOn[row] = item.ItemId;
        }
        catch (Exception) { /* sin dato: al guardar se decide con lo de antes de la sesión */ }
        return new ActionResult(rows.Count == 1
            ? $"Row {MaterialRow.RowName(rows.Keys.First().Row)} updated."
            : $"{rows.Count} rows updated.", false);
    }

    // Devuelve filas al color del juego (o del mod). "Revert all" vuelve a poner las de tu diseño.
    public ActionResult ResetAdvancedDyes(int objectIndex, IReadOnlyCollection<MaterialRow> rows)
    {
        if (rows.Count == 0) return new ActionResult("Nothing to reset.", false);
        if (!Before(objectIndex))
            return new ActionResult("Could not save your current look, so nothing was changed.", true);

        var ec = glamourer.ApplyMaterials(objectIndex, AdvancedDyeJson.Revert(rows));
        touchedRows.ExceptWith(rows);
        foreach (var row in rows) dyedOn.Remove(row);
        var ok = ec is GlamourerApiEc.Success or GlamourerApiEc.NothingDone;
        return new ActionResult(ok ? (rows.Count == 1 ? "Row reset." : "Rows reset.") : GlamourerIpc.Describe(ec), !ok);
    }

    // Elige el perfil de C+ base (null = el que ya tenías) y el tamaño general. Cambiar de perfil
    // descarta los huesos editados a mano (empiezan desde el perfil nuevo).
    public ActionResult SetBody(int objectIndex, Guid? profileId, float scale)
    {
        try
        {
            CaptureOriginalBody(objectIndex);
            if (body is null || profileId != BodyProfileId)
            {
                string? baseProfile = bodyOriginal;
                if (profileId is { } id)
                {
                    baseProfile = customizePlus.GetProfileJson(id);
                    if (baseProfile is null) return new ActionResult(CustomizePlusIpc.Describe(CustomizePlusIpc.ProfileNotFound), true);
                }
                body = BodyEdit.FromProfile(baseProfile);
                bodyFromPartner = false;
                BodyProfileId = profileId;
            }
            BodyScale = BodyProfile.ClampScale(scale);
            return ApplyBody(objectIndex, "Body updated.");
        }
        catch (Exception)
        {
            return new ActionResult("Customize+ isn't available.", true);
        }
    }

    // Cambia un hueso (y su pareja del otro lado si mirror), en vivo.
    public ActionResult SetBone(int objectIndex, string bone, BoneTransform value, bool mirror)
    {
        try
        {
            CaptureOriginalBody(objectIndex);
            body ??= BodyEdit.FromProfile(bodyOriginal);
            body.Set(bone, value, mirror);
            return ApplyBody(objectIndex, $"{BoneCatalog.Get(bone).DisplayName} updated.");
        }
        catch (Exception)
        {
            return new ActionResult("Customize+ isn't available.", true);
        }
    }

    // Se pone el perfil de C+ que armó la pareja (con sus huesos y tamaño ya incluidos).
    public ActionResult SetBodyFromPartner(int objectIndex, string profileJson)
    {
        try
        {
            CaptureOriginalBody(objectIndex);
            body = BodyEdit.FromProfile(profileJson);
            bodyFromPartner = true;
            BodyProfileId = null;
            BodyScale = 1f;
            return ApplyBody(objectIndex, "Your partner changed your body.");
        }
        catch (Exception)
        {
            return new ActionResult("Customize+ isn't available.", true);
        }
    }

    // Devuelve un hueso al valor del perfil elegido.
    public ActionResult ResetBone(int objectIndex, string bone, bool mirror)
    {
        if (body is null) return new ActionResult("Nothing to reset.", false);
        try
        {
            body.Reset(bone, mirror);
            return ApplyBody(objectIndex, $"{BoneCatalog.Get(bone).DisplayName} reset.");
        }
        catch (Exception)
        {
            return new ActionResult("Customize+ isn't available.", true);
        }
    }

    // El hueso tal como se está mostrando ahora (perfil elegido + cambios).
    public BoneTransform GetBone(string bone) => body?.Get(bone) ?? BoneTransform.Identity;

    public bool IsBoneChanged(string bone) => body?.IsChanged(bone) ?? false;

    public BoneTransform OriginalBone(string bone) => body?.Original(bone) ?? BoneTransform.Identity;

    public bool BonePropagates(string bone, BoneAttribute attribute) => body?.Propagates(bone, attribute) ?? false;

    public ActionResult SetBonePropagate(int objectIndex, string bone, BoneAttribute attribute, bool on, bool mirror)
    {
        try
        {
            CaptureOriginalBody(objectIndex);
            body ??= BodyEdit.FromProfile(bodyOriginal);
            body.SetPropagate(bone, attribute, on, mirror);
            var name = BoneCatalog.Get(bone).DisplayName;
            return ApplyBody(objectIndex, on ? $"{name} now changes its child bones too." : $"{name} no longer changes its child bones.");
        }
        catch (Exception)
        {
            return new ActionResult("Customize+ isn't available.", true);
        }
    }

    // El perfil temporal de C+ que tenemos puesto (lo que se le manda a la pareja), o null.
    public string? CurrentBodyJson => bodyIndex is not null && body is not null
        ? BodyProfile.WithOverallScale(body.ToJson(), BodyScale)
        : null;

    // Mods que activamos temporalmente (por carpeta).
    public IReadOnlyCollection<string> ActiveMods => activeMods;

    // Quita nuestro perfil temporal de C+: vuelve tu perfil normal.
    public ActionResult ResetBody() =>
        ResetBodyProfile() ? new ActionResult("Back to your own body.", false) : new ActionResult("Nothing to reset.", false);

    // Guarda el perfil que tenía el personaje antes de nuestro primer cambio de cuerpo.
    private void CaptureOriginalBody(int objectIndex)
    {
        if (body is null && bodyIndex is null) bodyOriginal = customizePlus.GetActiveProfileJson(objectIndex);
    }

    private ActionResult ApplyBody(int objectIndex, string message)
    {
        // Sin perfil elegido, tamaño normal y sin huesos cambiados: es tu cuerpo de siempre.
        if (!bodyFromPartner && BodyProfileId is null && Math.Abs(BodyScale - 1f) < 0.001f && body is { HasChanges: false })
        {
            if (bodyIndex is { } index)
            {
                bodyIndex = null;
                RemoveBodyProfile(index);
            }
            return new ActionResult("Back to your own body.", false);
        }

        var json = BodyProfile.WithOverallScale(body!.ToJson(), BodyScale);
        var (ec, id) = customizePlus.SetTemporaryProfileWithId(objectIndex, json);
        if (ec != CustomizePlusIpc.Success) return new ActionResult(CustomizePlusIpc.Describe(ec), true);
        bodyIndex = objectIndex;
        var scaled = BodyProfile.ScalesWholeBody(json);
        if (bodyScaled && !scaled) RedrawForSize(objectIndex);
        bodyScaled = scaled;
        // Al reemplazarlo, C+ puede darle otro id: se guarda el último.
        if (id is { } newId && newId != Guid.Empty) bodyProfileTempId = newId;
        return new ActionResult(message, false);
    }

    // Quita nuestro perfil temporal de C+: por su id y, si no se pudo, por personaje.
    private void RemoveBodyProfile(int objectIndex)
    {
        var removed = false;
        if (bodyProfileTempId is { } id)
        {
            var code = customizePlus.DeleteTemporaryProfile(id);
            removed = code == CustomizePlusIpc.Success;
        }
        bodyProfileTempId = null;
        if (!removed) customizePlus.DeleteTemporaryProfile(objectIndex);
        if (bodyScaled) RedrawForSize(objectIndex);
        bodyScaled = false;
    }

    // C+ deja puesto el último tamaño general aunque ya no haya perfil que lo cambie; al redibujar,
    // el personaje vuelve a su tamaño (y C+ vuelve a poner el perfil que le quede, si tiene).
    private void RedrawForSize(int objectIndex)
    {
        try { penumbra.Redraw(objectIndex); }
        catch (Exception) { /* sin Penumbra: se arregla solo al cambiar de zona */ }
    }
    private bool ResetBodyProfile()
    {
        BodyProfileId = null;
        BodyScale = 1f;
        body = null;
        bodyFromPartner = false;
        bodyOriginal = null;
        if (bodyIndex is not { } index) return false;
        bodyIndex = null;
        try { RemoveBodyProfile(index); }
        catch (Exception) { /* C+ descargado: su perfil temporal ya no existe. */ }
        return true;
    }

    private ActionResult? EnableMod(int objectIndex, ModRef mod, IReadOnlyDictionary<string, IReadOnlyList<string>>? options)
    {
        var (ec, collection) = penumbra.EnableTemporarily(objectIndex, mod.Directory, options, ModPriority(mod.Directory));
        if (ec is not (PenumbraApiEc.Success or PenumbraApiEc.NothingChanged))
            return new ActionResult(PenumbraIpc.Describe(ec), true);
        modCollections.Add(collection);
        activeMods.Add(mod.Directory);
        ownMods[mod.Directory] = (mod, options);
        return null;
    }

    private bool RevertTouchedRows(int objectIndex)
    {
        if (touchedRows.Count == 0) return false;
        glamourer.ApplyMaterials(objectIndex, AdvancedDyeJson.Revert(touchedRows));
        touchedRows.Clear();
        dyedOn.Clear();
        return true;
    }

    // Ajuste: al revertir, volver a activar los mods que estaban activos antes (los que Glamourer quitó
    // si alguien cambió el glamour durante la sesión). Apagado, "Revert all" solo devuelve el glamour.
    public Func<bool> BringBackModsOnRevert { get; set; } = () => false;

    // Mods activos antes del primer cambio (para devolverlos al revertir) y colecciones donde los devolvimos.
    private Dictionary<string, EnabledMod>? modsBefore;
    private readonly HashSet<Guid> restoredIn = [];

    // Vuelve al look de la foto. Si cambiaste de clase desde entonces, sin las armas (las de la foto son
    // de la otra clase): la ropa vuelve y el arma se queda la de tu clase actual.
    private bool RestoreOutfit(int objectIndex, string state)
    {
        if (classChanged && GlamourerShare.Decode(state) is { } json)
            return glamourer.RestoreState(objectIndex, StateWeapons.WithoutWeapons(json)) == GlamourerApiEc.Success;
        return glamourer.RestoreState(objectIndex, state) == GlamourerApiEc.Success;
    }

    // Antes de cada cambio: la primera vez se guarda el look de Glamourer y qué mods estaban activos.
    private bool Before(int objectIndex)
    {
        var first = !snapshot.HasChanges;
        if (!snapshot.BeforeChange(() => glamourer.CaptureState(objectIndex))) return false;
        if (first)
        {
            classChanged = false;
            try { modsBefore = penumbra.EnabledMods(objectIndex); }
            catch (Exception) { modsBefore = null; }
        }
        return true;
    }

    // Si alguien cambió el glamour en Glamourer durante la sesión, Glamourer quitó los mods que había
    // puesto con el look de antes; al revertir, se vuelven a activar igual que estaban.
    private bool RestoreLostMods(int objectIndex)
    {
        var before = modsBefore;
        modsBefore = null;
        if (before is null || !BringBackModsOnRevert()) return false;
        Dictionary<string, EnabledMod>? now;
        try { now = penumbra.EnabledMods(objectIndex); }
        catch (Exception) { return false; }
        if (now is null) return false;
        var any = false;
        foreach (var (directory, mod) in ModRestore.Lost(before, now))
        {
            try
            {
                var (ec, collection) = penumbra.Reenable(objectIndex, directory, mod);
                if (ec is not (PenumbraApiEc.Success or PenumbraApiEc.NothingChanged)) continue;
                restoredIn.Add(collection);
                any = true;
            }
            catch (Exception) { }
        }
        return any;
    }

    private bool RemoveTemporaryMods()
    {
        if (modCollections.Count == 0) return false;
        foreach (var collection in modCollections)
        {
            try { penumbra.RemoveOurTemporaryMods(collection); }
            catch (Exception) { /* Penumbra descargado: sus ajustes temporales ya no existen. */ }
        }
        modCollections.Clear();
        activeMods.Clear();
        ownMods.Clear();
        priorities.Clear();
        slotMods.Clear();
        return true;
    }
}
