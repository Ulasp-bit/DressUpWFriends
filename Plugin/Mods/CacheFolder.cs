namespace DressUpWFriends.Plugin.Mods;

// La carpeta para los archivos de mods que llegan de tu pareja. La elige (y la crea) el jugador, como la
// carpeta de mods de Penumbra: el plugin nunca crea carpetas por su cuenta.
public static class CacheFolder
{
    // null si la carpeta sirve; si no, por qué (para mostrarlo). No crea nada.
    public static string? Validate(string? path, string? penumbraRoot)
    {
        path = path?.Trim();
        if (string.IsNullOrEmpty(path)) return "Choose a folder.";
        if (!Path.IsPathFullyQualified(path)) return @"Use a full path, like D:\DressUp cache.";
        string full;
        try { full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path)); }
        catch (Exception) { return "That isn't a valid folder path."; }
        if (Path.GetPathRoot(full) is { } drive && string.Equals(Path.TrimEndingDirectorySeparator(drive), full, StringComparison.OrdinalIgnoreCase))
            return "Choose a folder, not a whole drive.";
        if (!Directory.Exists(full)) return "That folder doesn't exist. Create it first, then choose it.";
        if (!string.IsNullOrWhiteSpace(penumbraRoot))
        {
            try
            {
                var penumbra = Path.TrimEndingDirectorySeparator(Path.GetFullPath(penumbraRoot));
                if (string.Equals(full, penumbra, StringComparison.OrdinalIgnoreCase)
                    || full.StartsWith(penumbra + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                    return "Don't use your Penumbra mod folder or a folder inside it: Penumbra would read it as a mod.";
            }
            catch (Exception) { /* ruta de Penumbra rara: no se compara */ }
        }
        return null;
    }

    // ¿Es un archivo del plugin? Solo esos se borran: "<SHA-256 en hex>.<extensión>" (los descargados)
    // o "<32 hex>.part" (una descarga a medias). Cualquier otro archivo de la carpeta se deja en paz.
    public static bool IsOurs(string fileName)
    {
        var dot = fileName.IndexOf('.');
        if (dot <= 0) return false;
        var stem = fileName[..dot];
        var extension = fileName[(dot + 1)..];
        if (extension == "part") return stem.Length == 32 && stem.All(char.IsAsciiHexDigit);
        return stem.Length == 64 && stem.All(char.IsAsciiHexDigit)
               && extension.Length is > 0 and <= 5 && extension.All(char.IsAsciiLetterOrDigit);
    }
}