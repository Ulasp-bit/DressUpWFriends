using DressUpWFriends.Plugin.Dressing;

namespace DressUpWFriends.Plugin.Tests;

public class ModCatalogTests
{
    private const int PenumbraItem = 1;        // ChangedItemType.Item
    private const int PenumbraOffhand = 4;     // ChangedItemType.ItemOffhand
    private const int PenumbraCustomization = 3;

    private static CatalogItem Item(uint id, string name, params EquipSlot[] slots) => new(id, name, slots.ToHashSet(), 2, 0);

    private static readonly ItemCatalog Items = new(
    [
        Item(10, "Bunny Chief Tights", EquipSlot.Legs),
        Item(11, "Bunny Chief Jacket", EquipSlot.Body),
        Item(20, "Sky Rat Tights", EquipSlot.Legs),
        Item(30, "Aetherial Shield", EquipSlot.OffHand),
    ]);

    private static readonly Dictionary<string, string> ModNames = new()
    {
        ["bunny-dir"] = "Cute Bunny Set",
        ["rat-dir"] = "Rat Legs Retexture",
        ["hair-dir"] = "Fancy Hair",
        ["shield-dir"] = "Shiny Shield",
    };

    private static ModCatalog Build(params RawModItems[] raw) => ModCatalogBuilder.Build(ModNames, raw, Items);

    [Fact]
    public void Mods_are_mapped_to_items_by_penumbra_id()
    {
        var catalog = Build(new RawModItems("bunny-dir",
        [
            new RawChangedItem("Bunny Chief Tights", PenumbraItem, 10),
            new RawChangedItem("Bunny Chief Jacket", PenumbraItem, 11),
        ]));

        var legs = Assert.Single(catalog.Search(EquipSlot.Legs, ""));
        Assert.Equal("Cute Bunny Set", legs.Mod.Name);
        Assert.Equal("bunny-dir", legs.Mod.Directory);
        Assert.Equal(["Bunny Chief Tights"], legs.Items.Select(i => i.Name));
    }

    [Fact]
    public void Falls_back_to_the_item_name_when_there_is_no_id()
    {
        var catalog = Build(new RawModItems("rat-dir", [new RawChangedItem("sky rat tights", null, null)]));
        Assert.Equal([20u], Assert.Single(catalog.Search(EquipSlot.Legs, "")).Items.Select(i => i.Id));
    }

    [Fact]
    public void Offhand_items_are_included()
    {
        var catalog = Build(new RawModItems("shield-dir", [new RawChangedItem("Aetherial Shield", PenumbraOffhand, 30)]));
        Assert.Single(catalog.Search(EquipSlot.OffHand, ""));
    }

    [Fact]
    public void Mods_that_change_no_wearable_item_are_left_out()
    {
        var catalog = Build(new RawModItems("hair-dir", [new RawChangedItem("Hairstyle 42", PenumbraCustomization, 42)]));
        Assert.Equal(0, catalog.Count);
    }

    [Fact]
    public void Search_matches_mod_name_or_item_name()
    {
        var catalog = Build(
            new RawModItems("bunny-dir", [new RawChangedItem("Bunny Chief Tights", PenumbraItem, 10)]),
            new RawModItems("rat-dir", [new RawChangedItem("Sky Rat Tights", PenumbraItem, 20)]));

        Assert.Equal(["Cute Bunny Set"], catalog.Search(EquipSlot.Legs, "cute").Select(m => m.Mod.Name));
        Assert.Equal(["Rat Legs Retexture"], catalog.Search(EquipSlot.Legs, "sky rat").Select(m => m.Mod.Name));
        Assert.Equal(2, catalog.Search(EquipSlot.Legs, "tights").Count);
    }

    [Fact]
    public void When_the_mod_name_matches_all_its_slot_items_are_shown()
    {
        var catalog = Build(new RawModItems("bunny-dir",
        [
            new RawChangedItem("Bunny Chief Tights", PenumbraItem, 10),
            new RawChangedItem("Sky Rat Tights", PenumbraItem, 20),
        ]));

        var match = Assert.Single(catalog.Search(EquipSlot.Legs, "bunny set"));
        Assert.Equal(2, match.Items.Count);
    }

    [Fact]
    public void Results_are_sorted_by_mod_name_and_unknown_directories_use_the_directory()
    {
        var catalog = Build(
            new RawModItems("zzz-unnamed", [new RawChangedItem("Sky Rat Tights", PenumbraItem, 20)]),
            new RawModItems("bunny-dir", [new RawChangedItem("Bunny Chief Tights", PenumbraItem, 10)]));

        Assert.Equal(["Cute Bunny Set", "zzz-unnamed"], catalog.Search(EquipSlot.Legs, "").Select(m => m.Mod.Name));
    }

    [Fact]
    public void The_same_item_listed_twice_appears_once()
    {
        var catalog = Build(new RawModItems("bunny-dir",
        [
            new RawChangedItem("Bunny Chief Tights", PenumbraItem, 10),
            new RawChangedItem("Bunny Chief Tights (2)", PenumbraItem, 10),
        ]));
        Assert.Single(Assert.Single(catalog.Search(EquipSlot.Legs, "")).Items);
    }
}
