using DressUpWFriends.Plugin.Dressing;

namespace DressUpWFriends.Plugin.Tests;

public class ModOptionsTests
{
    private static readonly ModOptionGroup Color = new("Color", ["Red", "Blue", "Black"], IsSingle: true);
    private static readonly ModOptionGroup Extras = new("Extras", ["Belt", "Gloves", "Cape"], IsSingle: false);

    private static ModOptionSelection Make(Dictionary<string, List<string>>? current = null) =>
        new([Color, Extras], current ?? []);

    [Fact]
    public void Starts_from_the_players_current_settings()
    {
        var s = Make(new() { ["Color"] = ["Blue"], ["Extras"] = ["Belt", "Cape"] });
        Assert.Equal(["Blue"], s.Selected("Color"));
        Assert.Equal(["Belt", "Cape"], s.Selected("Extras"));
    }

    [Fact]
    public void Single_groups_without_a_choice_use_the_first_option()
    {
        var s = Make();
        Assert.Equal(["Red"], s.Selected("Color"));
        Assert.Empty(s.Selected("Extras"));
    }

    [Fact]
    public void Unknown_groups_and_options_are_dropped()
    {
        var s = Make(new() { ["Color"] = ["Purple"], ["Extras"] = ["Belt", "Hat"], ["Old"] = ["X"] });
        Assert.Equal(["Red"], s.Selected("Color"));
        Assert.Equal(["Belt"], s.Selected("Extras"));
        Assert.False(s.ToSettings().ContainsKey("Old"));
    }

    [Fact]
    public void Selecting_in_a_single_group_replaces_the_choice()
    {
        var s = Make();
        s.Select("Color", "Black");
        Assert.Equal(["Black"], s.Selected("Color"));
    }

    [Fact]
    public void Multi_groups_toggle_options_and_keep_mod_order()
    {
        var s = Make();
        s.Toggle("Extras", "Cape", true);
        s.Toggle("Extras", "Belt", true);
        s.Toggle("Extras", "Belt", true); // dos veces no duplica
        Assert.Equal(["Belt", "Cape"], s.Selected("Extras"));

        s.Toggle("Extras", "Belt", false);
        Assert.Equal(["Cape"], s.Selected("Extras"));
    }

    [Fact]
    public void Invalid_changes_are_ignored()
    {
        var s = Make();
        s.Select("Color", "Purple");
        s.Select("Extras", "Belt");          // no es de "elige uno"
        s.Toggle("Color", "Blue", true);     // no es de "varios"
        s.Toggle("Nope", "X", true);
        Assert.Equal(["Red"], s.Selected("Color"));
        Assert.Empty(s.Selected("Extras"));
    }

    [Fact]
    public void Settings_include_every_group()
    {
        var settings = Make().ToSettings();
        Assert.Equal(["Red"], settings["Color"]);
        Assert.Empty(settings["Extras"]);
    }
}
