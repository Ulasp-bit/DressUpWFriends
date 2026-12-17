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

    /// <summary>Qué le dejas cambiarte a tu pareja.</summary>
    public Permissions AllowPartner { get; set; } = Permissions.All;
}
