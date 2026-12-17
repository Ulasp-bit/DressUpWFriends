using DressUpWFriends.Plugin.Dressing;

namespace DressUpWFriends.Plugin.Tests;

public class EquipSlotTests
{
    // Valores leídos de Glamourer 1.7.1.3 (ItemManager.NothingId): uint.MaxValue - 128 - índice del espacio.
    [Theory]
    [InlineData(EquipSlot.Head, 4294967164UL)]
    [InlineData(EquipSlot.Body, 4294967163UL)]
    [InlineData(EquipSlot.Hands, 4294967162UL)]
    [InlineData(EquipSlot.Legs, 4294967160UL)]
    [InlineData(EquipSlot.Feet, 4294967159UL)]
    [InlineData(EquipSlot.Ears, 4294967158UL)]
    [InlineData(EquipSlot.Neck, 4294967157UL)]
    [InlineData(EquipSlot.Wrists, 4294967156UL)]
    [InlineData(EquipSlot.RightRing, 4294967155UL)]
    [InlineData(EquipSlot.LeftRing, 4294967155UL)]
    public void Armor_and_accessories_can_be_left_empty(EquipSlot slot, ulong nothing)
    {
        Assert.Equal(nothing, slot.NothingId());
        Assert.True(slot.IsNothing(nothing));
        Assert.False(slot.IsNothing(12345));
    }

    [Theory]
    [InlineData(EquipSlot.MainHand)]
    [InlineData(EquipSlot.OffHand)]
    public void Weapons_cannot_be_left_empty(EquipSlot slot) => Assert.Null(slot.NothingId());
}
