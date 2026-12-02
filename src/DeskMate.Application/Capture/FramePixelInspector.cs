namespace DeskMate.Application.Capture;

/// <summary>
/// Pure pixel-region inspector operating on decoded BGRA8 frame buffers for deterministic
/// capture-exclusion testing (detecting solid magenta <c>#FF00FF</c> marker leaks and blue <c>#0044FF</c> targets).
/// </summary>
public static class FramePixelInspector
{
    public static int CountMagentaMarkerPixels(
        ReadOnlySpan<byte> bgraBytes,
        int frameWidth,
        int frameHeight,
        int regionX = 0,
        int regionY = 0,
        int? regionWidth = null,
        int? regionHeight = null) =>
        CountMatchingPixels(
            bgraBytes,
            frameWidth,
            frameHeight,
            regionX,
            regionY,
            regionWidth,
            regionHeight,
            static (r, g, b) => r >= 200 && g <= 60 && b >= 200);

    public static int CountBlueTargetPixels(
        ReadOnlySpan<byte> bgraBytes,
        int frameWidth,
        int frameHeight,
        int regionX = 0,
        int regionY = 0,
        int? regionWidth = null,
        int? regionHeight = null) =>
        CountMatchingPixels(
            bgraBytes,
            frameWidth,
            frameHeight,
            regionX,
            regionY,
            regionWidth,
            regionHeight,
            static (r, g, b) => r <= 60 && g is >= 25 and <= 115 && b >= 200);

    private static int CountMatchingPixels(
        ReadOnlySpan<byte> bgraBytes,
        int frameWidth,
        int frameHeight,
        int regionX,
        int regionY,
        int? regionWidth,
        int? regionHeight,
        Func<byte, byte, byte, bool> predicate)
    {
        if (frameWidth <= 0 || frameHeight <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(frameWidth));
        }

        var requiredBytes = checked(frameWidth * frameHeight * 4);
        if (bgraBytes.Length < requiredBytes)
        {
            throw new ArgumentException("Pixel buffer is smaller than frame dimensions.", nameof(bgraBytes));
        }

        var startX = Math.Clamp(regionX, 0, frameWidth);
        var startY = Math.Clamp(regionY, 0, frameHeight);
        var endX = regionWidth is { } rw ? Math.Clamp(regionX + rw, 0, frameWidth) : frameWidth;
        var endY = regionHeight is { } rh ? Math.Clamp(regionY + rh, 0, frameHeight) : frameHeight;

        var count = 0;
        for (var y = startY; y < endY; y++)
        {
            var rowOffset = y * frameWidth * 4;
            for (var x = startX; x < endX; x++)
            {
                var px = rowOffset + (x * 4);
                var b = bgraBytes[px];
                var g = bgraBytes[px + 1];
                var r = bgraBytes[px + 2];
                if (predicate(r, g, b))
                {
                    count++;
                }
            }
        }

        return count;
    }
}
