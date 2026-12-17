using System.IO.Compression;
using System.Text;
using DressUpWFriends.Plugin.Dressing;
using Newtonsoft.Json.Linq;

namespace DressUpWFriends.Plugin.Tests;

public class GlamourerShareTests
{
    private const string Json = """{"FileVersion":2,"Equipment":{"Body":{"ItemId":42}}}""";

    private static byte[] Gzip(byte[] data)
    {
        using var output = new MemoryStream();
        using (var zip = new GZipStream(output, CompressionMode.Compress)) zip.Write(data);
        return output.ToArray();
    }

    [Fact]
    public void Version_inside_the_compressed_data()
    {
        var bytes = Gzip([6, .. Encoding.UTF8.GetBytes(Json)]);
        Assert.Equal(42, GlamourerShare.Decode(Convert.ToBase64String(bytes))!["Equipment"]!["Body"]!["ItemId"]!.Value<int>());
    }

    [Fact]
    public void Version_before_the_compressed_data()
    {
        byte[] bytes = [6, .. Gzip(Encoding.UTF8.GetBytes(Json))];
        Assert.Equal(42, GlamourerShare.Decode(Convert.ToBase64String(bytes))!["Equipment"]!["Body"]!["ItemId"]!.Value<int>());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not base64!")]
    [InlineData("AAAA")]
    public void Garbage_gives_null(string? text) => Assert.Null(GlamourerShare.Decode(text));

    [Fact]
    public void A_compression_bomb_is_refused()
    {
        var bytes = Gzip([.. "{\"a\":\""u8, .. new byte[5 * 1024 * 1024], .. "\"}"u8]);
        Assert.Null(GlamourerShare.Decode(Convert.ToBase64String(bytes)));
    }
}
