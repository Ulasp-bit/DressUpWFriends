namespace DressUpWFriends.Plugin.Ipc;

/// <summary>Resultado de comprobar si un plugin externo responde y en qué versión de API.</summary>
public sealed record IpcStatus(string Plugin, bool Available, string Version, string? Problem)
{
    public static IpcStatus Ok(string plugin, string version) => new(plugin, true, version, null);
    public static IpcStatus Missing(string plugin, string problem) => new(plugin, false, "-", problem);
}
