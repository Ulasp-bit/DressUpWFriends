using DressUpWFriends.Plugin.Windows;

namespace DressUpWFriends.Plugin.Tests;

public class ThemePresetsTests
{
    [Fact]
    public void Default_is_the_violet_terminal_palette()
    {
        Assert.Equal("Morado Cyberpunk", ThemePresets.Default.Name);
        Assert.Same(ThemePresets.Default, ThemePresets.All[0]);
    }

    [Fact]
    public void Includes_the_requested_colors()
    {
        var names = ThemePresets.All.Select(p => p.Name).ToList();
        Assert.Contains("Pastel Pink", names);
        Assert.Contains("Crimson", names);
        Assert.Contains("Forest", names);
        Assert.True(names.Count >= 6);
    }

    [Fact]
    public void Names_are_unique() =>
        Assert.Equal(ThemePresets.All.Count, ThemePresets.All.Select(p => p.Name).Distinct().Count());

    [Theory]
    [InlineData("Crimson", "Crimson")]
    [InlineData("crimson", "Crimson")]
    [InlineData("Does not exist", "Morado Cyberpunk")]
    [InlineData(null, "Morado Cyberpunk")]
    public void Finds_a_preset_by_name_or_falls_back(string? name, string expected) =>
        Assert.Equal(expected, ThemePresets.Get(name).Name);
}
