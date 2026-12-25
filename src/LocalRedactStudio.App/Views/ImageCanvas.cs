using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using LocalRedactStudio.App.ViewModels;
using LocalRedactStudio.Core.Images;
using PixelRect = LocalRedactStudio.Core.Images.PixelRect;

namespace LocalRedactStudio.App.Views;

/// <summary>Shows the image with its rectangles, and draws, moves and resizes them with the pointer or keys.</summary>
internal sealed class ImageCanvas : Control
{
    public static readonly StyledProperty<ImageDocumentViewModel?> DocumentProperty =
        AvaloniaProperty.Register<ImageCanvas, ImageDocumentViewModel?>(nameof(Document));

    public static readonly StyledProperty<double> ZoomProperty =
        AvaloniaProperty.Register<ImageCanvas, double>(nameof(Zoom), 1);

    public static readonly StyledProperty<bool> ShowResultProperty =
        AvaloniaProperty.Register<ImageCanvas, bool>(nameof(ShowResult));

    /// <summary>How close to an edge, in screen pixels, a press grabs the edge.</summary>
    private const double GrabDistance = 6;

    private static readonly IBrush ProposedBrush = new SolidColorBrush(Color.Parse("#66FF8C1A"));
    private static readonly IPen CoveredPen = new Pen(new SolidColorBrush(Color.Parse("#BC4C00")), 1, DashStyle.Dash);
    private static readonly IPen OutlinePen = new Pen(new SolidColorBrush(Color.Parse("#BC4C00")), 2);
    private static readonly IPen SelectedPen = new Pen(new SolidColorBrush(Color.Parse("#0969DA")), 3);

    private WriteableBitmap? _bitmap;
    private Drag? _drag;

    static ImageCanvas()
    {
        AffectsRender<ImageCanvas>(ShowResultProperty);
        AffectsMeasure<ImageCanvas>(DocumentProperty, ZoomProperty);
        FocusableProperty.OverrideDefaultValue<ImageCanvas>(true);
    }

    /// <summary>A pointer movement in progress. <see cref="Current"/> is applied when the button is released.</summary>
    private sealed record Drag(Point Start, PixelRect? Original, bool Left, bool Top, bool Right, bool Bottom, PixelRect Current);

    public ImageDocumentViewModel? Document
    {
        get => GetValue(DocumentProperty);
        set => SetValue(DocumentProperty, value);
    }

    public double Zoom
    {
        get => GetValue(ZoomProperty);
        set => SetValue(ZoomProperty, value);
    }

    public bool ShowResult
    {
        get => GetValue(ShowResultProperty);
        set => SetValue(ShowResultProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        if (Document is not { } document || _bitmap is null)
        {
            return;
        }

        context.DrawImage(_bitmap, new Rect(0, 0, document.Image.Width * Zoom, document.Image.Height * Zoom));
        if (ShowResult)
        {
            var colour = ImageExporter.ToColour(document.Fill);
            var brush = new SolidColorBrush(Color.FromRgb(colour.Red, colour.Green, colour.Blue));
            foreach (var area in document.CoveredAreas())
            {
                context.FillRectangle(brush, ToScreen(area));
            }

            return;
        }

        for (var i = 0; i < document.Rectangles.Count; i++)
        {
            var selected = i == document.SelectedIndex;
            Draw(selected && _drag is { Original: not null } drag ? drag.Current : document.Rectangles[i], selected);
        }

        if (_drag is { Original: null, Current.IsEmpty: false })
        {
            Draw(_drag.Current, selected: true);
        }

        void Draw(PixelRect rect, bool selected)
        {
            context.FillRectangle(ProposedBrush, ToScreen(rect));
            var covered = document.Image.Grid.Cover(rect, document.Image.Width, document.Image.Height);
            if (covered != rect)
            {
                context.DrawRectangle(CoveredPen, ToScreen(covered));
            }

            context.DrawRectangle(selected ? SelectedPen : OutlinePen, ToScreen(rect));
        }
    }

    protected override Size MeasureOverride(Size availableSize) =>
        Document is { } document ? new Size(document.Image.Width * Zoom, document.Image.Height * Zoom) : default;

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != DocumentProperty)
        {
            return;
        }

        if (change.GetOldValue<ImageDocumentViewModel?>() is { } previous)
        {
            previous.Changed -= OnDocumentChanged;
        }

        _bitmap?.Dispose();
        _bitmap = null;
        _drag = null;
        if (change.GetNewValue<ImageDocumentViewModel?>() is { } next)
        {
            next.Changed += OnDocumentChanged;
            _bitmap = ToBitmap(next.Image);
        }

