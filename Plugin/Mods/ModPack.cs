using DressUpWFriends.Shared;
using Newtonsoft.Json.Linq;

namespace DressUpWFriends.Plugin.Mods;

/// <summary>Un archivo por su contenido: SHA-256 (hex en mayúsculas) y tamaño.</summary>
public readonly record struct FileRef(string Hash, long Size);

/// <summary>
/// Lo que hace falta para ver un mod puesto, sin el mod instalado: qué archivo (por hash) va en cada
/// ruta del juego, y qué rutas se cambian por otras del juego (swaps). Los archivos viajan aparte,
/// cifrados, y solo los que el otro no tenga ya.
/// </summary>
public sealed record ModPack(string Directory, string Name, IReadOnlyDictionary<string, FileRef> Files, IReadOnlyDictionary<string, string> Swaps,
    IReadOnlyList<JObject>? Meta = null)
{
    /// <summary>Metadatos de Penumbra que se aceptan (todos son de cómo se ve un personaje).</summary>
    public static readonly IReadOnlySet<string> MetaTypes = new HashSet<string>(StringComparer.Ordinal)
        { "Imc", "Eqdp", "Eqp", "Est", "Gmp", "Rsp", "GlobalEqp", "Atch", "Shp", "Atr" };
    public const int MaxMeta = 4000;
    private const int MaxMetaChars = 1024;

    public IReadOnlyList<JObject> Manipulations => Meta ?? [];
    public bool IsEmpty => Files.Count + Swaps.Count + Manipulations.Count == 0;

    public const int MaxFiles = 2000;
    public const int MaxNameChars = 260;
    /// <summary>Cabe en un envío del relay ya cifrado.</summary>
    public const long MaxFileBytes = Protocol.Limits.MaxBlobBytes - 8L * 1024 * 1024;
    public const long MaxTotalBytes = 1024L * 1024 * 1024;

    public long TotalBytes => Files.Values.DistinctBy(f => f.Hash).Sum(f => f.Size);

    public JObject ToJson() => new()
    {
        ["dir"] = Directory,
        ["name"] = Name,
        ["files"] = new JObject(Files.Select(f => new JProperty(f.Key, new JArray(f.Value.Hash, f.Value.Size)))),
        ["swaps"] = new JObject(Swaps.Select(s => new JProperty(s.Key, s.Value))),
        ["meta"] = new JArray(Manipulations),
    };

    /// <summary>Un metadato con forma válida: {"Type": tipo conocido, "Manipulation": {...}}, y no enorme.</summary>
    public static bool IsValidMeta(JToken? token) =>
        token is JObject { Count: 2 } m
        && m["Type"]?.Type == JTokenType.String && MetaTypes.Contains(m["Type"]!.Value<string>()!)
        && m["Manipulation"] is JObject
        && m.ToString(Newtonsoft.Json.Formatting.None).Length <= MaxMetaChars;

    /// <summary>El paquete validado, o null si trae algo raro (rutas fuera de lo permitido, tamaños, etc.).</summary>
    public static ModPack? FromJson(JToken? token)
    {
        if (token is not JObject json) return null;
        if (Str(json["dir"]) is not { Length: > 0 } dir || Str(json["name"]) is not { } name) return null;
        if (json["files"] is not JObject files || json["swaps"] is not JObject swaps) return null;
        if (files.Count + swaps.Count > MaxFiles) return null;

        var fileMap = new Dictionary<string, FileRef>(StringComparer.Ordinal);
        foreach (var (path, value) in files)
        {
            if (!GamePaths.IsAllowed(path) || value is not JArray { Count: 2 } pair) return null;
            if (pair[0].Type != JTokenType.String || pair[1].Type != JTokenType.Integer) return null;
            var hash = pair[0].Value<string>()!;
            var size = pair[1].Value<long>();
            if (!IsHash(hash) || size is < 0 or > MaxFileBytes) return null;
            fileMap[path] = new FileRef(hash, size);
        }

        var swapMap = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (path, value) in swaps)
        {
            // El destino de un swap es un archivo del juego, pero igual solo de personajes.
            if (!GamePaths.IsAllowed(path) || value?.Type != JTokenType.String || !GamePaths.IsAllowed(value.Value<string>()!)) return null;
            swapMap[path] = value.Value<string>()!;
        }

        var meta = new List<JObject>();
        if (json["meta"] is { } metaToken)
        {
            if (metaToken is not JArray { Count: <= MaxMeta } array || !array.All(IsValidMeta)) return null;
            meta.AddRange(array.Cast<JObject>());
        }

        var pack = new ModPack(dir, name, fileMap, swapMap, meta);
        return pack.TotalBytes <= MaxTotalBytes ? pack : null;
    }

    public static bool IsHash(string? hash) =>
        hash is { Length: 64 } && hash.All(c => c is >= '0' and <= '9' or >= 'A' and <= 'F');

    private static string? Str(JToken? token) =>
        token?.Type == JTokenType.String && token.Value<string>() is { Length: <= MaxNameChars } s ? s : null;
}
