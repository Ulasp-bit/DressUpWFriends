using System.Collections.Concurrent;

namespace DressUpWFriends.Plugin.Mods;

// Los archivos de mods por su hash. Hay dos fuentes:
// - la caché: archivos que te mandó tu pareja, en la carpeta que TÚ elegiste para eso (el plugin nunca
//   crea esa carpeta por su cuenta; sin carpeta elegida, no se descargan ni se envían mods);
// - tus propios mods: archivos de tu carpeta de Penumbra que ya calculamos para mandarlos.
// Con eso se sabe qué hay que pedir, qué se puede mandar y dónde está cada archivo para Penumbra.
// En la caché solo se borran archivos del plugin (CacheFolder.IsOurs): cualquier otro se deja.
public sealed class FileStore
{
    private static readonly TimeSpan KeepFor = TimeSpan.FromDays(30);
    // Lo más que ocupa la caché en el disco; al abrir el juego y al terminar cada sesión se borra lo más
    // viejo hasta quedar debajo.
    public const long DefaultMaxCacheBytes = 5L * 1024 * 1024 * 1024;

    private readonly string? cacheDir;

    // Carpeta de la caché, o null si todavía no se eligió ninguna.
    public string? CacheDir => cacheDir;
    public bool IsReady => cacheDir is not null;

    private readonly ConcurrentDictionary<string, string> cached = new();   // hash → archivo en la caché
    private readonly ConcurrentDictionary<string, string> local = new();    // hash → archivo de tus mods
    private readonly ConcurrentDictionary<string, (long Size, DateTime Time, string Hash)> hashes = new(); // ruta → hash ya calculado
    private readonly ConcurrentDictionary<string, byte> touched = new();     // archivos de la caché ya marcados como usados

    // Sin carpeta elegida: no hay caché (no se puede descargar ni enviar).
    public static FileStore Unconfigured() => new();

    private FileStore() { }

