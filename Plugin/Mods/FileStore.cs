using System.Collections.Concurrent;

namespace DressUpWFriends.Plugin.Mods;

/// <summary>
/// Los archivos de mods por su hash. Hay dos fuentes:
/// - la caché: archivos que te mandó tu pareja (en la carpeta de configuración del plugin);
/// - tus propios mods: archivos de tu carpeta de Penumbra que ya calculamos para mandarlos.
/// Con eso se sabe qué hay que pedir, qué se puede mandar y dónde está cada archivo para Penumbra.
/// </summary>
public sealed class FileStore
{
    private static readonly TimeSpan KeepFor = TimeSpan.FromDays(30);

    private readonly string cacheDir;
    private readonly ConcurrentDictionary<string, string> cached = new();   // hash → archivo en la caché
    private readonly ConcurrentDictionary<string, string> local = new();    // hash → archivo de tus mods
    private readonly ConcurrentDictionary<string, (long Size, DateTime Time, string Hash)> hashes = new(); // ruta → hash ya calculado

    public FileStore(string cacheDir)
    {
        this.cacheDir = cacheDir;
        Directory.CreateDirectory(cacheDir);
        foreach (var file in Directory.EnumerateFiles(cacheDir))
        {
            try
            {
                var info = new FileInfo(file);
                // Restos de descargas cortadas, o archivos que no se usan hace mucho: fuera.
                if (info.Extension == ".part" || DateTime.UtcNow - info.LastWriteTimeUtc > KeepFor)
                {
                    info.Delete();
                    continue;
                }
                var hash = Path.GetFileNameWithoutExtension(file);
                if (ModPack.IsHash(hash)) cached[hash] = file;
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    public bool Has(string hash) => PathOf(hash) is not null;

    /// <summary>Dónde está el archivo (caché o tus mods), o null si no lo tienes.</summary>
    public string? PathOf(string hash)
    {
        if (cached.TryGetValue(hash, out var path) && File.Exists(path)) return path;
        if (local.TryGetValue(hash, out path) && File.Exists(path)) return path;
        return null;
    }

    /// <summary>Un archivo temporal para descargar (se guarda con <see cref="Commit"/>).</summary>
    public string NewPartFile() => Path.Combine(cacheDir, $"{Guid.NewGuid():N}.part");

    /// <summary>Guarda una descarga ya verificada. La extensión es la de la ruta del juego (Penumbra la usa).</summary>
    public void Commit(string partFile, string hash, string extension)
    {
        var final = Path.Combine(cacheDir, hash + SafeExtension(extension));
        if (File.Exists(final)) File.Delete(partFile);
        else File.Move(partFile, final);
        cached[hash] = final;
    }

    /// <summary>
    /// Calcula el paquete de un mod tuyo (en un hilo aparte: leer y calcular hashes de archivos grandes tarda).
    /// Los archivos quedan registrados para poder mandarlos cuando la pareja los pida.
    /// </summary>
    public ModPack BuildPack(string modRoot, string modDirectory, string modName,
        IReadOnlyDictionary<string, IReadOnlyList<string>> options)
    {
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(modRoot)) + Path.DirectorySeparatorChar;
        var folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.Combine(root, modDirectory))) + Path.DirectorySeparatorChar;
        if (!folder.StartsWith(root, StringComparison.OrdinalIgnoreCase) || folder == root || !Directory.Exists(folder))
            throw new DirectoryNotFoundException("The mod folder was not found.");

        var jsonFiles = Directory.EnumerateFiles(folder, "*.json").Select(Path.GetFileName).OfType<string>().ToList();
        var resolved = ModFileResolver.Resolve(jsonFiles, name => ReadText(Path.Combine(folder, name)), options);

        var files = new Dictionary<string, FileRef>(StringComparer.Ordinal);
        foreach (var (gamePath, relative) in resolved.Files)
        {
            if (!GamePaths.IsAllowed(gamePath)) continue;
            var full = Path.GetFullPath(Path.Combine(folder, relative));
            if (!full.StartsWith(folder, StringComparison.OrdinalIgnoreCase) || !File.Exists(full)) continue;
            var info = new FileInfo(full);
            if (info.Length > ModPack.MaxFileBytes) continue;
            var hash = HashOf(info);
            local[hash] = full;
            files[gamePath] = new FileRef(hash, info.Length);
            if (files.Count >= ModPack.MaxFiles) break;
        }
        var swaps = resolved.Swaps
            .Where(s => GamePaths.IsAllowed(s.Key) && GamePaths.IsAllowed(s.Value))
            .Take(ModPack.MaxFiles - files.Count)
            .ToDictionary(s => s.Key, s => s.Value);
        var meta = resolved.Meta.Where(ModPack.IsValidMeta).Take(ModPack.MaxMeta).ToList();
        return new ModPack(modDirectory, modName, files, swaps, meta);
    }

    /// <summary>Para Penumbra: ruta del juego → archivo en tu PC (o ruta del juego, para los swaps). null si falta algo.</summary>
    public Dictionary<string, string>? Redirections(ModPack pack)
    {
        var result = new Dictionary<string, string>(pack.Swaps);
        foreach (var (gamePath, file) in pack.Files)
        {
            if (PathOf(file.Hash) is not { } path) return null;
            result[gamePath] = path;
            if (cached.ContainsKey(file.Hash))
                try { File.SetLastWriteTimeUtc(path, DateTime.UtcNow); } catch (Exception) { /* solo es para no borrarlo por viejo */ }
        }
        return result;
    }

    /// <summary>Los archivos del paquete que todavía no tienes (uno por hash).</summary>
    public List<(string Hash, long Size, string Extension)> Missing(ModPack pack) =>
        pack.Files
            .Where(f => !Has(f.Value.Hash))
            .DistinctBy(f => f.Value.Hash)
            .Select(f => (f.Value.Hash, f.Value.Size, Path.GetExtension(f.Key)))
            .ToList();

    private string HashOf(FileInfo info)
    {
        if (hashes.TryGetValue(info.FullName, out var known) && known.Size == info.Length && known.Time == info.LastWriteTimeUtc)
            return known.Hash;
        using var stream = info.OpenRead();
        var hash = Network.BlobCrypto.Sha256Hex(stream);
        hashes[info.FullName] = (info.Length, info.LastWriteTimeUtc, hash);
        return hash;
    }

    private static string SafeExtension(string extension) =>
        extension.Length is > 1 and <= 6 && extension[0] == '.' && extension.Skip(1).All(char.IsAsciiLetterOrDigit) ? extension : ".bin";

    private static string? ReadText(string path)
    {
        try { return File.ReadAllText(path); }
        catch (Exception) { return null; }
    }
}
