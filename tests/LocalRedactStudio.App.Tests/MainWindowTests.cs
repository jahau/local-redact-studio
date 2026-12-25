using System.Runtime.InteropServices;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Threading;
using Avalonia.VisualTree;
using LocalRedactStudio.App.Tests;
using LocalRedactStudio.App.ViewModels;
using LocalRedactStudio.App.Views;
using LocalRedactStudio.Core.Files;
using LocalRedactStudio.Core.Images;
using LocalRedactStudio.Core.Text;
using LocalRedactStudio.Tests;
using PixelRect = LocalRedactStudio.Core.Images.PixelRect;

[assembly: AvaloniaTestApplication(typeof(TestAppBuilder))]

namespace LocalRedactStudio.App.Tests;

/// <summary>Builds the real application on Avalonia's headless platform with the Skia renderer.</summary>
public static class TestAppBuilder
{
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UseSkia()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
            .WithInterFont()
            .With(new FontManagerOptions { DefaultFamilyName = Program.DefaultFontFamily });
}

internal sealed class FakeDialogs : IFileDialogs
{
    public string? Source { get; set; }

    public string? Target { get; set; }

    public string? Settings { get; set; }

    public string? SuggestedName { get; private set; }

    public Task<string?> PickSourceAsync() => Task.FromResult(Source);

    public Task<string?> PickSettingsAsync() => Task.FromResult(Settings);

    public Task<string?> PickTargetAsync(string suggestedName, SaveKind kind)
    {
        SuggestedName = suggestedName;
        return Task.FromResult(Target);
    }
}

/// <summary>The real main window, driven with pointer and key input as a user would.</summary>
public class MainWindowTests
{
    private const string Log = "10:00 login ada@example.com from 192.0.2.17\n10:01 password=hunter22 accepted\n10:02 hunter22 seen, customer Ada Example\n";

    private static (MainWindow Window, MainWindowViewModel Vm, FakeDialogs Dialogs) Open()
    {
        var dialogs = new FakeDialogs();
        var vm = new MainWindowViewModel(dialogs);
        var window = new MainWindow { DataContext = vm, Width = 1280, Height = 820 };
        window.Show();
        Pump();
        return (window, vm, dialogs);
    }

    private static void Pump()
    {
        Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        Dispatcher.UIThread.RunJobs();
    }

    private static T Find<T>(Window window, string name) where T : Control =>
        window.GetVisualDescendants().OfType<T>().FirstOrDefault(c => c.Name == name)
        ?? throw new InvalidOperationException($"control {name} not found");

    private static Point In(Visual visual, Window window, double x, double y) =>
        visual.TranslatePoint(new Point(x, y), window) ?? throw new InvalidOperationException("not in the window");

    private static void Drag(Window window, Point from, Point to)
    {
        window.MouseDown(from, MouseButton.Left);
        window.MouseMove(new Point((from.X + to.X) / 2, (from.Y + to.Y) / 2), RawInputModifiers.LeftMouseButton);
        window.MouseMove(to, RawInputModifiers.LeftMouseButton);
        window.MouseUp(to, MouseButton.Left);
        Pump();
    }

    private static async Task<TextDocumentViewModel> OpenLog(MainWindowViewModel vm, string path, string content = Log)
    {
        await File.WriteAllTextAsync(path, content, TestContext.Current.CancellationToken);
        await vm.OpenAsync(path);
        Pump();
        return vm.Text ?? throw new InvalidOperationException(vm.StatusText);
    }

    [AvaloniaFact]
    public void WelcomeIsShownBeforeOpening()
    {
        var (window, vm, _) = Open();
        Assert.True(Find<ScrollViewer>(window, "Welcome").IsVisible);
        Assert.False(vm.HasDocument);
        Assert.True(vm.OpenCommand.CanExecute(null));
        Assert.False(vm.ExportCommand.CanExecute(null));
        window.Close();
    }

