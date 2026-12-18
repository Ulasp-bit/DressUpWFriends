using System.Numerics;
using DressUpWFriends.Plugin.Dressing;
using Newtonsoft.Json.Linq;

namespace DressUpWFriends.Plugin.Tests;

// Los botones de cada hueso, como en Customize+: volver al valor de antes, a neutro (por modo) y
// propagar el cambio a los huesos hijos.
public class BoneButtonsTests
{
    private const string Profile = """
        {"Bones":{"j_kao":{"Translation":{"X":0,"Y":0.2,"Z":0},"Rotation":{"X":0,"Y":0,"Z":0},"Scaling":{"X":1.1,"Y":1.1,"Z":1.1},"PropagateScale":true}}}
        """;

    [Fact]
    public void Original_is_the_value_before_any_change()
    {
        var edit = BodyEdit.FromProfile(Profile);
        edit.Set("j_kao", BoneTransform.Identity, mirror: false);
        Assert.Equal(new Vector3(1.1f), edit.Original("j_kao").Scaling);
        Assert.Equal(BoneTransform.Identity, edit.Original("j_mune_l"));
    }

    [Fact]
    public void Only_one_attribute_goes_back_to_default()
    {
        var value = new BoneTransform(new Vector3(1), new Vector3(10), new Vector3(2));
        Assert.Equal(value with { Scaling = Vector3.One }, value.WithAttribute(BoneAttribute.Scale, BoneTransform.Identity));
        Assert.Equal(value with { Rotation = Vector3.Zero }, value.WithAttribute(BoneAttribute.Rotation, BoneTransform.Identity));
        Assert.Equal(value with { Translation = Vector3.Zero }, value.WithAttribute(BoneAttribute.Position, BoneTransform.Identity));
    }

    [Fact]
    public void Propagate_is_read_and_written_per_attribute()
    {
        var edit = BodyEdit.FromProfile(Profile);
        Assert.True(edit.Propagates("j_kao", BoneAttribute.Scale));
        Assert.False(edit.Propagates("j_kao", BoneAttribute.Rotation));

        edit.SetPropagate("j_kao", BoneAttribute.Rotation, true, mirror: false);
        Assert.True(edit.Propagates("j_kao", BoneAttribute.Rotation));
        Assert.True(edit.IsChanged("j_kao"));
        var json = JObject.Parse(edit.ToJson());
        Assert.True(json["Bones"]!["j_kao"]!["PropagateRotation"]!.Value<bool>());

        edit.SetPropagate("j_kao", BoneAttribute.Rotation, false, mirror: false);
        Assert.False(edit.IsChanged("j_kao"));
    }

    [Fact]
    public void Propagate_follows_the_mirror()
    {
        var edit = BodyEdit.FromProfile(null);
        edit.SetPropagate("j_ude_a_l", BoneAttribute.Scale, true, mirror: true);
        Assert.True(edit.Propagates("j_ude_a_r", BoneAttribute.Scale));
        Assert.True(edit.IsChanged("j_ude_a_r"));
    }

    [Fact]
    public void Reset_also_brings_back_propagate()
    {
        var edit = BodyEdit.FromProfile(Profile);
        edit.SetPropagate("j_kao", BoneAttribute.Scale, false, mirror: false);
        edit.Reset("j_kao", mirror: false);
        Assert.True(edit.Propagates("j_kao", BoneAttribute.Scale));
    }
}
