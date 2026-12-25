using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LocalRedactStudio.Core;
using LocalRedactStudio.Core.Files;
using LocalRedactStudio.Core.Images;
using LocalRedactStudio.Core.Text;

namespace LocalRedactStudio.App.ViewModels;

public sealed partial class MainWindowViewModel(IFileDialogs dialogs) : ObservableObject
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDocument), nameof(Image), nameof(Text))]
    [NotifyCanExecuteChangedFor(nameof(ExportCommand))]
    private DocumentViewModel? _document;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(OpenCommand), nameof(ExportCommand))]
    private bool _isBusy;

    [ObservableProperty]
    private string _statusText = "Open a PNG or JPEG image or a text file. You can also drop a file here.";

    [ObservableProperty]
    private bool _statusIsError;

    public bool HasDocument => Document is not null;

    public ImageDocumentViewModel? Image => Document as ImageDocumentViewModel;

    public TextDocumentViewModel? Text => Document as TextDocumentViewModel;

    private bool CanOpen => !IsBusy;

    private bool CanExport => !IsBusy && Document is not null;

    [RelayCommand(CanExecute = nameof(CanOpen))]
    private async Task Open()
    {
        if (await dialogs.PickSourceAsync() is { } path)
        {
            await OpenAsync(path);
        }
    }

    public Task OpenAsync(string path) => RunAsync(async () =>
    {
        var source = await Task.Run(() => SourceFile.Read(path));
        DocumentViewModel next;
        if (source.Kind == FileKind.Text)
        {
            var text = new TextDocumentViewModel(source, await Task.Run(() => LoadedText.Load(source.Bytes)), dialogs);
            await text.WhenIdleAsync();
            next = text;
        }
        else
        {
            next = new ImageDocumentViewModel(source, await Task.Run(() => LoadedImage.Load(source.Bytes, source.Kind)));
        }

        var previous = Document;
        Document = next;
        previous?.Dispose();
        return "Opened. The original file is only read, never changed.";
    });

    [RelayCommand(CanExecute = nameof(CanExport))]
    private async Task Export()
    {
        if (Document is { } document && await dialogs.PickTargetAsync(document.SuggestedName, document.SaveKind) is { } path)
        {
            await RunAsync(() => document.ExportAsync(path));
        }
    }

    private async Task RunAsync(Func<Task<string>> action)
    {
        IsBusy = true;
        try
        {
            StatusText = await action();
            StatusIsError = false;
        }
        catch (RedactionException e)
        {
            StatusText = e.Message;
            StatusIsError = true;
        }
        catch (Exception e) when (e is OutOfMemoryException or InsufficientMemoryException)
        {
            StatusText = "There is not enough memory for this file.";
            StatusIsError = true;
        }
        finally
        {
            IsBusy = false;
        }
    }
}
