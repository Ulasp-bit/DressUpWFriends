using Newtonsoft.Json.Linq;

namespace DressUpWFriends.Plugin.Dressing;

/// <summary>
/// Arma un diseño de Glamourer con lo que llevas puesto: ropa, tintes, tintes avanzados y los mods de
/// Penumbra con sus opciones (al ponerte el diseño, Glamourer los activa solo).
///
/// Parte del estado que da Glamourer y lo convierte al formato de diseño (versión 2, que guarda los mods
/// como {"Name", "Directory", "Enabled", "Priority", "Settings": {grupo: [opciones]}}). La cara y el cuerpo quedan sin
/// aplicar: el diseño es el outfit, y así sirve para cualquiera de tus personajes.
/// </summary>
public static class LookDesign
{
    /// <summary>
    /// Qué prenda llevaba cada espacio antes de la sesión, y sobre qué prenda se puso cada tinte avanzado
    /// con el plugin. Sirve para saber qué tintes avanzados son de lo que llevas ahora.
    /// </summary>
    public sealed record DyeHistory(IReadOnlyDictionary<EquipSlot, ulong>? Before, IReadOnlyDictionary<MaterialRow, ulong> DyedOn);

    public static JObject Build(JObject state, string name, IEnumerable<(string Directory, string Name, IReadOnlyDictionary<string, IReadOnlyList<string>> Options, int Priority)> mods,
        DyeHistory? dyes = null)
    {
        var design = (JObject)state.DeepClone();
        design["FileVersion"] = 2;
        design["Identifier"] = Guid.NewGuid(); // Glamourer pide uno; al crearlo le da otro nuevo
        design["Name"] = name;
        // Glamourer exige Identifier, Name y CreationDate (sin la fecha rechaza el diseño).
        var now = DateTimeOffset.UtcNow;
        design["CreationDate"] = now;
        design["LastEdit"] = now;

        foreach (var section in new[] { "Customize", "Parameters" })
            if (design[section] is JObject values)
                foreach (var (_, value) in values)
                    if (value is JObject entry && entry["Apply"] is not null)
                        entry["Apply"] = false;

        if (dyes is not null) KeepCurrentDyes(design, dyes);

        design["Mods"] = new JArray(mods.Select(m => new JObject
        {
            ["Name"] = m.Name,
            ["Directory"] = m.Directory,
            ["Enabled"] = true,
            ["Priority"] = m.Priority, // quién gana si dos mods chocan
            ["Settings"] = new JObject(m.Options.Select(g => new JProperty(g.Key, new JArray(g.Value)))),
        }));
        return design;
    }

    /// <summary>
    /// Quita los tintes avanzados que no son de la prenda puesta. Glamourer guarda cada tinte avanzado
    /// junto a la prenda para la que se hizo y, si cambias de prenda, lo conserva pero no lo aplica. Un
    /// diseño no sabe de qué prenda era cada uno: si se quedaran, se pondrían sobre la prenda nueva.
    /// Se queda un tinte si se puso con el plugin sobre la prenda actual, o si ya estaba antes de la sesión
    /// y ese espacio sigue con la misma prenda.
    /// </summary>
    private static void KeepCurrentDyes(JObject design, DyeHistory dyes)
    {
        if (design["Materials"] is not JObject materials) return;
        var current = GlamourerStateReader.ReadEquipment(design);
        foreach (var (key, _) in materials.Properties().Select(p => (p.Name, p)).ToList())
        {
            if (!uint.TryParse(key, System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out var raw)
                || MaterialRow.FromKey(raw) is not { } row)
                continue; // algo que no entendemos: se deja como está
            ulong? now = current.TryGetValue(row.Slot, out var worn) ? worn.ItemId : null;
            bool keep;
            if (dyes.DyedOn.TryGetValue(row, out var dyedOn)) keep = now == dyedOn;
            else if (dyes.Before is null) keep = true; // sin cambios en la sesión: lo de Glamourer es tuyo
            else keep = now is not null && dyes.Before.TryGetValue(row.Slot, out var before) && before == now;
            if (!keep) materials.Remove(key);
        }
    }
}
