using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using LocalRedactStudio.Core.Text;

namespace LocalRedactStudio.App.Views;

/// <summary>
/// Shows a long text with marked ranges and lets the user select a part of it. Only the visible rows are
/// laid out, so files of many megabytes stay responsive.
/// </summary>
internal sealed class TextPreview : Control
{
    public static readonly StyledProperty<string> TextProperty =
        AvaloniaProperty.Register<TextPreview, string>(nameof(Text), "");

    public static readonly StyledProperty<IReadOnlyList<(TextRange Range, bool Accepted)>> MarksProperty =
        AvaloniaProperty.Register<TextPreview, IReadOnlyList<(TextRange Range, bool Accepted)>>(nameof(Marks), []);

    public static readonly StyledProperty<TextRange> SelectionProperty =
        AvaloniaProperty.Register<TextPreview, TextRange>(nameof(Selection), defaultBindingMode: Avalonia.Data.BindingMode.TwoWay);

    private const double TextSize = 13;
    private const double RowHeight = 19;

    private static readonly Typeface Monospace = new("Cascadia Mono, Consolas, DejaVu Sans Mono, Noto Sans Mono, Menlo, monospace");
    private static readonly IBrush AcceptedBrush = new SolidColorBrush(Color.Parse("#FFD8A8"));
    private static readonly IPen AcceptedPen = new Pen(new SolidColorBrush(Color.Parse("#BC4C00")));
    private static readonly IPen RejectedPen = new Pen(new SolidColorBrush(Color.Parse("#8C959F")), dashStyle: DashStyle.Dash);
    private static readonly IBrush SelectionBrush = new SolidColorBrush(Color.Parse("#B6D7FF"));
    private static readonly IBrush GutterBrush = new SolidColorBrush(Color.Parse("#F6F8FA"));
    private static readonly IBrush NumberBrush = new SolidColorBrush(Color.Parse("#59636E"));

    private readonly ScrollBar _scrollBar = new() { Orientation = Avalonia.Layout.Orientation.Vertical, AllowAutoHide = false };
    private List<TextRow> _rows = [new(1, 0, 0)];
    private double _characterWidth;
    private int _columns;
    private int? _anchor;

    static TextPreview()
    {
        AffectsRender<TextPreview>(MarksProperty, SelectionProperty);
        FocusableProperty.OverrideDefaultValue<TextPreview>(true);
        ClipToBoundsProperty.OverrideDefaultValue<TextPreview>(true);
    }

    public TextPreview()
    {
        LogicalChildren.Add(_scrollBar);
        VisualChildren.Add(_scrollBar);
        _scrollBar.ValueChanged += (_, _) => InvalidateVisual();
        Cursor = new Cursor(StandardCursorType.Ibeam);
    }

