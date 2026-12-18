using DressUpWFriends.Plugin.Dressing;
using Glamourer.Api.Enums;

namespace DressUpWFriends.Plugin.Tests;

// Qué mod va con cada pieza: al guardar el look solo entran los que siguen puestos.
public class SlotModsTests
{
    [Fact]
    public void A_mod_replaced_by_another_mod_is_no_longer_part_of_the_look()
    {
        var mods = new SlotMods();
        mods.Put(EquipSlot.Body, "Kitty", 100);
        mods.Put(EquipSlot.Body, "Bunny", 200);
        Assert.True(mods.IsReplaced("Kitty"));
        Assert.False(mods.IsReplaced("Bunny"));
    }

    [Fact]
    public void A_plain_item_on_the_same_piece_replaces_the_mod()
    {
        var mods = new SlotMods();
        mods.Put(EquipSlot.Body, "Kitty", 100);
        mods.Dressed(EquipSlot.Body, 300);
        Assert.True(mods.IsReplaced("Kitty"));
    }

    [Fact]
    public void Dyeing_the_same_item_keeps_the_mod()
    {
        var mods = new SlotMods();
        mods.Put(EquipSlot.Body, "Kitty", 100);
        mods.Dressed(EquipSlot.Body, 100);
        Assert.False(mods.IsReplaced("Kitty"));
    }

    [Fact]
    public void A_mod_still_on_another_piece_stays()
    {
        var mods = new SlotMods();
        mods.Put(EquipSlot.Body, "Outfit", 100);
        mods.Put(EquipSlot.Legs, "Outfit", 101);
        mods.Put(EquipSlot.Body, "Bunny", 200);
        Assert.False(mods.IsReplaced("Outfit"));
        Assert.Equal("Outfit", mods.ModToDrop(EquipSlot.Legs));
        Assert.Null(mods.ModToDrop(EquipSlot.Hands));
    }

    [Fact]
    public void Mods_never_put_on_a_piece_are_kept()
    {
        var mods = new SlotMods();
        Assert.False(mods.IsReplaced("Skin"));
    }

    [Fact]
    public void Reverting_a_piece_or_dropping_a_mod_forgets_it()
    {
        var mods = new SlotMods();
        mods.Put(EquipSlot.Body, "Kitty", 100);
        mods.Remove(EquipSlot.Body);
        Assert.True(mods.IsReplaced("Kitty"));

        mods.Put(EquipSlot.Feet, "Boots", 5);
        mods.Drop("Boots");
        Assert.False(mods.IsReplaced("Boots")); // ya no está puesto: no cuenta como reemplazado
        mods.Clear();
        Assert.False(mods.IsReplaced("Kitty"));
    }
}
