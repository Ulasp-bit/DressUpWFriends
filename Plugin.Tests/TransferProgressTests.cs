using DressUpWFriends.Plugin.Network;

namespace DressUpWFriends.Plugin.Tests;

public class TransferProgressTests
{
    [Fact]
    public void Nothing_to_do_is_idle()
    {
        var view = new TransferProgress().Update(0, 0);
        Assert.False(view.Active);
        Assert.False(view.Finished);
    }

    [Fact]
    public void Progress_goes_by_bytes_against_the_largest_amount_seen()
    {
        var t = new TransferProgress();
        Assert.Equal(0f, t.Update(4, 1000).Progress);
        var half = t.Update(2, 500);
        Assert.True(half.Active);
        Assert.Equal(0.5f, half.Progress, 3);
    }

    [Fact]
    public void Without_bytes_progress_goes_by_files()
    {
        var t = new TransferProgress();
        t.Update(4, 0);
        Assert.Equal(0.75f, t.Update(1, 0).Progress, 3);
    }

    [Fact]
    public void More_work_arriving_never_makes_progress_negative()
    {
        var t = new TransferProgress();
        t.Update(2, 100);
        var view = t.Update(5, 400);   // llegaron más mods
        Assert.Equal(0f, view.Progress);
        Assert.Equal(0.5f, t.Update(3, 200).Progress, 3);
    }

    [Fact]
    public void Reports_finished_once_and_then_starts_fresh()
    {
        var t = new TransferProgress();
        t.Update(3, 300);
        var done = t.Update(0, 0);
        Assert.True(done.Finished);
        Assert.False(done.Active);
        Assert.Equal(1f, done.Progress);
        Assert.False(t.Update(0, 0).Finished);
        Assert.Equal(0f, t.Update(1, 50).Progress);   // tanda nueva: empieza de cero
    }

    [Theory]
    [InlineData(1, 0, "1 file left")]
    [InlineData(3, 0, "3 files left")]
    [InlineData(3, 13002342, "3 files left · 12.4 MB")]
    public void Describes_what_is_left(int files, long bytes, string expected) =>
        Assert.Equal(expected, TransferProgress.Describe(files, bytes));
}
