namespace LocalRedactStudio.Core.Text;

public readonly record struct TextRange(int Start, int Length)
{
    public int End => Start + Length;

    public bool Overlaps(TextRange other) => Start < other.End && other.Start < End;
}

/// <summary>A proposed redaction.</summary>
/// <param name="RuleId">The rule that proposed it, or <see cref="ManualRule"/> or <see cref="RepeatRule"/>.</param>
/// <param name="Label">The word in the placeholder, for example EMAIL.</param>
public sealed record TextFinding(TextRange Range, string RuleId, string Label)
{
    public const string ManualRule = "manual";
    public const string RepeatRule = "repeat";
}
