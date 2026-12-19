using DressUpWFriends.Plugin.Windows;

namespace DressUpWFriends.Plugin.Tests;

public class ToastLaneTests
{
    private static readonly DateTime T0 = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Shows_while_files_are_on_their_way_with_its_progress()
    {
        var lane = new ToastLane("Receiving", "Received.");
        lane.Update(4, 400, T0);
        Assert.True(lane.Visible);
        Assert.False(lane.Done);
        Assert.Equal(0f, lane.Progress);
        Assert.Equal("4 files left · 0 MB", lane.Text);

        lane.Update(1, 100, T0.AddSeconds(1));
        Assert.Equal(0.75f, lane.Progress, 3);
    }

    [Fact]
    public void Says_done_and_hides_a_few_seconds_later()
    {
        var lane = new ToastLane("Receiving", "Received.");
        lane.Update(2, 200, T0);
        lane.Update(0, 0, T0.AddSeconds(1));
        Assert.True(lane.Visible);
        Assert.True(lane.Done);
        Assert.Equal(1f, lane.Progress);
        Assert.Equal("Received.", lane.Text);

        lane.Update(0, 0, T0.AddSeconds(1 + ToastLane.DoneSeconds - 0.1));
        Assert.True(lane.Visible);
        lane.Update(0, 0, T0.AddSeconds(1 + ToastLane.DoneSeconds));
        Assert.False(lane.Visible);
    }

    [Fact]
    public void A_click_hides_it_until_the_next_batch()
    {
        var lane = new ToastLane("Receiving", "Received.");
        lane.Update(3, 300, T0);
        lane.Dismiss();
        lane.Update(2, 200, T0.AddSeconds(1));
        Assert.False(lane.Visible);
        lane.Update(0, 0, T0.AddSeconds(2));   // terminó estando oculta: no aparece el "listo"
        Assert.False(lane.Visible);

        lane.Update(5, 500, T0.AddSeconds(3));
        Assert.True(lane.Visible);
    }

    [Fact]
    public void Cancel_hides_it_at_once()
    {
        var lane = new ToastLane("Receiving", "Received.");
        lane.Update(3, 300, T0);
        lane.Cancel();
        Assert.False(lane.Visible);
        lane.Update(0, 0, T0.AddSeconds(1));
        Assert.False(lane.Visible);
    }

    [Fact]
    public void A_cancelled_batch_says_so_instead_of_done()
    {
        var lane = new ToastLane("Receiving", "Received.");
        lane.Update(4, 400, T0);
        lane.MarkCancelled(T0.AddSeconds(1));
        lane.Update(2, 200, T0.AddSeconds(1.1));   // los archivos a medias tardan un momento en parar
        lane.Update(0, 0, T0.AddSeconds(1.2));
        Assert.True(lane.Visible);
        Assert.True(lane.Done);
        Assert.True(lane.Cancelled);
        Assert.Equal("Cancelled.", lane.Text);

        lane.Update(0, 0, T0.AddSeconds(1 + ToastLane.DoneSeconds));
        Assert.False(lane.Visible);
    }

    [Fact]
    public void A_new_batch_after_cancelling_is_shown_as_usual()
    {
        var lane = new ToastLane("Receiving", "Received.");
        lane.Update(4, 400, T0);
        lane.MarkCancelled(T0.AddSeconds(1));
        lane.Update(0, 0, T0.AddSeconds(1.2));
        lane.Update(2, 200, T0.AddSeconds(2));
        Assert.False(lane.Cancelled);
        Assert.False(lane.Done);
        lane.Update(0, 0, T0.AddSeconds(3));
        Assert.Equal("Received.", lane.Text);
        Assert.False(lane.Cancelled);
    }

    [Fact]
    public void Cancelling_with_nothing_on_its_way_shows_nothing()
    {
        var lane = new ToastLane("Receiving", "Received.");
        lane.MarkCancelled(T0);
        Assert.False(lane.Visible);
    }
}
