namespace GlamourLens.Core.Game;

/// <summary>
/// Converts between world coordinates (X/Z on the ground plane) and the map coordinates the
/// game shows (e.g. "X: 11.4 Y: 9.8"). Map texture pixels are a 2048-wide space.
/// </summary>
public static class MapMath
{
    public static double ToMap(double world, short offset, ushort sizeFactor)
    {
        var c = sizeFactor / 100.0;
        return 41.0 / c * (((world + offset) * c + 1024.0) / 2048.0) + 1.0;
    }

    public static double ToWorld(double map, short offset, ushort sizeFactor)
    {
        var c = sizeFactor / 100.0;
        return (((map - 1.0) * c / 41.0 * 2048.0) - 1024.0) / c - offset;
    }

    /// <summary>A MapMarker's X/Y (texture pixels, 0..2048) to world coordinates.</summary>
    public static double PixelToWorld(double pixel, short offset, ushort sizeFactor)
    {
        var c = sizeFactor / 100.0;
        return (pixel - 1024.0) / c - offset;
    }

    /// <summary>One decimal, as the game displays it.</summary>
    public static double Round(double map) => Math.Round(map, 1, MidpointRounding.AwayFromZero);
}
