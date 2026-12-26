using GlamourLens.Core.Game;

namespace GlamourLens.Tests;

public class PreviewViewTests
{
    [Fact]
    public void Camera_and_window_can_be_adjusted_independently()
    {
        Assert.Equal(default, PreviewView.Create(0, 0, 0, false, null));
        Assert.Equal(new PreviewView(-2, 35, -40, true, null), PreviewView.Create(-2, 35, -40, true, null));
        Assert.Equal(new PreviewView(0, 0, 0, false, 1.6f), PreviewView.Create(0, 0, 0, false, 160));
    }

    [Theory]
    [InlineData(double.NaN, 0, 0, 100)]
    [InlineData(21, 0, 0, 100)]
    [InlineData(0, 501, 0, 100)]
    [InlineData(0, 0, -501, 100)]
    [InlineData(0, 0, 0, 0)]
    [InlineData(0, 0, 0, 119)]
    [InlineData(0, 0, 0, double.PositiveInfinity)]
    public void Invalid_inputs_fail_before_changing_the_view(double zoom, double x, double y, double scale)
        => Assert.Throws<ArgumentException>(() => PreviewView.Create(zoom, x, y, true, scale));
}
