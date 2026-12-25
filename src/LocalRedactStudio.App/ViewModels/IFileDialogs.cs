namespace LocalRedactStudio.App.ViewModels;

public enum SaveKind
{
    Png,
    Jpeg,
    Text,
    Settings,
}

/// <summary>The file dialogs. Each returns a local path, or null when the user cancels.</summary>
public interface IFileDialogs
{
    Task<string?> PickSourceAsync();

    /// <summary>The dialog asks before it returns the path of an existing file.</summary>
    Task<string?> PickTargetAsync(string suggestedName, SaveKind kind);

    Task<string?> PickSettingsAsync();
}
