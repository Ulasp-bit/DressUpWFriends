using DressUpWFriends.Plugin.Mods;
using Newtonsoft.Json.Linq;

namespace DressUpWFriends.Plugin.Tests;

public class ModPackTests
{
    private static readonly string HashA = new('A', 64);

    private static ModPack Pack() => new("My Mod", "My Mod",
        new Dictionary<string, FileRef> { ["chara/equipment/e0001/model/c0201e0001_top.mdl"] = new(HashA, 1234) },
        new Dictionary<string, string> { ["chara/a.tex"] = "chara/b.tex" });

    [Fact]
    public void Round_trip()
    {
        var back = ModPack.FromJson(Pack().ToJson())!;
        Assert.Equal("My Mod", back.Directory);
        Assert.Equal(new FileRef(HashA, 1234), back.Files["chara/equipment/e0001/model/c0201e0001_top.mdl"]);
        Assert.Equal("chara/b.tex", back.Swaps["chara/a.tex"]);
    }

    [Fact]
    public void Paths_outside_character_files_are_rejected()
    {
        var json = Pack().ToJson();
        json["files"]!["ui/uld/x.tex"] = new JArray(HashA, 1);
        Assert.Null(ModPack.FromJson(json));
    }

    [Fact]
    public void Swaps_to_non_character_files_are_rejected()
    {
        var json = Pack().ToJson();
        json["swaps"]!["chara/a.tex"] = "shader/sm5/shpk/x.shpk";
        Assert.Null(ModPack.FromJson(json));
    }

    [Theory]
    [InlineData("abc")]
    [InlineData("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")] // minúsculas
    [InlineData("../../../../../../../../../../../../../../../../../../../../../x")]
    public void Bad_hashes_are_rejected(string hash)
    {
        var json = Pack().ToJson();
        json["files"]!["chara/equipment/e0001/model/c0201e0001_top.mdl"] = new JArray(hash, 1);
        Assert.Null(ModPack.FromJson(json));
    }

    [Fact]
    public void Too_big_files_are_rejected()
    {
        var json = Pack().ToJson();
        json["files"]!["chara/equipment/e0001/model/c0201e0001_top.mdl"] = new JArray(HashA, ModPack.MaxFileBytes + 1);
        Assert.Null(ModPack.FromJson(json));
        json["files"]!["chara/equipment/e0001/model/c0201e0001_top.mdl"] = new JArray(HashA, -1);
        Assert.Null(ModPack.FromJson(json));
    }

    [Fact]
    public void Too_many_files_are_rejected()
    {
        var json = Pack().ToJson();
        var files = (JObject)json["files"]!;
        for (var i = 0; i < ModPack.MaxFiles; i++) files[$"chara/x/{i}.tex"] = new JArray(HashA, 1);
        Assert.Null(ModPack.FromJson(json));
    }

    [Fact]
    public void Missing_parts_are_rejected()
    {
        Assert.Null(ModPack.FromJson(null));
        Assert.Null(ModPack.FromJson(new JObject { ["dir"] = "x", ["name"] = "x" }));
        Assert.Null(ModPack.FromJson(new JArray()));
    }

    [Fact]
    public void A_mod_order_carries_its_pack()
    {
        var op = new Network.ModOp(Dressing.EquipSlot.Body, "My Mod", "My Mod", 42, 1, 2, null, false, Pack());
        var back = (Network.ModOp)Network.PartnerOpCodec.Decode(Network.PartnerOpCodec.Encode(op))!;
        Assert.Equal(new FileRef(HashA, 1234), back.Pack!.Files["chara/equipment/e0001/model/c0201e0001_top.mdl"]);
    }

    [Fact]
    public void A_mod_order_with_a_bad_pack_is_dropped()
    {
        var json = Network.PartnerOpCodec.Encode(new Network.ModOp(Dressing.EquipSlot.Body, "My Mod", "My Mod", 42, 1, 2, null, false, Pack()));
        json["pack"]!["files"]!["ui/x.tex"] = new JArray(HashA, 1);
        Assert.Null(Network.PartnerOpCodec.Decode(json));

        json = Network.PartnerOpCodec.Encode(new Network.ModOp(Dressing.EquipSlot.Body, "Other", "Other", 42, 1, 2, null, false, Pack()));
        Assert.Null(Network.PartnerOpCodec.Decode(json)); // el paquete es de otro mod
    }
}