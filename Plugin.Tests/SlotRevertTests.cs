using DressUpWFriends.Plugin.Dressing;
using DressUpWFriends.Plugin.Network;
using Newtonsoft.Json.Linq;

namespace DressUpWFriends.Plugin.Tests;

// Revertir una sola pieza (no todo el look).
public class SlotRevertTests
{
    [Fact]
    public void The_order_travels_with_its_slot()
    {
        var op = new RevertSlotOp(EquipSlot.Feet);
        var back = PartnerOpCodec.Decode(JObject.Parse(PartnerOpCodec.Encode(op).ToString()));
        Assert.Equal(op, back);
        Assert.Equal(PartnerOps.RevertSlot, PartnerOpCodec.OpName(op));
    }

    [Fact]
    public void Going_back_is_always_allowed() =>
        Assert.True(Permissions.None.Allows(PartnerOps.RevertSlot));

    [Fact]
    public void The_mod_of_that_piece_goes_only_if_no_other_piece_uses_it()
    {
        var mods = new Dictionary<EquipSlot, string> { [EquipSlot.Body] = "Kitty", [EquipSlot.Legs] = "Kitty", [EquipSlot.Feet] = "Boots" };

        Assert.Null(SlotRevert.ModToDrop(mods, EquipSlot.Body));       // las piernas aún lo usan
        Assert.Equal("Boots", SlotRevert.ModToDrop(mods, EquipSlot.Feet));
        Assert.Null(SlotRevert.ModToDrop(mods, EquipSlot.Head));       // sin mod
    }
}
