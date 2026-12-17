using DressUpWFriends.Plugin.Dressing;
using DressUpWFriends.Plugin.Ipc;

namespace DressUpWFriends.Plugin.Network;

/// <summary>
/// Viste a tu pareja: cada acción de la ventana se convierte en una orden cifrada que su plugin aplica
/// (si sus permisos lo dejan). El resultado y su nuevo look llegan después por <see cref="PartnerLink"/>.
///
/// El cuerpo (C+) se arma aquí: tu pareja no tiene tus perfiles, así que se le manda el perfil ya listo.
/// </summary>
public sealed class RemoteDresser(PartnerLink link, CustomizePlusIpc customizePlus) : IDresser
{
    private BodyEdit? body;
    private string? partnerBase; // el cuerpo que tenía tu pareja antes de que lo tocaras

    public bool HasChanges => link.PartnerLook.HasChanges;
    public bool IsModActive(string modDirectory) =>
        link.PartnerLook.ActiveMods.Contains(modDirectory) || link.PartnerLook.Packs.Any(p => p.Directory == modDirectory);

    public ActionResult Dress(int objectIndex, EquipSlot slot, ulong itemId, byte dye1, byte dye2) =>
        link.SendOp(new DressOp(slot, itemId, dye1, dye2, DyeOnly: false));

    public ActionResult Dye(int objectIndex, EquipSlot slot, ulong itemId, byte dye1, byte dye2) =>
        link.SendOp(new DressOp(slot, itemId, dye1, dye2, DyeOnly: true));

    public ActionResult DressWithMod(int objectIndex, EquipSlot slot, ModRef mod, ulong itemId, byte dye1, byte dye2, ModOptionSelection? options = null) =>
        link.SendMod(new ModOp(slot, mod.Directory, mod.Name, itemId, dye1, dye2, options?.ToSettings(), OptionsOnly: false));

    // Para cambiar solo las opciones no importan el espacio ni la prenda.
    public ActionResult ChangeModOptions(int objectIndex, ModRef mod, ModOptionSelection options) =>
        link.SendMod(new ModOp(EquipSlot.Body, mod.Directory, mod.Name, 0, 0, 0, options.ToSettings(), OptionsOnly: true));

    public ActionResult SetAdvancedDyes(int objectIndex, IReadOnlyDictionary<MaterialRow, RowValues> rows, bool legacy) =>
        link.SendOp(new AdvancedDyesOp(rows, legacy));

    public ActionResult ResetAdvancedDyes(int objectIndex, IReadOnlyCollection<MaterialRow> rows) =>
        link.SendOp(new ResetDyesOp(rows.ToList()));

    public ActionResult RevertAll(int objectIndex)
    {
        ForgetBody();
        return link.SendOp(new RevertOp());
    }

    public Guid? BodyProfileId { get; private set; }
    public float BodyScale { get; private set; } = 1f;
    public bool HasBodyChanges => body is not null;

    public ActionResult SetBody(int objectIndex, Guid? profileId, float scale)
    {
        if (body is null || profileId != BodyProfileId)
        {
            partnerBase ??= link.PartnerLook.Body;
            string? profile = partnerBase;
            if (profileId is { } id)
            {
                try { profile = customizePlus.GetProfileJson(id); }
                catch (Exception) { return new ActionResult("Customize+ isn't available.", true); }
                if (profile is null) return new ActionResult(CustomizePlusIpc.Describe(CustomizePlusIpc.ProfileNotFound), true);
            }
            body = BodyEdit.FromProfile(profile);
            BodyProfileId = profileId;
        }
        BodyScale = BodyProfile.ClampScale(scale);
        return SendBody();
    }

    public ActionResult SetBone(int objectIndex, string bone, BoneTransform value, bool mirror)
    {
        if (body is null)
        {
            partnerBase ??= link.PartnerLook.Body;
            body = BodyEdit.FromProfile(partnerBase);
        }
        body.Set(bone, value, mirror);
        return SendBody();
    }

    public ActionResult ResetBone(int objectIndex, string bone, bool mirror)
    {
        if (body is null) return new ActionResult("Nothing to reset.", false);
        body.Reset(bone, mirror);
        return SendBody();
    }

    public BoneTransform GetBone(string bone) => body?.Get(bone) ?? BodyEdit.FromProfile(link.PartnerLook.Body).Get(bone);

    public bool IsBoneChanged(string bone) => body?.IsChanged(bone) ?? false;

    public ActionResult ResetBody()
    {
        ForgetBody();
        return link.SendOp(new BodyOp(null));
    }

    /// <summary>Olvida lo editado del cuerpo (al terminar la sesión o al revertir).</summary>
    public void ForgetBody()
    {
        body = null;
        partnerBase = null;
        BodyProfileId = null;
        BodyScale = 1f;
    }

    private ActionResult SendBody() => link.SendOp(new BodyOp(BodyProfile.WithOverallScale(body!.ToJson(), BodyScale)));
}
