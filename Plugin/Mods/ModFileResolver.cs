using Newtonsoft.Json.Linq;

namespace DressUpWFriends.Plugin.Mods;

/// <summary>Qué archivos usa un mod con ciertas opciones: ruta del juego → archivo dentro de la carpeta del mod.</summary>
/// <param name="Meta">Metadatos del mod ({"Type", "Manipulation"}, como en sus archivos): p. ej. qué razas usan el modelo de otra.</param>
public sealed record ModFiles(IReadOnlyDictionary<string, string> Files, IReadOnlyDictionary<string, string> Swaps, IReadOnlyList<JObject> Meta);

/// <summary>
/// Lee el formato de carpeta de Penumbra y calcula qué archivos
/// quedan activos con las opciones elegidas, como lo haría Penumbra. Así mandamos solo esos archivos
/// (no el mod entero) y la pareja ve exactamente lo que elegiste.
///
/// Formatos: hasta Penumbra 1.6, default_mod.json + group_*.json. Desde 1.7, todo en meta.json
/// (DefaultData + Groups, en orden); los archivos viejos quedan como .bak y se ignoran.
///
/// Prioridad: lo de los grupos gana sobre default_mod; entre grupos, el de mayor "Priority"
/// (a igual prioridad, el que va después en el orden de archivos); dentro de un grupo Multi, igual
/// con la prioridad de cada opción. Los grupos "Imc" solo cambian metadatos y se ignoran.
/// </summary>
public static class ModFileResolver
{
    public const string DefaultFile = "default_mod.json";
    public const string MetaFile = "meta.json";

