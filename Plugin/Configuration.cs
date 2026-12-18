using Dalamud.Configuration;
using DressUpWFriends.Plugin.Network;

namespace DressUpWFriends.Plugin;

// Ajustes que se guardan entre sesiones (Dalamud los escribe en su carpeta de configuración).
[Serializable]
public sealed class Configuration : IPluginConfiguration
{
    public const string DefaultRelay = "https://dressup.ulaslab.duckdns.org";

    public int Version { get; set; } = 1;

    // Dirección del relay. Se puede cambiar por uno propio.
    public string RelayAddress { get; set; } = DefaultRelay;

    // Carpeta de la lista de Penumbra para los mods que te mandan (se puede cambiar en los ajustes).
    public string PenumbraFolder { get; set; } = Mods.PenumbraFolder.Default;

    // Tema de colores de las ventanas (nombre de ThemePresets).
    public string ThemeName { get; set; } = Windows.ThemePresets.Default.Name;

    // Abrir la ventana sola cuando tu pareja se conecta.
    public bool OpenOnPartnerJoin { get; set; } = true;

    // Notificaciones en la esquina con barra mientras llegan o se envían mods.
    public bool ShowTransferNotifications { get; set; } = true;

    // Al terminar una sesión, volver al look de antes (si no guardaste el look, se vuelve siempre).
    public bool RevertOnSessionEnd { get; set; } = true;

    // "Revert all" también vuelve a activar los mods que estaban activos antes del primer cambio.
    public bool BringBackModsOnRevert { get; set; } = false;

    // Mandar a tu pareja las huellas de tus mods, para que vea resaltados los que tienen los dos.
    public bool ShareModMatches { get; set; } = true;

    // Lo máximo que se descarga de tu pareja en una sesión, en GB (para que nadie te llene el disco).
    public int MaxDownloadGb { get; set; } = 10;

    // Carpeta para los archivos de mods que llegan de tu pareja. La elige el jugador; vacía = sin elegir
    // (no se descargan ni se envían mods hasta elegirla).
    public string CacheFolder { get; set; } = "";

    // Huesos marcados con la estrella en el editor de Customize+ (salen arriba, en "Favorites").
    public HashSet<string> FavoriteBones { get; set; } = [];

    // Al terminar la sesión, preguntar si guardar el look (si no, se descarta lo de la pareja).
    public bool AskToSaveOnEnd { get; set; } = true;

    // Qué le dejas cambiarte a tu pareja.
    public Permissions AllowPartner { get; set; } = Permissions.All;

    // Carpetas de mods que te mandó tu pareja y todavía no guardaste (se borran al salir).
    public List<string> TemporaryMods { get; set; } = [];
}
