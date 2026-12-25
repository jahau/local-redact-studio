namespace LocalRedactStudio.Core.Images;

/// <summary>A rectangle of whole pixels. <see cref="Right"/> and <see cref="Bottom"/> are exclusive.</summary>
public readonly record struct PixelRect(int X, int Y, int Width, int Height)
{
    public int Right => X + Width;

    public int Bottom => Y + Height;

    public bool IsEmpty => Width <= 0 || Height <= 0;

    /// <summary>
    /// The smallest rectangle that covers every pixel the two corners touch, cut to the image. Partly
    /// covered pixels count as covered.
    /// </summary>
    public static PixelRect FromCorners(double x1, double y1, double x2, double y2, int imageWidth, int imageHeight)
    {
        var left = (int)Math.Clamp(Math.Floor(Math.Min(x1, x2)), 0, imageWidth);
        var top = (int)Math.Clamp(Math.Floor(Math.Min(y1, y2)), 0, imageHeight);
        var right = (int)Math.Clamp(Math.Ceiling(Math.Max(x1, x2)), 0, imageWidth);
        var bottom = (int)Math.Clamp(Math.Ceiling(Math.Max(y1, y2)), 0, imageHeight);
        return new PixelRect(left, top, right - left, bottom - top);
    }

    public PixelRect CutTo(int imageWidth, int imageHeight)
    {
        var left = Math.Clamp((long)X, 0, imageWidth);
        var top = Math.Clamp((long)Y, 0, imageHeight);
        var right = Math.Clamp((long)X + Math.Max(0, Width), left, imageWidth);
        var bottom = Math.Clamp((long)Y + Math.Max(0, Height), top, imageHeight);
        return new PixelRect((int)left, (int)top, (int)(right - left), (int)(bottom - top));
    }

    public bool Contains(double x, double y) => x >= X && x < Right && y >= Y && y < Bottom;
}
