namespace GlamourLens.Core.Imaging;

/// <summary>The back-buffer formats a Snapshot can read, as DXGI_FORMAT values.</summary>
public enum BackBufferFormat
{
    R10G10B10A2Unorm = 24,
    R8G8B8A8Unorm = 28,
    R8G8B8A8UnormSrgb = 29,
    B8G8R8A8Unorm = 87,
    B8G8R8X8Unorm = 88,
    B8G8R8A8UnormSrgb = 91,
    B8G8R8X8UnormSrgb = 93,
}

public static class Pixels
{
    public static bool IsSupported(uint dxgiFormat) => Enum.IsDefined(typeof(BackBufferFormat), (int)dxgiFormat);

    /// <summary>Converts one row of back-buffer pixels to opaque RGBA8.</summary>
    public static void RowToRgba(BackBufferFormat format, ReadOnlySpan<byte> src, Span<byte> dst, int width)
    {
        for (var x = 0; x < width; x++)
        {
            var s = src.Slice(x * 4, 4);
            var d = dst.Slice(x * 4, 4);
            switch (format)
            {
                case BackBufferFormat.R8G8B8A8Unorm or BackBufferFormat.R8G8B8A8UnormSrgb:
                    d[0] = s[0]; d[1] = s[1]; d[2] = s[2];
                    break;
                case BackBufferFormat.R10G10B10A2Unorm:
                    var v = BitConverter.ToUInt32(s);
                    d[0] = (byte)((v & 0x3FF) >> 2);
                    d[1] = (byte)(((v >> 10) & 0x3FF) >> 2);
                    d[2] = (byte)(((v >> 20) & 0x3FF) >> 2);
                    break;
                default: // BGRA / BGRX
                    d[0] = s[2]; d[1] = s[1]; d[2] = s[0];
                    break;
            }

            d[3] = 255; // the back buffer's alpha is not meaningful for a picture
        }
    }
}
