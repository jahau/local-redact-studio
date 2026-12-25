namespace LocalRedactStudio.Core.Images;

/// <summary>
/// The compression blocks of a JPEG source, in the coordinates of the upright image.
/// </summary>
/// <remarks>
/// JPEG stores whole blocks of 8 to 32 pixels, so compression noise next to covered text still carries
/// traces of that text. Covering every block a rectangle touches removes those traces. Colour is stored at
/// a lower resolution and blended across block edges on decoding, hence the extra pixels around the blocks.
/// </remarks>
public readonly record struct BlockGrid(int BlockWidth, int BlockHeight, int OffsetX, int OffsetY)
{
    private const int ColourBlend = 2;

    /// <summary>For lossless sources: rectangles stay as drawn.</summary>
    public static BlockGrid None { get; } = new(1, 1, 0, 0);

    public PixelRect Cover(PixelRect rect, int imageWidth, int imageHeight)
    {
        rect = rect.CutTo(imageWidth, imageHeight);
        if (rect.IsEmpty || (BlockWidth <= 1 && BlockHeight <= 1))
        {
            return rect;
        }

        var left = Down(rect.X, BlockWidth, OffsetX) - ColourBlend;
        var top = Down(rect.Y, BlockHeight, OffsetY) - ColourBlend;
        var right = Up(rect.Right, BlockWidth, OffsetX) + ColourBlend;
        var bottom = Up(rect.Bottom, BlockHeight, OffsetY) + ColourBlend;
        return new PixelRect(left, top, right - left, bottom - top).CutTo(imageWidth, imageHeight);
    }

    private static int Down(int value, int size, int offset) =>
        (int)Math.Floor((value - offset) / (double)size) * size + offset;

    private static int Up(int value, int size, int offset) =>
        (int)Math.Ceiling((value - offset) / (double)size) * size + offset;
}
