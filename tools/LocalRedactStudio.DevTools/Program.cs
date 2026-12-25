using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using LocalRedactStudio.App.ViewModels;
using LocalRedactStudio.App.Views;
using LocalRedactStudio.Core.Files;
using LocalRedactStudio.Core.Images;
using LocalRedactStudio.Core.Text;

namespace LocalRedactStudio.DevTools;

/// <summary>Usage: DevTools examples DIR | screenshots EXAMPLES_DIR OUT_DIR.</summary>
internal static class Program
{
    public static int Main(string[] args)
    {
        AppBuilder.Configure<App.App>()
            .UseSkia()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
            .WithInterFont()
            .With(new FontManagerOptions { DefaultFamilyName = App.Program.DefaultFontFamily })
            .SetupWithoutStarting();
        switch (args)
        {
            case ["examples", var directory]:
                WriteExamples(directory);
                return 0;
            case ["screenshots", var examples, var output]:
                Directory.CreateDirectory(output);
                Wait(TakeScreenshots(examples, output));
                return 0;
            default:
                Console.Error.WriteLine("usage: examples DIR | screenshots EXAMPLES_DIR OUT_DIR");
                return 2;
        }
    }

    /// <summary>Writes the picture, and redacts it and the committed log with the code the application uses.</summary>
    private static void WriteExamples(string directory)
    {
        var picture = ExampleImage.Draw();
        File.WriteAllBytes(Path.Combine(directory, "console-before.png"), picture);
        using var image = LoadedImage.Load(picture, FileKind.Png);
        File.WriteAllBytes(
            Path.Combine(directory, "console-after.png"),
            ImageExporter.Export(image, ExampleImage.Areas, new ImageExportOptions(FileKind.Png)).Bytes);

        var log = LoadedText.Load(File.ReadAllBytes(Path.Combine(directory, "server-before.log"))).Text;
        var settings = DetectionSettings.FromJson(File.ReadAllText(Path.Combine(directory, "detection-settings.json")));
        var result = TextRedactor.Apply(log, TextDetector.Detect(log, settings).Findings, numberValues: true);
        File.WriteAllBytes(Path.Combine(directory, "server-after.log"), result.ToBytes());
    }

    private static async Task TakeScreenshots(string examples, string output)
    {
        var viewModel = new MainWindowViewModel(new NoDialogs());
        var window = new MainWindow { DataContext = viewModel, Width = 1280, Height = 800 };
        window.Show();

        await viewModel.OpenAsync(Path.Combine(examples, "console-before.png"));
        foreach (var area in ExampleImage.Areas)
        {
            viewModel.Image!.Add(area);
        }

        Capture(window, output, "image-proposed.png");
        viewModel.Image!.ShowResult = true;
        Capture(window, output, "image-result.png");

        await viewModel.OpenAsync(Path.Combine(examples, "server-before.log"));
        viewModel.Text!.NewPattern = "Ada Example";
        viewModel.Text.AddPatternCommand.Execute(null);
        await viewModel.Text.WhenIdleAsync();
        Capture(window, output, "text-proposed.png");
        window.GetVisualDescendants().OfType<TabControl>().First(t => t.Name == "Tabs").SelectedIndex = 1;
        viewModel.Text.ShowResult = true;
        Capture(window, output, "text-result.png");
        window.Close();
    }

    private static void Capture(Window window, string output, string name)
    {
        for (var i = 0; i < 5; i++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick(30);
        }

        using var frame = window.CaptureRenderedFrame() ?? throw new InvalidOperationException("nothing was rendered");
        using var stream = File.Create(Path.Combine(output, name));
        frame.Save(stream, new PngBitmapEncoderOptions());
    }

    /// <summary>Runs the UI thread's work until the task is done.</summary>
    private static void Wait(Task task)
    {
        while (!task.IsCompleted)
        {
            Dispatcher.UIThread.RunJobs();
            Thread.Sleep(5);
        }

        task.GetAwaiter().GetResult();
    }

    private sealed class NoDialogs : IFileDialogs
    {
        public Task<string?> PickSourceAsync() => Task.FromResult<string?>(null);

        public Task<string?> PickSettingsAsync() => Task.FromResult<string?>(null);

        public Task<string?> PickTargetAsync(string suggestedName, SaveKind kind) => Task.FromResult<string?>(null);
    }
}
