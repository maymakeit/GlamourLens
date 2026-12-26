namespace GlamourLens.Core.Imaging;

public static class PreviewContent
{
    // The empty Fitting Room has a smooth vertical gradient. Look for horizontal
    // detail inside the model viewport, excluding the frame and equipment icons.
    public static bool HasDetail(ReadOnlySpan<byte> rgba, int width, int height)
    {
        if (width < 32 || height < 32 || rgba.Length != (long)width * height * 4) return false;
        int left = width / 4, right = width - left;
        int gap = Math.Max(1, width / 160);
        int detailedRows = 0;
        for (int y = height / 6; y < height * 5 / 6; y++)
        {
            for (int x = left; x < right - gap; x++)
            {
                int i = (y * width + x) * 4, j = i + gap * 4;
                if (Math.Abs(rgba[i] - rgba[j]) + Math.Abs(rgba[i+1] - rgba[j+1]) +
                    Math.Abs(rgba[i+2] - rgba[j+2]) < 36) continue;
                if (++detailedRows >= height / 20) return true;
                break;
            }
        }
        return false;
    }
}
