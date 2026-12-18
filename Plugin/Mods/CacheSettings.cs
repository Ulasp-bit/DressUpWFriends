using Dalamud.Plugin.Services;
using DressUpWFriends.Plugin.Ipc;
using DressUpWFriends.Plugin.Network;

namespace DressUpWFriends.Plugin.Mods;

// La carpeta de los archivos de mods: la elige el jugador (el plugin nunca la crea), se puede cambiar en
// los ajustes y vaciar a mano. También deja borrar la caché vieja, de cuando el plugin la guardaba en su
// carpeta de configuración (solo los archivos del plugin, y solo si el jugador lo pide).
public sealed class CacheSettings
{
    private readonly Configuration config;
    private readonly Action save;
    private readonly PenumbraIpc penumbra;
    private readonly IPluginLog log;
    private readonly string oldCacheDir;
    private long? size;
    private long? oldSize;
    private DateTime nextSize;
    private bool measuring;

    public CacheSettings(Configuration config, Action save, PenumbraIpc penumbra, IPluginLog log, string oldCacheDir)
    {
        this.config = config;
        this.save = save;
        this.penumbra = penumbra;
        this.log = log;
        this.oldCacheDir = oldCacheDir;
        Store = Open(config.CacheFolder);
    }

    public FileStore Store { get; private set; }
    public PartnerLink? Link { get; set; }
    public bool IsReady => Store.IsReady;
    public string Folder => config.CacheFolder;

    // Durante una sesión no se cambia (los archivos que van y vienen usan la carpeta). Elegirla la primera
    // vez sí se puede: todavía no hay nada usándola.
    public bool Locked => Store.IsReady && Link is { State: not SessionState.Offline };

    // null si todo bien; si no, por qué no se pudo usar esa carpeta.
    public string? Apply(string path)
    {
        if (Locked) return "Leave the session first.";
        if (CacheFolder.Validate(path, PenumbraRoot()) is { } error) return error;
        var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path.Trim()));
        FileStore store;
        try { store = new FileStore(full); }
        catch (Exception e)
        {
            log.Warning(e, "Could not use the folder for mod files.");
            return "Couldn't use that folder. Check that you can write in it.";
        }
        Store = store;
        Link?.UseFileStore(store);
        config.CacheFolder = full;
        save();
        nextSize = DateTime.MinValue;
        return null;
    }

    // Lo que ocupan los archivos del plugin en la carpeta (se mide en segundo plano cada pocos segundos).
    public long? Size
    {
        get
        {
            if (DateTime.UtcNow >= nextSize && !measuring)
            {
                measuring = true;
                nextSize = DateTime.UtcNow.AddSeconds(5);
                var store = Store;
                _ = Task.Run(() =>
                {
                    try
                    {
                        size = store.IsReady ? store.CacheBytes() : null;
                        oldSize = OldCacheBytes();
                    }
                    finally { measuring = false; }
                });
            }
            return size;
        }
    }

    // Lo que ocupa la caché vieja (en la carpeta de configuración del plugin), o 0 si no hay.
    public long OldSize => oldSize ?? 0;
    public bool OldIsCurrent => string.Equals(Path.TrimEndingDirectorySeparator(oldCacheDir), config.CacheFolder, StringComparison.OrdinalIgnoreCase);

    // Vacía la caché (solo archivos del plugin). Devuelve el mensaje para mostrar.
    public string Clear()
    {
        if (Locked) return "Leave the session first.";
        var freed = Store.Trim(0);
        nextSize = DateTime.MinValue;
        return $"Freed {freed / (1024.0 * 1024 * 1024):0.##} GB.";
    }

    // Borra la caché vieja: solo los archivos del plugin, y la carpeta si queda vacía.
    public string DeleteOldCache()
    {
        if (OldIsCurrent) return "That's the folder you're using now: use Clear instead.";
        long freed = 0;
        try
        {
            if (Directory.Exists(oldCacheDir))
            {
                foreach (var file in Directory.EnumerateFiles(oldCacheDir))
                {
                    if (!CacheFolder.IsOurs(Path.GetFileName(file))) continue;
                    try
                    {
                        var length = new FileInfo(file).Length;
                        File.Delete(file);
                        freed += length;
                    }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
                if (!Directory.EnumerateFileSystemEntries(oldCacheDir).Any()) Directory.Delete(oldCacheDir);
            }
        }
        catch (Exception e) { log.Warning(e, "Could not delete the old mod file cache."); }
        oldSize = 0;
        nextSize = DateTime.MinValue;
        return $"Freed {freed / (1024.0 * 1024 * 1024):0.##} GB.";
    }

    private long OldCacheBytes()
    {
        if (OldIsCurrent) return 0;
        try
        {
            return Directory.Exists(oldCacheDir)
                ? Directory.EnumerateFiles(oldCacheDir).Where(f => CacheFolder.IsOurs(Path.GetFileName(f))).Sum(f => new FileInfo(f).Length)
                : 0;
        }
        catch (Exception) { return 0; }
    }

    private FileStore Open(string path)
    {
        if (CacheFolder.Validate(path, PenumbraRoot()) is not null) return FileStore.Unconfigured();
        try { return new FileStore(Path.GetFullPath(path.Trim())); }
        catch (Exception e)
        {
            log.Warning(e, "Could not open the folder for mod files.");
            return FileStore.Unconfigured();
        }
    }

    private string? PenumbraRoot()
    {
        try { return penumbra.ModRoot(); }
        catch (Exception) { return null; }
    }
}
