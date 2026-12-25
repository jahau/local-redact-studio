using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using LocalRedactStudio.App.ViewModels;

namespace LocalRedactStudio.App.Views;

public partial class ImageView : UserControl
{
    private const double Margins = 40;

    private bool _fit = true;

    public ImageView()
    {
        InitializeComponent();
        Scroller.SizeChanged += (_, _) => FitIfWanted();
        DataContextChanged += (_, _) =>
        {
            _fit = true;
            FitIfWanted();
        };
    }

    private void OnZoomIn(object? sender, RoutedEventArgs e) => SetZoom(Canvas.Zoom * 1.25);

    private void OnZoomOut(object? sender, RoutedEventArgs e) => SetZoom(Canvas.Zoom / 1.25);

    private void OnZoomFull(object? sender, RoutedEventArgs e) => SetZoom(1);

    private void OnZoomFit(object? sender, RoutedEventArgs e)
    {
        _fit = true;
        FitIfWanted();
    }

    private void SetZoom(double zoom)
    {
        _fit = false;
        Canvas.Zoom = Math.Clamp(zoom, 0.02, 16);
    }

    private void FitIfWanted()
    {
        if (_fit && DataContext is ImageDocumentViewModel document && Scroller.Bounds is { Width: > Margins, Height: > Margins } space)
        {
            Canvas.Zoom = Math.Min(1, Math.Min((space.Width - Margins) / document.Image.Width, (space.Height - Margins) / document.Image.Height));
        }
    }
}
