using Avalonia.Controls;
using Avalonia.Platform.Storage;
using LocalRedactStudio.App.ViewModels;

namespace LocalRedactStudio.App.Views;

/// <summary>The system's open and save dialogs.</summary>
internal sealed class FileDialogs(TopLevel owner) : IFileDialogs
{
    private static readonly FilePickerFileType Png = new("PNG image") { Patterns = ["*.png"] };
    private static readonly FilePickerFileType Jpeg = new("JPEG image") { Patterns = ["*.jpg", "*.jpeg"] };
    private static readonly FilePickerFileType Text = new("Text file") { Patterns = ["*.log", "*.txt", "*.json", "*.xml", "*.yaml", "*.yml", "*.csv", "*.ini", "*.conf", "*.env"] };
    private static readonly FilePickerFileType Settings = new("Detection settings") { Patterns = ["*.json"] };

    public Task<string?> PickSourceAsync() => OpenAsync(
        "Open an image or a text file",
        new FilePickerFileType("Images and text files") { Patterns = [.. Png.Patterns!, .. Jpeg.Patterns!, .. Text.Patterns!] },
        FilePickerFileTypes.All);

    public Task<string?> PickSettingsAsync() => OpenAsync("Load detection settings", Settings);

    public async Task<string?> PickTargetAsync(string suggestedName, SaveKind kind)
    {
        var type = kind switch
        {
            SaveKind.Png => Png,
            SaveKind.Jpeg => Jpeg,
            SaveKind.Settings => Settings,
            _ => Text,
        };
        var file = await owner.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = kind == SaveKind.Settings ? "Save detection settings" : "Save a redacted copy",
            SuggestedFileName = suggestedName,
            DefaultExtension = Path.GetExtension(suggestedName).TrimStart('.'),
            ShowOverwritePrompt = true,
            FileTypeChoices = [type, FilePickerFileTypes.All],
        });
        return file?.TryGetLocalPath();
    }

    private async Task<string?> OpenAsync(string title, params FilePickerFileType[] types)
    {
        var files = await owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = title, AllowMultiple = false, FileTypeFilter = types });
        return files.Count > 0 ? files[0].TryGetLocalPath() : null;
    }
}