    /// <param name="fileNames">Nombres de los archivos .json en la raíz del mod.</param>
    /// <param name="readText">Lee uno de esos archivos (null si no se puede).</param>
    /// <param name="options">Grupo → opciones elegidas. Un grupo que falta usa su opción por defecto.</param>
    public static ModFiles Resolve(IEnumerable<string> fileNames, Func<string, string?> readText,
        IReadOnlyDictionary<string, IReadOnlyList<string>> options)
    {
        var names = fileNames.ToList();
        JObject? defaults;
        List<JObject> groupList;
        var oldGroups = names
            .Where(n => n.StartsWith("group_", StringComparison.OrdinalIgnoreCase) && n.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (names.Contains(DefaultFile, StringComparer.OrdinalIgnoreCase) || oldGroups.Count > 0)
        {
            defaults = names.Contains(DefaultFile, StringComparer.OrdinalIgnoreCase) ? Parse(readText(DefaultFile)) : null;
            groupList = oldGroups
                .Order(StringComparer.OrdinalIgnoreCase)
                .Select(n => Parse(readText(n)))
                .OfType<JObject>()
                .ToList();
        }
        else
        {
            var meta = Parse(readText(MetaFile));
            defaults = meta?["DefaultData"] as JObject;
            groupList = (meta?["Groups"] as JArray ?? []).OfType<JObject>().ToList();
        }
        return Resolve(defaults, groupList, options);
    }

    private static ModFiles Resolve(JObject? defaults, List<JObject> groupList, IReadOnlyDictionary<string, IReadOnlyList<string>> options)
    {
        var files = new Dictionary<string, string>(StringComparer.Ordinal);
        var swaps = new Dictionary<string, string>(StringComparer.Ordinal);
        var meta = new Dictionary<string, JObject>(StringComparer.Ordinal);

        if (defaults is not null) Apply(defaults, files, swaps, meta);

        var groups = groupList
            .Select((g, order) => (Group: g, Order: order))
            .OrderBy(g => Priority(g.Group))
            .ThenBy(g => g.Order);

        foreach (var (group, _) in groups)
        {
            var name = group["Name"]?.Value<string>() ?? "";
            var optionList = group["Options"] as JArray ?? [];
            var chosen = Chosen(group, optionList, options.TryGetValue(name, out var picked) ? picked : null);

            switch (group["Type"]?.Value<string>())
            {
                case "Single":
                    if (chosen.FirstOrDefault() is var index && index >= 0 && index < optionList.Count && optionList[index] is JObject single)
                        Apply(single, files, swaps, meta);
                    break;
                case "Multi":
                    foreach (var option in chosen.Where(i => i >= 0 && i < optionList.Count)
                                 .Select(i => (Option: optionList[i] as JObject, Index: i))
                                 .Where(o => o.Option is not null)
                                 .OrderBy(o => Priority(o.Option!))
                                 .ThenBy(o => o.Index))
                        Apply(option.Option!, files, swaps, meta);
                    break;
                case "Combining":
                    var mask = chosen.Where(i => i is >= 0 and < 31).Aggregate(0, (m, i) => m | (1 << i));
                    if (group["Containers"] is JArray containers && mask < containers.Count && containers[mask] is JObject container)
                        Apply(container, files, swaps, meta);
                    break;
            }
        }
        return new ModFiles(files, swaps, meta.Values.ToList());
    }

    /// <summary>Índices de las opciones elegidas (o las por defecto del grupo si no se eligió nada).</summary>
    private static List<int> Chosen(JObject group, JArray optionList, IReadOnlyList<string>? picked)
    {
        if (picked is not null)
        {
            var names = optionList.Select(o => o["Name"]?.Value<string>()).ToList();
            return picked.Select(p => names.IndexOf(p)).Where(i => i >= 0).Distinct().ToList();
        }
        var defaults = group["DefaultSettings"]?.Type == JTokenType.Integer ? group["DefaultSettings"]!.Value<long>() : 0;
        return group["Type"]?.Value<string>() == "Single"
            ? [(int)defaults]
            : Enumerable.Range(0, Math.Min(optionList.Count, 63)).Where(i => (defaults & (1L << i)) != 0).ToList();
    }

    private static int Priority(JObject obj) =>
        obj["Priority"]?.Type == JTokenType.Integer ? obj["Priority"]!.Value<int>() : 0;

    private static void Apply(JObject container, Dictionary<string, string> files, Dictionary<string, string> swaps, Dictionary<string, JObject> meta)
    {
        // Si dos opciones cambian lo mismo, gana la que se aplica después (más prioridad), igual que los archivos.
        if (container["Manipulations"] is JArray manipulations)
            foreach (var m in manipulations.OfType<JObject>())
                if (MetaKey(m) is { } key) meta[key] = (JObject)m.DeepClone();
        if (container["Files"] is JObject fileMap)
            foreach (var (gamePath, value) in fileMap)
                if (value?.Type == JTokenType.String && SafeRelative(value.Value<string>()!) is { } relative)
                {
                    var key = gamePath.ToLowerInvariant();
                    files[key] = relative;
                    swaps.Remove(key);
                }
        if (container["FileSwaps"] is JObject swapMap)
            foreach (var (gamePath, value) in swapMap)
                if (value?.Type == JTokenType.String)
                {
                    var key = gamePath.ToLowerInvariant();
                    swaps[key] = value.Value<string>()!.ToLowerInvariant();
                    files.Remove(key);
                }
    }

    /// <summary>Qué cambia un metadato (su tipo y a qué afecta, sin el valor nuevo), o null si no se entiende.</summary>
    public static string? MetaKey(JObject manipulation)
    {
        if (manipulation["Type"]?.Type != JTokenType.String || manipulation["Manipulation"] is not JObject what) return null;
        var target = (JObject)what.DeepClone();
        target.Remove("Entry");
        return manipulation["Type"]!.Value<string>() + ":" + target.ToString(Newtonsoft.Json.Formatting.None);
    }

    /// <summary>Ruta relativa a la carpeta del mod con "/", o null si se sale de ella.</summary>
    private static string? SafeRelative(string path)
    {
        var p = path.Replace('\\', '/').Trim();
        if (p.Length == 0 || p.StartsWith('/') || p.Contains(':')) return null;
        var parts = p.Split('/');
        if (parts.Any(s => s is "" or "." or "..")) return null;
        return p;
    }

    private static JObject? Parse(string? text)
    {
        if (text is null) return null;
        try { return JObject.Parse(text); }
        catch (Exception) { return null; }
    }
}

/// <summary>Qué rutas del juego aceptamos de la pareja: solo cosas de personajes (ropa, cuerpo, efectos).</summary>
public static class GamePaths
{
    private static readonly HashSet<string> AllowedExtensions =
    [
        ".mdl", ".mtrl", ".tex", ".atex", ".avfx", ".phyb", ".sklb", ".pbd", ".eid", ".skp", ".tmb", ".pap", ".imc", ".atch", ".kdb", ".bnmb",
    ];

    public const int MaxLength = 260;

    public static bool IsAllowed(string path)
    {
        if (path.Length is 0 or > MaxLength || !path.StartsWith("chara/", StringComparison.Ordinal)) return false;
        foreach (var c in path)
            if (!(c is >= 'a' and <= 'z' or >= '0' and <= '9' or '_' or '-' or '.' or '/')) return false;
        if (path.Split('/').Any(s => s is "" or "." or "..")) return false;
        return AllowedExtensions.Contains(Path.GetExtension(path));
    }
}
