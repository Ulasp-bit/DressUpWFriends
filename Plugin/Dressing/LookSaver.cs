using DressUpWFriends.Plugin.Ipc;
using DressUpWFriends.Plugin.Mods;
using Glamourer.Api.Enums;

namespace DressUpWFriends.Plugin.Dressing;

/// <summary>
/// "Save look": guarda lo que llevas como diseño de Glamourer, con los mods y sus opciones. Los mods que
/// te mandó tu pareja y van en el diseño dejan de ser temporales (si no, el diseño quedaría sin ellos).
/// El cuerpo (Customize+) no se puede guardar: Customize+ no deja que otros plugins creen perfiles.
/// </summary>
public sealed class LookSaver(GlamourerIpc glamourer, PenumbraIpc penumbra, Dresser dresser, TemporaryMods temporaryMods)
{
    public static string DefaultName() => $"DressUp look {DateTime.Now:yyyy-MM-dd HH:mm}";

    public ActionResult Save(int objectIndex, string name, bool includeMods)
    {
        name = name.Trim();
        if (name.Length == 0) name = DefaultName();
        try
        {
            if (glamourer.GetStateJson(objectIndex) is not { } state)
                return new ActionResult("Couldn't read your look from Glamourer.", true);

            var mods = includeMods ? WornMods(objectIndex) : [];
            var (ec, _) = glamourer.CreateDesign(LookDesign.Build(state, name, mods, dresser.DyeHistory()), name);
            if (ec != GlamourerApiEc.Success) return new ActionResult(GlamourerIpc.Describe(ec), true);

            var kept = mods.Count(m => temporaryMods.IsTemporary(m.Directory));
            foreach (var mod in mods) temporaryMods.Keep(mod.Directory);
            var extra = kept > 0 ? $" Kept {kept} mod{(kept == 1 ? "" : "s")} from your partner in Penumbra." : "";
            return new ActionResult($"Saved \"{name}\" in Glamourer.{extra}", false);
        }
        catch (Exception)
        {
            return new ActionResult("Glamourer isn't available.", true);
        }
    }

    /// <summary>Los mods que llevas puestos con el plugin, con las opciones con que los llevas.</summary>
    private List<(string Directory, string Name, IReadOnlyDictionary<string, IReadOnlyList<string>> Options, int Priority)> WornMods(int objectIndex)
    {
        var result = new List<(string, string, IReadOnlyDictionary<string, IReadOnlyList<string>>, int)>();
        foreach (var (mod, options) in dresser.OwnMods)
        {
            IReadOnlyDictionary<string, IReadOnlyList<string>> chosen;
            try { chosen = options ?? penumbra.GetOptions(objectIndex, mod.Directory)?.ToSettings() ?? new Dictionary<string, IReadOnlyList<string>>(); }
            catch (Exception) { chosen = new Dictionary<string, IReadOnlyList<string>>(); }
            result.Add((mod.Directory, mod.Name, chosen, dresser.ModPriority(mod.Directory)));
        }
        return result;
    }
}
