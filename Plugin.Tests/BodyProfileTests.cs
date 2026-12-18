using DressUpWFriends.Plugin.Dressing;
using Newtonsoft.Json.Linq;

namespace DressUpWFriends.Plugin.Tests;

public class BodyProfileTests
{
    private static JObject Root(string json) => (JObject)JObject.Parse(json)["Bones"]![BodyProfile.RootBone]!;

    private static float[] Vec(JToken v) => [v["X"]!.Value<float>(), v["Y"]!.Value<float>(), v["Z"]!.Value<float>()];

    [Fact]
    public void Without_a_profile_creates_a_neutral_root_bone_with_the_size()
    {
        var root = Root(BodyProfile.WithOverallScale(null, 1.2f));

        Assert.Equal([1.2f, 1.2f, 1.2f], Vec(root["Scaling"]!));
        Assert.Equal([0f, 0f, 0f], Vec(root["Translation"]!));
        Assert.Equal([0f, 0f, 0f], Vec(root["Rotation"]!));
        Assert.Equal([1f, 1f, 1f], Vec(root["ChildScaling"]!));
    }

    [Fact]
    public void Multiplies_the_profile_root_and_keeps_every_other_bone()
    {
        const string profile = """
            {"Bones":{
              "n_root":{"Translation":{"X":0,"Y":0.1,"Z":0},"Rotation":{"X":0,"Y":0,"Z":0},"Scaling":{"X":1,"Y":1.1,"Z":1},"ChildScaling":{"X":1,"Y":1,"Z":1}},
              "j_kao":{"Translation":{"X":0,"Y":0,"Z":0},"Rotation":{"X":0,"Y":0,"Z":0},"Scaling":{"X":0.9,"Y":0.9,"Z":0.9},"ChildScaling":{"X":1,"Y":1,"Z":1}}
            }}
            """;
        var result = JObject.Parse(BodyProfile.WithOverallScale(profile, 1.2f));

        var root = (JObject)result["Bones"]!["n_root"]!;
        Assert.Equal(1.2f, Vec(root["Scaling"]!)[0], 4);
        Assert.Equal(1.32f, Vec(root["Scaling"]!)[1], 4);
        Assert.Equal(0.1f, Vec(root["Translation"]!)[1], 4); // lo demás del hueso se conserva
        Assert.Equal(0.9f, Vec(result["Bones"]!["j_kao"]!["Scaling"]!)[0], 4);
    }

    [Theory]
    [InlineData(3f, BodyProfile.MaxScale)]
    [InlineData(0.1f, BodyProfile.MinScale)]
    public void Keeps_the_size_within_limits(float asked, float expected) =>
        Assert.Equal(expected, Vec(Root(BodyProfile.WithOverallScale(null, asked))["Scaling"]!)[0], 4);

    [Fact]
    public void A_broken_size_means_normal_size() =>
        Assert.Null(JObject.Parse(BodyProfile.WithOverallScale(null, float.NaN))["Bones"]!["n_root"]);

    [Theory]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("{\"Bones\":5}")]
    public void A_broken_profile_is_treated_as_empty(string broken) =>
        Assert.Equal([1.1f, 1.1f, 1.1f], Vec(Root(BodyProfile.WithOverallScale(broken, 1.1f))["Scaling"]!));

    [Fact]
    public void At_normal_size_the_root_bone_is_not_added()
    {
        // Si C+ toca n_root, SimpleHeels deja de funcionar en ese personaje: solo se agrega si hace falta.
        var json = BodyProfile.WithOverallScale("""{"Bones":{"j_kao":{"Scaling":{"X":2,"Y":2,"Z":2}}}}""", 1f);
        Assert.Null(JObject.Parse(json)["Bones"]!["n_root"]);
        Assert.NotNull(JObject.Parse(json)["Bones"]!["j_kao"]);
    }

    [Fact]
    public void A_root_bone_that_was_already_there_is_kept()
    {
        var json = BodyProfile.WithOverallScale("""{"Bones":{"n_root":{"Scaling":{"X":1.2,"Y":1.2,"Z":1.2}}}}""", 1f);
        Assert.Equal(1.2f, JObject.Parse(json)["Bones"]!["n_root"]!["Scaling"]!["X"]!.Value<float>(), 3);
    }

    [Fact]
    public void Template_for_Customize_plus_import()
    {
        const string profile = """{"Bones":{"n_hara":{"Translation":{"X":0,"Y":0.1,"Z":0},"Rotation":{"X":0,"Y":0,"Z":0},"Scaling":{"X":1.5,"Y":1.5,"Z":1.5},"PropagateScale":true,"Extra":5}}}""";

        var bytes = Convert.FromBase64String(BodyProfile.ToTemplateClipboard(profile, "Look"));
        using var zip = new System.IO.Compression.GZipStream(new MemoryStream(bytes), System.IO.Compression.CompressionMode.Decompress);
        using var data = new MemoryStream();
        zip.CopyTo(data);
        var raw = data.ToArray();

        Assert.Equal(BodyProfile.TemplateVersion, raw[0]);
        var template = JObject.Parse(System.Text.Encoding.UTF8.GetString(raw, 1, raw.Length - 1));
        Assert.Equal(7, (int)template["Version"]!);
        Assert.Equal("Look", (string?)template["Name"]);
        var bone = (JObject)template["Bones"]!["n_hara"]!;
        Assert.Equal(1.5f, bone["Scaling"]!["Y"]!.Value<float>(), 3);
        Assert.True((bool)bone["PropagateScale"]!);
        Assert.Null(bone["Extra"]);
    }

    [Theory]
    [InlineData(1.003f, 1f)]   // el deslizador dice "100%": es tu tamaño normal (así se quita el perfil temporal)
    [InlineData(0.996f, 1f)]
    [InlineData(1.02f, 1.02f)]
    [InlineData(0.2f, BodyProfile.MinScale)]
    [InlineData(float.NaN, 1f)]
    public void Scale_that_shows_as_100_percent_is_exactly_normal(float input, float expected) =>
        Assert.Equal(expected, BodyProfile.ClampScale(input));

    // C+ cambia el tamaño del personaje entero solo mientras la raíz está escalada, y no lo devuelve
    // al quitarla: hay que saber cuándo un perfil lo escala para redibujar al personaje después.
    [Theory]
    [InlineData(null, false)]
    [InlineData("""{"Bones":{}}""", false)]
    [InlineData("""{"Bones":{"n_root":{"Scaling":{"X":1,"Y":1,"Z":1}}}}""", false)]
    [InlineData("""{"Bones":{"n_root":{"Scaling":{"X":0,"Y":0,"Z":0}}}}""", false)]
    [InlineData("""{"Bones":{"n_root":{"Scaling":{"X":1.2,"Y":1.2,"Z":1.2}}}}""", true)]
    [InlineData("""{"Bones":{"n_root":{"Scaling":{"X":1,"Y":0.9,"Z":1}}}}""", true)]
    [InlineData("""{"Bones":{"j_kosi":{"Scaling":{"X":2,"Y":2,"Z":2}}}}""", false)]
    [InlineData("not json", false)]
    public void Knows_when_a_profile_changes_the_whole_body_size(string? json, bool expected) =>
        Assert.Equal(expected, BodyProfile.ScalesWholeBody(json));

    [Fact]
    public void Overall_size_other_than_100_percent_scales_the_whole_body()
    {
        Assert.True(BodyProfile.ScalesWholeBody(BodyProfile.WithOverallScale(null, 1.3f)));
        Assert.False(BodyProfile.ScalesWholeBody(BodyProfile.WithOverallScale(null, 1f)));
    }
}