    public string Text
    {
        get => GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    /// <summary>Sorted by position and not overlapping.</summary>
    public IReadOnlyList<(TextRange Range, bool Accepted)> Marks
    {
        get => GetValue(MarksProperty);
        set => SetValue(MarksProperty, value);
    }

    public TextRange Selection
    {
        get => GetValue(SelectionProperty);
        set => SetValue(SelectionProperty, value);
    }

    internal IReadOnlyList<TextRow> Rows => _rows;

    private int TopRow => (int)Math.Round(_scrollBar.Value);

    private int VisibleRows => Math.Max(1, (int)(Bounds.Height / RowHeight));

    private double GutterWidth => (CharacterWidth * Math.Max(4, _rows.Count == 0 ? 0 : LastLine().ToString(CultureInfo.InvariantCulture).Length)) + 20;

    private double CharacterWidth =>
        _characterWidth > 0 ? _characterWidth : _characterWidth = Layout("0000000000").WidthIncludingTrailingWhitespace / 10;

    /// <summary>Scrolls so that the position is in view, a third from the top.</summary>
    public void ScrollTo(int position)
    {
        var row = RowOf(position);
        if (row < TopRow || row >= TopRow + VisibleRows)
        {
            _scrollBar.Value = Math.Max(0, row - (VisibleRows / 3));
        }
    }

    /// <summary>The text position under a point of this control.</summary>
    internal int PositionAt(Point point)
    {
        var index = Math.Clamp(TopRow + (int)Math.Floor(point.Y / RowHeight), 0, _rows.Count - 1);
        var row = _rows[index];
        using var layout = Layout(TextRows.ToVisible(Text.AsSpan(row.Start, row.Length)));
        var hit = layout.HitTestPoint(new Point(Math.Max(0, point.X - GutterWidth), RowHeight / 2));
        return row.Start + Math.Clamp(hit.TextPosition, 0, row.Length);
    }

    public override void Render(DrawingContext context)
    {
        var gutter = GutterWidth;
        context.FillRectangle(Brushes.White, new Rect(Bounds.Size));
        context.FillRectangle(GutterBrush, new Rect(0, 0, gutter - 8, Bounds.Height));
        var marks = Marks;
        var mark = FirstMarkFrom(marks, _rows[Math.Min(TopRow, _rows.Count - 1)].Start);
        for (var index = TopRow; index < Math.Min(_rows.Count, TopRow + VisibleRows + 1); index++)
        {
            var row = _rows[index];
            var y = (index - TopRow) * RowHeight;
            if (row.Line > 0)
            {
                using var number = Layout(row.Line.ToString(CultureInfo.InvariantCulture), NumberBrush);
                number.Draw(context, new Point(gutter - 14 - number.Width, y + 1));
            }

            using var layout = Layout(TextRows.ToVisible(Text.AsSpan(row.Start, row.Length)));
            while (mark < marks.Count && marks[mark].Range.End <= row.Start)
            {
                mark++;
            }

            for (var i = mark; i < marks.Count && marks[i].Range.Start < row.End; i++)
            {
                Highlight(marks[i].Range, marks[i].Accepted ? AcceptedBrush : null, marks[i].Accepted ? AcceptedPen : RejectedPen);
            }

            Highlight(Selection, SelectionBrush, null);
            layout.Draw(context, new Point(gutter, y + 1));

            void Highlight(TextRange range, IBrush? fill, IPen? pen)
            {
                var start = Math.Max(range.Start, row.Start);
                var end = Math.Min(range.End, row.End);
                if (start >= end)
                {
                    return;
                }

                foreach (var rect in layout.HitTestTextRange(start - row.Start, end - start))
                {
                    context.DrawRectangle(fill, pen, new Rect(gutter + rect.X, y + 1.5, Math.Max(2, rect.Width), RowHeight - 3), 3, 3);
                }
            }
        }
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == TextProperty)
        {
            _columns = 0;
            UpdateRows(Bounds.Size);
        }
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        _scrollBar.Measure(availableSize);
        return new Size(
            double.IsInfinity(availableSize.Width) ? 400 : availableSize.Width,
            double.IsInfinity(availableSize.Height) ? 200 : availableSize.Height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var width = _scrollBar.DesiredSize.Width;
        _scrollBar.Arrange(new Rect(finalSize.Width - width, 0, width, finalSize.Height));
        UpdateRows(finalSize);
        return finalSize;
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        _scrollBar.Value -= e.Delta.Y * 3;
        e.Handled = true;
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (e.Source != this || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            return;
        }

        Focus();
        var position = PositionAt(e.GetPosition(this));
        if (e.ClickCount == 2)
        {
            Selection = WordAt(position);
        }
        else
        {
            _anchor = position;
            Selection = default;
            e.Pointer.Capture(this);
        }

        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_anchor is { } anchor)
        {
            var point = e.GetPosition(this);
            _scrollBar.Value += point.Y < 0 ? -1 : point.Y > Bounds.Height ? 1 : 0;
            var position = PositionAt(point);
            Selection = new TextRange(Math.Min(anchor, position), Math.Abs(position - anchor));
        }
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        _anchor = null;
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        _anchor = null;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        double? target = e.Key switch
        {
            Key.Up => _scrollBar.Value - 1,
            Key.Down => _scrollBar.Value + 1,
            Key.PageUp => _scrollBar.Value - VisibleRows,
            Key.PageDown => _scrollBar.Value + VisibleRows,
            Key.Home => 0,
            Key.End => _scrollBar.Maximum,
            _ => null,
        };
        if (target is { } value)
        {
            _scrollBar.Value = Math.Clamp(value, 0, _scrollBar.Maximum);
            e.Handled = true;
        }
        else if (e.Key == Key.A && e.KeyModifiers == KeyModifiers.Control)
        {
            Selection = new TextRange(0, Text.Length);
            e.Handled = true;
        }
    }

    private static TextLayout Layout(string text, IBrush? brush = null) => new(text, Monospace, TextSize, brush ?? Brushes.Black);

    private static int FirstMarkFrom(IReadOnlyList<(TextRange Range, bool Accepted)> marks, int position)
    {
        var (low, high) = (0, marks.Count);
        while (low < high)
        {
            var middle = (low + high) / 2;
            (low, high) = marks[middle].Range.End <= position ? (middle + 1, high) : (low, middle);
        }

        return low;
    }

    private void UpdateRows(Size size)
    {
        var width = size.Width - GutterWidth - _scrollBar.DesiredSize.Width - 4;
        var columns = Math.Max(20, (int)(width / CharacterWidth));
        if (columns != _columns)
        {
            var top = TopRow < _rows.Count && _columns > 0 ? _rows[TopRow].Start : 0;
            _columns = columns;
            _rows = TextRows.Split(Text, columns);
            _scrollBar.Maximum = Math.Max(0, _rows.Count - 1);
            _scrollBar.Value = RowOf(top);
        }

        var visible = Math.Max(1, (int)(size.Height / RowHeight));
        _scrollBar.ViewportSize = visible;
        _scrollBar.LargeChange = visible;
        _scrollBar.SmallChange = 1;
        _scrollBar.Maximum = Math.Max(0, _rows.Count - visible);
        InvalidateVisual();
    }

    private int LastLine()
    {
        for (var i = _rows.Count - 1; i >= 0; i--)
        {
            if (_rows[i].Line > 0)
            {
                return _rows[i].Line;
            }
        }

        return 1;
    }

    private int RowOf(int position)
    {
        var (low, high) = (0, _rows.Count - 1);
        while (low < high)
        {
            var middle = (low + high + 1) / 2;
            (low, high) = _rows[middle].Start <= position ? (middle, high) : (low, middle - 1);
        }

        return low;
    }

    private TextRange WordAt(int position)
    {
        var (start, end) = (position, position);
        while (start > 0 && !char.IsWhiteSpace(Text[start - 1]))
        {
            start--;
        }

        while (end < Text.Length && !char.IsWhiteSpace(Text[end]))
        {
            end++;
        }

        return new TextRange(start, end - start);
    }
}
