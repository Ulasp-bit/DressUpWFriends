using DressUpWFriends.Plugin.Mods;

namespace DressUpWFriends.Plugin.Tests;

public class ModRestoreTests
{
    private static EnabledMod Mod(int priority, params (string Group, string[] Options)[] settings) =>
        new(priority, settings.ToDictionary(s => s.Group, s => (IReadOnlyList<string>)s.Options));

    [Fact]
    public void Mods_that_were_on_before_and_are_off_now_come_back_with_their_settings()
    {
        var before = new Dictionary<string, EnabledMod>
        {
            ["Lost Top"] = Mod(5, ("Color", ["Red"])),
            ["Still On"] = Mod(0),
        };
        var now = new Dictionary<string, EnabledMod> { ["Still On"] = Mod(0), ["New One"] = Mod(1) };

        var lost = ModRestore.Lost(before, now);

        var (directory, mod) = Assert.Single(lost);
        Assert.Equal("Lost Top", directory);
        Assert.Equal(5, mod.Priority);
        Assert.Equal(["Red"], mod.Settings["Color"]);
    }

    [Fact]
    public void Nothing_to_bring_back_without_a_list_from_before() =>
        Assert.Empty(ModRestore.Lost(null, new Dictionary<string, EnabledMod>()));
}
