using DressUpWFriends.Plugin.Mods;

namespace DressUpWFriends.Plugin.Tests;

public class ModFingerprintsTests
{
    [Fact]
    public void A_mod_both_have_is_found_whatever_the_casing()
    {
        var mine = ModFingerprints.Make(["Kitty Vibe Outfit ♥", "Cute Top"]);
        var back = ModFingerprints.FromJson(mine.ToJson())!;

        Assert.True(back.Has("kitty vibe outfit ♥"));
        Assert.True(back.Has(" Cute Top "));
        Assert.False(back.Has("Something Else"));
    }

    [Fact]
    public void The_names_themselves_never_travel()
    {
        var json = ModFingerprints.Make(["Kitty Vibe Outfit"]).ToJson().ToString();
        Assert.DoesNotContain("Kitty", json, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Each_list_uses_its_own_salt()
    {
        var a = ModFingerprints.Make(["Cute Top"]).ToJson();
        var b = ModFingerprints.Make(["Cute Top"]).ToJson();
        Assert.NotEqual(a["names"]![0]!.ToString(), b["names"]![0]!.ToString());
    }

    [Fact]
    public void Bad_lists_are_rejected()
    {
        var json = ModFingerprints.Make(["Cute Top"]).ToJson();
        json["salt"] = "nope";
        Assert.Null(ModFingerprints.FromJson(json));
        Assert.Null(ModFingerprints.FromJson(new Newtonsoft.Json.Linq.JObject()));
    }
}
