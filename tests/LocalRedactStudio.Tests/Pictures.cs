using System.Buffers.Binary;
using System.Text;
using LocalRedactStudio.Core.Files;
using SkiaSharp;

namespace LocalRedactStudio.Tests;

/// <summary>Builds image files for the tests, including parts that normal encoders do not write.</summary>
internal static class Pictures
{
    /// <summary>Noise, so that every pixel carries information that a redaction must remove.</summary>
    public static SKBitmap Noise(int width, int height, int seed = 1)
    {
        var bitmap = new SKBitmap(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Unpremul));
        var random = new Random(seed);
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                bitmap.SetPixel(x, y, new SKColor((byte)random.Next(256), (byte)random.Next(256), (byte)random.Next(256)));
            }
        }

        return bitmap;
    }

    public static byte[] Encode(SKBitmap bitmap, FileKind kind, SKJpegEncoderDownsample sampling = SKJpegEncoderDownsample.Downsample420)
    {
        using var pixmap = bitmap.PeekPixels();
        using var data = kind == FileKind.Png
            ? pixmap.Encode(SKPngEncoderOptions.Default)
            : pixmap.Encode(new SKJpegEncoderOptions(90, sampling, SKJpegEncoderAlphaOption.Ignore));
        return data!.ToArray();
    }

    public static SKBitmap Decode(byte[] bytes) =>
        SKBitmap.Decode(bytes) ?? throw new InvalidOperationException("The test image cannot be decoded.");

    /// <summary>Inserts a chunk directly after IHDR.</summary>
    public static byte[] WithPngChunk(byte[] png, string type, byte[] data)
    {
        const int AfterHeader = 8 + 25;
        var chunk = new byte[data.Length + 12];
        BinaryPrimitives.WriteInt32BigEndian(chunk, data.Length);
        Encoding.ASCII.GetBytes(type).CopyTo(chunk, 4);
        data.CopyTo(chunk, 8);
        BinaryPrimitives.WriteUInt32BigEndian(chunk.AsSpan(8 + data.Length), Crc32(chunk.AsSpan(4, data.Length + 4)));
        return [.. png[..AfterHeader], .. chunk, .. png[AfterHeader..]];
    }

    /// <summary>Inserts a segment directly after the start marker.</summary>
    public static byte[] WithJpegSegment(byte[] jpeg, byte marker, byte[] body)
    {
        var length = body.Length + 2;
        return [0xFF, 0xD8, 0xFF, marker, (byte)(length >> 8), (byte)length, .. body, .. jpeg[2..]];
    }

    /// <summary>A minimal EXIF block that holds only an orientation.</summary>
    public static byte[] Orientation(int value) =>
        [.. "Exif\0\0"u8, .. "MM"u8, 0, 42, 0, 0, 0, 8, 0, 1, 0x01, 0x12, 0, 3, 0, 0, 0, 1, 0, (byte)value, 0, 0, 0, 0, 0, 0];

    private static uint Crc32(ReadOnlySpan<byte> bytes)
    {
        var crc = 0xFFFFFFFF;
        foreach (var b in bytes)
        {
            crc ^= b;
            for (var i = 0; i < 8; i++)
            {
                crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320 : crc >> 1;
            }
        }

        return ~crc;
    }
}

/// <summary>A folder that is removed after the test.</summary>
internal sealed class TemporaryFolder : IDisposable
{
    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("local-redact-studio-tests-");

    public string this[string name] => Path.Combine(_directory.FullName, name);

    public string FullName => _directory.FullName;

    public void Dispose() => _directory.Delete(recursive: true);
}
