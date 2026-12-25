namespace LocalRedactStudio.Core.Files;

public enum FileKind
{
    Text,
    Png,
    Jpeg,
}

/// <summary>An input file, read once into memory. The file itself is only ever opened for reading.</summary>
public sealed record SourceFile(string FullPath, FileKind Kind, byte[] Bytes)
{
    private static readonly byte[] PngSignature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    private static readonly (string Name, byte[] Signature)[] Unsupported =
    [
        ("GIF image", "GIF8"u8.ToArray()),
        ("BMP image", [0x42, 0x4D, .. "\0"u8]),
        ("TIFF image", [0x49, 0x49, 0x2A, 0x00]),
        ("TIFF image", [0x4D, 0x4D, 0x00, 0x2A]),
        ("PDF document", "%PDF-"u8.ToArray()),
        ("ZIP archive or Office document", [0x50, 0x4B, 0x03, 0x04]),
        ("gzip archive", [0x1F, 0x8B]),
    ];

    public string Name => Path.GetFileName(FullPath);

    public static SourceFile Read(string path)
    {
        var fullPath = Path.GetFullPath(path);
        try
        {
            if (Directory.Exists(fullPath))
            {
                throw new RedactionException("That is a folder. Choose a PNG, JPEG or text file.");
            }

            using var stream = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var bytes = ReadBounded(stream, Limits.MaxImageBytes);
            var kind = Identify(bytes);
            if (kind == FileKind.Text && bytes.Length > Limits.MaxTextBytes)
            {
                throw TooLarge(Limits.MaxTextBytes, "text files");
            }

            return new SourceFile(fullPath, kind, bytes);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            var reason = e switch
            {
                FileNotFoundException or DirectoryNotFoundException => "The file does not exist.",
                UnauthorizedAccessException => "You do not have permission to read the file.",
                _ => "The file could not be read.",
            };
            throw new RedactionException(reason, e);
        }
    }

    /// <summary>Decides by content; a file extension says nothing reliable.</summary>
    public static FileKind Identify(ReadOnlySpan<byte> bytes)
    {
        if (bytes.IsEmpty)
        {
            throw new RedactionException("The file is empty.");
        }

        if (bytes.StartsWith(PngSignature))
        {
            return FileKind.Png;
        }

        if (bytes.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8, 0xFF]))
        {
            return FileKind.Jpeg;
        }

        if (bytes.Length > 12 && bytes.StartsWith("RIFF"u8) && bytes[8..].StartsWith("WEBP"u8))
        {
            throw NotSupported("WebP image");
        }

        foreach (var (name, signature) in Unsupported)
        {
            // "BM" alone also starts ordinary text, so a bitmap additionally needs a NUL among its size bytes.
            var matches = name.StartsWith("BMP", StringComparison.Ordinal)
                ? bytes.StartsWith("BM"u8) && bytes[..Math.Min(bytes.Length, 10)].Contains((byte)0)
                : bytes.StartsWith(signature);
            if (matches)
            {
                throw NotSupported(name);
            }
        }

        return FileKind.Text;
    }

    private static byte[] ReadBounded(Stream stream, int limit)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int read;
        while ((read = stream.Read(chunk)) > 0)
        {
            if (buffer.Length + read > limit)
            {
                throw TooLarge(limit, "images");
            }

            buffer.Write(chunk, 0, read);
        }

        return buffer.ToArray();
    }

    private static RedactionException TooLarge(int limit, string what) =>
        new($"The file is too large. The limit for {what} is {limit / (1024 * 1024)} MB.");

    private static RedactionException NotSupported(string name) =>
        new($"This looks like a {name}. Only PNG, JPEG and plain text files are supported.");
}
