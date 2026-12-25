using System.Text;
using LocalRedactStudio.Core;
using LocalRedactStudio.Core.Files;
using LocalRedactStudio.Core.Images;
using LocalRedactStudio.Core.Text;

namespace LocalRedactStudio.Tests;

public class FileTests
{
    [Fact]
    public void TheOriginalIsNeverATarget()
    {
        using var folder = new TemporaryFolder();
        var source = folder["app.log"];
        File.WriteAllText(source, "original");
        foreach (var target in (string[])[source, Path.Combine(folder.FullName, "x", "..", "app.log"), folder["APP.LOG"]])
        {
            Assert.Throws<RedactionException>(() => SafeFileWriter.Write(target, "new"u8.ToArray(), source, replaceExisting: true));
        }

        Assert.Equal("original", File.ReadAllText(source));
        Assert.Equal([source], Directory.GetFiles(folder.FullName));
    }

    [Fact]
    public void LinksToTheOriginalAreRecognised()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Creating links needs extra rights on Windows.");
        using var folder = new TemporaryFolder();
        var source = folder["app.log"];
        File.WriteAllText(source, "original");
        File.CreateSymbolicLink(folder["link.log"], "app.log");
        Directory.CreateSymbolicLink(folder["folder-link"], folder.FullName);
        foreach (var target in (string[])[folder["link.log"], Path.Combine(folder["folder-link"], "app.log")])
        {
            Assert.Throws<RedactionException>(() => SafeFileWriter.Write(target, "new"u8.ToArray(), source, replaceExisting: true));
            Assert.Throws<RedactionException>(() => SafeFileWriter.Write(source, "new"u8.ToArray(), target, replaceExisting: true));
        }

        Assert.Equal("original", File.ReadAllText(source));
    }

    [Fact]
    public void OtherFilesAreReplacedOnlyWithConsentAndCompletely()
    {
        using var folder = new TemporaryFolder();
        var target = folder["out.log"];
        File.WriteAllText(target, "a much longer earlier version with a secret");
        Assert.Throws<RedactionException>(() => SafeFileWriter.Write(target, "new"u8.ToArray(), folder["app.log"], replaceExisting: false));
        Assert.StartsWith("a much longer", File.ReadAllText(target), StringComparison.Ordinal);
        SafeFileWriter.Write(target, "new"u8.ToArray(), folder["app.log"], replaceExisting: true);
        Assert.Equal("new"u8.ToArray(), File.ReadAllBytes(target));
        Assert.Single(Directory.GetFiles(folder.FullName));
    }

    [Fact]
    public void FailedWritesLeaveNothingBehind()
    {
        using var folder = new TemporaryFolder();
        Assert.Throws<RedactionException>(() => SafeFileWriter.Write(folder["missing/out.log"], [1], folder["app.log"], false));
        Assert.Throws<RedactionException>(() => SafeFileWriter.Write(folder.FullName, [1], folder["app.log"], true));
        Assert.Empty(Directory.GetFileSystemEntries(folder.FullName));
    }

    [Fact]
    public void SuggestedNamesDifferFromTheSource()
    {
        Assert.Equal("app-redacted.log", SafeFileWriter.SuggestName(Path.Combine("logs", "app.log"), ".log"));
        Assert.Equal("shot-redacted.png", SafeFileWriter.SuggestName("shot.jpeg", ".png"));
    }

    [Fact]
    public void KindIsDecidedByContent()
    {
        using var folder = new TemporaryFolder();
        using var bitmap = Pictures.Noise(4, 4);
        File.WriteAllBytes(folder["a.txt"], Pictures.Encode(bitmap, FileKind.Png));
        File.WriteAllBytes(folder["b.png"], Pictures.Encode(bitmap, FileKind.Jpeg));
        File.WriteAllText(folder["c.jpg"], "BMW started the engine");
        Assert.Equal(FileKind.Png, SourceFile.Read(folder["a.txt"]).Kind);
        Assert.Equal(FileKind.Jpeg, SourceFile.Read(folder["b.png"]).Kind);
        Assert.Equal(FileKind.Text, SourceFile.Read(folder["c.jpg"]).Kind);
    }

    [Theory]
    [InlineData("GIF89a....", "GIF")]
    [InlineData("%PDF-1.7", "PDF")]
    [InlineData("PK\u0003\u0004....", "ZIP")]
    [InlineData("RIFF....WEBPVP8 ", "WebP")]
    [InlineData("BM\u0001\0\0\0....", "BMP")]
    [InlineData("", "empty")]
    public void OtherFormatsAreExplained(string content, string expected)
    {
        var error = Assert.Throws<RedactionException>(() => SourceFile.Identify(Encoding.Latin1.GetBytes(content)));
        Assert.Contains(expected, error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void MissingFilesAndFoldersAreExplained()
    {
        using var folder = new TemporaryFolder();
        Assert.Contains("does not exist", Assert.Throws<RedactionException>(() => SourceFile.Read(folder["none.log"])).Message, StringComparison.Ordinal);
        Assert.Contains("folder", Assert.Throws<RedactionException>(() => SourceFile.Read(folder.FullName)).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void TooLongTextIsRefused()
    {
        using var folder = new TemporaryFolder();
        File.WriteAllBytes(folder["big.log"], [.. Enumerable.Repeat((byte)'a', Limits.MaxTextBytes + 1)]);
        Assert.Contains("too large", Assert.Throws<RedactionException>(() => SourceFile.Read(folder["big.log"])).Message, StringComparison.Ordinal);
    }

    /// <summary>The application has no code that could send anything anywhere.</summary>
    [Fact]
    public void TheCoreReferencesNoNetworkLibrary()
    {
        var references = typeof(LoadedImage).Assembly.GetReferencedAssemblies().Select(a => a.Name!).ToList();
        Assert.DoesNotContain(references, n => n.StartsWith("System.Net", StringComparison.Ordinal) && n != "System.Net.Primitives");
        Assert.NotNull(typeof(TextDetector));
    }
}
