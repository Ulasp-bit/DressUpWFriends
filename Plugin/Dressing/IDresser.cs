namespace DressUpWFriends.Plugin.Dressing;

/// <summary>
/// A quién se viste desde la ventana. El <see cref="Dresser"/> te viste a ti (aplica al momento); el
/// RemoteDresser viste a tu pareja (le manda cada cambio como orden cifrada y ella lo aplica si lo permite).
/// <c>objectIndex</c> es el personaje en tu pantalla (tú o tu pareja): sirve para leer cómo se ve.
/// </summary>
public interface IDresser
{
    bool HasChanges { get; }
    bool IsModActive(string modDirectory);

    ActionResult Dress(int objectIndex, EquipSlot slot, ulong itemId, byte dye1, byte dye2);

    /// <summary>Solo cambiar los tintes de la prenda que ya lleva (es otro permiso que cambiar la prenda).</summary>
    ActionResult Dye(int objectIndex, EquipSlot slot, ulong itemId, byte dye1, byte dye2);

    ActionResult DressWithMod(int objectIndex, EquipSlot slot, ModRef mod, ulong itemId, byte dye1, byte dye2, ModOptionSelection? options = null);
    ActionResult ChangeModOptions(int objectIndex, ModRef mod, ModOptionSelection options);

    ActionResult SetAdvancedDyes(int objectIndex, IReadOnlyDictionary<MaterialRow, RowValues> rows, bool legacy);
    ActionResult ResetAdvancedDyes(int objectIndex, IReadOnlyCollection<MaterialRow> rows);

    ActionResult RevertAll(int objectIndex);

    Guid? BodyProfileId { get; }
    float BodyScale { get; }
    bool HasBodyChanges { get; }
    ActionResult SetBody(int objectIndex, Guid? profileId, float scale);
    ActionResult SetBone(int objectIndex, string bone, BoneTransform value, bool mirror);
    ActionResult ResetBone(int objectIndex, string bone, bool mirror);
    BoneTransform GetBone(string bone);
    bool IsBoneChanged(string bone);
    ActionResult ResetBody();
}
