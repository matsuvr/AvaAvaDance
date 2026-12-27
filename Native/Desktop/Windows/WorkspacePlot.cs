using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Media;

namespace AvaAvaDance.Desktop;

internal sealed class WorkspacePlot : FrameworkElement
{
    protected override AutomationPeer? OnCreateAutomationPeer() =>
        string.IsNullOrEmpty(AutomationProperties.GetName(this)) ? null : new PlotPeer(this);

    private sealed class PlotPeer(WorkspacePlot owner) : FrameworkElementAutomationPeer(owner)
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Image;
        protected override string GetClassNameCore() => nameof(WorkspacePlot);
    }

    private JsonElement plot;
    private static Pen Stroke(byte r, byte g, byte b, double thickness = 1, byte alpha = 255)
    {
        var pen = new Pen(new SolidColorBrush(Color.FromArgb(alpha, r, g, b)), thickness);
        pen.Freeze();
        return pen;
    }

    private static readonly Pen waveAxis = Stroke(69, 78, 86), waveInk = Stroke(119, 180, 215),
        floatingAxis = Stroke(197, 198, 208), floatingInk = Stroke(63, 90, 169),
        floatingHead = Stroke(186, 26, 26, 2), playhead = Stroke(238, 100, 107, 2),
        beatBar = Stroke(103, 183, 214, 1.25, 190), beatLine = Stroke(75, 102, 122, 1, 150),
        grid = Stroke(62, 68, 76), handles = Stroke(142, 144, 156), curvePen = Stroke(110, 193, 170, 2);
    private static readonly Pen[] axisPens = [Stroke(245,112,110), Stroke(147,222,139), Stroke(119,180,242)];
    private static readonly Pen gateFrame = Stroke(230,235,241,1,205), gateMask = Stroke(12,14,17,1,155);
    private static readonly Pen[] rigAxes = [Stroke(240,109,105,2), Stroke(136,209,121,2), Stroke(105,165,244,2)];
    private static readonly Pen colliderPen = Stroke(204,89,26,1,166), bodyPen = Stroke(51,179,77,1,204),
        tipPen = Stroke(102,224,224,2);
    private static readonly IReadOnlyDictionary<string, (Pen link, Pen marker, Pen selected)> jointPens =
        new Dictionary<string, (Pen, Pen, Pen)> {
            ["dynamic"] = JointPens(0, 255, 0), ["ik"] = JointPens(255, 255, 0),
            ["selected"] = JointPens(242, 31, 64), ["bone"] = JointPens(64, 74, 230, 199)
        };

    private static (Pen, Pen, Pen) JointPens(byte r, byte g, byte b, byte alpha = 255) =>
        (Stroke(r,g,b,1,alpha), Stroke(r,g,b,1.5,alpha), Stroke(r,g,b,3,alpha));

    internal void SetData(JsonElement data)
    {
        plot = data.Clone();
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext drawing)
    {
        base.OnRender(drawing);
        if (plot.ValueKind != JsonValueKind.Object || RenderSize.Width <= 0 || RenderSize.Height <= 0) return;
        drawing.PushClip(new RectangleGeometry(new Rect(RenderSize)));
        switch (plot.GetProperty("type").GetString())
        {
            case "wave": Wave(drawing); break;
            case "curves": Curves(drawing); break;
            case "rig": Rig(drawing); break;
            case "gate": DrawGate(drawing); break;
            case "orientation":
                int index = 0;
                foreach (var axis in plot.GetProperty("axes").EnumerateArray())
                {
                    var origin = new Point(24, 24);
                    var end = new Point(24 + 17 * axis[0].GetDouble(), 24 + 17 * axis[1].GetDouble());
                    var pen = axisPens[index++];
                    drawing.DrawLine(pen, origin, end);
                    if (index == 1) drawing.DrawRectangle(pen.Brush, null, new Rect(end.X - 2.5, end.Y - 2.5, 5, 5));
                    else drawing.DrawEllipse(index == 2 ? pen.Brush : null, pen, end, 2.5, 2.5);
                }
                break;
        }
        drawing.Pop();
    }

    private static Point PointAt(JsonElement coordinates, int index = 0) =>
        new(coordinates[index].GetDouble(), coordinates[index + 1].GetDouble());

    private void DrawGate(DrawingContext drawing)
    {
        if (!plot.TryGetProperty("rect", out var rect)) return;
        Rect Scale(JsonElement r) => new(r[0].GetDouble() * ActualWidth, r[1].GetDouble() * ActualHeight,
            r[2].GetDouble() * ActualWidth, r[3].GetDouble() * ActualHeight);
        var frame = Scale(rect);
        var area = Scale(plot.GetProperty("scene"));
        var mask = new GeometryGroup { FillRule = FillRule.EvenOdd };
        mask.Children.Add(new RectangleGeometry(area));
        mask.Children.Add(new RectangleGeometry(frame));
        drawing.DrawGeometry(gateMask.Brush, null, mask);
        drawing.DrawRectangle(null, gateFrame, frame);
    }

    private void Rig(DrawingContext drawing)
    {
        foreach (var body in plot.GetProperty("bodies").EnumerateArray())
        {
            var start = PointAt(body);
            var end = PointAt(body, 2);
            double radius = body[4].GetDouble();
            var pen = body[5].GetBoolean() ? colliderPen : bodyPen;
            var segment = end - start;
            if (segment.LengthSquared > 0)
            {
                segment.Normalize();
                var normal = new Vector(-segment.Y, segment.X) * radius;
                drawing.DrawLine(pen, start + normal, end + normal);
                drawing.DrawLine(pen, start - normal, end - normal);
                drawing.DrawEllipse(null, pen, end, radius, radius);
            }
            drawing.DrawEllipse(null, pen, start, radius, radius);
        }
        if (plot.TryGetProperty("axes", out var axes))
        {
            int index = 0;
            foreach (var axis in axes.EnumerateArray())
            {
                var pen = rigAxes[index++];
                if (axis.GetArrayLength() < 4) continue;
                if (plot.GetProperty("rotate").GetBoolean())
                {
                    var ring = new StreamGeometry();
                    using (var path = ring.Open())
                    {
                        path.BeginFigure(PointAt(axis), false, false);
                        for (int i = 2; i < axis.GetArrayLength(); i += 2) path.LineTo(PointAt(axis, i), true, false);
                    }
                    ring.Freeze();
                    drawing.DrawGeometry(null, pen, ring);
                }
                else
                {
                    var start = PointAt(axis);
                    var end = PointAt(axis, 2);
                    var direction = end - start;
                    if (direction.LengthSquared == 0) continue;
                    direction.Normalize();
                    var side = new Vector(direction.Y, -direction.X) * 3;
                    drawing.DrawLine(pen, start + direction * 7, end);
                    if (plot.TryGetProperty("scale", out var scale) && scale.GetBoolean())
                    {
                        drawing.DrawRectangle(pen.Brush, null, new Rect(end.X - 4, end.Y - 4, 8, 8));
                        continue;
                    }
                    drawing.DrawLine(pen, end, end - direction * 6 + side);
                    drawing.DrawLine(pen, end, end - direction * 6 - side);
                    if (plot.GetProperty("extended").GetBoolean()) drawing.DrawEllipse(null, pen, end, 5, 5);
                }
            }
            foreach (var tip in plot.GetProperty("tips").EnumerateArray()) drawing.DrawEllipse(null, tipPen, PointAt(tip), 10, 10);
        }
        foreach (var joint in plot.GetProperty("joints").EnumerateArray())
        {
            var position = PointAt(joint);
            var pens = jointPens[joint[3].GetString()!];
            if (joint.GetArrayLength() >= 6) drawing.DrawLine(pens.link, position, PointAt(joint, 4));
            bool selected = joint[2].GetBoolean();
            double radius = selected ? 5 : 3.5;
            if (joint[3].GetString() == "ik")
                drawing.DrawRectangle(null, selected ? pens.selected : pens.marker, new Rect(position.X - radius, position.Y - radius, radius * 2, radius * 2));
            else drawing.DrawEllipse(null, selected ? pens.selected : pens.marker, position, radius, radius);
            if (joint[3].GetString() == "dynamic") drawing.DrawEllipse(pens.marker.Brush, null, position, 1.5, 1.5);
        }
    }

    private void Wave(DrawingContext drawing)
    {
        double header = plot.GetProperty("header").GetDouble();
        bool floating = header > 0;
        var waveform = SystemParameters.HighContrast ? new Pen(SystemColors.WindowTextBrush, 1) : floating ? floatingInk : waveInk;
        double mid = (ActualHeight + header) / 2;
        double scale = floating ? Math.Max(1, (ActualHeight - header) * .46) : ActualHeight * .48;
        double spacing = plot.GetProperty("spacing").GetDouble(), gutter = plot.GetProperty("gutter").GetDouble();
        if (plot.TryGetProperty("beats", out var beats) && plot.TryGetProperty("first", out var firstProp))
        {
            int first = firstProp.GetInt32();
            var barPen = SystemParameters.HighContrast ? new Pen(SystemColors.WindowTextBrush, 1.25) : beatBar;
            var linePen = SystemParameters.HighContrast ? new Pen(SystemColors.GrayTextBrush, 1) : beatLine;
            for (int i = 0; i + 1 < beats.GetArrayLength(); i += 2)
            {
                int level = beats[i + 1].GetInt32();
                if (level < 1) continue;
                double x = gutter + (beats[i].GetInt32() - first + .5) * spacing;
                if (x >= gutter && x <= ActualWidth)
                    drawing.DrawLine(level >= 2 ? barPen : linePen, new Point(x, header), new Point(x, ActualHeight));
            }
        }
        drawing.DrawLine(floating ? floatingAxis : waveAxis, new Point(0, mid), new Point(ActualWidth, mid));
        int step = plot.GetProperty("step").GetInt32(), column = plot.GetProperty("start").GetInt32();
        var samples = plot.GetProperty("peaks").EnumerateArray();
        while (samples.MoveNext())
        {
            double min = samples.Current.GetDouble();
            if (!samples.MoveNext()) break;
            double x = gutter + (column + .5) * spacing;
            drawing.DrawLine(waveform, new Point(x, mid - samples.Current.GetDouble() * scale),
                new Point(x, mid - min * scale));
            column += step;
        }
        if (plot.GetProperty("playhead") is { ValueKind: JsonValueKind.Number } head)
        {
            double x = gutter + (head.GetDouble() + .5) * spacing;
            if (x >= gutter) drawing.DrawLine(floating ? floatingHead : playhead, new Point(x, 0), new Point(x, ActualHeight));
        }
    }

    private void Curves(DrawingContext drawing)
    {
        var line = SystemParameters.HighContrast ? new Pen(SystemColors.WindowTextBrush, 2) : curvePen;
        if (plot.TryGetProperty("first", out var startFrame))
        {
            int first = startFrame.GetInt32();
            double spacing = plot.GetProperty("spacing").GetDouble();
            for (int i = 1; i < 4; i++)
            {
                double y = ActualHeight * i / 4;
                drawing.DrawLine(grid, new Point(0, y), new Point(ActualWidth, y));
            }
            for (double x = ((5 - first % 5) % 5 + .5) * spacing; spacing > 0 && x < ActualWidth; x += 5 * spacing)
                drawing.DrawLine(grid, new Point(x, 0), new Point(x, ActualHeight));
            double head = (plot.GetProperty("frame").GetInt32() - first + .5) * spacing;
            drawing.DrawLine(playhead, new Point(head, 0), new Point(head, ActualHeight));
        }
        foreach (var segment in plot.GetProperty("segments").EnumerateArray())
        {
            double left = segment[0].GetDouble(), top = segment[1].GetDouble();
            double width = segment[2].GetDouble(), height = segment[3].GetDouble();
            Point At(double x, double y) => new(left + x * width, top + (1 - y) * height);
            var a = At(segment[4].GetDouble(), segment[5].GetDouble());
            var b = At(segment[6].GetDouble(), segment[7].GetDouble());
            var from = At(0, 0);
            var to = At(1, 1);
            drawing.DrawLine(handles, from, a);
            drawing.DrawLine(handles, to, b);
            var curve = new StreamGeometry();
            using (var path = curve.Open())
            {
                path.BeginFigure(from, false, false);
                path.BezierTo(a, b, to, true, true);
            }
            curve.Freeze();
            drawing.DrawGeometry(null, line, curve);
            drawing.DrawEllipse(line.Brush, null, a, 3, 3);
            drawing.DrawRectangle(line.Brush, null, new Rect(b.X - 3, b.Y - 3, 6, 6));
        }
    }
}
