using System.IO.Compression;
using System.Text;
using DressUpWFriends.Plugin.Ipc;
using DressUpWFriends.Plugin.Mods;
using Newtonsoft.Json.Linq;

namespace DressUpWFriends.Plugin.Tests;

public class ModMetaTests
{
    private static JObject Eqdp(int entry) => JObject.Parse(
        $$$"""{"Type":"Eqdp","Manipulation":{"Gender":"Female","Race":"Hrothgar","SetId":6268,"Slot":"Body","Entry":{{{entry}}}}}""");

    private static ModPack Pack(params JObject[] meta) =>
        new("dir", "Mod", new Dictionary<string, FileRef>(), new Dictionary<string, string>(), meta);

    [Fact]
    public void Metadata_survives_the_trip()
    {
        var back = ModPack.FromJson(Pack(Eqdp(0)).ToJson())!;
        Assert.True(JToken.DeepEquals(Eqdp(0), back.Manipulations.Single()));
        Assert.False(back.IsEmpty);
    }

    [Fact]
    public void A_pack_from_an_older_version_has_no_metadata()
    {
        var json = Pack().ToJson();
        json.Remove("meta");
        Assert.Empty(ModPack.FromJson(json)!.Manipulations);
    }

    [Theory]
    [InlineData("""{"Type":"Something","Manipulation":{}}""")]
    [InlineData("""{"Type":"Eqdp"}""")]
    [InlineData("""{"Type":"Eqdp","Manipulation":{},"Extra":1}""")]
    [InlineData("""{"Type":5,"Manipulation":{}}""")]
    public void Odd_metadata_rejects_the_pack(string bad)
    {
        var json = Pack().ToJson();
        json["meta"] = new JArray(JToken.Parse(bad));
        Assert.Null(ModPack.FromJson(json));
    }

    [Fact]
    public void Huge_metadata_rejects_the_pack()
    {
        var json = Pack().ToJson();
        json["meta"] = new JArray(JObject.Parse($$$"""{"Type":"Eqdp","Manipulation":{"X":"{{{new string('a', 2000)}}}"}}"""));
        Assert.Null(ModPack.FromJson(json));
    }

    [Fact]
    public void Penumbra_text_is_version_0_json()
    {
        var text = PenumbraIpc.ManipString([Eqdp(0)]);
        using var zip = new GZipStream(new MemoryStream(Convert.FromBase64String(text)), CompressionMode.Decompress);
        using var data = new MemoryStream();
        zip.CopyTo(data);
        var bytes = data.ToArray();
        Assert.Equal(0, bytes[0]);
        Assert.True(JToken.DeepEquals(new JArray(Eqdp(0)), JArray.Parse(Encoding.UTF8.GetString(bytes, 1, bytes.Length - 1))));
    }

    [Fact]
    public void No_metadata_is_an_empty_text() => Assert.Equal("", PenumbraIpc.ManipString([]));
}