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
// pueden probar con tu clase. Con la mano secundaria vacía, las de off hand de la clase de tu arma.
public class WeaponTypeTests
{
    private const ushort Sword = 1, Shield = 11, Lance = 5, SawPrimary = 12, SawSecondary = 13, Book = 7;
    private const ushort GladiatorJobs = 38, CarpenterJobs = 9, LancerJobs = 47;

    private static CatalogItem Weapon(uint id, string name, ushort category, EquipSlot slot, ushort jobs) =>
        new(id, name, new HashSet<EquipSlot> { slot }, 2, 0, category);

    private static readonly CatalogItem SwordA = Weapon(1, "Sword A", Sword, EquipSlot.MainHand, GladiatorJobs);
    private static readonly CatalogItem SwordB = Weapon(2, "Sword B", Sword, EquipSlot.MainHand, GladiatorJobs);
    private static readonly CatalogItem Grimoire = Weapon(3, "Grimoire", Book, EquipSlot.MainHand, 0);
    private static readonly CatalogItem ShieldA = Weapon(4, "Shield A", Shield, EquipSlot.OffHand, GladiatorJobs);
    private static readonly CatalogItem Saw = Weapon(6, "Saw", SawPrimary, EquipSlot.MainHand, CarpenterJobs);
    private static readonly CatalogItem Hammer = Weapon(7, "Hammer", SawSecondary, EquipSlot.OffHand, CarpenterJobs);
    private static readonly CatalogItem Spear = Weapon(8, "Spear", Lance, EquipSlot.MainHand, LancerJobs);
    private static readonly CatalogItem Hat = new(5, "Hat", new HashSet<EquipSlot> { EquipSlot.Head }, 2, 0, 30);

    private static readonly ItemCatalog Catalog = new([SwordA, SwordB, Grimoire, ShieldA, Saw, Hammer, Spear, Hat]);

    private static IEnumerable<string> List(EquipSlot slot, CatalogItem? worn, CatalogItem? mainHand) =>
        Catalog.Search(slot, "", int.MaxValue, ItemCatalog.WeaponFilterFor(slot, worn, mainHand)).Select(i => i.Name);

    [Fact]
    public void Main_hand_lists_only_weapons_of_the_type_you_wear() =>
        Assert.Equal(["Sword A", "Sword B"], List(EquipSlot.MainHand, SwordA, SwordA));

    [Fact]
    public void Off_hand_lists_only_its_own_type() =>
        Assert.Equal(["Shield A"], List(EquipSlot.OffHand, ShieldA, SwordA));

    // Las herramientas secundarias de crafter y gatherer no se ven en el personaje: Glamourer no las acepta.
    [Fact]
    public void Empty_off_hand_lists_nothing_even_for_crafters() =>
        Assert.Empty(List(EquipSlot.OffHand, null, Saw));

    [Fact]
    public void Two_handed_weapon_leaves_the_off_hand_empty() =>
        Assert.Empty(List(EquipSlot.OffHand, null, Spear));

    [Fact]
    public void Gear_slots_are_never_filtered() =>
        Assert.Equal(["Hat"], List(EquipSlot.Head, Hat, SwordA));

    [Fact]
    public void Unknown_weapon_shows_every_weapon() =>
        Assert.Equal(5, List(EquipSlot.MainHand, null, null).Count());
}