    // cacheDir: la carpeta que eligió el jugador (ya existe; el plugin la valida con CacheFolder.Validate).
    public FileStore(string cacheDir, long maxCacheBytes = DefaultMaxCacheBytes)
    {
        this.cacheDir = cacheDir;
        Directory.CreateDirectory(cacheDir); // ya existe: no hace nada (las pruebas usan carpetas nuevas)
        foreach (var file in Directory.EnumerateFiles(cacheDir))
        {
            var name = Path.GetFileName(file);
            if (!CacheFolder.IsOurs(name)) continue; // no es del plugin: ni se lee ni se borra
            try
            {
                var info = new FileInfo(file);
                // Restos de descargas cortadas, o archivos que no se usan hace mucho: fuera.
                if (info.Extension == ".part" || DateTime.UtcNow - info.LastWriteTimeUtc > KeepFor)
                {
                    info.Delete();
                    continue;
                }
                cached[Path.GetFileNameWithoutExtension(file)] = file;
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        Trim(maxCacheBytes);
    }

    // Lo que ocupan los archivos del plugin en la caché.
    public long CacheBytes() => OurFiles().Sum(f => f.Length);

    // Borra los archivos del plugin más viejos hasta que la caché ocupe como mucho maxBytes (0 = vaciarla).
    // Devuelve cuánto se liberó.
    public long Trim(long maxBytes)
    {
        var files = OurFiles();
        var total = files.Sum(f => f.Length);
        long freed = 0;
        foreach (var info in files.OrderBy(f => f.LastWriteTimeUtc))
        {
            if (total <= maxBytes) break;
            try
            {
                var length = info.Length;
                info.Delete();
                total -= length;
                freed += length;
                var hash = Path.GetFileNameWithoutExtension(info.Name);
                cached.TryRemove(hash, out _);
                touched.TryRemove(hash, out _);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        return freed;
    }

    private List<FileInfo> OurFiles()
    {
        if (cacheDir is null || !Directory.Exists(cacheDir)) return [];
        var result = new List<FileInfo>();
        try
        {
            foreach (var file in Directory.EnumerateFiles(cacheDir))
                if (CacheFolder.IsOurs(Path.GetFileName(file)))
                    try { result.Add(new FileInfo(file)); }
                    catch (IOException) { }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        return result;
    }

    private string Folder => cacheDir ?? throw new InvalidOperationException("Choose the plugin cache folder first.");
    public bool Has(string hash) => PathOf(hash) is not null;

    // Dónde está el archivo (caché o tus mods), o null si no lo tienes.
    public string? PathOf(string hash)
    {
        if (cached.TryGetValue(hash, out var path) && File.Exists(path)) return path;
        if (local.TryGetValue(hash, out path) && File.Exists(path)) return path;
        return null;
    }

    // Un archivo temporal para descargar (se guarda con Commit).
    public string NewPartFile() => Path.Combine(Folder, $"{Guid.NewGuid():N}.part");

    // Guarda una descarga ya verificada. La extensión es la de la ruta del juego (Penumbra la usa).
    public void Commit(string partFile, string hash, string extension)
    {
        var final = Path.Combine(Folder, hash + SafeExtension(extension));
        if (File.Exists(final)) File.Delete(partFile);
        else File.Move(partFile, final);
        cached[hash] = final;
    }

    // La lista de un mod tuyo entero, para instalarlo en el Penumbra de tu pareja (en un hilo aparte:
    // calcular hashes tarda). Los archivos quedan registrados para mandarlos cuando los pida, y la lista
    // misma queda guardada como un archivo más (viaja igual, cifrada).
    public (ModBundle Bundle, BundleRef Ref) BuildBundle(string modRoot, string modDirectory, string modName)
    {
        if (!ModBundle.IsSafeDirectory(modDirectory)) throw new InvalidDataException("That mod's folder name can't be sent.");
        var folder = ModFolder(modRoot, modDirectory);
        if (!Directory.Exists(folder)) throw new DirectoryNotFoundException("The mod folder was not found.");

        var files = new Dictionary<string, FileRef>(StringComparer.OrdinalIgnoreCase);
        foreach (var full in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(folder, full).Replace('\\', '/');
            if (!ModBundle.IsSafeFile(relative)) continue; // .bak, ejecutables, nombres raros: no viajan
            var info = new FileInfo(full);
            if (info.Length > ModPack.MaxFileBytes) throw new InvalidDataException("A file of that mod is too big to send.");
            var hash = HashOf(info);
            local[hash] = full;
            files[relative] = new FileRef(hash, info.Length);
            if (files.Count > ModBundle.MaxFiles) throw new InvalidDataException("That mod has too many files to send.");
        }
        var bundle = new ModBundle(modDirectory, modName, files);
        if (files.Count == 0) throw new InvalidDataException("That mod has no files to send.");
        if (bundle.TotalBytes > ModBundle.MaxTotalBytes) throw new InvalidDataException("That mod is too big to send (over 2 GB).");

        var json = System.Text.Encoding.UTF8.GetBytes(bundle.ToJson().ToString(Newtonsoft.Json.Formatting.None));
        if (json.Length > BundleRef.MaxSize) throw new InvalidDataException("That mod has too many files to send.");
        var listHash = Network.BlobCrypto.Sha256Hex(new MemoryStream(json));
        var listFile = Path.Combine(Folder, listHash + ".json");
        if (!File.Exists(listFile)) File.WriteAllBytes(listFile, json);
        cached[listHash] = listFile;
        return (bundle, new BundleRef(listHash, json.Length));
    }

    // La lista de un mod que te mandaron (ya descargada y verificada), validada; null si es rara.
    public ModBundle? ReadBundle(BundleRef reference)
    {
        if (PathOf(reference.Hash) is not { } path) return null;
        try
        {
            var info = new FileInfo(path);
            if (info.Length != reference.Size) return null;
            return ModBundle.FromJson(Newtonsoft.Json.Linq.JToken.Parse(File.ReadAllText(path)));
        }
        catch (Exception) { return null; }
    }

    // Los archivos del mod que todavía no tienes (uno por hash).
    public List<(string Hash, long Size, string Extension)> Missing(ModBundle bundle) =>
        bundle.Files
            .Where(f => !Has(f.Value.Hash))
            .DistinctBy(f => f.Value.Hash)
            .Select(f => (f.Value.Hash, f.Value.Size, Path.GetExtension(f.Key)))
            .ToList();

    // Si ya tienes ese mod instalado igualito (misma carpeta o la "(from partner)" de antes), su carpeta;
    // si no, null. Sus archivos quedan registrados, así no se vuelven a descargar.
    public string? FindInstalled(string modRoot, ModBundle bundle)
    {
        foreach (var candidate in Candidates(bundle.Directory))
        {
            var folder = ModFolder(modRoot, candidate);
            if (Directory.Exists(folder) && Matches(folder, bundle)) return candidate;
        }
        return null;
    }

    // Instala el mod en tu carpeta de Penumbra con los archivos ya descargados. Nunca pisa un mod tuyo:
    // si ya hay una carpeta con ese nombre y es distinta, usa "nombre (from partner)", "(from partner 2)"...
    // Devuelve el nombre de la carpeta y si la creó (solo esas se pueden borrar después).
    // Carpeta donde se arma un mod que llega (dentro de la de Penumbra, para poder moverla al final). Se
    // anota como temporal antes de copiar: si el juego se cierra a medias, se borra al volver a abrirlo.
    public static string DownloadFolderName(BundleRef reference) => $"DressUpWFriends download {reference.Hash[..12]}";

    public (string Directory, bool Created) Install(string modRoot, ModBundle bundle, string? tempName = null)
    {
        foreach (var candidate in Candidates(bundle.Directory))
        {
            var folder = ModFolder(modRoot, candidate);
            if (Directory.Exists(folder))
            {
                if (Matches(folder, bundle)) return (candidate, false);
                continue;
            }
            var temp = tempName is null ? folder + ".part" : ModFolder(modRoot, tempName);
            if (Directory.Exists(temp)) Directory.Delete(temp, recursive: true);
            foreach (var (relative, file) in bundle.Files)
            {
                var target = Path.GetFullPath(Path.Combine(temp, relative));
                if (!target.StartsWith(Path.TrimEndingDirectorySeparator(temp) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("A file of that mod points outside its folder.");
                if (PathOf(file.Hash) is not { } source) throw new FileNotFoundException("A file of that mod is missing.");
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Copy(source, target, overwrite: true);
            }
            // Se arma aparte y se mueve al final: Penumbra nunca ve un mod a medias.
            Directory.Move(temp, folder);
            return (candidate, true);
        }
        throw new IOException("There are too many copies of that mod already.");
    }

    private static IEnumerable<string> Candidates(string directory)
    {
        yield return directory;
        yield return $"{directory} (from partner)";
        for (var i = 2; i <= 20; i++) yield return $"{directory} (from partner {i})";
    }

    private static string ModFolder(string modRoot, string directory)
    {
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(modRoot)) + Path.DirectorySeparatorChar;
        var folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.Combine(root, directory)));
        if (!folder.StartsWith(root, StringComparison.OrdinalIgnoreCase) || folder.Length < root.Length)
            throw new InvalidDataException("That mod folder is outside Penumbra's folder.");
        return folder;
    }

    // ¿La carpeta tiene todos los archivos del mod con el mismo contenido?
    private bool Matches(string folder, ModBundle bundle)
    {
        var found = new List<(string Hash, string Path)>();
        foreach (var (relative, file) in bundle.Files)
        {
            var path = Path.Combine(folder, relative);
            var info = new FileInfo(path);
            if (!info.Exists || info.Length != file.Size || HashOf(info) != file.Hash) return false;
            found.Add((file.Hash, path));
        }
        foreach (var (hash, path) in found) local[hash] = path;
        return true;
    }

    // Los archivos de configuración del mod (los .json de la raíz) que todavía no tienes: con ellos se sabe
    // qué archivos usan las opciones que eligió tu pareja, antes de descargar el resto.
    public List<(string Hash, long Size, string Extension)> MissingSettings(ModBundle bundle) =>
        SettingsFiles(bundle)
            .Where(f => !Has(f.Value.Hash))
            .DistinctBy(f => f.Value.Hash)
            .Select(f => (f.Value.Hash, f.Value.Size, ".json"))
            .ToList();

    private static IEnumerable<KeyValuePair<string, FileRef>> SettingsFiles(ModBundle bundle) =>
        bundle.Files.Where(f => !f.Key.Contains('/') && f.Key.EndsWith(".json", StringComparison.OrdinalIgnoreCase));

    // Si uno de tus mods (candidates: carpetas en tu Penumbra) se ve exactamente igual que el de tu pareja
    // con esas opciones, su carpeta; si no, null. Solo cuenta lo que se ve: los mismos archivos del juego,
    // los mismos swaps y metadatos. Así tu copia sirve aunque tenga otro nombre o tallas extra, pero si la
    // talla elegida es distinta (u otra versión), se descarga la de tu pareja.
    public string? FindSameLocal(string modRoot, ModBundle bundle, IReadOnlyDictionary<string, IReadOnlyList<string>> options,
        IEnumerable<string> candidates)
    {
        if (PartnerPack(bundle, options) is not { } theirs) return null;
        foreach (var candidate in candidates)
        {
            ModPack mine;
            try { mine = BuildPack(modRoot, candidate, bundle.Name, options); }
            catch (Exception) { continue; }
            if (SameLook(mine, theirs)) return candidate;
        }
        return null;
    }

    // Lo que se ve del mod de tu pareja con esas opciones, leído de sus .json (null si aún no llegan).
    private ModPack? PartnerPack(ModBundle bundle, IReadOnlyDictionary<string, IReadOnlyList<string>> options)
    {
        var settings = SettingsFiles(bundle).ToDictionary(f => f.Key, f => f.Value, StringComparer.OrdinalIgnoreCase);
        if (settings.Count == 0 || settings.Values.Any(f => !Has(f.Hash))) return null;
        var byPath = new Dictionary<string, FileRef>(bundle.Files, StringComparer.OrdinalIgnoreCase);
        var resolved = ModFileResolver.Resolve(settings.Keys,
            name => settings.TryGetValue(name, out var file) && PathOf(file.Hash) is { } path ? ReadText(path) : null, options);

        var files = new Dictionary<string, FileRef>(StringComparer.Ordinal);
        foreach (var (gamePath, relative) in resolved.Files)
        {
            if (!GamePaths.IsAllowed(gamePath)) continue;
            var key = relative.Replace('\\', '/').TrimStart('/');
            if (key.StartsWith("./", StringComparison.Ordinal)) key = key[2..];
            if (!byPath.TryGetValue(key, out var file) || file.Size > ModPack.MaxFileBytes) continue;
            files[gamePath] = file;
            if (files.Count >= ModPack.MaxFiles) break;
        }
        var swaps = resolved.Swaps
            .Where(s => GamePaths.IsAllowed(s.Key) && GamePaths.IsAllowed(s.Value))
            .Take(ModPack.MaxFiles - files.Count)
            .ToDictionary(s => s.Key, s => s.Value);
        var meta = resolved.Meta.Where(ModPack.IsValidMeta).Take(ModPack.MaxMeta).ToList();
        return new ModPack(bundle.Directory, bundle.Name, files, swaps, meta);
    }

    private static bool SameLook(ModPack a, ModPack b)
    {
        if (a.Files.Count != b.Files.Count || a.Swaps.Count != b.Swaps.Count) return false;
        var filesB = new Dictionary<string, FileRef>(b.Files, StringComparer.OrdinalIgnoreCase);
        foreach (var (gamePath, file) in a.Files)
            if (!filesB.TryGetValue(gamePath, out var other) || other.Hash != file.Hash) return false;
        var swapsB = new Dictionary<string, string>(b.Swaps, StringComparer.OrdinalIgnoreCase);
        foreach (var (from, to) in a.Swaps)
            if (!swapsB.TryGetValue(from, out var other) || !string.Equals(other, to, StringComparison.OrdinalIgnoreCase)) return false;
        var metaA = a.Meta ?? [];
        var metaB = (b.Meta ?? []).ToList();
        if (metaA.Count != metaB.Count) return false;
        foreach (var entry in metaA)
        {
            var match = metaB.FindIndex(m => Newtonsoft.Json.Linq.JToken.DeepEquals(m, entry));
            if (match < 0) return false;
            metaB.RemoveAt(match);
        }
        return true;
    }

    // Calcula el paquete de un mod tuyo (en un hilo aparte: leer y calcular hashes de archivos grandes tarda).
    // Los archivos quedan registrados para poder mandarlos cuando la pareja los pida.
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

    // Para Penumbra: ruta del juego → archivo en tu PC (o ruta del juego, para los swaps). null si falta algo.
    public Dictionary<string, string>? Redirections(ModPack pack)
    {
        var result = new Dictionary<string, string>(pack.Swaps);
        foreach (var (gamePath, file) in pack.Files)
        {
            if (PathOf(file.Hash) is not { } path) return null;
            result[gamePath] = path;
        }
        // Se marcan como usados (para no borrarlos por viejos) una sola vez por sesión: escribir la fecha
        // cada vez que se revisa un paquete serían miles de escrituras inútiles en el disco.
        foreach (var file in pack.Files.Values)
            if (cached.TryGetValue(file.Hash, out var path) && touched.TryAdd(file.Hash, 0))
                try { File.SetLastWriteTimeUtc(path, DateTime.UtcNow); } catch (Exception) { /* solo es para no borrarlo por viejo */ }
        return result;
    }

    // Los archivos del paquete que todavía no tienes (uno por hash).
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