    [AvaloniaFact]
    public async Task ALogIsReviewedAndExported()
    {
        using var folder = new TemporaryFolder();
        var (window, vm, dialogs) = Open();
        var text = await OpenLog(vm, folder["app.log"]);
        Assert.Equal(["ada@example.com", "192.0.2.17", "hunter22", "hunter22"], text.Findings.Select(f => f.Value));
        Assert.Equal([1, 1, 2, 3], text.Findings.Select(f => f.Line));
        Assert.Equal("4 of 4 will be redacted", Find<TextBlock>(window, "Summary").Text);

        // Keep the IP address; the result and the preview follow.
        text.Findings[1].IsAccepted = false;
        await text.WhenIdleAsync();
        Assert.False(text.HasRemaining);
        text.Findings[3].IsAccepted = false;
        await text.WhenIdleAsync();
        Pump();
        Assert.Equal("One redacted value still appears elsewhere in the text.", Find<TextBlock>(window, "RemainingLine").Text);
        text.Findings[3].IsAccepted = true;
        await text.WhenIdleAsync();
        text.ShowResult = true;
        Pump();
        var preview = Find<TextPreview>(window, "Redacted");
        Assert.True(preview.IsVisible);
        Assert.False(Find<TextPreview>(window, "Original").IsVisible);
        Assert.StartsWith("10:00 login [REDACTED:EMAIL] from 192.0.2.17\n10:01 password=[REDACTED:SECRET] accepted\n", preview.Text, StringComparison.Ordinal);

        dialogs.Target = folder["out.log"];
        await vm.ExportCommand.ExecuteAsync(null);
        Assert.False(vm.StatusIsError, vm.StatusText);
        Assert.Equal("app-redacted.log", dialogs.SuggestedName);
        Assert.Equal(preview.Text, await File.ReadAllTextAsync(folder["out.log"], TestContext.Current.CancellationToken));
        Assert.Equal(Log, await File.ReadAllTextAsync(folder["app.log"], TestContext.Current.CancellationToken));
        window.Close();
    }

    [AvaloniaFact]
    public async Task SelectedTextCanBeRedacted()
    {
        using var folder = new TemporaryFolder();
        var (window, vm, _) = Open();
        var text = await OpenLog(vm, folder["app.log"]);
        var preview = Find<TextPreview>(window, "Original");
        var from = Log.IndexOf("Ada Example", StringComparison.Ordinal);
        Drag(window, PointOf(preview, window, from), PointOf(preview, window, from + 11));
        Assert.Equal(new TextRange(from, 11), text.Selection);

        text.RedactSelectionCommand.Execute(null);
        await text.WhenIdleAsync();
        Assert.EndsWith("customer [REDACTED:MANUAL]\n", text.Result.Text, StringComparison.Ordinal);
        Assert.Equal("Marked by you", text.Findings[^1].Source);

        // Manual marks and rejected proposals survive another search.
        text.Findings[0].IsAccepted = false;
        text.Rules.First(r => r.Id == "ipv4").IsEnabled = false;
        await text.WhenIdleAsync();
        Assert.StartsWith("10:00 login ada@example.com from 192.0.2.17\n", text.Result.Text, StringComparison.Ordinal);
        Assert.EndsWith("customer [REDACTED:MANUAL]\n", text.Result.Text, StringComparison.Ordinal);
        window.Close();
    }

    [AvaloniaFact]
    public async Task ExportWaitsForTheLatestChanges()
    {
        using var folder = new TemporaryFolder();
        var (window, vm, dialogs) = Open();
        var text = await OpenLog(vm, folder["app.log"], string.Concat(Enumerable.Repeat(Log, 2000)));
        dialogs.Target = folder["out.log"];
        text.NewPattern = "customer";
        text.AddPatternCommand.Execute(null);
        text.NumberValues = true;
        text.NumberValues = false;
        text.NewPattern = "accepted";
        text.AddPatternCommand.Execute(null);
        text.NumberValues = true;
        await vm.ExportCommand.ExecuteAsync(null);
        var written = await File.ReadAllTextAsync(folder["out.log"], TestContext.Current.CancellationToken);
        Assert.DoesNotContain("customer", written, StringComparison.Ordinal);
        Assert.DoesNotContain("accepted", written, StringComparison.Ordinal);
        Assert.DoesNotContain("hunter22", written, StringComparison.Ordinal);
        Assert.Contains("[REDACTED:SECRET-1]", written, StringComparison.Ordinal);
        window.Close();
    }

