using Newtonsoft.Json.Linq;

namespace DressUpWFriends.Plugin.Mods;

/// <summary>Dónde encontrar la lista de archivos de un mod: viaja como un archivo más (cifrado), por su hash.</summary>
public sealed record BundleRef(string Hash, long Size)
{
    public const long MaxSize = 16 * 1024 * 1024;

    public JObject ToJson() => new() { ["hash"] = Hash, ["size"] = Size };

    public static BundleRef? FromJson(JToken? token) =>
        token is JObject { Count: 2 } json
        && json["hash"]?.Type == JTokenType.String && ModPack.IsHash(json["hash"]!.Value<string>())
        && json["size"]?.Type == JTokenType.Integer && json["size"]!.Value<long>() is > 0 and <= MaxSize
            ? new BundleRef(json["hash"]!.Value<string>()!, json["size"]!.Value<long>())
            : null;
}

/// <summary>
/// Un mod entero, para instalarlo en el Penumbra de tu pareja: cada archivo (ruta dentro de la carpeta
/// del mod, con "/") con su hash y tamaño. Así tu pareja lo tiene como un mod suyo: puede cambiar sus
/// opciones, guardarlo en Glamourer, y Mare lo sincroniza como cualquier otro.
///
/// Lo que se escribe en el disco de otro se valida con cuidado: solo tipos de archivo de mods (nada
/// ejecutable), rutas que no salen de la carpeta del mod y nombres válidos en Windows.
/// </summary>
public sealed record ModBundle(string Directory, string Name, IReadOnlyDictionary<string, FileRef> Files)
{
    public const int MaxFiles = 30_000;
    public const long MaxTotalBytes = 2L * 1024 * 1024 * 1024;
    private const int MaxPathChars = 200;
    private const int MaxDirectoryChars = 100;

    /// <summary>Lo que trae un mod: archivos del juego, la configuración de Penumbra e imágenes de vista previa.</summary>
    public static readonly IReadOnlySet<string> AllowedExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        ".mdl", ".mtrl", ".tex", ".atex", ".avfx", ".pap", ".tmb", ".scd", ".phyb", ".sklb", ".skp", ".pbd", ".eid",
        ".kdb", ".bnmb", ".imc", ".atch", ".shpk", ".uld",
        ".json", ".png", ".jpg", ".jpeg", ".webp", ".txt",
    };

    private static readonly HashSet<string> ReservedNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };

    public long TotalBytes => Files.Values.DistinctBy(f => f.Hash).Sum(f => f.Size);

    public JObject ToJson() => new()
    {
        ["dir"] = Directory,
        ["name"] = Name,
        ["files"] = new JObject(Files.Select(f => new JProperty(f.Key, new JArray(f.Value.Hash, f.Value.Size)))),
    };

    /// <summary>La lista validada, o null si trae algo raro.</summary>
    public static ModBundle? FromJson(JToken? token)
    {
        if (token is not JObject json || json["files"] is not JObject files || files.Count is 0 or > MaxFiles) return null;
        if (json["dir"]?.Type != JTokenType.String || json["name"]?.Type != JTokenType.String) return null;
        var dir = json["dir"]!.Value<string>()!;
        var name = json["name"]!.Value<string>()!;
        if (!IsSafeDirectory(dir) || name.Length is 0 or > ModPack.MaxNameChars) return null;

        var map = new Dictionary<string, FileRef>(StringComparer.OrdinalIgnoreCase);
        foreach (var (path, value) in files)
        {
            if (!IsSafeFile(path) || value is not JArray { Count: 2 } pair) return null;
            if (pair[0].Type != JTokenType.String || pair[1].Type != JTokenType.Integer) return null;
            var hash = pair[0].Value<string>()!;
            var size = pair[1].Value<long>();
            if (!ModPack.IsHash(hash) || size is < 0 or > ModPack.MaxFileBytes) return null;
            if (!map.TryAdd(path, new FileRef(hash, size))) return null; // dos rutas iguales en Windows
        }
        var bundle = new ModBundle(dir, name, map);
        return bundle.TotalBytes <= MaxTotalBytes ? bundle : null;
    }

    /// <summary>Una ruta relativa dentro del mod ("carpeta/archivo.tex") que es seguro escribir.</summary>
    public static bool IsSafeFile(string path) =>
        path.Length is > 0 and <= MaxPathChars
        && path.Split('/').All(IsSafeSegment)
        && AllowedExtensions.Contains(Path.GetExtension(path));

    /// <summary>Un nombre de carpeta de mod que es seguro crear (una sola carpeta, sin subir de nivel).</summary>
    public static bool IsSafeDirectory(string directory) =>
        directory.Length <= MaxDirectoryChars && IsSafeSegment(directory);

    private static bool IsSafeSegment(string segment) =>
        segment.Length > 0
        && segment is not ("." or "..")
        && segment.Trim() == segment && !segment.EndsWith('.')
        && segment.IndexOfAny(['<', '>', ':', '"', '/', '\\', '|', '?', '*']) < 0
        && !segment.Any(char.IsControl)
        && !ReservedNames.Contains(segment.Split('.')[0]);
}
