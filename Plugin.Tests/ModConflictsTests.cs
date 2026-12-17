using DressUpWFriends.Plugin.Dressing;
using DressUpWFriends.Plugin.Mods;

namespace DressUpWFriends.Plugin.Tests;

public class ModConflictsTests
{
    private static readonly ModRef A = new("A dir", "Mod A");
    private static readonly ModRef B = new("B dir", "Mod B");
    private static readonly ModRef C = new("C dir", "Mod C");

    private const string TopModel = "chara/equipment/e0100/model/c0201e0100_top.mdl";
    private const string TopMaterial = "chara/equipment/e0100/material/v0001/mt_c0201e0100_top_a.mtrl";
    private const string LegModel = "chara/equipment/e0200/model/c0201e0200_dwn.mdl";
    private const string HandModel = "chara/equipment/e0300/model/c0201e0300_glv.mdl";

    private static WornModFiles Worn(ModRef mod, int priority, params string[] paths) =>
        new(mod, priority, new HashSet<string>(paths, StringComparer.OrdinalIgnoreCase));

    [Fact]
    public void Two_mods_with_the_same_body_piece_clash()
    {
        var conflicts = ModConflicts.Find([Worn(A, 1, TopModel, TopMaterial, HandModel), Worn(B, 1, LegModel, TopModel)]);

        var conflict = Assert.Single(conflicts);
        Assert.Equal(A, conflict.First);
        Assert.Equal(B, conflict.Second);
        Assert.Equal(["Body"], conflict.Parts);
        Assert.Null(conflict.Winner); // misma prioridad: empate
    }

    [Fact]
    public void Higher_priority_wins()
    {
        var conflict = Assert.Single(ModConflicts.Find([Worn(A, 5, TopModel), Worn(B, 6, TopModel)]));
        Assert.Equal(B, conflict.Winner);
    }

    [Fact]
    public void Mods_on_different_pieces_do_not_clash()
    {
        Assert.Empty(ModConflicts.Find([Worn(A, 1, TopModel), Worn(B, 1, LegModel), Worn(C, 1, HandModel)]));
    }

    [Fact]
    public void Paths_are_compared_ignoring_case()
    {
        Assert.Single(ModConflicts.Find([Worn(A, 1, TopModel), Worn(B, 1, TopModel.ToUpperInvariant())]));
    }

    [Fact]
    public void Parts_are_named_like_the_window()
    {
        Assert.Equal(["Body", "Legs", "Weapon", "other files"], ModConflicts.Parts(
            [LegModel, TopMaterial, "chara/weapon/w0101/obj/body/b0001/model/w0101b0001.mdl", "chara/human/c0201/skin.tex"]));
        Assert.Equal(["Body"], ModConflicts.Parts(["chara/equipment/e0100/texture/--c0201e0100_top_d.tex"]));
    }

    [Fact]
    public void Changed_paths_include_swaps()
    {
        var files = new ModFiles(
            new Dictionary<string, string> { [TopModel] = "a.mdl" },
            new Dictionary<string, string> { [LegModel] = "chara/x.mdl" },
            []);
        Assert.Equal(2, ModConflicts.ChangedPaths(files).Count);
    }
}
