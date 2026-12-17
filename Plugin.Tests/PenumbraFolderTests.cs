using DressUpWFriends.Plugin.Mods;

namespace DressUpWFriends.Plugin.Tests;

public class PenumbraFolderTests
{
    [Theory]
    [InlineData("Friends", "Friends")]
    [InlineData("  My mods  ", "My mods")]
    [InlineData("/Friends/DressUp/", "Friends/DressUp")]
    [InlineData("Friends//DressUp", "Friends/DressUp")]
    [InlineData("Friends / DressUp", "Friends/DressUp")]
    [InlineData("Friends\\DressUp", "Friends/DressUp")]
    public void Cleans_the_folder_name(string input, string expected) =>
        Assert.Equal(expected, PenumbraFolder.Clean(input));

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("///")]
    [InlineData(null)]
    public void Empty_goes_back_to_the_default(string? input) =>
        Assert.Equal(PenumbraFolder.Default, PenumbraFolder.Clean(input));

    [Fact]
    public void Very_long_names_are_cut() =>
        Assert.Equal(PenumbraFolder.MaxLength, PenumbraFolder.Clean(new string('a', 200)).Length);

    [Fact]
    public void Control_characters_are_removed() =>
        Assert.Equal("Friends", PenumbraFolder.Clean("Frie\nnds\t"));
}
