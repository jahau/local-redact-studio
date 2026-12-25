using System.Runtime.InteropServices;
using System.Text;
using LocalRedactStudio.Core;
using LocalRedactStudio.Core.Files;
using LocalRedactStudio.Core.Images;
using SkiaSharp;

namespace LocalRedactStudio.Tests;

public class ImageExportTests
{
    private const string Secret = "synthetic-secret-in-metadata";

    public static TheoryData<FileKind, FileKind> Formats => new()
    {
        { FileKind.Png, FileKind.Png },
        { FileKind.Png, FileKind.Jpeg },
        { FileKind.Jpeg, FileKind.Png },
        { FileKind.Jpeg, FileKind.Jpeg },
    };

    /// <summary>
    /// The central guarantee: two originals that differ only under the rectangle give byte-identical exports,
    /// so an export cannot hold any information about what was covered.
    /// </summary>
    [Theory]
    [MemberData(nameof(Formats))]
    public void ExportsDoNotDependOnWhatWasCovered(FileKind source, FileKind target)
    {
        var secretArea = new PixelRect(37, 21, 50, 19);
        using var first = Pictures.Noise(160, 96);
        using var second = first.Copy();
        using (var other = Pictures.Noise(secretArea.Width, secretArea.Height, seed: 2))
        using (var canvas = new SKCanvas(second))
        {
            canvas.DrawBitmap(other, secretArea.X, secretArea.Y);
        }

        var exports = new List<byte[]>();
        foreach (var bitmap in (SKBitmap[])[first, second])
        {
            using var image = LoadedImage.Load(Pictures.Encode(bitmap, source), source);
            exports.Add(ImageExporter.Export(image, [secretArea], new ImageExportOptions(target)).Bytes);
        }

        Assert.NotEqual(Pictures.Encode(first, source), Pictures.Encode(second, source));
        Assert.Equal(exports[0], exports[1]);
    }

    /// <summary>The same guarantee for every way a camera can store a rotated JPEG and for each colour resolution.</summary>
    [Fact]
    public void RotatedJpegSourcesLeaveNoTraces()
    {
        foreach (var sampling in Enum.GetValues<SKJpegEncoderDownsample>())
        {
            for (var orientation = 1; orientation <= 8; orientation++)
            {
                using var first = Pictures.Noise(107, 75);
                using var second = first.Copy();
                second.Erase(SKColors.Red, new SKRectI(41, 26, 60, 39));

                var exports = new List<byte[]>();
                foreach (var bitmap in (SKBitmap[])[first, second])
                {
                    var bytes = Pictures.WithJpegSegment(Pictures.Encode(bitmap, FileKind.Jpeg, sampling), 0xE1, Pictures.Orientation(orientation));
                    using var image = LoadedImage.Load(bytes, FileKind.Jpeg);
                    var area = Upright(new PixelRect(41, 26, 19, 13), orientation, 107, 75);
                    Assert.Equal(orientation >= 5 ? (75, 107) : (107, 75), (image.Width, image.Height));
                    exports.Add(ImageExporter.Export(image, [area], new ImageExportOptions(FileKind.Png)).Bytes);
                }

                Assert.True(exports[0].AsSpan().SequenceEqual(exports[1]), $"orientation {orientation}, {sampling}");
            }
        }
    }

    /// <summary>Shows why JPEG rectangles grow: covering only the drawn rectangle leaves traces next to it.</summary>
    [Fact]
    public void CoveringOnlyTheDrawnRectangleOfAJpegWouldLeaveTraces()
    {
        var area = new PixelRect(41, 26, 19, 13);
        using var first = Pictures.Noise(107, 75);
        using var second = first.Copy();
        second.Erase(SKColors.Red, new SKRectI(area.X, area.Y, area.Right, area.Bottom));
        using var firstImage = LoadedImage.Load(Pictures.Encode(first, FileKind.Jpeg), FileKind.Jpeg);
        using var secondImage = LoadedImage.Load(Pictures.Encode(second, FileKind.Jpeg), FileKind.Jpeg);
        Assert.Equal(new BlockGrid(16, 16, 0, 0), firstImage.Grid);
        Assert.Equal(new PixelRect(30, 14, 36, 36), firstImage.Grid.Cover(area, 107, 75));

        using var naiveFirst = ImageExporter.Render(firstImage, [area], FillColour.Black);
        using var naiveSecond = ImageExporter.Render(secondImage, [area], FillColour.Black);
        Assert.False(naiveFirst.GetPixelSpan().SequenceEqual(naiveSecond.GetPixelSpan()));
    }

