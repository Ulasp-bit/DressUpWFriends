using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json.Linq;

namespace DressUpWFriends.Plugin.Mods;

// Para resaltar los mods que tienen los dos sin mandar tu lista de mods: viaja una huella de cada nombre
// (SHA-256 con una sal al azar de esta lista, recortada). Tu pareja solo puede comprobar nombres que ya
// conoce (los de sus mods): el resto de tu lista no lo puede leer.
public sealed class ModFingerprints
{
    public const int MaxNames = 20_000;
    private const int SaltBytes = 16;
    private const int HashChars = 16;

    private readonly byte[] salt;
    private readonly HashSet<string> names;

    private ModFingerprints(byte[] salt, HashSet<string> names)
    {
        this.salt = salt;
        this.names = names;
    }

    public static ModFingerprints Make(IEnumerable<string> modNames)
    {
        var salt = RandomNumberGenerator.GetBytes(SaltBytes);
        return new ModFingerprints(salt, modNames.Take(MaxNames).Select(n => Of(salt, n)).ToHashSet(StringComparer.Ordinal));
    }

    public static ModFingerprints Empty { get; } = new([], []);

    public int Count => names.Count;

    // ¿Tiene un mod con ese nombre? (sin importar mayúsculas ni espacios al inicio o al final)
    public bool Has(string name) => names.Count > 0 && names.Contains(Of(salt, name));

    public JObject ToJson() => new()
    {
        ["salt"] = Convert.ToHexString(salt),
        ["names"] = new JArray(names),
    };

    public static ModFingerprints? FromJson(JToken? token)
    {
        if (token is not JObject json || json["salt"]?.Type != JTokenType.String || json["names"] is not JArray list) return null;
        var saltHex = json["salt"]!.Value<string>()!;
        if (saltHex.Length != SaltBytes * 2 || !saltHex.All(char.IsAsciiHexDigit) || list.Count > MaxNames) return null;
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in list)
        {
            if (item.Type != JTokenType.String) return null;
            var hash = item.Value<string>()!;
            if (hash.Length != HashChars || !hash.All(char.IsAsciiHexDigit)) return null;
            names.Add(hash.ToUpperInvariant());
        }
        return new ModFingerprints(Convert.FromHexString(saltHex), names);
    }

    private static string Of(byte[] salt, string name)
    {
        var text = Encoding.UTF8.GetBytes(name.Trim().ToLowerInvariant());
        var hash = SHA256.HashData([.. salt, .. text]);
        return Convert.ToHexString(hash, 0, HashChars / 2);
    }
}
