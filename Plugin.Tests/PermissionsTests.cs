using DressUpWFriends.Plugin.Network;
using Newtonsoft.Json.Linq;

namespace DressUpWFriends.Plugin.Tests;

public class PermissionsTests
{
    [Theory]
    [InlineData(PartnerOps.Dress, "Gear")]
    [InlineData(PartnerOps.DressWithMod, "Mods")]
    [InlineData(PartnerOps.ModOptions, "Mods")]
    [InlineData(PartnerOps.SetAdvancedDyes, "Dyes")]
    [InlineData(PartnerOps.ResetAdvancedDyes, "Dyes")]
    [InlineData(PartnerOps.SetBody, "Body")]
    [InlineData(PartnerOps.ResetBody, "Body")]
    public void Each_change_needs_its_permission(string op, string permission)
    {
        var none = new Permissions { Gear = false, Dyes = false, Mods = false, Body = false };
        Assert.False(none.Allows(op));

        var only = new Permissions
        {
            Gear = permission == "Gear", Dyes = permission == "Dyes", Mods = permission == "Mods", Body = permission == "Body",
        };
        Assert.True(only.Allows(op));
    }

    [Fact]
    public void Reverting_is_always_allowed_and_unknown_orders_never()
    {
        var none = new Permissions { Gear = false, Dyes = false, Mods = false, Body = false };
        Assert.True(none.Allows(PartnerOps.RevertAll));
        Assert.False(Permissions.All.Allows("DeleteEverything"));
        Assert.False(Permissions.All.Allows(""));
    }

    [Fact]
    public void Dyes_with_the_item_need_gear_and_changing_dyes_on_the_worn_item_needs_dyes()
    {
        var dyesOnly = new Permissions { Gear = false, Dyes = true, Mods = false, Body = false };
        Assert.True(dyesOnly.Allows(PartnerOps.Dye));
        Assert.False(dyesOnly.Allows(PartnerOps.Dress));
    }

    [Fact]
    public void Round_trips_as_json()
    {
        var p = new Permissions { Gear = true, Dyes = false, Mods = true, Body = false };
        Assert.Equal(p, Permissions.FromJson(p.ToJson()));
        Assert.Equal(Permissions.None, Permissions.FromJson(new JObject { ["gear"] = "yes" })); // basura = nada
    }
}
