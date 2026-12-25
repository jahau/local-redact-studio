using LocalRedactStudio.Core.Files;
using SkiaSharp;

namespace LocalRedactStudio.Core.Images;

/// <summary>
/// The decoded pixels of a source image: upright, opaque, 8 bits per channel, sRGB. What the user sees in
/// the editor is exactly this, so nothing can hide in transparency, rotation or unused channels.
/// </summary>
public sealed class LoadedImage : IDisposable
{
    private LoadedImage(SKBitmap pixels, FileKind format, BlockGrid grid, IReadOnlyList<ContainerPart> extraData, bool hadTransparency)
    {
        Pixels = pixels;
        Format = format;
        Grid = grid;
        ExtraData = extraData;
        HadTransparency = hadTransparency;
    }

    public SKBitmap Pixels { get; }

    public FileKind Format { get; }

    public BlockGrid Grid { get; }

    /// <summary>What the original file holds besides pixels. None of it reaches an export.</summary>
    public IReadOnlyList<ContainerPart> ExtraData { get; }

    public bool HadTransparency { get; }

    public int Width => Pixels.Width;

    public int Height => Pixels.Height;

    public static LoadedImage Load(byte[] bytes, FileKind kind)
    {
        var parts = ImageContainer.Read(bytes, kind);
        using var data = SKData.CreateCopy(bytes);
        using var codec = SKCodec.Create(data) ?? throw Unreadable();
        CheckSize(codec.Info.Width, codec.Info.Height);

        using var srgb = SKColorSpace.CreateSrgb();
        var info = new SKImageInfo(codec.Info.Width, codec.Info.Height, SKColorType.Rgba8888, SKAlphaType.Premul, srgb);
        using var decoded = new SKBitmap();
        if (!decoded.TryAllocPixels(info))
        {
            throw new RedactionException("There is not enough memory to open the image.");
        }

        if (codec.GetPixels(info, decoded.GetPixels()) != SKCodecResult.Success)
        {
            throw Unreadable();
        }

        var hadTransparency = codec.Info.AlphaType != SKAlphaType.Opaque && HasTransparentPixel(decoded);
        var origin = codec.EncodedOrigin;
        var upright = MakeUpright(decoded, origin, srgb);
        var grid = kind == FileKind.Jpeg
            ? UprightGrid(ImageContainer.ReadJpegBlockSize(bytes), origin, upright.Width, upright.Height)
            : BlockGrid.None;
        return new LoadedImage(upright, kind, grid, [.. parts.Where(p => !p.IsEssential)], hadTransparency);
    }

    public void Dispose() => Pixels.Dispose();

    /// <summary>Applies the EXIF rotation and paints the image on white.</summary>
    private static SKBitmap MakeUpright(SKBitmap decoded, SKEncodedOrigin origin, SKColorSpace srgb)
    {
        var (swapped, flipX, flipY) = Describe(origin);
        var width = swapped ? decoded.Height : decoded.Width;
        var height = swapped ? decoded.Width : decoded.Height;
        var upright = new SKBitmap();
        if (!upright.TryAllocPixels(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Opaque, srgb)))
        {
            upright.Dispose();
            throw new RedactionException("There is not enough memory to open the image.");
        }

        using var canvas = new SKCanvas(upright);
        canvas.Clear(SKColors.White);
        // The last call applies first: swap the axes, then mirror within the upright image.
        canvas.Translate(flipX ? width : 0, flipY ? height : 0);
        canvas.Scale(flipX ? -1 : 1, flipY ? -1 : 1);
        if (swapped)
        {
            canvas.Concat(new SKMatrix(0, 1, 0, 1, 0, 0, 0, 0, 1));
        }

        canvas.DrawBitmap(decoded, 0, 0);
        return upright;
    }

    private static BlockGrid UprightGrid((int Width, int Height) stored, SKEncodedOrigin origin, int width, int height)
    {
        var (swapped, flipX, flipY) = Describe(origin);
        var (blockWidth, blockHeight) = swapped ? (stored.Height, stored.Width) : stored;
        return new BlockGrid(blockWidth, blockHeight, flipX ? width % blockWidth : 0, flipY ? height % blockHeight : 0);
    }

    /// <summary>How to turn stored pixels upright: swap the axes first, then mirror.</summary>
    private static (bool Swapped, bool FlipX, bool FlipY) Describe(SKEncodedOrigin origin) => origin switch
    {
        SKEncodedOrigin.TopRight => (false, true, false),
        SKEncodedOrigin.BottomRight => (false, true, true),
        SKEncodedOrigin.BottomLeft => (false, false, true),
        SKEncodedOrigin.LeftTop => (true, false, false),
        SKEncodedOrigin.RightTop => (true, true, false),
        SKEncodedOrigin.RightBottom => (true, true, true),
        SKEncodedOrigin.LeftBottom => (true, false, true),
        _ => (false, false, false),
    };

    private static bool HasTransparentPixel(SKBitmap bitmap)
    {
        var pixels = bitmap.GetPixelSpan();
        for (var i = 3; i < pixels.Length; i += 4)
        {
            if (pixels[i] != 255)
            {
                return true;
            }
        }

        return false;
    }

    private static void CheckSize(int width, int height)
    {
        if (width <= 0 || height <= 0)
        {
            throw Unreadable();
        }

        if (width > Limits.MaxImageSide || height > Limits.MaxImageSide || (long)width * height > Limits.MaxImagePixels)
        {
            throw new RedactionException(
                $"The image is too large ({width} × {height} pixels). The limit is {Limits.MaxImagePixels / 1_000_000} megapixels and {Limits.MaxImageSide} pixels per side.");
        }
    }

    private static RedactionException Unreadable() => new("The image is damaged or incomplete, so it cannot be opened safely.");
}
