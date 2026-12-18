using DressUpWFriends.Plugin.Dressing;
using DressUpWFriends.Plugin.Ipc;

namespace DressUpWFriends.Plugin.Network;

// Viste a tu pareja: cada acción de la ventana se convierte en una orden cifrada que su plugin aplica
// (si sus permisos lo dejan). El resultado y su nuevo look llegan después por PartnerLink.
// El cuerpo (C+) se arma aquí: tu pareja no tiene tus perfiles, así que se le manda el perfil ya listo.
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

    public ActionResult DressWithMod(int objectIndex, EquipSlot slot, ModRef mod, ulong itemId, byte dye1, byte dye2, ModOptionSelection? options = null)
    {
        var settings = options?.ToSettings();
        Remember(mod, settings);
        return link.SendMod(new ModOp(slot, mod.Directory, mod.Name, itemId, dye1, dye2, settings, OptionsOnly: false));
    }

    // Para cambiar solo las opciones no importan el espacio ni la prenda.
    public ActionResult ChangeModOptions(int objectIndex, ModRef mod, ModOptionSelection options)
    {
        var settings = options.ToSettings();
        Remember(mod, settings);
        return link.SendMod(new ModOp(EquipSlot.Body, mod.Directory, mod.Name, 0, 0, 0, settings, OptionsOnly: true));
    }

    // Los mods que le pusiste (tus mods: aquí tienes sus archivos para ver si chocan) y su prioridad allá.
    private readonly Dictionary<string, (ModRef Mod, IReadOnlyDictionary<string, IReadOnlyList<string>>? Options)> sent = [];
    private readonly Dictionary<string, int> priorities = [];

    private void Remember(ModRef mod, IReadOnlyDictionary<string, IReadOnlyList<string>>? options) =>
        sent[mod.Directory] = (mod, options ?? (sent.TryGetValue(mod.Directory, out var old) ? old.Options : null));

    private int Priority(string directory) => priorities.TryGetValue(directory, out var p) ? p : PenumbraIpc.TemporaryPriority;

    public IReadOnlyList<WornMod> WornMods =>
        sent.Values.Where(m => IsModActive(m.Mod.Directory)).Select(m => new WornMod(m.Mod, m.Options, Priority(m.Mod.Directory))).ToList();

    public ActionResult PreferMod(int objectIndex, ModRef mod)
    {
        var top = sent.Keys.Where(d => d != mod.Directory).Select(Priority).DefaultIfEmpty(PenumbraIpc.TemporaryPriority).Max();
        priorities[mod.Directory] = Math.Max(Priority(mod.Directory), top + 1);
        return link.SendOp(new PreferModOp(mod.Directory, mod.Name));
    }

    public ActionResult SetAdvancedDyes(int objectIndex, IReadOnlyDictionary<MaterialRow, RowValues> rows, bool legacy) =>
        link.SendOp(new AdvancedDyesOp(rows, legacy));

    public ActionResult ResetAdvancedDyes(int objectIndex, IReadOnlyCollection<MaterialRow> rows) =>
        link.SendOp(new ResetDyesOp(rows.ToList()));

    public ActionResult RevertAll(int objectIndex)
    {
        ForgetBody();
        sent.Clear();
        priorities.Clear();
        return link.SendOp(new RevertOp());
    }

    public ActionResult RevertSlot(int objectIndex, EquipSlot slot) => link.SendOp(new RevertSlotOp(slot));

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

    public BoneTransform OriginalBone(string bone) => (body ?? BodyEdit.FromProfile(link.PartnerLook.Body)).Original(bone);

    public bool BonePropagates(string bone, BoneAttribute attribute) =>
        (body ?? BodyEdit.FromProfile(link.PartnerLook.Body)).Propagates(bone, attribute);

    public ActionResult SetBonePropagate(int objectIndex, string bone, BoneAttribute attribute, bool on, bool mirror)
    {
        if (body is null)
        {
            partnerBase ??= link.PartnerLook.Body;
            body = BodyEdit.FromProfile(partnerBase);
        }
        body.SetPropagate(bone, attribute, on, mirror);
        return SendBody();
    }

    public ActionResult ResetBody()
    {
        ForgetBody();
        return link.SendOp(new BodyOp(null));
    }

    // Olvida lo editado del cuerpo (al terminar la sesión o al revertir).
    public void ForgetBody()
    {
        body = null;
        partnerBase = null;
        BodyProfileId = null;
        BodyScale = 1f;
    }

    private ActionResult SendBody() => link.SendOp(new BodyOp(BodyProfile.WithOverallScale(body!.ToJson(), BodyScale)));
}
