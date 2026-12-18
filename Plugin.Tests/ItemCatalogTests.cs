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

// Armas: solo las del mismo tipo que el arma que llevas (como el glamour del juego); las demás no se
// pueden probar con tu clase.
public class WeaponTypeTests
{
    private const ushort Sword = 1, Shield = 11, Book = 7;

    private static CatalogItem Weapon(uint id, string name, ushort category, EquipSlot slot) =>
        new(id, name, new HashSet<EquipSlot> { slot }, 2, 0, category);

    private static readonly CatalogItem SwordA = Weapon(1, "Sword A", Sword, EquipSlot.MainHand);
    private static readonly CatalogItem SwordB = Weapon(2, "Sword B", Sword, EquipSlot.MainHand);
    private static readonly CatalogItem Grimoire = Weapon(3, "Grimoire", Book, EquipSlot.MainHand);
    private static readonly CatalogItem ShieldA = Weapon(4, "Shield A", Shield, EquipSlot.OffHand);
    private static readonly CatalogItem Hat = new(5, "Hat", new HashSet<EquipSlot> { EquipSlot.Head }, 2, 0, 30);

    private static readonly ItemCatalog Catalog = new([SwordA, SwordB, Grimoire, ShieldA, Hat]);

    [Fact]
    public void Main_hand_lists_only_weapons_of_the_type_you_wear()
    {
        var type = ItemCatalog.SameTypeAs(EquipSlot.MainHand, SwordA);
        Assert.Equal(["Sword A", "Sword B"], Catalog.Search(EquipSlot.MainHand, "", int.MaxValue, type).Select(i => i.Name));
    }

    [Fact]
    public void Off_hand_lists_only_its_own_type() =>
        Assert.Equal(["Shield A"], Catalog.Search(EquipSlot.OffHand, "", int.MaxValue, ItemCatalog.SameTypeAs(EquipSlot.OffHand, ShieldA)).Select(i => i.Name));

    [Fact]
    public void Gear_slots_are_never_filtered() =>
        Assert.Equal(0, ItemCatalog.SameTypeAs(EquipSlot.Head, Hat));

    [Fact]
    public void Unknown_weapon_shows_every_weapon()
    {
        Assert.Equal(0, ItemCatalog.SameTypeAs(EquipSlot.MainHand, null));
        Assert.Equal(3, Catalog.Search(EquipSlot.MainHand, "", int.MaxValue, 0).Count);
    }
}
