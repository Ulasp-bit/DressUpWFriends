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

    private static float Light(System.Numerics.Vector4 c) => 0.2126f * c.X + 0.7152f * c.Y + 0.0722f * c.Z;

    [Fact]
    public void Pastel_pink_is_a_light_theme()
    {
        var pink = ThemePresets.Get("Pastel Pink");
        Assert.True(Light(pink.Background) > 0.85f, "white-ish background");
        Assert.True(Light(pink.Text) < 0.3f, "dark text on it");
        Assert.True(Light(pink.Warn) < 0.6f, "warnings stay readable on white");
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
