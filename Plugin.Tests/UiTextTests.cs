using DressUpWFriends.Plugin.Ipc;
using DressUpWFriends.Plugin.Network;
using DressUpWFriends.Plugin.Windows;

namespace DressUpWFriends.Plugin.Tests;

public class UiTextTests
{
    [Fact]
    public void All_plugins_ready() =>
        Assert.Equal((true, "All required plugins are ready."),
            UiText.StatusSummary([new("Glamourer", true, "1.0", null), new("Penumbra", true, "5.0", null)]));

    [Fact]
    public void Missing_plugins_are_named() =>
        Assert.Equal((false, "Missing: Glamourer, Customize+"), UiText.StatusSummary(
            [new("Glamourer", false, "", "Not installed"), new("Penumbra", true, "5.0", null), new("Customize+", false, "", "x")]));

    [Fact]
    public void Message_fades_after_four_seconds()
    {
        var t = new DateTime(2026, 1, 1);
        Assert.Equal(1f, UiText.MessageAlpha(t, t.AddSeconds(3.9)));
        Assert.Equal(0.5f, UiText.MessageAlpha(t, t.AddSeconds(5)), 3);
        Assert.Equal(0f, UiText.MessageAlpha(t, t.AddSeconds(7)));
    }

    [Fact]
    public void Message_time_can_be_changed()
    {
        var t = new DateTime(2026, 1, 1);
        Assert.Equal(1f, UiText.MessageAlpha(t, t.AddSeconds(7.9), seconds: 10));
        Assert.Equal(0.5f, UiText.MessageAlpha(t, t.AddSeconds(9), seconds: 10), 3);
        Assert.Equal(0f, UiText.MessageAlpha(t, t.AddSeconds(10), seconds: 10));
        // Muy corto: al menos 1 s completo antes de desvanecerse.
        Assert.Equal(1f, UiText.MessageAlpha(t, t.AddSeconds(0.9), seconds: 1));
    }

    [Fact]
    public void Message_not_shown_yet_stays_fully_visible() =>
        Assert.Equal(1f, UiText.MessageAlpha(null, new DateTime(2026, 1, 1)));

    [Fact]
    public void Allows_lists_permissions_in_order()
    {
        Assert.Equal("gear, mods", UiText.Allows(new Permissions { Gear = true, Dyes = false, Mods = true, Body = false }));
        Assert.Equal("nothing", UiText.Allows(new Permissions { Gear = false, Dyes = false, Mods = false, Body = false }));
    }
}
