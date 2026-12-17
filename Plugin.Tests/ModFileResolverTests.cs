using Newtonsoft.Json.Linq;
using DressUpWFriends.Plugin.Mods;

namespace DressUpWFriends.Plugin.Tests;

public class ModFileResolverTests
{
    private static Func<string, string?> Folder(Dictionary<string, string> files) =>
        name => files.TryGetValue(name, out var text) ? text : null;

    private static IEnumerable<string> Names(Dictionary<string, string> files) => files.Keys;

    private static Dictionary<string, IReadOnlyList<string>> Opt(params (string Group, string[] Options)[] picks) =>
        picks.ToDictionary(p => p.Group, p => (IReadOnlyList<string>)p.Options);

    [Fact]
    public void Default_files_and_swaps_are_used()
    {
        var mod = new Dictionary<string, string>
        {
            ["default_mod.json"] = """{"Files":{"chara/equipment/e0001/model/c0201e0001_top.mdl":"models\\top.mdl"},"FileSwaps":{"chara/a.tex":"chara/b.tex"}}""",
        };
        var result = ModFileResolver.Resolve(Names(mod), Folder(mod), Opt());
        Assert.Equal("models/top.mdl", result.Files["chara/equipment/e0001/model/c0201e0001_top.mdl"]);
        Assert.Equal("chara/b.tex", result.Swaps["chara/a.tex"]);
    }

    [Fact]
    public void Single_group_uses_the_chosen_option_over_default()
    {
        var mod = new Dictionary<string, string>
        {
            ["default_mod.json"] = """{"Files":{"chara/x.tex":"base.tex"}}""",
            ["group_001_color.json"] = """
                {"Name":"Color","Type":"Single","DefaultSettings":0,"Options":[
                  {"Name":"Red","Files":{"chara/x.tex":"red.tex"}},
                  {"Name":"Blue","Files":{"chara/x.tex":"blue.tex"}}]}
                """,
        };
        Assert.Equal("blue.tex", ModFileResolver.Resolve(Names(mod), Folder(mod), Opt(("Color", ["Blue"]))).Files["chara/x.tex"]);
        // Sin elegir: la opción por defecto del grupo.
        Assert.Equal("red.tex", ModFileResolver.Resolve(Names(mod), Folder(mod), Opt()).Files["chara/x.tex"]);
    }

    [Fact]
    public void Multi_group_adds_every_chosen_option()
    {
        var mod = new Dictionary<string, string>
        {
            ["group_001_extras.json"] = """
                {"Name":"Extras","Type":"Multi","DefaultSettings":0,"Options":[
                  {"Name":"Belt","Files":{"chara/belt.mdl":"belt.mdl"}},
                  {"Name":"Gloves","Files":{"chara/gloves.mdl":"gloves.mdl"}},
                  {"Name":"Hat","Files":{"chara/hat.mdl":"hat.mdl"}}]}
                """,
        };
        var result = ModFileResolver.Resolve(Names(mod), Folder(mod), Opt(("Extras", ["Belt", "Hat"])));
        Assert.Equal(["chara/belt.mdl", "chara/hat.mdl"], result.Files.Keys.Order());
    }

    [Fact]
    public void Multi_default_settings_is_a_bitmask()
    {
        var mod = new Dictionary<string, string>
        {
            ["group_001_extras.json"] = """
                {"Name":"Extras","Type":"Multi","DefaultSettings":2,"Options":[
                  {"Name":"Belt","Files":{"chara/belt.mdl":"belt.mdl"}},
                  {"Name":"Gloves","Files":{"chara/gloves.mdl":"gloves.mdl"}}]}
                """,
        };
        Assert.Equal(["chara/gloves.mdl"], ModFileResolver.Resolve(Names(mod), Folder(mod), Opt()).Files.Keys);
    }

    [Fact]
    public void Higher_priority_group_wins_a_conflict()
    {
        var mod = new Dictionary<string, string>
        {
            ["group_001_low.json"] = """{"Name":"Low","Type":"Single","Priority":5,"Options":[{"Name":"A","Files":{"chara/x.tex":"low.tex"}}]}""",
            ["group_002_high.json"] = """{"Name":"High","Type":"Single","Priority":1,"Options":[{"Name":"A","Files":{"chara/x.tex":"high.tex"}}]}""",
        };
        Assert.Equal("low.tex", ModFileResolver.Resolve(Names(mod), Folder(mod), Opt()).Files["chara/x.tex"]);
    }

    [Fact]
    public void Combining_group_uses_the_container_of_the_chosen_set()
    {
        var mod = new Dictionary<string, string>
        {
            ["group_001_combo.json"] = """
                {"Name":"Combo","Type":"Combining","Options":[{"Name":"A"},{"Name":"B"}],"Containers":[
                  {"Files":{"chara/x.tex":"none.tex"}},
                  {"Files":{"chara/x.tex":"a.tex"}},
                  {"Files":{"chara/x.tex":"b.tex"}},
                  {"Files":{"chara/x.tex":"ab.tex"}}]}
                """,
        };
        Assert.Equal("ab.tex", ModFileResolver.Resolve(Names(mod), Folder(mod), Opt(("Combo", ["A", "B"]))).Files["chara/x.tex"]);
        Assert.Equal("b.tex", ModFileResolver.Resolve(Names(mod), Folder(mod), Opt(("Combo", ["B"]))).Files["chara/x.tex"]);
    }

