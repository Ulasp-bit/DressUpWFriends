using DressUpWFriends.Plugin.Ipc;
using Penumbra.Api.Enums;

namespace DressUpWFriends.Plugin.Mods;

/// <summary>
/// Los mods que te mandó tu pareja y se instalaron en tu Penumbra "de prestado". Tienen que estar en tu
/// carpeta de Penumbra (si no, Mare no los sincroniza), pero solo se quedan si guardas el look: los demás
/// se borran al terminar la sesión con tu pareja (y, por si acaso, al cerrar sesión o el juego). La lista vive en la configuración, así que si el juego se cierra
/// de golpe, se borran la próxima vez.
///
/// Solo se borran carpetas que creó el plugin (las anota al instalarlas); nunca un mod que ya tenías.
/// </summary>
public sealed class TemporaryMods(Configuration config, Action save, PenumbraIpc penumbra)
{
    /// <summary>Los que ya estaban anotados al abrir el juego: quedaron de una vez anterior.</summary>
    private readonly List<string> leftovers = config.TemporaryMods.ToList();
    private DateTime nextTry;

    public void Add(string directory)
    {
        if (config.TemporaryMods.Contains(directory)) return;
        config.TemporaryMods.Add(directory);
        save();
    }

    /// <summary>Guardaste un look con ese mod: se queda para siempre.</summary>
    public void Keep(string directory)
    {
        if (config.TemporaryMods.Remove(directory)) save();
    }

    public bool IsTemporary(string directory) => config.TemporaryMods.Contains(directory);

    public bool HasAny => config.TemporaryMods.Count > 0;

    private static bool DeleteFolder(string root, string directory)
    {
        if (!ModBundle.IsSafeDirectory(directory) || string.IsNullOrEmpty(root)) return false;
        var full = Path.GetFullPath(Path.Combine(root, directory));
        var parent = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        if (!string.Equals(Path.GetDirectoryName(full), parent, StringComparison.OrdinalIgnoreCase)) return false;
        try
        {
            if (Directory.Exists(full)) Directory.Delete(full, recursive: true);
            return true;
        }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }

    /// <summary>
    /// Al empezar: borra los que quedaron de una vez anterior (juego cerrado de golpe). Se intenta hasta
    /// que Penumbra responda.
    /// </summary>
    public void RemoveLeftovers()
    {
        if (leftovers.Count == 0 || DateTime.UtcNow < nextTry) return;
        nextTry = DateTime.UtcNow.AddSeconds(5);
        if (Remove(leftovers.Where(config.TemporaryMods.Contains).ToList())) leftovers.Clear();
    }

    /// <summary>Borra todos los temporales. false si Penumbra no está para hacerlo (queda para después).</summary>
    public bool RemoveAll(IReadOnlyCollection<string>? except = null) =>
        Remove(config.TemporaryMods.Where(d => except is null || !except.Contains(d)).ToList());

    /// <summary>Borra solo ese (de Penumbra si lo tiene, si no la carpeta). false si Penumbra no está.</summary>
    public bool RemoveOne(string directory) => Remove([directory]);

    private bool Remove(List<string> directories)
    {
        var removedAny = false;
        foreach (var directory in directories)
        {
            PenumbraApiEc ec;
            string root;
            try
            {
                ec = penumbra.DeleteInstalledMod(directory);
                root = penumbra.ModRoot();
            }
            catch (Exception) { return false; } // Penumbra no está cargado
            // "NothingChanged" = Penumbra no lo tenía cargado y no borró la carpeta: la borramos nosotros
            // (solo si es una carpeta válida dentro de la de Penumbra; nunca otra cosa).
            if (ec is PenumbraApiEc.NothingChanged or PenumbraApiEc.ModMissing && !DeleteFolder(root, directory)) continue;
            if (ec is PenumbraApiEc.Success or PenumbraApiEc.NothingChanged or PenumbraApiEc.ModMissing)
            {
                config.TemporaryMods.Remove(directory);
                removedAny = true;
            }
        }
        if (removedAny) save();
        return true;
    }
}
