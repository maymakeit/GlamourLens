using System.Numerics;
using GlamourLens.Core.Game;

namespace GlamourLens.Tests;

public class MeasuredFramingTests
{
    [Theory]
    [InlineData(-7, 0, -91)]
    [InlineData(-5, 25, 0)]
    [InlineData(-10, -20, 45)]
    [InlineData(0, 0, 0)]
    [InlineData(1.5f, 4.25f, -100)]
    public void Recovers_zoom_and_two_pan_axes_without_input_history(float zoom, float x, float y)
    {
        var rate = (15 + zoom) / 3600;
        var view = MeasuredFraming.Recover(new Vector2(x, y) * rate, rate, 1f/240, 1f/360);
        Assert.Equal(zoom, view.Zoom, 4);
        Assert.Equal(x, view.PanX, 4);
        Assert.Equal(y, view.PanY, 4);
        Assert.True(view.Reset);
    }

    [Fact]
    public void Rejects_invalid_samples()
    {
        Assert.Throws<ArgumentException>(() => MeasuredFraming.Recover(default, 0, 1, .5f));
        Assert.Throws<ArgumentException>(() => MeasuredFraming.Recover(default, 1, 1, 1));
        Assert.Throws<ArgumentException>(() => MeasuredFraming.Recover(default, float.NaN, 1, .5f));
    }
}