    [Fact]
    public void Paths_leaving_the_mod_folder_are_dropped()
    {
        var mod = new Dictionary<string, string>
        {
            ["default_mod.json"] = """{"Files":{"chara/a.tex":"..\\..\\secret.txt","chara/b.tex":"C:\\x.tex","chara/c.tex":"ok\\c.tex"}}""",
        };
        Assert.Equal(["chara/c.tex"], ModFileResolver.Resolve(Names(mod), Folder(mod), Opt()).Files.Keys);
    }

    [Fact]
    public void Broken_json_is_ignored()
    {
        var mod = new Dictionary<string, string>
        {
            ["default_mod.json"] = "{ nope",
            ["group_001_a.json"] = """{"Name":"A","Type":"Single","Options":[{"Name":"X","Files":{"chara/x.tex":"x.tex"}}]}""",
        };
        Assert.Equal(["chara/x.tex"], ModFileResolver.Resolve(Names(mod), Folder(mod), Opt()).Files.Keys);
    }

    [Fact]
    public void Penumbra_1_7_meta_json_is_read()
    {
        // Desde Penumbra 1.7 todo va en meta.json: DefaultData + Groups (en orden).
        var meta = """
            {"FileVersion":4,"Name":"Suit",
             "DefaultData":{"Version":4,"Files":{"chara/base.tex":"base.tex"},"FileSwaps":{"chara/s.tex":"chara/t.tex"}},
             "Groups":[
               {"Type":"Single","Name":"Chest","Options":[{"Name":"Small","Files":{"chara/x.mdl":"small.mdl"}},{"Name":"Big","Files":{"chara/x.mdl":"big.mdl"}}]},
               {"Type":"Imc","Name":"Bottom","Options":[{"Name":"A","AttributeMask":1}]},
               {"Type":"Multi","Name":"Extras","DefaultSettings":1,"Options":[{"Name":"Belt","Files":{"chara/belt.mdl":"belt.mdl"}}]}]}
            """;
        var mod = new Dictionary<string, string> { ["meta.json"] = meta, ["default_mod.json.bak"] = "{}" };
        var result = ModFileResolver.Resolve(Names(mod), Folder(mod), Opt(("Chest", ["Big"])));
        Assert.Equal("base.tex", result.Files["chara/base.tex"]);
        Assert.Equal("big.mdl", result.Files["chara/x.mdl"]);
        Assert.Equal("belt.mdl", result.Files["chara/belt.mdl"]);
        Assert.Equal("chara/t.tex", result.Swaps["chara/s.tex"]);
    }

    [Fact]
    public void Metadata_is_collected_and_the_later_option_wins()
    {
        // Ej.: "Eqdp" hace que otras razas usen el modelo de Hyur; sin esto se ven con la ropa normal.
        var meta = """
            {"FileVersion":4,
             "DefaultData":{"Manipulations":[{"Type":"Eqdp","Manipulation":{"Gender":"Female","Race":"Hrothgar","SetId":6268,"Slot":"Body","Entry":0}}]},
             "Groups":[{"Type":"Single","Name":"Fix","Options":[{"Name":"On","Manipulations":[
                {"Type":"Eqdp","Manipulation":{"Gender":"Female","Race":"Hrothgar","SetId":6268,"Slot":"Body","Entry":3}},
                {"Type":"Est","Manipulation":{"Gender":"Female","Race":"Midlander","SetId":6268,"Slot":"Body","Entry":622}}]}]}]}
            """;
        var mod = new Dictionary<string, string> { ["meta.json"] = meta };
        var result = ModFileResolver.Resolve(Names(mod), Folder(mod), Opt(("Fix", ["On"])));
        Assert.Equal(2, result.Meta.Count);
        Assert.Equal(3, result.Meta.Single(m => (string)m["Type"]! == "Eqdp")["Manipulation"]!["Entry"]!.Value<int>());
    }

    [Fact]
    public void Old_format_wins_when_default_mod_json_exists()
    {
        var mod = new Dictionary<string, string>
        {
            ["meta.json"] = """{"FileVersion":3,"Name":"Old"}""",
            ["default_mod.json"] = """{"Files":{"chara/a.tex":"a.tex"}}""",
        };
        Assert.Equal(["chara/a.tex"], ModFileResolver.Resolve(Names(mod), Folder(mod), Opt()).Files.Keys);
    }

    [Theory]
    [InlineData("chara/equipment/e0001/model/c0201e0001_top.mdl", true)]
    [InlineData("chara/human/c0201/obj/body/b0001/texture/x.tex", true)]
    [InlineData("chara/x/vfx/eff/a.avfx", true)]
    [InlineData("shader/sm5/shpk/character.shpk", false)]
    [InlineData("ui/icon/000000/000001.tex", false)]
    [InlineData("chara/../ui/x.tex", false)]
    [InlineData("chara/x.exe", false)]
    [InlineData("chara/x.shpk", false)]
    [InlineData("Chara/x.tex", false)]
    [InlineData("/chara/x.tex", false)]
    [InlineData("chara\\x.tex", false)]
    [InlineData("chara/x:y.tex", false)]
    public void Only_character_game_paths_are_allowed(string path, bool allowed) =>
        Assert.Equal(allowed, GamePaths.IsAllowed(path));
}
