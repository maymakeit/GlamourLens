namespace GlamourLens.Core.Game;

/// <summary>Relative camera inputs and an independent absolute window scale.</summary>
public readonly record struct PreviewView(float Zoom, float PanX, float PanY, bool Reset, float? Scale)
{
    public static PreviewView Create(double zoom, double x, double y, bool reset, double? percent)
    {
        if (!(zoom is >= -20 and <= 20 && x is >= -500 and <= 500 && y is >= -500 and <= 500))
            throw new ArgumentException("Zoom must be within ±20 and pan within ±500 per adjustment.");
        if (percent is not (null or 60 or 80 or 90 or 100 or 110 or 120 or 140 or 160 or 180 or 200))
            throw new ArgumentException("Choose a window scale of 60, 80, 90, 100, 110, 120, 140, 160, 180 or 200 percent.");
        return new((float)zoom, (float)x, (float)y, reset, (float?)(percent / 100));
    }
}
