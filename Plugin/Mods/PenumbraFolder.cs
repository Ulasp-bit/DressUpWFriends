namespace DressUpWFriends.Plugin.Mods;

/// <summary>
/// Nombre de la carpeta de la lista de Penumbra donde quedan los mods que te manda tu pareja.
/// Lo escribe el usuario en los ajustes; aquí se limpia para que Penumbra siempre lo acepte.
/// </summary>
public static class PenumbraFolder
{
    public const string Default = "DressUpWFriends";
    public const int MaxLength = 64;

    /// <summary>
    /// Quita espacios sobrantes, caracteres de control y barras sueltas. "/" separa subcarpetas
    /// ("Friends/DressUp"); "\" cuenta igual. Vacío vuelve al nombre por defecto.
    /// </summary>
    public static string Clean(string? input)
    {
        if (string.IsNullOrWhiteSpace(input)) return Default;
        var noControl = new string(input.Where(c => !char.IsControl(c)).ToArray()).Replace('\\', '/');
        var parts = noControl.Split('/').Select(p => p.Trim()).Where(p => p.Length > 0);
        var cleaned = string.Join("/", parts);
        if (cleaned.Length > MaxLength) cleaned = cleaned[..MaxLength].TrimEnd('/', ' ');
        return cleaned.Length == 0 ? Default : cleaned;
    }
}
