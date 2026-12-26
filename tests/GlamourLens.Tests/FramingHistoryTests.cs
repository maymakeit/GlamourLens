using GlamourLens.Core.Game;

namespace GlamourLens.Tests;

public class FramingHistoryTests
{
    [Fact]
    public void Replays_clamped_steps_in_order_without_changing_the_window()
    {
        var history = new FramingHistory();
        history.Record(1, new PreviewView(-20, 0, 0, true, 1.6f));
        history.Record(1, new PreviewView(3, -15, 50, false, 2));
        var saved = history.Save(1);
        history.Record(1, new PreviewView(0, 0, 0, true, null));
        Assert.Empty(history.Save(1));
        Assert.Equal([new PreviewView(-20, 0, 0, false, null), new PreviewView(3, -15, 50, false, null)], saved);
    }

    [Fact]
    public void A_different_preview_does_not_inherit_the_previous_camera()
    {
        var history = new FramingHistory();
        history.Record(1, new PreviewView(-7, 0, -91, true, null));
        Assert.Empty(history.Save(2));
        history.Record(2, new PreviewView(0, 1, 0, false, null));
        Assert.Single(history.Save(2));
    }
}
