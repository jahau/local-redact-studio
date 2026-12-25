using System.ComponentModel;
using Avalonia.Controls;
using LocalRedactStudio.App.ViewModels;

namespace LocalRedactStudio.App.Views;

public partial class TextView : UserControl
{
    private TextDocumentViewModel? _document;

    public TextView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => Follow(DataContext as TextDocumentViewModel);
    }

    private void Follow(TextDocumentViewModel? document)
    {
        if (_document is not null)
        {
            _document.PropertyChanged -= OnDocumentChanged;
        }

        _document = document;
        if (document is not null)
        {
            document.PropertyChanged += OnDocumentChanged;
            ShowResultText(document);
        }
    }

    private void OnDocumentChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_document is not { } document)
        {
            return;
        }

        if (e.PropertyName == nameof(TextDocumentViewModel.Result))
        {
            ShowResultText(document);
        }
        else if (e.PropertyName == nameof(TextDocumentViewModel.SelectedFinding) && document.SelectedFinding is { } finding)
        {
            document.ShowResult = false;
            Original.ScrollTo(finding.Finding.Range.Start);
        }
    }

    /// <summary>Text and marks belong together, so they are set in one go.</summary>
    private void ShowResultText(TextDocumentViewModel document)
    {
        Redacted.Marks = [];
        Redacted.Text = document.Result.Text;
        Redacted.Marks = [.. document.Result.Placeholders.Select(p => (p, true))];
    }
}
