namespace DressUpWFriends.Plugin.Network;

// Qué relay se usa: el que escribió el jugador o, si no escribió ninguno, el del plugin.
// En los ajustes se guarda vacío cuando se usa el del plugin (antes se guardaba su dirección).
public static class RelayChoice
{
    // El relay propio del jugador, o "" si usa el del plugin.
    public static string Custom(string? saved)
    {
        var address = (saved ?? "").Trim();
        return string.Equals(address.TrimEnd('/'), Configuration.DefaultRelay, StringComparison.OrdinalIgnoreCase) ? "" : address;
    }

    // La dirección a la que hay que conectarse.
    public static string Address(string? saved) => Custom(saved) is { Length: > 0 } custom ? custom : Configuration.DefaultRelay;
}