        InvalidateVisual();
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (Document is not { } document || ShowResult || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            return;
        }

        Focus();
        var point = e.GetPosition(this) / Zoom;
        var grab = GrabDistance / Zoom;
        // The selected rectangle first, then the topmost one.
        var order = Enumerable.Range(0, document.Rectangles.Count).Reverse().OrderByDescending(i => i == document.SelectedIndex);
        _drag = null;
        foreach (var index in order)
        {
            var rect = document.Rectangles[index];
            if (point.X < rect.X - grab || point.X > rect.Right + grab || point.Y < rect.Y - grab || point.Y > rect.Bottom + grab)
            {
                continue;
            }

            document.SelectedIndex = index;
            var left = Math.Abs(point.X - rect.X) <= grab;
            var top = Math.Abs(point.Y - rect.Y) <= grab;
            _drag = new Drag(
                point, rect, left, top,
                !left && Math.Abs(point.X - rect.Right) <= grab,
                !top && Math.Abs(point.Y - rect.Bottom) <= grab,
                rect);
            break;
        }

        if (_drag is null)
        {
            document.SelectedIndex = -1;
            _drag = new Drag(point, null, false, false, false, false, default);
        }

        e.Pointer.Capture(this);
        e.Handled = true;
        InvalidateVisual();
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_drag is { } drag && Document is { } document)
        {
            _drag = drag with { Current = Follow(drag, e.GetPosition(this) / Zoom, document.Image) };
            InvalidateVisual();
        }
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (_drag is not { } drag || Document is not { } document)
        {
            return;
        }

        _drag = null;
        if (drag.Original is null)
        {
            document.Add(drag.Current);
        }
        else
        {
            document.Resize(drag.Current);
        }

        InvalidateVisual();
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        _drag = null;
        InvalidateVisual();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (Document is not { HasSelection: true } document || ShowResult)
        {
            return;
        }

        var (x, y) = e.Key switch
        {
            Key.Left => (-1, 0),
            Key.Right => (1, 0),
            Key.Up => (0, -1),
            Key.Down => (0, 1),
            _ => (0, 0),
        };
        if (e.Key is Key.Delete or Key.Back)
        {
            document.DeleteCommand.Execute(null);
            e.Handled = true;
        }
        else if ((x, y) != (0, 0))
        {
            var rect = document.Rectangles[document.SelectedIndex];
            var next = e.KeyModifiers.HasFlag(KeyModifiers.Shift)
                ? rect with { Width = rect.Width + x, Height = rect.Height + y }
                : rect with { X = Math.Clamp(rect.X + x, 0, document.Image.Width - rect.Width), Y = Math.Clamp(rect.Y + y, 0, document.Image.Height - rect.Height) };
            document.Resize(next);
            e.Handled = true;
        }
    }

    private static PixelRect Follow(Drag drag, Point point, LoadedImage image)
    {
        if (drag.Original is not { } rect)
        {
            return PixelRect.FromCorners(drag.Start.X, drag.Start.Y, point.X, point.Y, image.Width, image.Height);
        }

        var x = (int)Math.Round(point.X - drag.Start.X);
        var y = (int)Math.Round(point.Y - drag.Start.Y);
        if (drag is { Left: false, Top: false, Right: false, Bottom: false })
        {
            return rect with { X = Math.Clamp(rect.X + x, 0, image.Width - rect.Width), Y = Math.Clamp(rect.Y + y, 0, image.Height - rect.Height) };
        }

        return PixelRect.FromCorners(
            rect.X + (drag.Left ? x : 0),
            rect.Y + (drag.Top ? y : 0),
            rect.Right + (drag.Right ? x : 0),
            rect.Bottom + (drag.Bottom ? y : 0),
            image.Width,
            image.Height);
    }

    private static WriteableBitmap ToBitmap(LoadedImage image)
    {
        var bitmap = new WriteableBitmap(new PixelSize(image.Width, image.Height), new Vector(96, 96), PixelFormat.Rgba8888, AlphaFormat.Opaque);
        using var target = bitmap.Lock();
        var source = image.Pixels.GetPixelSpan();
        var row = new byte[image.Width * 4];
        for (var y = 0; y < image.Height; y++)
        {
            source.Slice(y * image.Pixels.RowBytes, row.Length).CopyTo(row);
            Marshal.Copy(row, 0, target.Address + (y * target.RowBytes), row.Length);
        }

        return bitmap;
    }

    private void OnDocumentChanged(object? sender, EventArgs e) => InvalidateVisual();

    private Rect ToScreen(PixelRect rect) => new(rect.X * Zoom, rect.Y * Zoom, rect.Width * Zoom, rect.Height * Zoom);
}
