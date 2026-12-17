using DressUpWFriends.Plugin.Dressing;

namespace DressUpWFriends.Plugin.Tests;

public class DyeCatalogTests
{
    private static readonly DyeCatalog Catalog = new(
    [
        new Dye(36, "Jet Black", 0x1E1E1E, Shade: 2, SubOrder: 5),
        new Dye(1, "Snow White", 0xE4DFD0, Shade: 2, SubOrder: 1),
        new Dye(10, "Dalamud Red", 0x781A1A, Shade: 4, SubOrder: 1),
        new Dye(0, "Should be ignored", 0, 0, 0),
    ]);

    [Fact]
    public void No_dye_comes_first_then_game_order()
    {
        Assert.Equal(["No dye", "Snow White", "Jet Black", "Dalamud Red"], Catalog.All.Select(d => d.Name));
    }

    [Fact]
    public void Unknown_id_is_treated_as_no_dye()
    {
        Assert.Same(Dye.None, Catalog.Get(200));
        Assert.Equal("Jet Black", Catalog.Get(36).Name);
    }

    [Fact]
    public void Search_by_name_ignores_case()
    {
        Assert.Equal(["Dalamud Red"], Catalog.Search("dalamud").Select(d => d.Name));
    }

    [Fact]
    public void Color_converts_rgb_to_0_1_floats()
    {
        var red = Catalog.Get(10).Color;
        Assert.Equal(0x78 / 255f, red.X, 3);
        Assert.Equal(0x1A / 255f, red.Y, 3);
        Assert.Equal(0x1A / 255f, red.Z, 3);
        Assert.Equal(1f, red.W);
    }
}
