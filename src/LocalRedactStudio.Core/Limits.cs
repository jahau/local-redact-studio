namespace LocalRedactStudio.Core;

/// <summary>Upper bounds on what is read, so that a hostile or accidental file cannot exhaust memory.</summary>
public static class Limits
{
    public const int MaxImageBytes = 64 * 1024 * 1024;

    /// <summary>Longest side of an image in pixels.</summary>
    public const int MaxImageSide = 20_000;

    /// <summary>Width times height. One decoded copy takes four bytes per pixel.</summary>
    public const long MaxImagePixels = 64_000_000;

    public const int MaxTextBytes = 20 * 1024 * 1024;

    public const int MaxFindings = 500_000;

    public const int MaxCustomPatterns = 100;

    public const int MaxPatternLength = 1_000;
}
