using System.Buffers;
using System.Text.RegularExpressions;

namespace LocalRedactStudio.Core.Text;

/// <param name="Findings">Sorted by position, one per place; overlapping findings of several rules are joined.</param>
/// <param name="Warnings">Searches that did not finish. Their results are missing.</param>
public sealed record DetectionResult(IReadOnlyList<TextFinding> Findings, IReadOnlyList<string> Warnings);

/// <summary>Proposes redactions. It cannot find everything, and the user decides what is applied.</summary>
public static class TextDetector
{
    private const int MinRepeatLength = 6;
    private const int MaxRepeatValues = 2_000;

    public static DetectionResult Detect(string text, DetectionSettings settings, CancellationToken cancellation = default)
    {
        var findings = new List<TextFinding>();
        var warnings = new List<string>();
        var custom = settings.CustomPatterns.Select(p => p.Compile()).ToList();
        foreach (var view in ScanView.Create(text))
        {
            foreach (var rule in DetectionRules.All.Where(r => !settings.DisabledRules.Contains(r.Id)))
            {
                Run(rule.Name, rule.Id, rule.Label, view, rule.Find);
            }

            for (var i = 0; i < custom.Count; i++)
            {
                var regex = custom[i];
                Run($"Custom pattern {i + 1}", "custom", "CUSTOM", view, t => DetectionRules.Matches(regex, t));
            }
        }

        // In "://user:password@host" the password and the host look like an email address, but the host may stay.
        var credentialEnds = findings.Where(f => f.RuleId == "url-credentials").Select(f => f.Range.End).ToHashSet();
        findings.RemoveAll(f => f.RuleId == "email" && credentialEnds.Contains(text.IndexOf('@', f.Range.Start, f.Range.Length)));

        if (settings.FindRepeats)
        {
            findings.AddRange(FindRepeats(text, findings, cancellation));
        }

        return new DetectionResult(Join(findings), [.. warnings.Distinct()]);

        void Run(string name, string id, string label, ScanView view, Func<string, IEnumerable<TextRange>> find)
        {
            try
            {
                foreach (var range in find(view.Text))
                {
                    cancellation.ThrowIfCancellationRequested();
                    if (findings.Count >= Limits.MaxFindings)
                    {
                        warnings.Add($"The search stopped after {Limits.MaxFindings:N0} findings. The rest of the text was not checked.");
                        return;
                    }

                    findings.Add(new TextFinding(view.ToOriginal(range.Start, range.Length), id, label));
                }
            }
            catch (RegexMatchTimeoutException)
            {
                warnings.Add($"“{name}” took too long and did not finish. Its results are missing.");
            }
        }
    }

    /// <summary>
    /// Joins findings that overlap into one that covers them all. It takes the label of the longest, and of
    /// the first rule when they are equally long.
    /// </summary>
    public static List<TextFinding> Join(IEnumerable<TextFinding> findings)
    {
        var joined = new List<TextFinding>();
        var longest = 0;
        foreach (var finding in findings.OrderBy(f => f.Range.Start).ThenByDescending(f => f.Range.Length))
        {
            if (joined.Count > 0 && joined[^1].Range.Overlaps(finding.Range))
            {
                var last = joined[^1];
                var range = new TextRange(last.Range.Start, Math.Max(last.Range.End, finding.Range.End) - last.Range.Start);
                joined[^1] = finding.Range.Length > longest ? finding with { Range = range } : last with { Range = range };
                longest = Math.Max(longest, finding.Range.Length);
                continue;
            }

            joined.Add(finding);
            longest = finding.Range.Length;
        }

        return joined;
    }

    private static List<TextFinding> FindRepeats(string text, List<TextFinding> findings, CancellationToken cancellation)
    {
        var secretRules = DetectionRules.All.Where(r => r.IsSecret).Select(r => r.Id).ToHashSet();
        var labels = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var finding in findings.Where(f => secretRules.Contains(f.RuleId)))
        {
            var value = text.Substring(finding.Range.Start, finding.Range.Length);
            if (labels.Count < MaxRepeatValues && IsDistinctive(value))
            {
                labels.TryAdd(value, finding.Label);
            }
        }

        var known = findings.Select(f => f.Range).ToHashSet();
        return [.. FindValues(text, labels.Keys, cancellation)
            .Where(range => !known.Contains(range))
            .Select(range => new TextFinding(range, TextFinding.RepeatRule, labels[text.Substring(range.Start, range.Length)]))];
    }

    /// <summary>Every occurrence of any of the values; the longest one where several start together.</summary>
    internal static IEnumerable<TextRange> FindValues(string text, IReadOnlyCollection<string> values, CancellationToken cancellation = default)
    {
        if (values.Count == 0)
        {
            yield break;
        }

        var search = SearchValues.Create([.. values], StringComparison.Ordinal);
        var byStart = values.OrderByDescending(v => v.Length).ToLookup(v => v[0]);
        var position = 0;
        while (position < text.Length)
        {
            cancellation.ThrowIfCancellationRequested();
            var next = text.AsSpan(position).IndexOfAny(search);
            if (next < 0)
            {
                yield break;
            }

            position += next;
            var value = byStart[text[position]].First(v => string.CompareOrdinal(text, position, v, 0, v.Length) == 0);
            yield return new TextRange(position, value.Length);
            position += value.Length;
        }
    }

    /// <summary>"required" after "password:" is prose; do not mark that word everywhere.</summary>
    private static bool IsDistinctive(string value) =>
        value.Length >= 16 || (value.Length >= MinRepeatLength && value.Any(char.IsLetter) && value.Any(char.IsDigit));
}
