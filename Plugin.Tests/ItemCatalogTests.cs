using DressUpWFriends.Plugin.Dressing;

namespace DressUpWFriends.Plugin.Tests;

public class ItemCatalogTests
{
    private static CatalogItem Item(uint id, string name, params EquipSlot[] slots) =>
        new(id, name, slots.ToHashSet(), 2, 0);

    private static readonly ItemCatalog Catalog = new(
    [
        Item(1, "Bunny Chief Tights", EquipSlot.Legs),
        Item(2, "Sky Rat Tights", EquipSlot.Legs),
        Item(3, "Bunny Ears", EquipSlot.Head),
        Item(4, "Archaeoskin Choker", EquipSlot.Neck),
        Item(5, "Aetherial Ring", EquipSlot.RightRing, EquipSlot.LeftRing),
        Item(6, "aardvark tights", EquipSlot.Legs),
    ]);

    [Fact]
    public void Search_only_returns_items_for_that_slot()
    {
        var names = Catalog.Search(EquipSlot.Head, "bunny").Select(i => i.Name);
        Assert.Equal(["Bunny Ears"], names);
    }

    [Fact]
    public void Search_ignores_case_and_word_order()
    {
        var ids = Catalog.Search(EquipSlot.Legs, "TIGHTS bunny").Select(i => i.Id);
        Assert.Equal([1u], ids);
    }

    [Fact]
    public void Empty_search_lists_slot_items_alphabetically_ignoring_case()
    {
        var names = Catalog.Search(EquipSlot.Legs, "  ").Select(i => i.Name);
        Assert.Equal(["aardvark tights", "Bunny Chief Tights", "Sky Rat Tights"], names);
    }

    [Fact]
    public void Rings_appear_in_both_ring_slots()
    {
        Assert.Single(Catalog.Search(EquipSlot.RightRing, "ring"));
        Assert.Single(Catalog.Search(EquipSlot.LeftRing, "ring"));
    }

    [Fact]
    public void Search_respects_the_limit()
    {
        Assert.Equal(2, Catalog.Search(EquipSlot.Legs, "", limit: 2).Count);
    }

    [Fact]
    public void Get_finds_by_id_or_returns_null()
    {
        Assert.Equal("Bunny Ears", Catalog.Get(3)?.Name);
        Assert.Null(Catalog.Get(999));
    }
}
