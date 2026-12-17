using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;

namespace DressUpWFriends.Plugin.Ipc;

/// <summary>
/// Acceso a Customize+. No publica librería, así que nos suscribimos a sus funciones por nombre.
/// Nombres y firmas tomados de CustomizePlus/Api/CustomizePlusIpc.*.cs (API 6.x).
/// </summary>
public sealed class CustomizePlusIpc(IDalamudPluginInterface pi)
{
    public const string Name = "Customize+";

    /// <summary>Si C+ sube este número, cambió algo incompatible y no debemos llamarlo.</summary>
    public const int SupportedBreakingVersion = 6;

    private readonly ICallGateSubscriber<(int, int)> apiVersion =
        pi.GetIpcSubscriber<(int, int)>("CustomizePlus.General.GetApiVersion");
    private readonly ICallGateSubscriber<bool> isValid =
        pi.GetIpcSubscriber<bool>("CustomizePlus.General.IsValid");

    public IpcStatus Check()
    {
        try
        {
            var (breaking, feature) = apiVersion.InvokeFunc();
            var version = $"{breaking}.{feature}";
            if (breaking != SupportedBreakingVersion)
                return new IpcStatus(Name, false, version, $"Incompatible API version (expected {SupportedBreakingVersion}.x).");
            if (!isValid.InvokeFunc())
                return new IpcStatus(Name, false, version, "Customize+ reports an internal error.");
            return IpcStatus.Ok(Name, version);
        }
        catch (Exception)
        {
            return IpcStatus.Missing(Name, "Not installed or not enabled.");
        }
    }
}
