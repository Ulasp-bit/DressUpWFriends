using Dalamud.Plugin;
using DressUpWFriends.Plugin.Dressing;
using Glamourer.Api.Enums;
using Glamourer.Api.IpcSubscribers;
using Newtonsoft.Json.Linq;

namespace DressUpWFriends.Plugin.Ipc;

/// <summary>
/// Acceso a Glamourer mediante su librería oficial (Glamourer.Api). Cada "IpcSubscriber" es una
/// función que Glamourer publica para que otros plugins la llamen.
/// </summary>
public sealed class GlamourerIpc(IDalamudPluginInterface pi)
{
    public const string Name = "Glamourer";

    /// <summary>
    /// Llave con la que pedimos los cambios. Con 0 no se bloquea el estado: el jugador puede seguir
    /// editando en Glamourer. (En las sesiones con amigos usaremos una llave propia.)
    /// </summary>
    private const uint Key = 0;

    /// <summary>Como al aplicar un diseño: se comporta como una edición manual y respeta las automatizaciones.</summary>
    private const ApplyFlag DressFlags = ApplyFlag.Once | ApplyFlag.Equipment;

    private readonly ApiVersion apiVersion = new(pi);
    private readonly GetState getState = new(pi);
    private readonly GetStateBase64 getStateBase64 = new(pi);
    private readonly ApplyState applyState = new(pi);
    private readonly SetItem setItem = new(pi);
    private readonly RevertState revertState = new(pi);
    private readonly RevertStateName revertStateName = new(pi);
    private readonly AddDesign addDesign = new(pi);

    public IpcStatus Check()
    {
        try
        {
            var (major, minor) = apiVersion.Invoke();
            return IpcStatus.Ok(Name, $"{major}.{minor}");
        }
        catch (Exception)
        {
            return IpcStatus.Missing(Name, "Not installed or not enabled.");
        }
    }

    /// <summary>Qué lleva puesto ahora el personaje (según Glamourer, o sea, lo que se ve) y sus tintes avanzados.</summary>
    public (Dictionary<EquipSlot, WornItem> Equipment, Dictionary<MaterialRow, RowValues> Materials) GetOutfit(int objectIndex)
    {
        var (ec, state) = getState.Invoke(objectIndex, Key);
        return ec == GlamourerApiEc.Success
            ? (GlamourerStateReader.ReadEquipment(state), AdvancedDyeJson.Read(state))
            : ([], []);
    }

    /// <summary>
    /// Aplica un "diseño" que solo trae materiales (tintes avanzados). Sin las banderas de equipo ni
    /// apariencia, Glamourer no toca nada más.
    /// </summary>
    public GlamourerApiEc ApplyMaterials(int objectIndex, JObject materialsDesign) =>
        applyState.Invoke(AdvancedDyeJson.OnTopOf(materialsDesign, StateTemplate(objectIndex)), objectIndex, Key, ApplyFlag.Once);

    // Copia del estado para envolver los materiales. Como de ella solo se usan los materiales, no importa
    // que tenga unos segundos: así la mirilla no pide el estado completo 12 veces por segundo.
    private (int Index, DateTime At, JObject State)? template;

    private JObject? StateTemplate(int objectIndex)
    {
        if (template is { } t && t.Index == objectIndex && DateTime.UtcNow - t.At < TimeSpan.FromSeconds(5)) return t.State;
        var (ec, state) = getState.Invoke(objectIndex, Key);
        if (ec != GlamourerApiEc.Success || state is null) return null;
        template = (objectIndex, DateTime.UtcNow, state);
        return state;
    }

    public GlamourerApiEc Dress(int objectIndex, EquipSlot slot, ulong itemId, byte dye1, byte dye2) =>
        setItem.Invoke(objectIndex, slot.ToGlamourer(), itemId, [dye1, dye2], Key, DressFlags);

    /// <summary>Estado actual como JSON (para armar un diseño), o null si falla.</summary>
    public JObject? GetStateJson(int objectIndex)
    {
        var (ec, state) = getState.Invoke(objectIndex, Key);
        return ec == GlamourerApiEc.Success ? state : null;
    }

    /// <summary>Crea un diseño nuevo en Glamourer (se guarda en su lista).</summary>
    public (GlamourerApiEc Result, Guid Id) CreateDesign(JObject design, string name)
    {
        var ec = addDesign.Invoke(design.ToString(Newtonsoft.Json.Formatting.None), name, out var id);
        return (ec, id);
    }

    /// <summary>Estado completo actual (lo mismo que copia Glamourer al portapapeles), o null si falla.</summary>
    public string? CaptureState(int objectIndex)
    {
        var (ec, base64) = getStateBase64.Invoke(objectIndex, Key);
        return ec == GlamourerApiEc.Success && !string.IsNullOrEmpty(base64) ? base64 : null;
    }

    /// <summary>
    /// Vuelve a aplicar un estado capturado, solo en el equipo (no tocamos la apariencia).
    /// OJO: no usamos RevertState de Glamourer, porque ese deja al personaje como sin Glamourer
    /// (quita diseños, mods asociados, peinados...), no como estaba antes de nuestros cambios.
    /// </summary>
    public GlamourerApiEc RestoreState(int objectIndex, string base64State) =>
        applyState.Invoke(base64State, objectIndex, Key, ApplyFlag.Once | ApplyFlag.Equipment);

    /// <summary>
    /// Reflejo de la pareja: en NUESTRA pantalla, pone en su personaje el estado completo que ella ve
    /// (equipo, tintes y apariencia). Solo lo vemos nosotros.
    /// </summary>
    public GlamourerApiEc ApplyMirror(int objectIndex, string base64State) =>
        applyState.Invoke(base64State, objectIndex, Key, ApplyFlag.Once | ApplyFlag.Equipment | ApplyFlag.Customization);

    /// <summary>
    /// Quita el reflejo de la pareja en nuestra pantalla. Aquí sí sirve RevertState: antes de la sesión,
    /// en nuestra pantalla su personaje no tenía nada de Glamourer.
    /// </summary>
    public GlamourerApiEc RemoveMirror(int objectIndex) =>
        revertState.Invoke(objectIndex, Key, ApplyFlag.Equipment | ApplyFlag.Customization);

    /// <summary>Igual que <see cref="RemoveMirror"/>, por nombre (si la pareja ya no está cerca). El nombre no sale de tu PC.</summary>
    public GlamourerApiEc RemoveMirror(string playerName) =>
        revertStateName.Invoke(playerName, Key, ApplyFlag.Equipment | ApplyFlag.Customization);

    /// <summary>Mensaje en inglés para el jugador.</summary>
    public static string Describe(GlamourerApiEc ec) => ec switch
    {
        GlamourerApiEc.Success => "Done.",
        GlamourerApiEc.NothingDone => "Nothing changed.",
        GlamourerApiEc.ActorNotFound => "Character not found.",
        GlamourerApiEc.ActorNotHuman => "That character can't be dressed.",
        GlamourerApiEc.ItemInvalid => "That item can't be worn in this slot (weapons must match the current job).",
        GlamourerApiEc.InvalidKey => "Glamourer state is locked by another plugin.",
        _ => $"Glamourer error: {ec}.",
    };
}
