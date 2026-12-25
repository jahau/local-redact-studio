namespace LocalRedactStudio.Core.Files;

/// <summary>
/// Writes an export as a new file. The source file is never a valid target, and any other existing file
/// is replaced only when the caller says the user agreed to it.
/// </summary>
public static class SafeFileWriter
{
    public static void Write(string targetPath, byte[] content, string sourcePath, bool replaceExisting)
    {
        var target = Path.GetFullPath(targetPath);
        if (IsSameFile(target, sourcePath))
        {
            throw new RedactionException("The original file is never overwritten. Choose another file name.");
        }

        if (Directory.Exists(target))
        {
            throw new RedactionException("That is a folder. Choose a file name.");
        }

        if (!replaceExisting && File.Exists(target))
        {
            throw new RedactionException("A file with that name already exists. Choose another file name.");
        }

        // The content goes to a new file which is then renamed. Writing over an existing file in place could
        // leave the end of its old content behind.
        var temporary = Path.Combine(Path.GetDirectoryName(target)!, $".{Guid.NewGuid():N}.tmp");
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(content);
                stream.Flush(flushToDisk: true);
            }

            File.Move(temporary, target, replaceExisting);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            TryDelete(temporary);
            throw new RedactionException("The file could not be saved. Check that the folder exists and is writable.", e);
        }
    }

    /// <summary>
    /// True when both paths lead to one file through any symbolic links. Case is ignored on every system:
    /// refusing too much is harmless here.
    /// </summary>
    public static bool IsSameFile(string first, string second) =>
        string.Equals(ResolveLinks(first), ResolveLinks(second), StringComparison.OrdinalIgnoreCase);

    /// <summary>"C:\logs\app.log" becomes "app-redacted.log"; never the source's own name.</summary>
    public static string SuggestName(string sourcePath, string extension) =>
        Path.GetFileNameWithoutExtension(sourcePath) + "-redacted" + extension;

    private static string ResolveLinks(string path, int depth = 0)
    {
        var full = Path.GetFullPath(path);
        var root = Path.GetPathRoot(full) ?? "";
        var current = root;
        foreach (var part in full[root.Length..].Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
        {
            current = Path.Combine(current, part);
            try
            {
                FileSystemInfo info = Directory.Exists(current) ? new DirectoryInfo(current) : new FileInfo(current);
                if (depth < 40 && info.LinkTarget is { } link)
                {
                    current = ResolveLinks(Path.Combine(Path.GetDirectoryName(current) ?? root, link), depth + 1);
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Not readable: keep the unresolved name for this part.
            }
        }

        return current;
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Nothing more can be done; the file holds redacted content only.
        }
    }
}
