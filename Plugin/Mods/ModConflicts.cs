using DressUpWFriends.Plugin.Dressing;
using System.Text.RegularExpressions;

namespace DressUpWFriends.Plugin.Mods;

/// <summary>Dos mods puestos que cambian los mismos archivos del juego: solo uno se ve en esas partes.</summary>
/// <param name="Parts">Qué partes chocan, para el jugador (p. ej. "Body", "Legs").</param>
/// <param name="Winner">El que se ve ahora, o null si empatan (Penumbra elige uno).</param>
public sealed record ModConflict(ModRef First, ModRef Second, IReadOnlyList<string> Parts, ModRef? Winner);

/// <summary>Un mod puesto: qué archivos del juego cambia (con sus opciones) y con qué prioridad.</summary>
public sealed record WornModFiles(ModRef Mod, int Priority, IReadOnlySet<string> Paths);

/// <summary>
/// Busca choques entre mods puestos. Penumbra no sabe de "prendas": si dos mods traen el mismo archivo,
/// gana el de mayor prioridad. Así se avisa al jugador y puede elegir cuál se ve.
/// </summary>
public static partial class ModConflicts
{
    public static IReadOnlyList<ModConflict> Find(IReadOnlyList<WornModFiles> worn)
    {
        var result = new List<ModConflict>();
        for (var i = 0; i < worn.Count; i++)
        for (var j = i + 1; j < worn.Count; j++)
        {
            var (a, b) = (worn[i], worn[j]);
            var shared = a.Paths.Where(b.Paths.Contains).ToList();
            if (shared.Count == 0) continue;
            var winner = a.Priority == b.Priority ? null : a.Priority > b.Priority ? a.Mod : b.Mod;
            result.Add(new ModConflict(a.Mod, b.Mod, Parts(shared), winner));
        }
        return result;
    }

    /// <summary>Los archivos del juego que cambia el mod con esas opciones (los reemplazos y los "swaps").</summary>
    public static IReadOnlySet<string> ChangedPaths(ModFiles files)
    {
        var set = new HashSet<string>(files.Files.Keys, StringComparer.OrdinalIgnoreCase);
        set.UnionWith(files.Swaps.Keys);
        return set;
    }

    /// <summary>Lee la configuración del mod (solo sus .json) y devuelve los archivos que cambia.</summary>
    public static IReadOnlySet<string> ChangedPaths(string modRoot, string modDirectory, IReadOnlyDictionary<string, IReadOnlyList<string>> options)
    {
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(modRoot)) + Path.DirectorySeparatorChar;
        var folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.Combine(root, modDirectory))) + Path.DirectorySeparatorChar;
        if (!folder.StartsWith(root, StringComparison.OrdinalIgnoreCase) || folder == root || !Directory.Exists(folder))
            return new HashSet<string>();
        var jsonFiles = Directory.EnumerateFiles(folder, "*.json").Select(Path.GetFileName).OfType<string>().ToList();
        return ChangedPaths(ModFileResolver.Resolve(jsonFiles, name =>
        {
            try { return File.ReadAllText(Path.Combine(folder, name)); }
            catch (Exception) { return null; }
        }, options));
    }

    private static readonly (string Code, string Name)[] SlotCodes =
    [
        ("met", "Head"), ("top", "Body"), ("glv", "Hands"), ("dwn", "Legs"), ("sho", "Feet"),
        ("ear", "Ears"), ("nek", "Neck"), ("wrs", "Wrists"), ("rir", "Right ring"), ("ril", "Left ring"),
    ];

    [GeneratedRegex(@"_(met|top|glv|dwn|sho|ear|nek|wrs|rir|ril)(?=[_.])", RegexOptions.IgnoreCase)]
    private static partial Regex SlotPattern();

    /// <summary>Las partes del cuerpo a las que pertenecen esos archivos, en el orden de la ventana.</summary>
    public static IReadOnlyList<string> Parts(IEnumerable<string> gamePaths)
    {
        var found = new HashSet<string>();
        foreach (var path in gamePaths)
        {
            var name = path.Replace('\\', '/');
            name = name[(name.LastIndexOf('/') + 1)..];
            var match = SlotPattern().Match(name);
            if (match.Success) found.Add(match.Groups[1].Value.ToLowerInvariant());
            else if (path.StartsWith("chara/weapon/", StringComparison.OrdinalIgnoreCase)) found.Add("weapon");
            else found.Add("other");
        }
        var parts = SlotCodes.Where(s => found.Contains(s.Code)).Select(s => s.Name).ToList();
        if (found.Contains("weapon")) parts.Add("Weapon");
        if (found.Contains("other")) parts.Add("other files");
        return parts;
    }
}
