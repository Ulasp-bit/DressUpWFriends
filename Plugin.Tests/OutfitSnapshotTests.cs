using DressUpWFriends.Plugin.Dressing;

namespace DressUpWFriends.Plugin.Tests;

public class OutfitSnapshotTests
{
    private int captures;
    private string current = "ORIGINAL";
    private readonly List<string> applied = [];

    private string? Capture()
    {
        captures++;
        return current;
    }

    private bool Apply(string state)
    {
        applied.Add(state);
        return true;
    }

    [Fact]
    public void Captures_only_before_the_first_change()
    {
        var snapshot = new OutfitSnapshot();

        snapshot.BeforeChange(Capture);
        current = "AFTER FIRST CHANGE";
        snapshot.BeforeChange(Capture);
        snapshot.BeforeChange(Capture);

        Assert.Equal(1, captures);
        Assert.True(snapshot.HasChanges);
    }

    [Fact]
    public void Restore_applies_the_original_state_and_clears_it()
    {
        var snapshot = new OutfitSnapshot();
        snapshot.BeforeChange(Capture);
        current = "DRESSED";

        Assert.Equal(RestoreResult.Restored, snapshot.Restore(Apply));
        Assert.Equal(["ORIGINAL"], applied);
        Assert.False(snapshot.HasChanges);
    }

    [Fact]
    public void After_restoring_the_next_change_takes_a_new_snapshot()
    {
        var snapshot = new OutfitSnapshot();
        snapshot.BeforeChange(Capture);
        snapshot.Restore(Apply);

        current = "NEW BASE";
        snapshot.BeforeChange(Capture);
        snapshot.Restore(Apply);

        Assert.Equal(["ORIGINAL", "NEW BASE"], applied);
    }

    [Fact]
    public void Failed_restore_keeps_the_snapshot_to_retry()
    {
        var snapshot = new OutfitSnapshot();
        snapshot.BeforeChange(Capture);

        Assert.Equal(RestoreResult.Failed, snapshot.Restore(_ => false));
        Assert.True(snapshot.HasChanges);
        Assert.Equal(RestoreResult.Restored, snapshot.Restore(Apply));
        Assert.Equal(["ORIGINAL"], applied);
    }

    [Fact]
    public void Restore_without_changes_does_nothing()
    {
        var snapshot = new OutfitSnapshot();
        Assert.Equal(RestoreResult.NothingToRestore, snapshot.Restore(Apply));
        Assert.Empty(applied);
    }

    [Fact]
    public void If_capture_fails_the_change_is_refused()
    {
        // Si no podemos guardar cómo estaba, no cambiamos nada: si no, "revertir" sería imposible.
        var snapshot = new OutfitSnapshot();
        Assert.False(snapshot.BeforeChange(() => null));
        Assert.False(snapshot.HasChanges);
    }

    [Fact]
    public void Forget_discards_the_snapshot()
    {
        var snapshot = new OutfitSnapshot();
        snapshot.BeforeChange(Capture);
        snapshot.Forget();
        Assert.False(snapshot.HasChanges);
    }
}