    [AvaloniaFact]
    public async Task SettingsAreSavedAndLoadedOnRequest()
    {
        using var folder = new TemporaryFolder();
        var (window, vm, dialogs) = Open();
        var text = await OpenLog(vm, folder["app.log"]);
        text.NewPatternIsRegex = true;
        text.NewPattern = "(";
        text.AddPatternCommand.Execute(null);
        Assert.True(text.HasPatternError);
        text.NewPattern = "customer .*";
        text.AddPatternCommand.Execute(null);
        Assert.False(text.HasPatternError);
        text.Rules.First(r => r.Id == "email").IsEnabled = false;
        dialogs.Target = dialogs.Settings = folder["settings.json"];
        await text.SaveSettingsCommand.ExecuteAsync(null);

        var again = await OpenLog(vm, folder["other.log"]);
        Assert.Empty(again.CustomPatterns);
        await again.LoadSettingsCommand.ExecuteAsync(null);
        await again.WhenIdleAsync();
        Assert.Single(again.CustomPatterns);
        Assert.StartsWith("10:00 login ada@example.com from [REDACTED:IP]", again.Result.Text, StringComparison.Ordinal);
        Assert.EndsWith("[REDACTED:CUSTOM]\n", again.Result.Text, StringComparison.Ordinal);

        dialogs.Settings = folder["app.log"];
        await again.LoadSettingsCommand.ExecuteAsync(null);
        Assert.True(again.HasPatternError);
        Assert.Single(again.CustomPatterns);
        window.Close();
    }

    [AvaloniaTheory]
    [InlineData(FileKind.Png)]
    [InlineData(FileKind.Jpeg)]
    public async Task AnImageIsCoveredWithThePointerAndExported(FileKind kind)
    {
        using var folder = new TemporaryFolder();
        using var noise = Pictures.Noise(300, 200);
        var original = Pictures.Encode(noise, kind);
        await File.WriteAllBytesAsync(folder["shot"], original, TestContext.Current.CancellationToken);
        var (window, vm, dialogs) = Open();
        await vm.OpenAsync(folder["shot"]);
        Pump();
        var image = vm.Image!;
        var canvas = Find<ImageCanvas>(window, "Canvas");
        Assert.Equal(1, canvas.Zoom);

        Drag(window, In(canvas, window, 50, 40), In(canvas, window, 110, 80));
        Assert.Equal(new PixelRect(50, 40, 60, 40), Assert.Single(image.Rectangles));
        // Move it, then pull its right edge.
        Drag(window, In(canvas, window, 80, 60), In(canvas, window, 90, 70));
        Drag(window, In(canvas, window, 120, 70), In(canvas, window, 140, 75));
        Assert.Equal(new PixelRect(60, 50, 80, 40), Assert.Single(image.Rectangles));
        // A click without dragging adds nothing.
        Drag(window, In(canvas, window, 250, 150), In(canvas, window, 250, 150));
        Assert.Single(image.Rectangles);

        image.ShowResult = true;
        Pump();
        using (var frame = window.CaptureRenderedFrame()!)
        {
            var point = In(canvas, window, 100, 70);
            Assert.Equal(Colors.Black, PixelOf(frame, (int)point.X, (int)point.Y));
        }

        dialogs.Target = folder["out"];
        await vm.ExportCommand.ExecuteAsync(null);
        Assert.False(vm.StatusIsError, vm.StatusText);
        using var result = Pictures.Decode(await File.ReadAllBytesAsync(folder["out"], TestContext.Current.CancellationToken));
        Assert.InRange(result.GetPixel(100, 70).Red, 0, 4);
        Assert.Equal(original, await File.ReadAllBytesAsync(folder["shot"], TestContext.Current.CancellationToken));
        window.Close();
    }

    [AvaloniaFact]
    public async Task AreasCanBeEditedWithoutAPointer()
    {
        using var folder = new TemporaryFolder();
        using var noise = Pictures.Noise(80, 40);
        await File.WriteAllBytesAsync(folder["shot.png"], Pictures.Encode(noise, FileKind.Png), TestContext.Current.CancellationToken);
        var (window, vm, _) = Open();
        await vm.OpenAsync(folder["shot.png"]);
        Pump();
        var image = vm.Image!;
        image.AddInMiddleCommand.Execute(null);
        Assert.Equal(new PixelRect(30, 15, 20, 10), image.Rectangles[0]);
        Find<ImageCanvas>(window, "Canvas").Focus();
        window.KeyPressQwerty(PhysicalKey.ArrowLeft, RawInputModifiers.None);
        window.KeyPressQwerty(PhysicalKey.ArrowDown, RawInputModifiers.Shift);
        Assert.Equal(new PixelRect(29, 15, 20, 11), image.Rectangles[0]);
        image.Width = 1000;
        Assert.Equal(new PixelRect(29, 15, 51, 11), image.Rectangles[0]);
        window.KeyPressQwerty(PhysicalKey.Delete, RawInputModifiers.None);
        Assert.Empty(image.Rectangles);
        image.UndoCommand.Execute(null);
        image.UndoCommand.Execute(null);
        Assert.Equal(new PixelRect(29, 15, 20, 11), image.Rectangles[0]);
        image.RedoCommand.Execute(null);
        Assert.Equal(51, image.Rectangles[0].Width);
        Assert.False(image.HasSelection);
        window.Close();
    }

