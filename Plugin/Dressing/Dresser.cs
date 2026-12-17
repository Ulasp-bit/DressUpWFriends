using DressUpWFriends.Plugin.Ipc;
using Glamourer.Api.Enums;
using Penumbra.Api.Enums;

namespace DressUpWFriends.Plugin.Dressing;

/// <summary>Resultado de una acción, listo para mostrar al jugador (en inglés).</summary>
public readonly record struct ActionResult(string Message, bool IsError);

/// <summary>
/// Viste a un personaje con Glamourer (y mods de Penumbra activados temporalmente), recordando cómo
/// estaba antes del primer cambio para poder volver exactamente a ese estado.
/// </summary>
public sealed class Dresser(GlamourerIpc glamourer, PenumbraIpc penumbra)
{
    private readonly OutfitSnapshot snapshot = new();

    /// <summary>Colecciones de Penumbra donde activamos mods temporales (para quitarlos luego).</summary>
    private readonly HashSet<Guid> modCollections = [];

    /// <summary>Mods que activamos (por carpeta), para mostrarlos como puestos.</summary>
    private readonly HashSet<string> activeMods = [];

    public bool IsModActive(string modDirectory) => activeMods.Contains(modDirectory);

    /// <summary>Filas de tinte avanzado que cambiamos (al revertir, se devuelven al valor del juego).</summary>
    private readonly HashSet<MaterialRow> touchedRows = [];

    public bool HasChanges => snapshot.HasChanges || modCollections.Count > 0 || touchedRows.Count > 0;

    public ActionResult Dress(int objectIndex, EquipSlot slot, ulong itemId, byte dye1, byte dye2)
    {
        if (!snapshot.BeforeChange(() => glamourer.CaptureState(objectIndex)))
            return new ActionResult("Could not save your current look, so nothing was changed.", true);

        var ec = glamourer.Dress(objectIndex, slot, itemId, dye1, dye2);
        return new ActionResult(GlamourerIpc.Describe(ec), ec is not (GlamourerApiEc.Success or GlamourerApiEc.NothingDone));
    }

    /// <summary>Activa el mod temporalmente (con las opciones dadas, o las del jugador) y pone la prenda que ese mod cambia.</summary>
    public ActionResult DressWithMod(int objectIndex, EquipSlot slot, ModRef mod, ulong itemId, byte dye1, byte dye2,
        ModOptionSelection? options = null)
    {
        if (!snapshot.BeforeChange(() => glamourer.CaptureState(objectIndex)))
            return new ActionResult("Could not save your current look, so nothing was changed.", true);

        if (EnableMod(objectIndex, mod, options) is { } error) return error;

        var result = Dress(objectIndex, slot, itemId, dye1, dye2);
        // Si la prenda ya estaba puesta, Glamourer no redibuja: hay que hacerlo para cargar los archivos del mod.
        penumbra.Redraw(objectIndex);
        return result.IsError ? result : new ActionResult($"Wearing it with \"{mod.Name}\".", false);
    }

    public ActionResult RevertAll(int objectIndex)
    {
        var hadMods = RemoveTemporaryMods();
        // Primero quitamos nuestros tintes avanzados; luego la foto vuelve a poner los que ya tenías.
        var hadDyes = RevertTouchedRows(objectIndex);
        var restored = snapshot.Restore(state => glamourer.RestoreState(objectIndex, state) == GlamourerApiEc.Success);
        if (hadMods) penumbra.Redraw(objectIndex);

        return restored switch
        {
            RestoreResult.Failed => new ActionResult("Could not revert your outfit. Try again.", true),
            RestoreResult.NothingToRestore when !hadMods && !hadDyes => new ActionResult("Nothing to revert.", false),
            _ => new ActionResult("Back to how you were.", false),
        };
    }

    /// <summary>
    /// Quita nuestros mods temporales y olvida la foto. Para cerrar sesión o descargar el plugin:
    /// los ajustes temporales de Penumbra duran hasta reiniciar el juego si no se quitan.
    /// </summary>
    public void Cleanup()
    {
        RemoveTemporaryMods();
        touchedRows.Clear();
        snapshot.Forget();
    }

    /// <summary>Cambia las opciones de un mod (lo activa temporalmente si no lo estaba) y redibuja.</summary>
    public ActionResult ChangeModOptions(int objectIndex, ModRef mod, ModOptionSelection options)
    {
        if (!snapshot.BeforeChange(() => glamourer.CaptureState(objectIndex)))
            return new ActionResult("Could not save your current look, so nothing was changed.", true);
        if (EnableMod(objectIndex, mod, options) is { } error) return error;
        penumbra.Redraw(objectIndex);
        return new ActionResult($"Updated \"{mod.Name}\" options.", false);
    }

    /// <summary>Cambia una o varias filas de tinte avanzado (varias = pegar un material entero).</summary>
    public ActionResult SetAdvancedDyes(int objectIndex, IReadOnlyDictionary<MaterialRow, RowValues> rows, bool legacy)
    {
        if (rows.Count == 0) return new ActionResult("Nothing to change.", false);
        if (!snapshot.BeforeChange(() => glamourer.CaptureState(objectIndex)))
            return new ActionResult("Could not save your current look, so nothing was changed.", true);

        var ec = glamourer.ApplyMaterials(objectIndex, AdvancedDyeJson.Apply(rows, legacy));
        if (ec is not (GlamourerApiEc.Success or GlamourerApiEc.NothingDone))
            return new ActionResult(GlamourerIpc.Describe(ec), true);
        touchedRows.UnionWith(rows.Keys);
        return new ActionResult(rows.Count == 1
            ? $"Row {MaterialRow.RowName(rows.Keys.First().Row)} updated."
            : $"{rows.Count} rows updated.", false);
    }

    /// <summary>Devuelve filas al color del juego (o del mod). "Revert all" vuelve a poner las de tu diseño.</summary>
    public ActionResult ResetAdvancedDyes(int objectIndex, IReadOnlyCollection<MaterialRow> rows)
    {
        if (rows.Count == 0) return new ActionResult("Nothing to reset.", false);
        if (!snapshot.BeforeChange(() => glamourer.CaptureState(objectIndex)))
            return new ActionResult("Could not save your current look, so nothing was changed.", true);

        var ec = glamourer.ApplyMaterials(objectIndex, AdvancedDyeJson.Revert(rows));
        touchedRows.ExceptWith(rows);
        var ok = ec is GlamourerApiEc.Success or GlamourerApiEc.NothingDone;
        return new ActionResult(ok ? (rows.Count == 1 ? "Row reset." : "Rows reset.") : GlamourerIpc.Describe(ec), !ok);
    }

    private ActionResult? EnableMod(int objectIndex, ModRef mod, ModOptionSelection? options)
    {
        var (ec, collection) = penumbra.EnableTemporarily(objectIndex, mod.Directory, options?.ToSettings());
        if (ec is not (PenumbraApiEc.Success or PenumbraApiEc.NothingChanged))
            return new ActionResult(PenumbraIpc.Describe(ec), true);
        modCollections.Add(collection);
        activeMods.Add(mod.Directory);
        return null;
    }

    private bool RevertTouchedRows(int objectIndex)
    {
        if (touchedRows.Count == 0) return false;
        glamourer.ApplyMaterials(objectIndex, AdvancedDyeJson.Revert(touchedRows));
        touchedRows.Clear();
        return true;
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
        return true;
    }
}
