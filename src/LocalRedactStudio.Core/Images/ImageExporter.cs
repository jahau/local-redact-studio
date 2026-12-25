using LocalRedactStudio.Core.Files;
using SkiaSharp;

namespace LocalRedactStudio.Core.Images;

public enum FillColour
{
    Black,
    White,
    Grey,
}

public sealed record ImageExportOptions(FileKind Format, FillColour Fill = FillColour.Black, int JpegQuality = 92);

/// <summary>An encoded export that has passed <see cref="ImageExporter"/>'s checks.</summary>
public sealed record ExportedImage(byte[] Bytes, IReadOnlyList<PixelRect> CoveredAreas);

/// <summary>
/// Replaces the pixels under each rectangle with one solid colour and encodes the result as a new image.
/// The replacement does not depend on what was there, so the export holds nothing to recover it from.
/// </summary>
public static class ImageExporter
{
    public static SKColor ToColour(FillColour fill) => fill switch
    {
        FillColour.White => SKColors.White,
        FillColour.Grey => new SKColor(128, 128, 128),
        _ => SKColors.Black,
    };

    /// <summary>The areas an export covers: the rectangles, grown to whole blocks for JPEG sources.</summary>
    public static IReadOnlyList<PixelRect> CoveredAreas(LoadedImage image, IEnumerable<PixelRect> rectangles) =>
        [.. rectangles.Select(r => image.Grid.Cover(r, image.Width, image.Height)).Where(r => !r.IsEmpty)];

    /// <summary>The redacted pixels, also used as the preview.</summary>
    public static SKBitmap Render(LoadedImage image, IReadOnlyList<PixelRect> coveredAreas, FillColour fill)
    {
        var result = image.Pixels.Copy() ?? throw new RedactionException("There is not enough memory to redact the image.");
        foreach (var area in coveredAreas)
        {
            result.Erase(ToColour(fill), new SKRectI(area.X, area.Y, area.Right, area.Bottom));
        }

        return result;
    }

    public static ExportedImage Export(LoadedImage image, IEnumerable<PixelRect> rectangles, ImageExportOptions options)
    {
        var areas = CoveredAreas(image, rectangles);
        using var redacted = Render(image, areas, options.Fill);
        var bytes = ImageContainer.KeepEssential(Encode(redacted, options), options.Format);
        Verify(bytes, redacted, areas, options);
        return new ExportedImage(bytes, areas);
    }

    private static byte[] Encode(SKBitmap bitmap, ImageExportOptions options)
    {
        using var pixmap = bitmap.PeekPixels();
        using var data = options.Format switch
        {
            FileKind.Png => pixmap.Encode(SKPngEncoderOptions.Default),
            // Full colour resolution: screenshots contain small coloured text.
            FileKind.Jpeg => pixmap.Encode(new SKJpegEncoderOptions(
                Math.Clamp(options.JpegQuality, 1, 100), SKJpegEncoderDownsample.Downsample444, SKJpegEncoderAlphaOption.Ignore)),
            _ => throw new ArgumentOutOfRangeException(nameof(options)),
        };
        return data?.ToArray() ?? throw new RedactionException("The image could not be encoded.");
    }

    /// <summary>
    /// Reads the finished file back and refuses it unless it holds nothing but pixels and every covered
    /// area has the fill colour.
    /// </summary>
    internal static void Verify(byte[] bytes, SKBitmap expected, IReadOnlyList<PixelRect> areas, ImageExportOptions options)
    {
        if (ImageContainer.Read(bytes, options.Format).Any(p => !p.IsEssential))
        {
            throw Failed();
        }

        using var decoded = SKBitmap.Decode(bytes, new SKImageInfo(expected.Width, expected.Height, SKColorType.Rgba8888, SKAlphaType.Unpremul));
        if (decoded is null || decoded.Width != expected.Width || decoded.Height != expected.Height)
        {
            throw Failed();
        }

        var fill = ToColour(options.Fill);
        foreach (var area in areas)
        {
            // JPEG blends an area with its new surroundings within one block of its edge, so only the inside
            // has to match closely there. PNG is exact everywhere.
            var (margin, tolerance) = options.Format == FileKind.Png ? (0, 0) : (8, 6);
            for (var y = area.Y + margin; y < area.Bottom - margin; y++)
            {
                var row = decoded.GetPixelSpan().Slice(y * decoded.RowBytes, decoded.Width * 4);
                for (var x = area.X + margin; x < area.Right - margin; x++)
                {
                    if (Math.Abs(row[x * 4] - fill.Red) > tolerance
                        || Math.Abs(row[(x * 4) + 1] - fill.Green) > tolerance
                        || Math.Abs(row[(x * 4) + 2] - fill.Blue) > tolerance)
                    {
                        throw Failed();
                    }
                }
            }
        }
    }

    private static RedactionException Failed() =>
        new("The finished image did not pass the safety check, so it was not saved.");
}
