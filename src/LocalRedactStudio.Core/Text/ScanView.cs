using System.Globalization;

namespace LocalRedactStudio.Core.Text;

/// <summary>
/// The text as the detection patterns see it, with a way back to positions in the original. Invisible
/// characters and terminal colour codes can split a secret so that a pattern no longer matches it.
/// </summary>
internal sealed class ScanView
{
    private readonly int[]? _positions;
    private readonly int _originalLength;

    private ScanView(string text, int[]? positions, int originalLength)
    {
        Text = text;
        _positions = positions;
        _originalLength = originalLength;
    }

    public string Text { get; }

    /// <summary>
    /// One view with colour codes and invisible characters taken out (finds split values) and, only when
    /// there are colour codes, one with spaces in their place (finds values that touch a colour code).
    /// </summary>
    public static IEnumerable<ScanView> Create(string original)
    {
        yield return Build(original, colourCodesAsSpaces: false);
        if (original.Contains('\u001b', StringComparison.Ordinal))
        {
            yield return Build(original, colourCodesAsSpaces: true);
        }
    }

    public TextRange ToOriginal(int start, int length)
    {
        if (_positions is null)
        {
            return new TextRange(start, length);
        }

        var from = _positions[start];
        var last = _positions[start + length - 1];
        return new TextRange(from, Math.Min(last + 1, _originalLength) - from);
    }

    private static ScanView Build(string original, bool colourCodesAsSpaces)
    {
        if (!original.AsSpan().ContainsAnyExceptInRange(' ', '~') || !NeedsMapping(original))
        {
            return new ScanView(original, null, original.Length);
        }

        var text = new char[original.Length];
        var positions = new int[original.Length];
        var count = 0;
        for (var i = 0; i < original.Length; i++)
        {
            var c = original[i];
            var codeLength = ColourCodeLength(original, i);
            if (codeLength > 0)
            {
                for (var j = 0; colourCodesAsSpaces && j < codeLength; j++)
                {
                    positions[count] = i + j;
                    text[count++] = ' ';
                }

                i += codeLength - 1;
                continue;
            }

            if (IsInvisible(c))
            {
                continue;
            }

            positions[count] = i;
            text[count++] = Simplify(c);
        }

        return new ScanView(new string(text, 0, count), positions, original.Length);
    }

    private static bool NeedsMapping(string text)
    {
        foreach (var c in text)
        {
            if (c == '\u001b' || (c > '~' && (IsInvisible(c) || Simplify(c) != c)))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Soft hyphens, zero-width and direction characters.</summary>
    internal static bool IsInvisible(char c) =>
        c > '~' && (char.GetUnicodeCategory(c) == UnicodeCategory.Format || c is >= '\uFE00' and <= '\uFE0F');

    /// <summary>Full-width letters, digits and punctuation, as typed with East Asian keyboards.</summary>
    private static char Simplify(char c) => c switch
    {
        >= '\uFF01' and <= '\uFF5E' => (char)(c - 0xFEE0),
        '\u3002' or '\uFF61' => '.',
        '\u00A0' or '\u3000' => ' ',
        _ => c,
    };

    /// <summary>The length of an "ESC [ … letter" sequence at this position, or 0.</summary>
    private static int ColourCodeLength(string text, int start)
    {
        if (text[start] != '\u001b' || start + 1 >= text.Length || text[start + 1] != '[')
        {
            return 0;
        }

        for (var i = start + 2; i < text.Length && i < start + 64; i++)
        {
            if (text[i] is >= '@' and <= '~')
            {
                return i - start + 1;
            }

            if (text[i] is < ' ' or > '?')
            {
                break;
            }
        }

        return 0;
    }
}