    [AvaloniaFact]
    public async Task ProblemsAreExplainedAndTheOpenFileStays()
    {
        using var folder = new TemporaryFolder();
        var (window, vm, dialogs) = Open();
        var text = await OpenLog(vm, folder["app.log"]);
        dialogs.Target = folder["app.log"];
        await vm.ExportCommand.ExecuteAsync(null);
        Assert.True(vm.StatusIsError);
        Assert.Contains("never overwritten", Find<TextBlock>(window, "StatusLine").Text, StringComparison.Ordinal);
        Assert.Equal(Log, await File.ReadAllTextAsync(folder["app.log"], TestContext.Current.CancellationToken));

        await File.WriteAllBytesAsync(folder["bad.png"], [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3], TestContext.Current.CancellationToken);
        await vm.OpenAsync(folder["bad.png"]);
        Assert.True(vm.StatusIsError);
        Assert.Contains("damaged", vm.StatusText, StringComparison.Ordinal);
        Assert.Same(text, vm.Document);
        window.Close();
    }

    [AvaloniaFact]
    public async Task ReadingProblemsAreShown()
    {
        using var folder = new TemporaryFolder();
        await File.WriteAllBytesAsync(folder["old.log"], Encoding.Latin1.GetBytes("käyttäjä"), TestContext.Current.CancellationToken);
        var (window, vm, _) = Open();
        await vm.OpenAsync(folder["old.log"]);
        Pump();
        Assert.True(Find<TextBlock>(window, "NoteLine").IsVisible);
        Assert.False(Find<TextBlock>(window, "WarningLine").IsVisible);
        window.Close();
    }

    [Fact]
    public void RowsShowEveryCharacter()
    {
        foreach (var text in (string[])["", "\n", "a\r\nb\n\nc", "ab\n", new string('x', 55), "用户用户用户🔑🔑🔑🔑", "a\ud83d"])
        {
            var rows = TextRows.Split(text, 10);
            var shown = rows.SelectMany(r => Enumerable.Range(r.Start, r.Length)).ToHashSet();
            for (var i = 0; i < text.Length; i++)
            {
                Assert.True(shown.Contains(i) || text[i] is '\r' or '\n', $"character {i}");
            }

            Assert.Equal(rows.Count(r => r.Line > 0), rows.Max(r => r.Line));
        }

        Assert.Equal([5, 1], TextRows.Split("用户用户用a", 10).Select(r => r.Length));
        Assert.Equal("a␛[0m··b", TextRows.ToVisible("a\u001b[0m\u202e\u200bb"));
    }

    [Fact]
    public void TheApplicationReferencesNoNetworkLibrary() =>
        Assert.DoesNotContain(typeof(MainWindow).Assembly.GetReferencedAssemblies(), a => a.Name!.StartsWith("System.Net", StringComparison.Ordinal));

    private static Point PointOf(TextPreview preview, Window window, int position)
    {
        var index = preview.Rows.ToList().FindLastIndex(r => r.Start <= position);
        var y = (index * 19) + 9;
        for (var x = 0; x < 1000; x++)
        {
            if (preview.PositionAt(new Point(x, y)) == position && x > 60)
            {
                return In(preview, window, x + 1, y);
            }
        }

        throw new InvalidOperationException("position not visible");
    }

    private static Color PixelOf(Avalonia.Media.Imaging.WriteableBitmap frame, int x, int y)
    {
        using var pixels = frame.Lock();
        var bytes = new byte[4];
        Marshal.Copy(pixels.Address + (y * pixels.RowBytes) + (x * 4), bytes, 0, 4);
        return pixels.Format == PixelFormat.Bgra8888 ? Color.FromRgb(bytes[2], bytes[1], bytes[0]) : Color.FromRgb(bytes[0], bytes[1], bytes[2]);
    }
}
