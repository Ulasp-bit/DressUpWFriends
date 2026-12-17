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
    public static JObject Build(JObject state, string name, IEnumerable<(string Directory, string Name, IReadOnlyDictionary<string, IReadOnlyList<string>> Options, int Priority)> mods)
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
}
