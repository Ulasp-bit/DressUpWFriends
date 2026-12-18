namespace DressUpWFriends.Plugin.Mods;

// Un mod activo en la colección de un personaje: su prioridad y las opciones elegidas.
public sealed record EnabledMod(int Priority, IReadOnlyDictionary<string, IReadOnlyList<string>> Settings);

// "Revert all" devuelve el look de Glamourer, pero no los mods que Glamourer (u otro plugin) había
// activado de forma temporal con ese look: si alguien cambió el glamour en Glamourer durante la sesión,
// esos ajustes se pierden. Aquí se ve cuáles estaban activos antes del primer cambio y ya no lo están.
public static class ModRestore
{
    public static List<(string Directory, EnabledMod Mod)> Lost(
        IReadOnlyDictionary<string, EnabledMod>? before, IReadOnlyDictionary<string, EnabledMod> now) =>
        before is null ? [] : before.Where(m => !now.ContainsKey(m.Key)).Select(m => (m.Key, m.Value)).ToList();
}
