using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LocalRedactStudio.Core;
using LocalRedactStudio.Core.Files;
using LocalRedactStudio.Core.Text;

namespace LocalRedactStudio.App.ViewModels;

/// <summary>A built-in rule with its switch.</summary>
public sealed partial class RuleViewModel(DetectionRule rule, Action changed) : ObservableObject
{
    [ObservableProperty]
    private bool _isEnabled = true;

    public string Id => rule.Id;

    public string Name => rule.Name;

    public string Description => rule.Description;

    partial void OnIsEnabledChanged(bool value) => changed();
}

/// <summary>A proposed redaction. It is applied only while <see cref="IsAccepted"/> is on.</summary>
public sealed partial class FindingViewModel(TextFinding finding, int line, string value, string source, bool isAccepted, Action<FindingViewModel> changed)
    : ObservableObject
{
    [ObservableProperty]
    private bool _isAccepted = isAccepted;

    public TextFinding Finding => finding;

    public int Line => line;

    public string Value => value;

    public string Source => source;

    public string Description => $"Line {line}, {source}: {value}";

    partial void OnIsAcceptedChanged(bool value) => changed(this);
}

public sealed partial class TextDocumentViewModel : DocumentViewModel
{
    private const int MaxShownValue = 80;

    private readonly IFileDialogs _dialogs;
    private readonly LoadedText _loaded;
    private readonly int[] _lineStarts;
    private readonly List<TextFinding> _manual = [];
    private readonly HashSet<TextRange> _rejected = [];
    private CancellationTokenSource _running = new();
    private Task _idle = Task.CompletedTask;
    private bool _searchDue;
    private bool _suspended;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Summary), nameof(Marks))]
    private IReadOnlyList<FindingViewModel> _findings = [];

    [ObservableProperty]
    private FindingViewModel? _selectedFinding;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Remaining), nameof(HasRemaining))]
    private RedactedText _result = new("", [], 0);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasWarnings))]
    private string _warnings = "";

    [ObservableProperty]
    private bool _findRepeats = true;

    [ObservableProperty]
    private bool _numberValues;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RedactSelectionCommand))]
    private TextRange _selection;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AddPatternCommand))]
    private string _newPattern = "";

    [ObservableProperty]
    private bool _newPatternIsRegex;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPatternError))]
    private string _patternError = "";

    public TextDocumentViewModel(SourceFile source, LoadedText loaded, IFileDialogs dialogs)
        : base(source)
    {
        _dialogs = dialogs;
        _loaded = loaded;
        _lineStarts = FindLineStarts(loaded.Text);
        Rules = [.. DetectionRules.All.Select(r => new RuleViewModel(r, Search))];
        _result = new RedactedText(loaded.Text, [], 0);
        Search();
    }

    public string Text => _loaded.Text;

    public string? Note => _loaded.Note;

    public bool HasNote => Note is not null;

    public bool HasWarnings => Warnings.Length > 0;

    public string Remaining => RemainingNote(Result.RemainingValues);

    public bool HasRemaining => Result.RemainingValues > 0;

    public bool HasPatternError => PatternError.Length > 0;

    public IReadOnlyList<RuleViewModel> Rules { get; }

    public ObservableCollection<CustomPattern> CustomPatterns { get; } = [];

    /// <summary>The proposals to mark in the original.</summary>
    public IReadOnlyList<(TextRange Range, bool Accepted)> Marks => [.. Findings.Select(f => (f.Finding.Range, f.IsAccepted))];

    public string Summary
    {
        get
        {
            var accepted = Findings.Count(f => f.IsAccepted);
            return Findings.Count == 0 ? "Nothing found" : $"{accepted:N0} of {Findings.Count:N0} will be redacted";
        }
    }

    public override string Details => $"{_lineStarts.Length:N0} lines, {_loaded.EncodingName}";

    public override SaveKind SaveKind => SaveKind.Text;

    public override string SuggestedName =>
        SafeFileWriter.SuggestName(SourcePath, Path.GetExtension(SourcePath) is { Length: > 0 } extension ? extension : ".txt");

    public DetectionSettings Settings => new()
    {
        DisabledRules = [.. Rules.Where(r => !r.IsEnabled).Select(r => r.Id)],
        CustomPatterns = [.. CustomPatterns],
        FindRepeats = FindRepeats,
    };

    /// <summary>Completes when the findings and the result match the current settings.</summary>
    public async Task WhenIdleAsync()
    {
        Task current;
        do
        {
            current = _idle;
            await current;
        }
        while (current != _idle);
    }

    public override async Task<string> ExportAsync(string targetPath)
    {
        await WhenIdleAsync();
        var result = Result;
        await Task.Run(() => SafeFileWriter.Write(targetPath, result.ToBytes(), SourcePath, replaceExisting: true));
        var replaced = result.Placeholders.Count == 1 ? "One place was" : $"{result.Placeholders.Count:N0} places were";
        var remaining = result.RemainingValues == 0 ? "" : $" {RemainingNote(result.RemainingValues)}";
        return $"Saved {Path.GetFileName(targetPath)}. {replaced} replaced.{remaining} Read the file before you share it: automatic search misses things.";
    }

    private static string RemainingNote(int count) => count == 1
        ? "One redacted value still appears elsewhere in the text."
        : $"{count:N0} redacted values still appear elsewhere in the text.";

    /// <summary>Redacts a part of the original that the user marked.</summary>
    public void AddManual(IEnumerable<TextRange> ranges)
    {
        foreach (var range in ranges.Where(r => r.Length > 0))
        {
            _manual.Add(new TextFinding(range, TextFinding.ManualRule, "MANUAL"));
            _rejected.RemoveWhere(r => r.Overlaps(range));
        }

        Search();
    }

    protected override void Dispose(bool disposing) => _running.Cancel();

    private bool CanRedactSelection => Selection.Length > 0;

    [RelayCommand(CanExecute = nameof(CanRedactSelection))]
    private void RedactSelection()
    {
        AddManual([Selection]);
        Selection = default;
    }

    private bool CanAddPattern => !string.IsNullOrWhiteSpace(NewPattern);

    [RelayCommand(CanExecute = nameof(CanAddPattern))]
    private void AddPattern()
    {
        var pattern = new CustomPattern(NewPattern, NewPatternIsRegex);
        try
        {
            pattern.Validate();
            if (CustomPatterns.Count >= Limits.MaxCustomPatterns)
            {
                throw new RedactionException($"There can be at most {Limits.MaxCustomPatterns} custom patterns.");
            }
        }
        catch (RedactionException e)
        {
            PatternError = e.Message;
            return;
        }

        PatternError = "";
        NewPattern = "";
        if (!CustomPatterns.Contains(pattern))
        {
            CustomPatterns.Add(pattern);
            Search();
        }
    }

    [RelayCommand]
    private void RemovePattern(CustomPattern pattern)
    {
        CustomPatterns.Remove(pattern);
        Search();
    }

    [RelayCommand]
    private void AcceptAll() => SetAll(true);

    [RelayCommand]
    private void RejectAll() => SetAll(false);

    [RelayCommand]
    private async Task LoadSettings()
    {
        if (await _dialogs.PickSettingsAsync() is not { } path)
        {
            return;
        }

        try
        {
            var settings = DetectionSettings.FromJson(LoadedText.Load(SourceFile.Read(path).Bytes).Text);
            _suspended = true;
            foreach (var rule in Rules)
            {
                rule.IsEnabled = !settings.DisabledRules.Contains(rule.Id);
            }

            CustomPatterns.Clear();
            foreach (var pattern in settings.CustomPatterns)
            {
                CustomPatterns.Add(pattern);
            }

            FindRepeats = settings.FindRepeats;
            PatternError = "";
        }
        catch (RedactionException e)
        {
            PatternError = e.Message;
        }
        finally
        {
            _suspended = false;
        }

        Search();
    }

    [RelayCommand]
    private async Task SaveSettings()
    {
        if (await _dialogs.PickTargetAsync("detection-settings.json", SaveKind.Settings) is not { } path)
        {
            return;
        }

        try
        {
            SafeFileWriter.Write(path, System.Text.Encoding.UTF8.GetBytes(Settings.ToJson()), SourcePath, replaceExisting: true);
            PatternError = "";
        }
        catch (RedactionException e)
        {
            PatternError = e.Message;
        }
    }

    partial void OnFindRepeatsChanged(bool value) => Search();

    partial void OnNumberValuesChanged(bool value) => Rebuild();

    private void SetAll(bool accepted)
    {
        _suspended = true;
        foreach (var finding in Findings)
        {
            finding.IsAccepted = accepted;
        }

        _suspended = false;
        Rebuild();
    }

    private void OnAcceptedChanged(FindingViewModel finding)
    {
        if (finding.IsAccepted)
        {
            _rejected.Remove(finding.Finding.Range);
        }
        else
        {
            _rejected.Add(finding.Finding.Range);
        }

        if (!_suspended)
        {
            Rebuild();
        }
    }

    private void Search() => Refresh(search: true);

    private void Rebuild()
    {
        OnPropertyChanged(nameof(Summary));
        OnPropertyChanged(nameof(Marks));
        Refresh(search: false);
    }

    /// <summary>
    /// Brings the findings and the result up to date in the background, instead of whatever is still running.
    /// A search that is cut short stays due and is done by the next run.
    /// </summary>
    private void Refresh(bool search)
    {
        if (_suspended)
        {
            return;
        }

        _searchDue |= search;
        _running.Cancel();
        _running = new CancellationTokenSource();
        _idle = RefreshAsync(_running.Token);
    }

    private async Task RefreshAsync(CancellationToken cancellation)
    {
        try
        {
            if (_searchDue)
            {
                await SearchAsync(cancellation);
                _searchDue = false;
            }

            TextFinding[] accepted = [.. Findings.Where(f => f.IsAccepted).Select(f => f.Finding)];
            var number = NumberValues;
            var result = await Task.Run(() => TextRedactor.Apply(Text, accepted, number), cancellation);
            cancellation.ThrowIfCancellationRequested();
            Result = result;
        }
        catch (OperationCanceledException)
        {
            // A newer run has taken over.
        }
    }

    /// <summary>Manual marks and rejected proposals are kept. A mark absorbs the proposals it touches.</summary>
    private async Task SearchAsync(CancellationToken cancellation)
    {
        var settings = Settings;
        TextFinding[] manual = [.. _manual];
        var rejected = _rejected.ToHashSet();
        var (findings, warnings) = await Task.Run(
            () =>
            {
                var detected = TextDetector.Detect(Text, settings, cancellation);
                var all = manual.Length == 0 ? detected.Findings : TextDetector.Join([.. manual, .. detected.Findings]);
                return (all.Select(f => Describe(f, !rejected.Contains(f.Range))).ToList(), detected.Warnings);
            },
            cancellation);
        cancellation.ThrowIfCancellationRequested();
        Findings = findings;
        Warnings = string.Join(" ", warnings);
    }

    private FindingViewModel Describe(TextFinding finding, bool accepted)
    {
        var (start, length) = (finding.Range.Start, finding.Range.Length);
        var shown = Text.Substring(start, Math.Min(length, MaxShownValue)).ReplaceLineEndings(" ");
        var source = finding.RuleId switch
        {
            TextFinding.ManualRule => "Marked by you",
            TextFinding.RepeatRule => "Repeated value",
            "custom" => "Custom pattern",
            var id => DetectionRules.All.First(r => r.Id == id).Name,
        };
        return new FindingViewModel(finding, LineOf(start), length > MaxShownValue ? shown + "…" : shown, source, accepted, OnAcceptedChanged);
    }

    private int LineOf(int position)
    {
        var index = Array.BinarySearch(_lineStarts, position);
        return index >= 0 ? index + 1 : ~index;
    }

    private static int[] FindLineStarts(string text)
    {
        var starts = new List<int> { 0 };
        for (var i = text.IndexOf('\n'); i >= 0 && i + 1 < text.Length; i = text.IndexOf('\n', i + 1))
        {
            starts.Add(i + 1);
        }

        return [.. starts];
    }
}
