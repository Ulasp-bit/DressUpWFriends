using System.Numerics;
using DressUpWFriends.Plugin.Dressing;
using DressUpWFriends.Plugin.Network;
using Newtonsoft.Json.Linq;

namespace DressUpWFriends.Plugin.Tests;

public class PartnerOpCodecTests
{
    private static T RoundTrip<T>(T op) where T : PartnerOp
    {
        // Por la red viaja como texto: lo convertimos ida y vuelta como pasaría de verdad.
        var json = JObject.Parse(PartnerOpCodec.Encode(op).ToString());
        return Assert.IsType<T>(PartnerOpCodec.Decode(json));
    }

    [Fact]
    public void Dress_and_dye_round_trip()
    {
        var dress = new DressOp(EquipSlot.Legs, 123456, 5, 0, DyeOnly: false);
        Assert.Equal(dress, RoundTrip(dress));
        Assert.Equal(PartnerOps.Dress, PartnerOpCodec.OpName(dress));

        var dye = dress with { DyeOnly = true };
        Assert.Equal(dye, RoundTrip(dye));
        Assert.Equal(PartnerOps.Dye, PartnerOpCodec.OpName(dye));
    }

    [Fact]
    public void Mods_round_trip_with_their_options()
    {
        var op = new ModOp(EquipSlot.Body, "Cool Mod", "Cool Mod v2", 42, 1, 2,
            new Dictionary<string, IReadOnlyList<string>> { ["Color"] = ["Red"], ["Extras"] = ["Bow", "Belt"] }, OptionsOnly: false);
        var back = RoundTrip(op);
        Assert.Equal(op.Directory, back.Directory);
        Assert.Equal(op.ItemId, back.ItemId);
        Assert.Equal(["Bow", "Belt"], back.Options!["Extras"]);
        Assert.Equal(PartnerOps.DressWithMod, PartnerOpCodec.OpName(op));
        Assert.Equal(PartnerOps.ModOptions, PartnerOpCodec.OpName(op with { OptionsOnly = true }));
    }

    [Fact]
    public void Advanced_dyes_round_trip()
    {
        var row = new MaterialRow(EquipSlot.Body, 1, 3);
        var values = new RowValues(new Vector3(1, 0.5f, 0), new Vector3(0.2f), Vector3.Zero, 0.4f, float.NaN);
        var back = RoundTrip(new AdvancedDyesOp(new Dictionary<MaterialRow, RowValues> { [row] = values }, Legacy: false));
        Assert.Equal(values.Diffuse, back.Rows[row].Diffuse);
        Assert.Equal(0.4f, back.Rows[row].Roughness);
        Assert.True(float.IsNaN(back.Rows[row].Metalness));

        var reset = RoundTrip(new ResetDyesOp([row]));
        Assert.Equal([row], reset.Rows);
    }

    [Fact]
    public void Body_and_revert_round_trip()
    {
        Assert.Equal("{\"Bones\":{}}", RoundTrip(new BodyOp("{\"Bones\":{}}")).ProfileJson);
        Assert.Null(RoundTrip(new BodyOp(null)).ProfileJson);
        Assert.Equal(PartnerOps.ResetBody, PartnerOpCodec.OpName(new BodyOp(null)));
        RoundTrip(new RevertOp());
    }

    [Theory]
    [InlineData("""{"op":"dress","slot":"Nope","item":1,"dye1":0,"dye2":0}""")]
    [InlineData("""{"op":"dress","slot":"Body","item":-1,"dye1":0,"dye2":0}""")]
    [InlineData("""{"op":"dress","slot":"Body","item":1,"dye1":300,"dye2":0}""")]
    [InlineData("""{"op":"dress","slot":"Body","item":"x","dye1":0,"dye2":0}""")]
    [InlineData("""{"op":"setAdvancedDyes","legacy":false,"rows":[{"key":"ZZ","d":[1,1,1],"s":[1,1,1],"e":[0,0,0]}]}""")]
    [InlineData("""{"op":"setAdvancedDyes","legacy":false,"rows":[{"key":"01010103","d":[1,1],"s":[1,1,1],"e":[0,0,0]}]}""")]
    [InlineData("""{"op":"setAdvancedDyes","legacy":false,"rows":[{"key":"01010103","d":[1e30,1,1],"s":[1,1,1],"e":[0,0,0]}]}""")]
    [InlineData("""{"op":"dressWithMod","slot":"Body","dir":"","name":"x","item":1,"dye1":0,"dye2":0}""")]
    [InlineData("""{"op":"setBody","profile":5}""")]
    [InlineData("""{"op":"deleteEverything"}""")]
    [InlineData("""{}""")]
    public void Invalid_orders_are_dropped(string json) => Assert.Null(PartnerOpCodec.Decode(JObject.Parse(json)));

    [Fact]
    public void Oversized_orders_are_dropped()
    {
        var huge = new string('a', PartnerOpCodec.MaxProfileChars + 1);
        Assert.Null(PartnerOpCodec.Decode(new JObject { ["op"] = "setBody", ["profile"] = huge }));

        var rows = new JArray(Enumerable.Range(0, PartnerOpCodec.MaxRows + 1).Select(_ =>
            new JObject { ["key"] = "01010103", ["d"] = new JArray(1, 1, 1), ["s"] = new JArray(1, 1, 1), ["e"] = new JArray(0, 0, 0) }));
        Assert.Null(PartnerOpCodec.Decode(new JObject { ["op"] = "setAdvancedDyes", ["legacy"] = false, ["rows"] = rows }));
    }

    [Fact]
    public void Prefer_mod_round_trips_and_needs_the_mods_permission()
    {
        var json = PartnerOpCodec.Encode(new PreferModOp("Dress Dir", "Dress"));
        var op = Assert.IsType<PreferModOp>(PartnerOpCodec.Decode(json));
        Assert.Equal(("Dress Dir", "Dress"), (op.Directory, op.Name));

        Assert.True(new Permissions { Gear = false, Dyes = false, Mods = true, Body = false }.Allows(PartnerOps.PreferMod));
        Assert.False(new Permissions { Gear = true, Dyes = true, Mods = false, Body = true }.Allows(PartnerOps.PreferMod));
        Assert.Null(PartnerOpCodec.Decode(new JObject { ["op"] = "preferMod", ["name"] = "x" }));
    }
}