    [Fact]
    public void OnlyCoveredPixelsChangeInAPng()
    {
        using var bitmap = Pictures.Noise(64, 48);
        using var image = LoadedImage.Load(Pictures.Encode(bitmap, FileKind.Png), FileKind.Png);
        PixelRect[] areas = [new(5, 6, 7, 8), new(60, 40, 100, 100)];
        using var result = Pictures.Decode(ImageExporter.Export(image, areas, new ImageExportOptions(FileKind.Png, FillColour.Grey)).Bytes);
        for (var y = 0; y < 48; y++)
        {
            for (var x = 0; x < 64; x++)
            {
                var expected = areas.Any(a => a.Contains(x, y)) ? new SKColor(128, 128, 128) : bitmap.GetPixel(x, y);
                Assert.Equal(expected, result.GetPixel(x, y));
            }
        }
    }

    [Theory]
    [InlineData(FileKind.Png)]
    [InlineData(FileKind.Jpeg)]
    public void MetadataAndTrailingDataAreRemoved(FileKind target)
    {
        using var bitmap = Pictures.Noise(40, 30);
        var secret = Encoding.ASCII.GetBytes(Secret);
        var png = Pictures.Encode(bitmap, FileKind.Png);
        foreach (var chunk in (string[])["tEXt", "iTXt", "eXIf", "tIME", "prVt"])
        {
            png = Pictures.WithPngChunk(png, chunk, chunk == "tEXt" ? [.. "Comment\0"u8, .. secret] : secret);
        }

        var jpeg = Pictures.Encode(bitmap, FileKind.Jpeg);
        jpeg = Pictures.WithJpegSegment(jpeg, 0xFE, secret);
        jpeg = Pictures.WithJpegSegment(jpeg, 0xED, secret);
        jpeg = Pictures.WithJpegSegment(jpeg, 0xE1, [.. "http://ns.adobe.com/xap/1.0/\0"u8, .. secret]);
        jpeg = Pictures.WithJpegSegment(jpeg, 0xE1, [.. Pictures.Orientation(1), .. secret]);

        foreach (var (bytes, kind) in (ReadOnlySpan<(byte[], FileKind)>)[(png, FileKind.Png), (jpeg, FileKind.Jpeg)])
        {
            // Data after the end is how cropped screenshots have leaked their uncropped version.
            byte[] original = [.. bytes, .. secret];
            using var image = LoadedImage.Load(original, kind);
            Assert.True(image.ExtraData.Count >= 5, string.Join(", ", image.ExtraData));
            Assert.Contains(image.ExtraData, p => p.Name == "(end)" && p.Length == secret.Length);

            var export = ImageExporter.Export(image, [], new ImageExportOptions(target)).Bytes;
            Assert.True(original.AsSpan().IndexOf(secret) >= 0);
            Assert.True(export.AsSpan().IndexOf(secret) < 0);
            var parts = ImageContainer.Read(export, target);
            Assert.All(parts, p => Assert.True(p.IsEssential, p.Name));
            Assert.Equal(export.Length, parts[^1].Offset + parts[^1].Length);
        }
    }

    [Fact]
    public void HiddenColoursOfTransparentPixelsAreFlattened()
    {
        using var bitmap = new SKBitmap(new SKImageInfo(20, 10, SKColorType.Rgba8888, SKAlphaType.Unpremul));
        var pixels = new byte[bitmap.ByteCount];
        for (var i = 0; i < pixels.Length; i += 4)
        {
            (pixels[i], pixels[i + 1], pixels[i + 2], pixels[i + 3]) = (200, 30, 40, 0);
        }

        const int Point = ((3 * 20) + 3) * 4;
        (pixels[Point], pixels[Point + 1], pixels[Point + 2], pixels[Point + 3]) = (0, 0, 0, 128);
        Marshal.Copy(pixels, 0, bitmap.GetPixels(), pixels.Length);
        var png = Pictures.Encode(bitmap, FileKind.Png);
        using (var original = SKBitmap.Decode(png, bitmap.Info))
        {
            Assert.Equal(new SKColor(200, 30, 40, 0), original.GetPixel(0, 0));
        }

        using var image = LoadedImage.Load(png, FileKind.Png);
        Assert.True(image.HadTransparency);
        using var result = Pictures.Decode(ImageExporter.Export(image, [], new ImageExportOptions(FileKind.Png)).Bytes);
        Assert.Equal(SKColors.White, result.GetPixel(0, 0));
        Assert.InRange(result.GetPixel(3, 3).Red, 126, 128);
        Assert.Equal(255, result.GetPixel(3, 3).Alpha);
    }

