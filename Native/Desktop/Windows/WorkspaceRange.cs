using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace AvaAvaDance.Desktop;

internal sealed class WorkspaceRange : Panel
{
    private const double Handle = 10;
    private readonly Border track = new() { Background = Brushes.DimGray, CornerRadius = new CornerRadius(2) };
    private readonly Thumb start = new(), finish = new(), selection = new();
    private double min, max, low, high;
    internal event Action<double, double>? Changed;

    internal WorkspaceRange()
    {
        MinWidth = 32;
        MinHeight = 16;
        selection.Background = new SolidColorBrush(Color.FromRgb(87, 117, 140));
        Children.Add(track); Children.Add(selection); Children.Add(start); Children.Add(finish);
        Bind(start);
        Bind(finish);
        Bind(selection);
        track.MouseLeftButtonDown += (_, e) =>
        {
            double value = At(e.GetPosition(this).X);
            Thumb target = Math.Abs(value - low) < Math.Abs(value - high) ? start : finish;
            Move(target, value - (target == start ? low : high)); target.Focus(); e.Handled = true;
        };
    }

    internal void ApplyLanguage(WorkspaceLocale locale)
    {
        AutomationProperties.SetName(start, locale.Text("範囲の開始"));
        AutomationProperties.SetName(finish, locale.Text("範囲の終了"));
        AutomationProperties.SetName(selection, locale.Text("再生範囲"));
    }

    private void Bind(Thumb thumb)
    {
        thumb.Cursor = Cursors.SizeWE;
        thumb.Focusable = true;
        thumb.DragDelta += (_, e) => Move(thumb, e.HorizontalChange * (max - min) / Math.Max(1, ActualWidth - Handle));
        thumb.KeyDown += (_, e) =>
        {
            if (e.Key is not (Key.Left or Key.Right or Key.Home or Key.End)) return;
            double delta = e.Key switch { Key.Left => -1, Key.Right => 1, Key.Home => -(max - min), _ => max - min };
            Move(thumb, delta); e.Handled = true;
        };
    }

    private void Move(Thumb target, double delta)
    {
        double first = low, last = high;
        if (target == start) first = Math.Clamp(low + delta, min, high);
        else if (target == finish) last = Math.Clamp(high + delta, low, max);
        else { delta = Math.Clamp(delta, min - low, max - high); first += delta; last += delta; }
        if ((low, high) == (first, last)) return;
        low = first; high = last;
        InvalidateArrange(); Changed?.Invoke(low, high);
    }

    internal void Apply(double minimum, double maximum, double first, double last)
    {
        if ((min, max, low, high) == (minimum, maximum, first, last)) return;
        min = minimum; max = Math.Max(min, maximum);
        low = Math.Clamp(first, min, max); high = Math.Clamp(last, low, max); InvalidateArrange();
    }
    private double At(double x) => min + Math.Clamp((x - Handle / 2) / Math.Max(1, ActualWidth - Handle), 0, 1) * (max - min);

    protected override Size MeasureOverride(Size available)
    {
        foreach (UIElement child in Children) child.Measure(available);
        return new Size(48, 18);
    }
    protected override Size ArrangeOverride(Size size)
    {
        double Span(double value) => max <= min ? 0 : (value - min) / (max - min) * Math.Max(0, size.Width - Handle);
        double first = Span(low), last = Span(high);
        double y = Math.Max(0, (size.Height - 12) / 2);
        track.Arrange(new Rect(0, y + 4, size.Width, 4));
        selection.Arrange(new Rect(first + Handle / 2, y + 2, Math.Max(0, last - first), 8));
        start.Arrange(new Rect(first, y, Handle, 12));
        finish.Arrange(new Rect(last, y, Handle, 12));
        return size;
    }
}
