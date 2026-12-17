using System.Numerics;
using DressUpWFriends.Plugin.Dressing;
using Newtonsoft.Json.Linq;

namespace DressUpWFriends.Plugin.Tests;

public class BodyEditTests
{
    private const string Profile = """
        {"Bones":{
          "j_kao":{"Translation":{"X":0,"Y":0,"Z":0},"Rotation":{"X":0,"Y":0,"Z":0},"Scaling":{"X":1.1,"Y":1.1,"Z":1.1},
                   "ChildScaling":{"X":0.5,"Y":0.5,"Z":0.5},"ChildScaleIndependent":true}
        }}
        """;

    private static readonly BoneTransform Head = new(new Vector3(0, 0.1f, 0), Vector3.Zero, new Vector3(1.3f));

    [Fact]
    public void Unknown_or_missing_bones_are_neutral()
    {
        var edit = BodyEdit.FromProfile(null);
        Assert.Equal(BoneTransform.Identity, edit.Get("j_kao"));
        Assert.Equal(BoneTransform.Identity, BodyEdit.FromProfile("not json").Get("j_kao"));
    }

    [Fact]
    public void Reads_the_profile_values()
    {
        var edit = BodyEdit.FromProfile(Profile);
        Assert.Equal(new Vector3(1.1f), edit.Get("j_kao").Scaling);
        Assert.False(edit.IsChanged("j_kao"));
    }

    [Fact]
    public void Setting_a_bone_keeps_its_other_fields_and_the_other_bones()
    {
        var edit = BodyEdit.FromProfile(Profile);
        edit.Set("j_kubi", Head, mirror: false);
        edit.Set("j_kao", Head, mirror: false);

        var bones = JObject.Parse(edit.ToJson())["Bones"]!;
        Assert.Equal(1.3f, bones["j_kao"]!["Scaling"]!["X"]!.Value<float>(), 4);
        Assert.True(bones["j_kao"]!["ChildScaleIndependent"]!.Value<bool>());
        Assert.Equal(0.5f, bones["j_kao"]!["ChildScaling"]!["Y"]!.Value<float>(), 4);
        Assert.Equal(1f, bones["j_kubi"]!["ChildScaling"]!["Y"]!.Value<float>(), 4); // hueso nuevo: neutro
        Assert.True(edit.IsChanged("j_kao"));
        Assert.Equal(Head, BodyEdit.FromProfile(edit.ToJson()).Get("j_kao"));
    }

    [Fact]
    public void Mirror_reflects_onto_the_other_side_like_customize_plus()
    {
        var edit = BodyEdit.FromProfile(null);
        edit.Set("j_mune_l", new BoneTransform(new Vector3(1, 2, 3), new Vector3(10, 20, 30), new Vector3(1.2f, 1.1f, 1f)), mirror: true);

        var right = edit.Get("j_mune_r");
        Assert.Equal(new Vector3(1, 2, -3), right.Translation);
        Assert.Equal(new Vector3(-10, -20, 30), right.Rotation);
        Assert.Equal(new Vector3(1.2f, 1.1f, 1f), right.Scaling);
    }

    [Fact]
    public void Without_mirror_only_that_side_changes()
    {
        var edit = BodyEdit.FromProfile(null);
        edit.Set("j_mune_l", Head, mirror: false);
        Assert.Equal(BoneTransform.Identity, edit.Get("j_mune_r"));
    }

    [Fact]
    public void Reset_goes_back_to_the_profile_value_or_removes_new_bones()
    {
        var edit = BodyEdit.FromProfile(Profile);
        edit.Set("j_kao", Head, mirror: false);
        edit.Set("j_mune_l", Head, mirror: true);

        edit.Reset("j_kao", mirror: false);
        edit.Reset("j_mune_l", mirror: true);

        Assert.Equal(new Vector3(1.1f), edit.Get("j_kao").Scaling);
        Assert.False(edit.IsChanged("j_kao"));
        var bones = (JObject)JObject.Parse(edit.ToJson())["Bones"]!;
        Assert.Null(bones["j_mune_l"]);
        Assert.Null(bones["j_mune_r"]);
    }

    [Fact]
    public void Bone_catalog_has_unique_codes_and_consistent_mirrors()
    {
        Assert.Equal(BoneCatalog.All.Count, BoneCatalog.All.Select(b => b.Code).Distinct().Count());
        foreach (var bone in BoneCatalog.All.Where(b => b.Mirror is not null))
            Assert.Equal(bone.Code, BoneCatalog.Get(bone.Mirror!).Mirror);
        Assert.Equal(BoneFamily.Other, BoneCatalog.Get("x_unknown").Family);
    }

    [Fact]
    public void Lists_the_changed_bones()
    {
        var edit = BodyEdit.FromProfile(Profile);
        edit.Set("j_mune_l", Head, mirror: true);
        Assert.Equal(["j_mune_l", "j_mune_r"], edit.ChangedBones.Order());
        Assert.True(edit.HasChanges);
    }
}
