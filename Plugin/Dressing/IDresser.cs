namespace DressUpWFriends.Plugin.Dressing;

// A quién se viste desde la ventana. El Dresser te viste a ti (aplica al momento); el
// RemoteDresser viste a tu pareja (le manda cada cambio como orden cifrada y ella lo aplica si lo permite).
// objectIndex es el personaje en tu pantalla (tú o tu pareja): sirve para leer cómo se ve.
// Un mod puesto: sus opciones (null = las que tenía el jugador) y su prioridad.
public sealed record WornMod(ModRef Mod, IReadOnlyDictionary<string, IReadOnlyList<string>>? Options, int Priority);

public interface IDresser
{
    bool HasChanges { get; }
    bool IsModActive(string modDirectory);

    ActionResult Dress(int objectIndex, EquipSlot slot, ulong itemId, byte dye1, byte dye2);

    // Solo cambiar los tintes de la prenda que ya lleva (es otro permiso que cambiar la prenda).
    ActionResult Dye(int objectIndex, EquipSlot slot, ulong itemId, byte dye1, byte dye2);

    ActionResult DressWithMod(int objectIndex, EquipSlot slot, ModRef mod, ulong itemId, byte dye1, byte dye2, ModOptionSelection? options = null);
    ActionResult ChangeModOptions(int objectIndex, ModRef mod, ModOptionSelection options);

    // Los mods puestos con el plugin (para buscar choques entre ellos).
    IReadOnlyList<WornMod> WornMods { get; }

    // En un choque, que este mod se vea por encima del otro.
    ActionResult PreferMod(int objectIndex, ModRef mod);

    ActionResult SetAdvancedDyes(int objectIndex, IReadOnlyDictionary<MaterialRow, RowValues> rows, bool legacy);
    ActionResult ResetAdvancedDyes(int objectIndex, IReadOnlyCollection<MaterialRow> rows);

    ActionResult RevertAll(int objectIndex);
    // Una sola pieza a como estaba antes del primer cambio.
    ActionResult RevertSlot(int objectIndex, EquipSlot slot);

    Guid? BodyProfileId { get; }
    float BodyScale { get; }
    bool HasBodyChanges { get; }
    ActionResult SetBody(int objectIndex, Guid? profileId, float scale);
    ActionResult SetBone(int objectIndex, string bone, BoneTransform value, bool mirror);
    ActionResult ResetBone(int objectIndex, string bone, bool mirror);
    BoneTransform GetBone(string bone);
    // Como estaba el hueso antes de los cambios, y la cadena de C+ (propagar a los hijos).
    BoneTransform OriginalBone(string bone);
    bool BonePropagates(string bone, BoneAttribute attribute);
    ActionResult SetBonePropagate(int objectIndex, string bone, BoneAttribute attribute, bool on, bool mirror);
    bool IsBoneChanged(string bone);
    ActionResult ResetBody();
}
