using System.Windows;
using System.Windows.Controls;

namespace AvaAvaDance.Desktop;

// Workspace rows and columns support proportional panes, wrapping toolbars and anchored overlays.
// Native controls take part in WPF measurement, including text, templates, localization and DPI changes.
internal sealed class WorkspacePanel : Panel
{
    internal WorkspaceStyle? Rules;
    internal static readonly DependencyProperty ItemStyleProperty =
        DependencyProperty.RegisterAttached("ItemStyle", typeof(WorkspaceStyle), typeof(WorkspacePanel),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsParentMeasure));

    private sealed class Slot(FrameworkElement element, WorkspaceStyle style, Thickness margin)
    {
        internal readonly FrameworkElement Element = element;
        internal readonly WorkspaceStyle Style = style;
        internal readonly Thickness Margin = margin;
        internal double Main, Cross, Min, Max, Grow, Shrink;
    }

    protected override Size MeasureOverride(Size available) => Layout(available, false);
    protected override Size ArrangeOverride(Size final) { Layout(final, true); return final; }

    private Size Layout(Size size, bool arrange)
    {
        bool row = Rules?.Row == true;
        double mainLimit = row ? size.Width : size.Height;
        double crossLimit = row ? size.Height : size.Width;
        string primary = row ? "width" : "height", secondary = row ? "height" : "width";
        Size Axes(double main, double cross) => row ? new(main, cross) : new(cross, main);
        double Main(Size value) => row ? value.Width : value.Height;
        double Cross(Size value) => row ? value.Height : value.Width;
        double Before(Thickness m) => row ? m.Left : m.Top;
        double After(Thickness m) => row ? m.Right : m.Bottom;
        double Near(Thickness m) => row ? m.Top : m.Left;
        double Far(Thickness m) => row ? m.Bottom : m.Right;
        double Outer(Slot s) => s.Main + Before(s.Margin) + After(s.Margin);
        bool wraps = Rules?.Wrap == true && double.IsFinite(mainLimit);
        var lines = new List<List<Slot>>();
        var line = new List<Slot>();
        double used = 0;
        foreach (FrameworkElement child in InternalChildren)
        {
            if (child.Visibility == Visibility.Collapsed || child.GetValue(ItemStyleProperty) is not WorkspaceStyle style) continue;
            if (style.Absolute) { Absolute(child, style, size, arrange); continue; }
            var s = new Slot(child, style, style.Edges("margin"));
            double natural = style.Metric("flex-basis", mainLimit, style.Metric(primary, mainLimit));
            s.Min = Math.Max(0, style.Metric("min-" + primary, mainLimit, 0));
            s.Max = Math.Max(s.Min, style.Metric("max-" + primary, mainLimit, double.PositiveInfinity));
            double cross = style.Metric(secondary, crossLimit, Math.Max(0, crossLimit - Near(s.Margin) - Far(s.Margin)));
            double cap = Math.Clamp(cross, Math.Max(0, style.Metric("min-" + secondary, crossLimit, 0)),
                Math.Max(style.Metric("min-" + secondary, crossLimit, 0), style.Metric("max-" + secondary, crossLimit, double.PositiveInfinity)));
            if (!arrange)
            {
                double probe = style.Metric(primary, mainLimit, mainLimit);
                child.Measure(Axes(Math.Clamp(probe, s.Min, s.Max), cap));
            }
            s.Main = Math.Clamp(double.IsNaN(natural) ? Main(child.DesiredSize) : natural, s.Min, s.Max);
            s.Cross = Math.Max(0, style.Metric(secondary, crossLimit, Cross(child.DesiredSize)));
            s.Grow = Math.Max(0, style.Metric("flex-grow", fallback: 0));
            s.Shrink = Math.Max(0, style.Metric("flex-shrink", fallback: 1)) * s.Main;
            double outer = Outer(s);
            if (wraps && line.Count > 0 && used + outer > mainLimit + .01)
            { lines.Add(line); line = new(); used = 0; }
            line.Add(s);
            used += outer;
        }
        if (line.Count > 0) lines.Add(line);
        double wantedMain = 0, wantedCross = 0;
        foreach (var slots in lines)
        {
            double natural = slots.Sum(Outer);
            wantedMain = Math.Max(wantedMain, natural);
            if (double.IsFinite(mainLimit))
            {
                double free = mainLimit - natural;
                // Honor minimum and maximum extents before distributing the remaining space.
                while (Math.Abs(free) > .01)
                {
                    bool expand = free > 0;
                    double weights = 0;
                    foreach (var s in slots)
                        if (expand ? s.Main < s.Max : s.Main > s.Min) weights += expand ? s.Grow : s.Shrink;
                    if (weights <= 0) break;
                    double consumed = 0;
                    foreach (var s in slots)
                    {
                        if (expand ? s.Main >= s.Max : s.Main <= s.Min) continue;
                        double next = Math.Clamp(s.Main + free * (expand ? s.Grow : s.Shrink) / weights, s.Min, s.Max);
                        consumed += next - s.Main; s.Main = next;
                    }
                    if (Math.Abs(consumed) < .01) break;
                    free -= consumed;
                }
            }
            double lineCross = 0;
            foreach (var s in slots)
            {
                double crossAvailable = Math.Max(0, crossLimit - Near(s.Margin) - Far(s.Margin));
                double min = Math.Max(0, s.Style.Metric("min-" + secondary, crossLimit, 0));
                double max = Math.Max(min, s.Style.Metric("max-" + secondary, crossLimit, double.PositiveInfinity));
                // A flex item can shrink below its intrinsic content. Complete that measurement
                // in the measure pass. Measuring a child from ArrangeOverride invalidates its
                // parent's desired size again and can keep the WPF dispatcher in a layout loop.
                if (!arrange && Main(s.Element.DesiredSize) > s.Main + .01)
                    s.Element.Measure(Axes(s.Main, Math.Clamp(s.Style.Metric(secondary, crossLimit, crossAvailable), min, max)));
                s.Cross = Math.Clamp(s.Style.Metric(secondary, crossLimit, Cross(s.Element.DesiredSize)), min, max);
                lineCross = Math.Max(lineCross, s.Cross + Near(s.Margin) + Far(s.Margin));
            }
            if (arrange)
            {
                double band = wraps ? lineCross : crossLimit;
                double slack = Math.Max(0, mainLimit - slots.Sum(Outer));
                string? justify = Rules?.Get("justify-content");
                double pos = justify == "center" ? slack / 2 : justify == "flex-end" ? slack : 0;
                double gap = justify == "space-between" && slots.Count > 1 ? slack / (slots.Count - 1) : 0;
                IEnumerable<Slot> order = Rules?.Reverse == true ? slots.AsEnumerable().Reverse() : slots;
                foreach (var s in order)
                {
                    pos += Before(s.Margin);
                    double near = Near(s.Margin), far = Far(s.Margin);
                    string? align = s.Style.Get("align-self") ?? Rules?.Get("align-items");
                    double room = Math.Max(0, band - near - far);
                    double length = s.Cross;
                    if ((align == null || align == "stretch") && double.IsNaN(s.Style.Metric(secondary, crossLimit)))
                    {
                        double min = s.Style.Metric("min-" + secondary, crossLimit, 0);
                        length = Math.Clamp(room, min, Math.Max(min, s.Style.Metric("max-" + secondary, crossLimit, double.PositiveInfinity)));
                    }
                    double offset = near + (align == "center" ? (room - length) / 2 : align == "flex-end" ? room - length : 0) + wantedCross;
                    var start = row ? new Point(pos, offset) : new Point(offset, pos);
                    Size slot = Axes(s.Main, Math.Max(0, length));
                    s.Element.Arrange(new Rect(start, slot));
                    pos += s.Main + After(s.Margin) + gap;
                }
            }
            wantedCross += lineCross;
        }
        // WPF stores the unconstrained desired size and can arrange a child wider
        // than its assigned slot. Flex children have already been allocated space.
        return Axes(Math.Min(mainLimit, wantedMain), Math.Min(crossLimit, wantedCross));
    }

    private static void Absolute(FrameworkElement child, WorkspaceStyle style, Size size, bool arrange)
    {
        double left = style.Metric("left", size.Width), right = style.Metric("right", size.Width),
            top = style.Metric("top", size.Height), bottom = style.Metric("bottom", size.Height);
        double width = style.Metric("width", size.Width, size.Width - left - right);
        double height = style.Metric("height", size.Height, size.Height - top - bottom);
        double maxWidth = style.Metric("max-width", size.Width, size.Width), maxHeight = style.Metric("max-height", size.Height, size.Height);
        if (!arrange)
        {
            child.Measure(new Size(Math.Max(0, Math.Min(maxWidth, double.IsFinite(width) ? width : size.Width)),
                Math.Max(0, Math.Min(maxHeight, double.IsFinite(height) ? height : size.Height))));
            return;
        }
        width = Math.Clamp(double.IsFinite(width) ? width : child.DesiredSize.Width, 0, maxWidth);
        height = Math.Clamp(double.IsFinite(height) ? height : child.DesiredSize.Height, 0, maxHeight);
        double x = double.IsFinite(left) ? left : double.IsFinite(right) ? size.Width - right - width : 0;
        double y = double.IsFinite(top) ? top : double.IsFinite(bottom) ? size.Height - bottom - height : 0;
        child.Arrange(new Rect(x, y, width, height));
    }
}
