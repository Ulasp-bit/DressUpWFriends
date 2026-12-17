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

    // Perfiles. La lista trae también a qué personajes está asignado cada perfil (nombre y mundo):
    // eso lo ignoramos, solo usamos id y nombre del perfil, y nada de esto sale de tu PC.
    private readonly ICallGateSubscriber<IList<(Guid, string, string, List<(string, ushort, byte, ushort)>, int, bool)>> getProfileList =
        pi.GetIpcSubscriber<IList<(Guid, string, string, List<(string, ushort, byte, ushort)>, int, bool)>>("CustomizePlus.Profile.GetList");
    private readonly ICallGateSubscriber<Guid, (int, string?)> getProfileByUniqueId =
        pi.GetIpcSubscriber<Guid, (int, string?)>("CustomizePlus.Profile.GetByUniqueId");
    private readonly ICallGateSubscriber<ushort, (int, Guid?)> getActiveProfileId =
        pi.GetIpcSubscriber<ushort, (int, Guid?)>("CustomizePlus.Profile.GetActiveProfileIdOnCharacter");
    private readonly ICallGateSubscriber<ushort, string, (int, Guid?)> setTemporaryProfile =
        pi.GetIpcSubscriber<ushort, string, (int, Guid?)>("CustomizePlus.Profile.SetTemporaryProfileOnCharacter");
    private readonly ICallGateSubscriber<Guid, int> deleteTemporaryProfileById =
        pi.GetIpcSubscriber<Guid, int>("CustomizePlus.Profile.DeleteTemporaryProfileByUniqueId");
    private readonly ICallGateSubscriber<ushort, int> deleteTemporaryProfile =
        pi.GetIpcSubscriber<ushort, int>("CustomizePlus.Profile.DeleteTemporaryProfileOnCharacter");

    /// <summary>Códigos de error de C+ (CustomizePlus.Api.Enums.ErrorCode).</summary>
    public const int Success = 0;
    public const int InvalidCharacter = 1;
    public const int CorruptedProfile = 2;
    public const int ProfileNotFound = 3;

    /// <summary>Tus perfiles de C+ (solo id y nombre), ordenados por nombre.</summary>
    public IReadOnlyList<(Guid Id, string Name)> GetProfiles() =>
        getProfileList.InvokeFunc()
            .Select(p => (p.Item1, p.Item2))
            .OrderBy(p => p.Item2, StringComparer.OrdinalIgnoreCase)
            .ToList();

    /// <summary>El perfil en JSON (formato de la API), o null si no existe.</summary>
    public string? GetProfileJson(Guid id)
    {
        var (ec, json) = getProfileByUniqueId.InvokeFunc(id);
        return ec == Success ? json : null;
    }

    /// <summary>El JSON del perfil que el personaje tiene puesto ahora, o null si no tiene ninguno.</summary>
    public string? GetActiveProfileJson(int objectIndex)
    {
        var (ec, id) = getActiveProfileId.InvokeFunc((ushort)objectIndex);
        return ec == Success && id is { } profile && profile != Guid.Empty ? GetProfileJson(profile) : null;
    }

    /// <summary>Pone un perfil temporal en el personaje (reemplaza el temporal anterior). Devuelve el código.</summary>
    public int SetTemporaryProfile(int objectIndex, string profileJson) => SetTemporaryProfileWithId(objectIndex, profileJson).Code;

    /// <summary>Igual, devolviendo también el id del perfil temporal (para borrarlo aunque el personaje ya no esté).</summary>
    public (int Code, Guid? Id) SetTemporaryProfileWithId(int objectIndex, string profileJson) =>
        setTemporaryProfile.InvokeFunc((ushort)objectIndex, profileJson);

    public int DeleteTemporaryProfile(Guid id) => deleteTemporaryProfileById.InvokeFunc(id);

    /// <summary>Quita el perfil temporal del personaje; vuelve a verse con su perfil normal.</summary>
    public int DeleteTemporaryProfile(int objectIndex) => deleteTemporaryProfile.InvokeFunc((ushort)objectIndex);

    public static string Describe(int ec) => ec switch
    {
        Success => "Done.",
        InvalidCharacter => "Customize+ can't find that character.",
        CorruptedProfile => "Customize+ couldn't read that profile.",
        ProfileNotFound => "That Customize+ profile doesn't exist anymore.",
        _ => "Customize+ couldn't do that.",
    };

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
