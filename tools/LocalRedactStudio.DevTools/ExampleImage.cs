using System.Text;
using LocalRedactStudio.Core.Files;
using LocalRedactStudio.Core.Images;
using LocalRedactStudio.Tests;
using SkiaSharp;

namespace LocalRedactStudio.DevTools;

/// <summary>Draws a made-up web console. Names, addresses and keys are invented.</summary>
internal static class ExampleImage
{
    private static readonly SKColor Ink = SKColor.Parse("#1F2328");
    private static readonly SKColor Muted = SKColor.Parse("#59636E");

    /// <summary>What a careful user would cover: the account, the customer columns and the key.</summary>
    public static PixelRect[] Areas { get; } = [new(806, 18, 180, 30), new(236, 158, 170, 170), new(436, 158, 250, 170), new(236, 426, 420, 34)];

    public static byte[] Draw()
    {
        using var bitmap = new SKBitmap(new SKImageInfo(1000, 520, SKColorType.Rgba8888, SKAlphaType.Opaque));
        using var canvas = new SKCanvas(bitmap);
        using var regular = new SKFont(Typeface("Inter-Regular"), 15);
        using var bold = new SKFont(Typeface("Inter-SemiBold"), 15);
        using var title = new SKFont(Typeface("Inter-SemiBold"), 22);
        canvas.Clear(SKColors.White);
        Fill(0, 0, 1000, 64, "#0B3D5C");
        Text("Harbour Console", 24, 40, title, SKColors.White);
        Text("ada@example.com", 816, 39, regular, SKColors.White);
        Fill(0, 64, 200, 456, "#F6F8FA");
        var y = 104;
        foreach (var item in (string[])["Overview", "Customers", "Deployments", "Logs", "Settings"])
        {
            Text(item, 24, y, item == "Customers" ? bold : regular, item == "Customers" ? Ink : Muted);
            y += 36;
        }

        Text("Customers", 236, 108, title, Ink);
        var columns = new[] { 244, 444, 724, 860 };
        Row(146, bold, Muted, "Name", "Email", "Plan", "Status");
        Row(186, regular, Ink, "Ada Example", "ada@example.com", "Team", "Active");
        Row(226, regular, Ink, "Bertil Sample", "bertil.sample@example.org", "Free", "Active");
        Row(266, regular, Ink, "Chloé Placeholder", "chloe@example.net", "Team", "Paused");
        Row(306, regular, Ink, "Daichi Madeup", "daichi.m@example.com", "Business", "Active");
        for (var line = 158; line <= 318; line += 40)
        {
            Fill(236, line, 728, 1, "#D1D9E0");
        }

        Text("API key", 236, 380, title, Ink);
        Text("Used by the nightly export. Do not share it.", 236, 408, regular, Muted);
        Fill(236, 426, 420, 34, "#EFF2F5");
        Text("demo-key-7f3a-91c2-synthetic-0b8e", 250, 448, regular, Ink);

        var png = Pictures.Encode(bitmap, FileKind.Png);
        return Pictures.WithPngChunk(png, "tEXt", Encoding.Latin1.GetBytes("Author\0Ada Example (synthetic metadata)"));

        void Fill(float x, float top, float width, float height, string colour)
        {
            using var paint = new SKPaint { Color = SKColor.Parse(colour) };
            canvas.DrawRect(x, top, width, height, paint);
        }

        void Text(string text, float x, float baseline, SKFont font, SKColor colour)
        {
            using var paint = new SKPaint { Color = colour, IsAntialias = true };
            canvas.DrawText(text, x, baseline, font, paint);
        }

        void Row(float baseline, SKFont font, SKColor colour, params string[] cells)
        {
            for (var i = 0; i < cells.Length; i++)
            {
                Text(cells[i], columns[i], baseline, font, colour);
            }
        }
    }

    private static SKTypeface Typeface(string name)
    {
        using var stream = Avalonia.Platform.AssetLoader.Open(new Uri($"avares://Avalonia.Fonts.Inter/Assets/{name}.ttf"));
        return SKTypeface.FromStream(stream);
    }
}
