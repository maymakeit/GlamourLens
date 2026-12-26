using System.Numerics;

namespace GlamourLens.Core.Game;

/// <summary>Convert observed horizontal motion per unit of camera drag to a reset-relative view.</summary>
public static class MeasuredFraming
{
    public const float Probe = 8f;
    public const float ReferenceZoom = -5f;

    public static PreviewView Recover(Vector2 position, float rate, float normal, float closer)
    {
        if (!(rate > 0 && normal > closer && closer > 0))
            throw new ArgumentException("Could not measure the Try On camera.");
        var zoom = ReferenceZoom * (rate - normal) / (closer - normal);
        var pan = position / rate;
        if (!float.IsFinite(zoom) || Math.Abs(zoom) > 100 ||
            !float.IsFinite(pan.X) || !float.IsFinite(pan.Y) || pan.Length() > 100000)
            throw new ArgumentException("Unexpected Try On camera coordinates.");
        return new(zoom, pan.X, pan.Y, true, null);
    }
}
