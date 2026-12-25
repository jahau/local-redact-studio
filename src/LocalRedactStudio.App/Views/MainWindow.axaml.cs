using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Platform.Storage;
using LocalRedactStudio.App.ViewModels;

namespace LocalRedactStudio.App.Views;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        DragDrop.SetAllowDrop(this, true);
        AddHandler(DragDrop.DropEvent, OnDrop);
    }

    private void OnDrop(object? sender, DragEventArgs e)
    {
        if (DataContext is MainWindowViewModel { IsBusy: false } viewModel
            && e.DataTransfer.TryGetFiles()?.FirstOrDefault()?.TryGetLocalPath() is { } path)
        {
            _ = viewModel.OpenAsync(path);
        }
    }
}
