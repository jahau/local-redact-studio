using System.Globalization;
using System.Text;

namespace LocalRedactStudio.Core.Text;

/// <param name="Placeholders">Where the placeholders are in <paramref name="Text"/>.</param>
/// <param name="RemainingValues">
/// How many of the redacted values still appear elsewhere in the text, because the user left them there.
/// </param>
public sealed record RedactedText(string Text, IReadOnlyList<TextRange> Placeholders, int RemainingValues)
{
    /// <summary>UTF-8 without a byte order mark, whatever the source was.</summary>
    public byte[] ToBytes() => new UTF8Encoding(false).GetBytes(Text);
}

/// <summary>Builds a new text from the parts to keep and fixed placeholders. Lengths and values are not hinted at.</summary>
public static class TextRedactor
{
    private const int MinRemainingLength = 4;

    /// <param name="numberValues">
    /// Gives equal values the same number, as in [REDACTED:IP-2], so that a log can still be followed. This
    /// reveals which redacted values are equal.
    /// </param>
    public static RedactedText Apply(string text, IEnumerable<TextFinding> findings, bool numberValues = false)
    {
        var result = new StringBuilder(text.Length);
        var placeholders = new List<TextRange>();
        var values = new HashSet<string>(StringComparer.Ordinal);
        var numbers = new Dictionary<(string Label, string Value), int>();
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        var position = 0;
        foreach (var finding in TextDetector.Join(findings.Select(f => f with { Range = WholeCharacters(text, f.Range) }).Where(f => f.Range.Length > 0)))
        {
            var value = text.Substring(finding.Range.Start, finding.Range.Length);
            values.Add(value);
            result.Append(text, position, finding.Range.Start - position);
            var placeholder = $"[REDACTED:{finding.Label}{(numberValues ? "-" + Number(finding.Label, value).ToString(CultureInfo.InvariantCulture) : "")}]";
            placeholders.Add(new TextRange(result.Length, placeholder.Length));
            result.Append(placeholder);
            position = finding.Range.End;
        }

        result.Append(text, position, text.Length - position);
        var redacted = result.ToString();
        return new RedactedText(redacted, placeholders, CountRemaining(redacted, placeholders, values));

        int Number(string label, string value)
        {
            if (!numbers.TryGetValue((label, value), out var number))
            {
                number = counts.GetValueOrDefault(label) + 1;
                counts[label] = number;
                numbers.Add((label, value), number);
            }

            return number;
        }
    }

    /// <summary>Cuts to the text and never splits a character that takes two UTF-16 units.</summary>
    internal static TextRange WholeCharacters(string text, TextRange range)
    {
        var start = Math.Clamp(range.Start, 0, text.Length);
        var end = Math.Clamp(range.End, start, text.Length);
        if (start == end)
        {
            return new TextRange(start, 0);
        }

        if (start > 0 && char.IsLowSurrogate(text[start]) && char.IsHighSurrogate(text[start - 1]))
        {
            start--;
        }

        if (end < text.Length && char.IsHighSurrogate(text[end - 1]) && char.IsLowSurrogate(text[end]))
        {
            end++;
        }

        return new TextRange(start, end - start);
    }

    private static int CountRemaining(string redacted, List<TextRange> placeholders, HashSet<string> values)
    {
        var remaining = new HashSet<string>(StringComparer.Ordinal);
        var index = 0;
        foreach (var range in TextDetector.FindValues(redacted, [.. values.Where(v => v.Length >= MinRemainingLength)]))
        {
            while (index < placeholders.Count && placeholders[index].End <= range.Start)
            {
                index++;
            }

            if (index >= placeholders.Count || !placeholders[index].Overlaps(range))
            {
                remaining.Add(redacted.Substring(range.Start, range.Length));
            }
        }

        return remaining.Count;
    }
}