    [Fact]
    public void PaletteAndGreyscaleImagesAreRedacted()
    {
        using var grey = new SKBitmap(new SKImageInfo(32, 32, SKColorType.Gray8));
        grey.Erase(SKColors.White);
        using var image = LoadedImage.Load(Pictures.Encode(grey, FileKind.Png), FileKind.Png);
        using var result = Pictures.Decode(ImageExporter.Export(image, [new PixelRect(4, 4, 4, 4)], new ImageExportOptions(FileKind.Png)).Bytes);
        Assert.Equal(SKColors.Black, result.GetPixel(5, 5));
        Assert.Equal(SKColors.White, result.GetPixel(9, 9));
    }

    [Theory]
    [InlineData(FileKind.Png)]
    [InlineData(FileKind.Jpeg)]
    public void TheSafetyCheckRefusesAnUncoveredArea(FileKind format)
    {
        using var bitmap = Pictures.Noise(80, 80);
        var options = new ImageExportOptions(format);
        var bytes = ImageContainer.KeepEssential(Pictures.Encode(bitmap, format), format);
        ImageExporter.Verify(bytes, bitmap, [], options);
        Assert.Throws<RedactionException>(() => ImageExporter.Verify(bytes, bitmap, [new PixelRect(10, 10, 40, 40)], options));
        Assert.Throws<RedactionException>(() => ImageExporter.Verify([.. bytes, 1], bitmap, [], options));
    }

    [Theory]
    [InlineData(FileKind.Png)]
    [InlineData(FileKind.Jpeg)]
    public void DamagedImagesAreRefused(FileKind kind)
    {
        using var bitmap = Pictures.Noise(48, 48);
        var bytes = Pictures.Encode(bitmap, kind);
        foreach (var length in (int[])[8, 20, 40, bytes.Length / 2, bytes.Length - 3])
        {
            Assert.Throws<RedactionException>(() => LoadedImage.Load(bytes[..length], kind).Dispose());
        }

        // Random damage must end in a decoded image or in an explanation, never in another exception.
        var random = new Random(5);
        for (var round = 0; round < 300; round++)
        {
            var damaged = bytes.ToArray();
            for (var i = 0; i < 4; i++)
            {
                damaged[random.Next(damaged.Length)] = (byte)random.Next(256);
            }

            try
            {
                using var image = LoadedImage.Load(damaged, kind);
                ImageExporter.Export(image, [new PixelRect(1, 1, 9, 9)], new ImageExportOptions(FileKind.Png));
            }
            catch (RedactionException)
            {
            }
        }
    }

    [Fact]
    public void HugeDimensionsAreRefusedBeforeDecoding()
    {
        using var bitmap = Pictures.Noise(4, 4);
        var png = Pictures.Encode(bitmap, FileKind.Png);
        byte[] header = [0, 0, 0x4E, 0x20, 0, 0, 0x4E, 0x20, .. png[24..29]];
        var forged = Pictures.WithPngChunk(png, "IHDR", header);
        byte[] onlyForged = [.. forged[..8], .. forged[33..]];
        var error = Assert.Throws<RedactionException>(() => LoadedImage.Load(onlyForged, FileKind.Png).Dispose());
        Assert.Contains("too large", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void RectanglesCoverEveryPixelTheyTouch()
    {
        Assert.Equal(new PixelRect(1, 2, 3, 3), PixelRect.FromCorners(3.1, 4.9, 1.9, 2.0, 100, 100));
        Assert.Equal(new PixelRect(0, 0, 10, 10), PixelRect.FromCorners(-5, -5, 500, 500, 10, 10));
        Assert.True(PixelRect.FromCorners(5, 5, 5, 5, 10, 10).IsEmpty);
        Assert.True(new PixelRect(50, 50, 5, 5).CutTo(10, 10).IsEmpty);
        Assert.Equal(new PixelRect(5, 5, 5, 5), new PixelRect(5, 5, int.MaxValue, int.MaxValue).CutTo(10, 10));
    }

    private static PixelRect Upright(PixelRect r, int orientation, int width, int height)
    {
        var (x, y, w, h) = orientation >= 5 ? (r.Y, r.X, r.Height, r.Width) : (r.X, r.Y, r.Width, r.Height);
        var (uprightWidth, uprightHeight) = orientation >= 5 ? (height, width) : (width, height);
        if (orientation is 2 or 3 or 6 or 7)
        {
            x = uprightWidth - x - w;
        }

        if (orientation is 3 or 4 or 7 or 8)
        {
            y = uprightHeight - y - h;
        }

        return new PixelRect(x, y, w, h);
    }
}
