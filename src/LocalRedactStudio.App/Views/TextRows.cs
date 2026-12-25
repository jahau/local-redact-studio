namespace LocalRedactStudio.App.Views;

/// <summary>A piece of a line that fits the width of the view.</summary>
/// <param name="Line">The line number, or 0 when the row continues the line above.</param>
internal readonly record struct TextRow(int Line, int Start, int Length)
{
    public int End => Start + Length;
}

/// <summary>Splits text into rows. Every character belongs to a visible row, so nothing is left out of a review.</summary>
internal static class TextRows
{
    public static List<TextRow> Split(string text, int columns)
    {
        columns = Math.Max(columns, 2);
        var rows = new List<TextRow>();
        var line = 1;
        var start = 0;
        while (start <= text.Length)
        {
            var newline = text.IndexOf('\n', start);
            var end = newline < 0 ? text.Length : newline;
            if (newline >= 0 || end > start || rows.Count == 0)
            {
                AddLine(rows, text, line, start, end > start && text[end - 1] == '\r' ? end - 1 : end, columns);
            }

            if (newline < 0)
            {
                break;
            }

            start = newline + 1;
            line++;
        }

        return rows;
    }

    /// <summary>
    /// The characters to draw, one for one with the source. Invisible and control characters become visible
    /// ones: they cannot reorder or hide what the user is reviewing.
    /// </summary>
    public static string ToVisible(ReadOnlySpan<char> text)
    {
        var visible = text.ToArray();
        foreach (ref var c in visible.AsSpan())
        {
            c = c switch
            {
                '\t' => ' ',
                < ' ' => (char)(0x2400 + c),
                '\u007F' => '\u2421',
                (>= '\u0080' and < '\u00A0') or '\u2028' or '\u2029' => '\u00B7',
                > '~' when char.GetUnicodeCategory(c) == System.Globalization.UnicodeCategory.Format => '\u00B7',
                _ => c,
            };
        }

        return new string(visible);
    }

    private static void AddLine(List<TextRow> rows, string text, int line, int start, int end, int columns)
    {
        var number = line;
        while (true)
        {
            var width = 0;
            var position = start;
            while (position < end)
            {
                var units = char.IsHighSurrogate(text[position]) && position + 1 < end && char.IsLowSurrogate(text[position + 1]) ? 2 : 1;
                // Wide characters (East Asian scripts, emoji) take two columns.
                var needed = units == 2 || text[position] >= '\u1100' ? 2 : 1;
                if (width + needed > columns)
                {
                    break;
                }

                width += needed;
                position += units;
            }

            rows.Add(new TextRow(number, start, position - start));
            if (position >= end)
            {
                return;
            }

            number = 0;
            start = position;
        }
    }
}
