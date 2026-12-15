using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace AvaAvaDance.Desktop;

internal sealed class WorkspaceRange : Panel
{
    private const double Handle = 10;
    private readonly Border track = new() { Background = Brushes.DimGray, CornerRadius = new CornerRadius(2) };
    private readonly RangeThumb start = new(), finish = new(), selection = new();
    private double min, max, low, high;
    internal event Action<double, double>? Changed;

    internal WorkspaceRange()
    {
        MinWidth = 32;
        MinHeight = 16;
        selection.Visibility = Visibility.Collapsed;
        Children.Add(track); Children.Add(selection); Children.Add(start); Children.Add(finish);
        KeyboardNavigation.SetTabNavigation(this, KeyboardNavigationMode.Local);
        KeyboardNavigation.SetTabIndex(start, 0);
        KeyboardNavigation.SetTabIndex(selection, 1);
        KeyboardNavigation.SetTabIndex(finish, 2);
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
        track.Background = SystemParameters.HighContrast ? SystemColors.WindowTextBrush : Brushes.DimGray;
        selection.Background = SystemParameters.HighContrast ? SystemColors.HighlightBrush : Brushes.SteelBlue;
        AutomationProperties.SetName(start, locale.Text("範囲の開始"));
        AutomationProperties.SetName(finish, locale.Text("範囲の終了"));
        AutomationProperties.SetName(selection, locale.Text("再生範囲"));
    }

    private sealed class RangeThumb : Thumb
    {
        protected override AutomationPeer OnCreateAutomationPeer() => new RangePeer(this, (WorkspaceRange)Parent);
    }

    private sealed class RangePeer(Thumb thumb, WorkspaceRange range) : FrameworkElementAutomationPeer(thumb), IRangeValueProvider
    {
        protected override string GetClassNameCore() => nameof(Slider);
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Slider;
        public override object? GetPattern(PatternInterface pattern) =>
            pattern == PatternInterface.RangeValue ? this : base.GetPattern(pattern);
        public bool IsReadOnly => false;
        public double SmallChange => 1;
        public double LargeChange => 10;
        public double Minimum => thumb == range.finish ? range.low : range.min;
        public double Maximum => thumb == range.start ? range.high :
            thumb == range.selection ? range.max - (range.high - range.low) : range.max;
        public double Value => thumb == range.finish ? range.high : range.low;
        public void SetValue(double value)
        {
            if (!thumb.IsEnabled) throw new ElementNotEnabledException();
            if (!double.IsFinite(value) || value < Minimum || value > Maximum)
                throw new ArgumentOutOfRangeException(nameof(value));
            range.Move(thumb, value - Value);
        }
    }

    private void UpdateHandles(double first, double last)
    {
        double oldLow = low, oldHigh = high;
        low = first;
        high = last;
        selection.Visibility = high > low ? Visibility.Visible : Visibility.Collapsed;
        AutomationProperties.SetItemStatus(selection, $"{low} – {high}");
        void Notify(Thumb thumb, double previous, double current)
        {
            if (previous != current)
                UIElementAutomationPeer.FromElement(thumb)?.RaisePropertyChangedEvent(
                    RangeValuePatternIdentifiers.ValueProperty, previous, current);
        }
        Notify(start, oldLow, low);
        Notify(selection, oldLow, low);
        Notify(finish, oldHigh, high);
        InvalidateArrange();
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
        UpdateHandles(first, last);
        Changed?.Invoke(low, high);
    }

    internal void Apply(double minimum, double maximum, double first, double last)
    {
        if ((min, max, low, high) == (minimum, maximum, first, last)) return;
        min = minimum; max = Math.Max(min, maximum);
        first = Math.Clamp(first, min, max);
        UpdateHandles(first, Math.Clamp(last, first, max));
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
