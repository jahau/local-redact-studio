using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using LocalRedactStudio.App.ViewModels;
using LocalRedactStudio.App.Views;

namespace LocalRedactStudio.App;

public partial class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var window = new MainWindow();
            var viewModel = new MainWindowViewModel(new FileDialogs(window));
            window.DataContext = viewModel;
            desktop.MainWindow = window;
            if (desktop.Args is [var path, ..] && !string.IsNullOrWhiteSpace(path))
            {
                _ = viewModel.OpenAsync(path);
            }
        }

        base.OnFrameworkInitializationCompleted();
    }
}
