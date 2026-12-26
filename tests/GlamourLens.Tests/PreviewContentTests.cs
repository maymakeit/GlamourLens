using GlamourLens.Core.Imaging;

namespace GlamourLens.Tests;

public class PreviewContentTests
{
    [Theory]
    [InlineData(340, 420)]
    [InlineData(680, 840)]
    public void Empty_gradient_with_equipment_icons_does_not_count_as_a_model(int w, int h)
    {
        var pixels = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
            pixels[(y * w + x) * 4] = x < w / 5 ? (byte)(x * 83) : (byte)(40 + y * 30 / h);
        Assert.False(PreviewContent.HasDetail(pixels, w, h));
        for (int y = h / 3; y < 2 * h / 3; y++)
            pixels[(y * w + w / 2) * 4] = 220;
        Assert.True(PreviewContent.HasDetail(pixels, w, h));
    }
}
