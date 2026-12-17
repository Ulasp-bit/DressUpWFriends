using Dalamud.Configuration;
using DressUpWFriends.Plugin.Network;

namespace DressUpWFriends.Plugin;

/// <summary>Ajustes que se guardan entre sesiones (Dalamud los escribe en su carpeta de configuración).</summary>
[Serializable]
public sealed class Configuration : IPluginConfiguration
{
    public const string DefaultRelay = "https://dressup.ulaslab.duckdns.org";

    public int Version { get; set; } = 1;

    /// <summary>Dirección del relay. Se puede cambiar por uno propio.</summary>
    public string RelayAddress { get; set; } = DefaultRelay;

    /// <summary>Carpeta de la lista de Penumbra para los mods que te mandan (se puede cambiar en los ajustes).</summary>
    public string PenumbraFolder { get; set; } = Mods.PenumbraFolder.Default;

    /// <summary>Tema de colores de las ventanas (nombre de ThemePresets).</summary>
    public string ThemeName { get; set; } = Windows.ThemePresets.Default.Name;

    /// <summary>Abrir la ventana sola cuando tu pareja se conecta.</summary>
    public bool OpenOnPartnerJoin { get; set; } = true;

    /// <summary>Notificaciones en la esquina con barra mientras llegan o se envían mods.</summary>
    public bool ShowTransferNotifications { get; set; } = true;

    /// <summary>Cuántos segundos se ve el mensaje de abajo antes de desaparecer.</summary>
    public double MessageSeconds { get; set; } = Windows.UiText.DefaultMessageSeconds;

    /// <summary>Al terminar la sesión, preguntar si guardar el look (si no, se descarta lo de la pareja).</summary>
    public bool AskToSaveOnEnd { get; set; } = true;

    /// <summary>Qué le dejas cambiarte a tu pareja.</summary>
    public Permissions AllowPartner { get; set; } = Permissions.All;

    /// <summary>Carpetas de mods que te mandó tu pareja y todavía no guardaste (se borran al salir).</summary>
    public List<string> TemporaryMods { get; set; } = [];
}
