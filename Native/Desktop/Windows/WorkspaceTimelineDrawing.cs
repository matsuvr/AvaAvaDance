using System.Globalization;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace AvaAvaDance.Desktop;

internal sealed partial class WorkspaceView
{
    private sealed partial class WorkspaceCanvas
    {
        private JsonElement? timelineState;
        internal bool IsShotLane => timelineState is { } plot && plot.GetProperty("kind").GetString() == "shots";
        private readonly Dictionary<int, TextBlock> tickLabels = new();
        internal bool SetTimeline(JsonElement row)
        {
            bool hasTimeline = row.TryGetProperty("timelinePlot", out var state);
            if (!hasTimeline && !timelineState.HasValue) return false;
            if (!timelineState.HasValue) Children.Clear();
            timelineState = hasTimeline ? state.Clone() : null;
            UpdateTickLabels();
            InvalidateVisual();
            return hasTimeline;
        }
        private void UpdateTickLabels()
        {
            var visible = new HashSet<int>();
            if (timelineState is { } state && state.GetProperty("kind").GetString() == "sheet")
            {
                int first = state.GetProperty("first").GetInt32();
                int frameLimit = state.GetProperty("frameLimit").GetInt32();
                int last = Math.Min(frameLimit, first + state.GetProperty("columns").GetInt32() - 1);
                double spacing = state.GetProperty("spacing").GetDouble();
                double names = state.GetProperty("nameWidth").GetDouble();
                double height = state.GetProperty("rowHeight").GetDouble();
                void PlaceTick(int frame, string caption)
                {
                    visible.Add(frame);
                    if (!tickLabels.TryGetValue(frame, out var label))
                    {
                        label = new TextBlock { Text = caption, FontFamily = new FontFamily("Segoe UI"),
                            FontSize = 10, IsHitTestVisible = false };
                        AutomationProperties.SetName(label, caption);
                        AutomationProperties.SetAutomationId(label, "timeline-tick-" + frame.ToString(CultureInfo.InvariantCulture));
                        tickLabels.Add(frame, label);
                        Children.Add(label);
                    }
                    else if (label.Text != caption)
                    {
                        label.Text = caption;
                        AutomationProperties.SetName(label, caption);
                    }
                    label.Foreground = TimelineDrawing.Current.text;
                    label.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                    SetLeft(label, names + (frame - first) * spacing);
                    SetTop(label, Math.Max(0, (height - label.DesiredSize.Height) / 2));
                }
                if (state.TryGetProperty("beatTicks", out var beatTicks))
                {
                    foreach (var entry in beatTicks.EnumerateArray())
                        PlaceTick(entry[0].GetInt32(), entry[1].GetString()!);
                }
                else
                {
                    int step = TimelineDrawing.TickStep(spacing, frameLimit);
                    for (int frame = first + (step - first % step) % step; frame <= last; frame += step)
                        PlaceTick(frame, frame.ToString(CultureInfo.InvariantCulture));
                }
            }
            foreach (int frame in tickLabels.Keys.Where(frame => !visible.Contains(frame)).ToArray())
            {
                Children.Remove(tickLabels[frame]);
                tickLabels.Remove(frame);
            }
        }
        protected override void OnRender(DrawingContext drawing)
        {
            base.OnRender(drawing);
            if (timelineState is { } state && ActualWidth > 0 && ActualHeight > 0)
                TimelineDrawing.Current.Draw(drawing, RenderSize, state, VisualTreeHelper.GetDpi(this).PixelsPerDip);
        }
    }

    private sealed class TimelineDrawing
    {
        private static TimelineDrawing? current;
        private readonly Brush? paper = SystemParameters.HighContrast ? SystemColors.WindowBrush : null;
        private readonly Brush? ink = SystemParameters.HighContrast ? SystemColors.WindowTextBrush : null;

        internal static TimelineDrawing Current
        {
            get
            {
                if (current == null || current.paper != (SystemParameters.HighContrast ? SystemColors.WindowBrush : null) ||
                    current.ink != (SystemParameters.HighContrast ? SystemColors.WindowTextBrush : null))
                    current = new TimelineDrawing();
                return current;
            }
        }
        private static SolidColorBrush Color(string value)
        {
            var brush = (SolidColorBrush)new BrushConverter().ConvertFromInvariantString(value)!;
            brush.Freeze();
            return brush;
        }
        private static Pen Stroke(Brush brush, double width = 1)
        {
            var pen = new Pen(brush, width);
            pen.Freeze();
            return pen;
        }
        internal readonly Brush text;
        private readonly Brush header, even, odd, active, span, key, selected, disabled, rangeFill, shotA, shotB, shotC;
        private readonly Pen grid, major, beatBar, beatLine, beatSub, bookmark, playhead, marquee, tick, keyTick, frameTick, cutBorder, liveCut,
            physics, pickedPhysics, valuePen;

        private TimelineDrawing()
        {
            Brush Fill(string hex) => paper ?? Color(hex);
            Brush Mark(string hex) => ink ?? Color(hex);
            header = Fill("#393E45");
            text = Mark("#FFFFFF");
            even = Fill("#2B2E33");
            odd = Fill("#31343A");
            active = Fill("#334453");
            span = ink == null ? Color("#D77C6630") : Brushes.Transparent;
            rangeFill = ink == null ? Color("#304FA5B8") : Brushes.Transparent;
            key = Mark("#DE7560");
            selected = Mark("#FFD77C");
            disabled = Mark("#8F97A4");
            shotA = Fill("#365770");
            shotB = Fill("#675075");
            shotC = Fill("#466959");
            grid = Stroke(ink == null ? Color("#383C41") : SystemColors.GrayTextBrush, ink == null ? 1 : .5);
            major = Stroke(Mark("#4F545C"));
            beatBar = Stroke(Mark("#67B7D6"), 2);
            beatLine = Stroke(ink == null ? Color("#4B667A") : SystemColors.GrayTextBrush, 1);
            beatSub = Stroke(ink == null ? Color("#3C4652") : SystemColors.GrayTextBrush, .75);
            bookmark = Stroke(Mark("#E7A65B"));
            playhead = Stroke(Mark("#EE646B"), 2);
            marquee = Stroke(Mark("#3F5AA9"));
            tick = Stroke(Mark("#8895A3"));
            keyTick = Stroke(Mark("#E8816D"));
            frameTick = Stroke(Mark("#FFDB90"));
            cutBorder = Stroke(selected, 2);
            liveCut = Stroke(Mark("#8FE6CF"), 2);
            physics = Stroke(key);
            pickedPhysics = Stroke(selected, 2);
            valuePen = Stroke(Mark("#75D4BC"), 2);
        }
        internal static int TickStep(double spacing, int frameLimit)
        {
            int step = 5;
            while (step < Math.Min(frameLimit + 1, Math.Ceiling(34 / spacing))) step *= 2;
            return step;
        }
        private static readonly StreamGeometry diamond = MakeDiamond();
        private static StreamGeometry MakeDiamond()
        {
            var geometry = new StreamGeometry();
            using (var stream = geometry.Open())
            {
                stream.BeginFigure(new Point(0,-5), true, true);
                stream.LineTo(new Point(5,0), true, false);
                stream.LineTo(new Point(0,5), true, false);
                stream.LineTo(new Point(-5,0), true, false);
            }
            geometry.Freeze();
            return geometry;
        }

        internal void Draw(DrawingContext d, Size size, JsonElement state, double pixelsPerDip)
        {
            d.PushClip(new RectangleGeometry(new Rect(size)));
            switch (state.GetProperty("kind").GetString())
            {
                case "transport": DrawTransport(d, size.Width, state); break;
                case "materials": DrawMaterials(d, size, state); break;
                case "shots": DrawShots(d, size, state, pixelsPerDip); break;
                case "values": DrawValues(d, size, state, pixelsPerDip); break;
                case "sheet": DrawSheet(d, size, state, pixelsPerDip); break;
                case "tracks": d.DrawRectangle(header, null, new Rect(0,0,size.Width,19)); break;
            }
            d.Pop();
        }
        private static void Vertical(DrawingContext d, Pen pen, double x, double from, double to) =>
            d.DrawLine(pen, new Point(x,from), new Point(x,to));

        private void Caption(DrawingContext d, string caption, double x, double y, double width, double dpi)
        {
            if (width < 8) return;
            var label = new FormattedText(caption, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                new Typeface("Segoe UI"), 11, text, dpi) { MaxTextWidth = width, MaxLineCount = 1,
                Trimming = TextTrimming.CharacterEllipsis };
            d.DrawText(label, new Point(x, y));
        }

        private void DrawShots(DrawingContext d, Size size, JsonElement state, double dpi)
        {
            int first = state.GetProperty("first").GetInt32();
            double names = state.GetProperty("nameWidth").GetDouble(), spacing = state.GetProperty("spacing").GetDouble();
            double X(int frame) => names + (frame - first) * spacing;
            d.DrawRectangle(header, null, new Rect(0, 0, names - 1, size.Height));
            Caption(d, "▶  Camera " + state.GetProperty("output").GetString(), 6, 5, names - 8, dpi);
            foreach (var segment in state.GetProperty("segments").EnumerateArray())
            {
                double x = X(segment[0].GetInt32()), width = Math.Min(size.Width, X(segment[1].GetInt32())) - x;
                if (width <= 0) continue;
                var fill = segment[2].GetString() switch { "A" => shotA, "B" => shotB, _ => shotC };
                d.DrawRectangle(fill, null, new Rect(x, 0, Math.Max(.5, width-1), size.Height));
                int start = segment[4].GetInt32();
                if (segment[6].GetBoolean())
                    d.DrawLine(liveCut, new Point(x, size.Height - 2), new Point(x + width - 1, size.Height - 2));
                if (segment[5].GetBoolean())
                    d.DrawRectangle(null, cutBorder, new Rect(x + 1, 1, Math.Max(0, width - 3), size.Height - 2));
                if (start > 0 && start >= first)
                    Vertical(d, start == state.GetProperty("drag").GetInt32() ? cutBorder : tick, x, 3, size.Height - 3);
                Caption(d, width < 48 ? segment[2].GetString()! : segment[3].GetString()!, x + 5, 5, width - 7, dpi);
            }
            double head = X(state.GetProperty("frame").GetInt32()) + spacing/2;
            if (head >= names) Vertical(d, playhead, head, 0, size.Height);
        }

        private void DrawValues(DrawingContext d, Size size, JsonElement state, double dpi)
        {
            var samples = state.GetProperty("values");
            if (samples.GetArrayLength() == 0 || size.Height <= 28) return;
            int first = state.GetProperty("first").GetInt32();
            double spacing = state.GetProperty("spacing").GetDouble();
            double low = double.PositiveInfinity, high = double.NegativeInfinity;
            foreach (var sample in samples.EnumerateArray())
            {
                var value = sample.GetDouble();
                low = Math.Min(low, value); high = Math.Max(high, value);
            }
            double bottom = size.Height - 17;
            double Y(double value) => low == high ? (bottom + 5)/2 : bottom - 4 - (value-low)/(high-low)*(bottom-10);
            int step = TickStep(spacing, first + samples.GetArrayLength());
            for (int index = (step - first % step) % step; index < samples.GetArrayLength(); index += step)
            {
                double x = (index+.5)*spacing;
                Vertical(d, grid, x, 0, bottom);
                Caption(d, (first+index).ToString(CultureInfo.CurrentCulture), x, bottom, step*spacing, dpi);
            }
            if (low < 0 && high > 0)
                d.DrawLine(major, new Point(0,Y(0)), new Point(size.Width,Y(0)));
            var line = new StreamGeometry();
            using (var path = line.Open())
            {
                int i = 0;
                foreach (var sample in samples.EnumerateArray())
                {
                    var p = new Point((i+.5)*spacing, Y(sample.GetDouble()));
                    if (i++ == 0) path.BeginFigure(p, false, false); else path.LineTo(p, true, false);
                }
            }
            line.Freeze();
            d.DrawGeometry(null, valuePen, line);
            Caption(d, high.ToString("0.###"), 3, 0, size.Width, dpi);
            if (low != high) Caption(d, low.ToString("0.###"), 3, bottom-15, size.Width, dpi);
            double head = (state.GetProperty("frame").GetInt32()-first+.5)*spacing;
            Vertical(d, playhead, head, 0, size.Height);
        }

        private void DrawMaterials(DrawingContext d, Size size, JsonElement state)
        {
            bool selectedActor = state.GetProperty("selected").GetBoolean();
            d.DrawRectangle(selectedActor ? active : odd, null, new Rect(size));
            int first = state.GetProperty("first").GetInt32();
            double names = state.GetProperty("nameWidth").GetDouble(), spacing = state.GetProperty("spacing").GetDouble();
            double X(int frame) => names + (frame - first) * spacing;
            var spans = state.GetProperty("spans");
            for (int i = 0; i < spans.GetArrayLength(); i += 2)
            {
                double left = X(spans[i].GetInt32()), right = X(spans[i + 1].GetInt32() + 1);
                d.DrawRectangle(selectedActor ? selected : key, null, new Rect(left, size.Height * (selectedActor ? .25 : .35), Math.Max(2, right - left), size.Height * (selectedActor ? .5 : .3)));
            }
            double cursor = X(state.GetProperty("frame").GetInt32()) + spacing / 2;
            if (cursor >= names) Vertical(d, playhead, cursor, 0, size.Height);
        }

        private void DrawTransport(DrawingContext d, double width, JsonElement s)
        {
            int end = s.GetProperty("end").GetInt32();
            double scale = Math.Max(0,width - 12) / end;
            double X(int at) => 6 + scale * at;
            for (int i = 0; i <= 20; i++) Vertical(d,tick,X(end*i/20),i%5 == 0 ? 0 : 3,7);
            var keys = s.GetProperty("keyRuns");
            double previous = double.NegativeInfinity;
            int stride = scale > 0 ? Math.Max(1,(int)Math.Ceiling(1/scale)) : end + 1;
            for (int i = 0; i < keys.GetArrayLength(); i+=2)
                for (int at=keys[i].GetInt32(), last=keys[i+1].GetInt32(); at<=last;)
                {
                    double x = X(at);
                    if (x-previous < 1) { at++; continue; }
                    Vertical(d,keyTick,x,0,8);
                    previous = x;
                    at += stride;
                }
            Vertical(d,frameTick,X(s.GetProperty("frame").GetInt32()),0,10);
        }

        private void DrawSheet(DrawingContext d, Size size, JsonElement s, double dpi)
        {
            int first = s.GetProperty("first").GetInt32(), rows = s.GetProperty("rows").GetInt32();
            int columns = s.GetProperty("columns").GetInt32(), visible = s.GetProperty("availableRows").GetInt32();
            double names = s.GetProperty("nameWidth").GetDouble(), spacing = s.GetProperty("spacing").GetDouble();
            double rowHeight = s.GetProperty("rowHeight").GetDouble(), width = size.Width;
            double height = visible < 0 ? size.Height : Math.Min(size.Height,(visible+1)*rowHeight);
            if (spacing <= 0 || width <= names) return;
            var tracks = s.GetProperty("tracks");
            d.DrawRectangle(header,null,new Rect(0,0,width,rowHeight));
            double X(int at) => names + (at-first+.5)*spacing;
            for (int r=0; r<rows && (r+1)*rowHeight<height; r++)
            {
                bool highlighted = r<tracks.GetArrayLength() && tracks[r].GetProperty("active").GetBoolean();
                d.DrawRectangle(highlighted ? active : r%2==0 ? even : odd,null,
                    new Rect(names,(r+1)*rowHeight,width-names,rowHeight));
            }
            if (s.TryGetProperty("playRange", out var range))
            {
                double left = Math.Clamp(X(range[0].GetInt32()) - spacing/2, names, width);
                double right = Math.Clamp(X(range[1].GetInt32()) + spacing/2, names, width);
                if (right > left) d.DrawRectangle(rangeFill, tick, new Rect(left, 1, right-left, Math.Max(0, height - 1)));
            }

            int frameLimit=s.GetProperty("frameLimit").GetInt32();
            if (s.TryGetProperty("beats", out var beats))
            {
                if (spacing >= 4)
                    for (int i = 0; i < columns; i++)
                        Vertical(d, grid, X(first + i), rowHeight, height);
                for (int i = 0; i + 1 < beats.GetArrayLength(); i += 2)
                {
                    int at = beats[i].GetInt32();
                    int level = beats[i + 1].GetInt32();
                    double x = X(at);
                    if (x < names || x >= width) continue;
                    var pen = level >= 2 ? beatBar : level == 1 ? beatLine : beatSub;
                    Vertical(d, pen, x, rowHeight, height);
                    if (level >= 1) Vertical(d, pen, x, level >= 2 ? rowHeight - 5 : rowHeight - 3, rowHeight);
                }
            }
            else
            {
                int step = TickStep(spacing,frameLimit);
                int minor=spacing>=4 ? 1 : step;
                for (int i=(minor-first%minor)%minor; i<columns; i+=minor)
                {
                    int at=first+i;
                    bool numbered=at%step==0;
                    Vertical(d,numbered?major:grid,X(at),rowHeight,height);
                }
            }
            for (double y=rowHeight;y<height;y+=rowHeight) d.DrawLine(grid,new Point(0,y),new Point(width,y));
            foreach (var at in s.GetProperty("bookmarks").EnumerateArray()) Vertical(d,bookmark,X(at.GetInt32()),0,rowHeight);
            int lyricRow = 0;
            foreach (var row in tracks.EnumerateArray())
            {
                double top = ++lyricRow * rowHeight;
                if (!row.TryGetProperty("lyrics", out var lyrics)) continue;
                foreach (var segment in lyrics.EnumerateArray())
                {
                    double left = Math.Max(names, X(segment[0].GetInt32())), right = Math.Min(width, X(segment[1].GetInt32()));
                    if (right <= left) continue;
                    d.DrawRectangle(shotC, null, new Rect(left, top + 2, right - left, rowHeight - 4));
                    Caption(d, segment[2].GetString()!, left + 7, top + 2, right - left - 12, dpi);
                }
            }
            double cursor=X(s.GetProperty("frame").GetInt32());
            if (cursor>=names && cursor<width) Vertical(d,playhead,cursor,0,size.Height);

            int rIndex=0, move=s.GetProperty("move").GetInt32();
            foreach (var row in tracks.EnumerateArray())
            {
                double y=(rIndex++ + 1.5)*rowHeight;
                if (row.TryGetProperty("selectedSpan",out var extent))
                {
                    double left=X(extent[0].GetInt32())-4, right=X(extent[1].GetInt32())+4;
                    void Span(double shift)
                    {
                        double a=Math.Clamp(left+shift,names,width), b=Math.Clamp(right+shift,names,width);
                        if (b>a) d.DrawRectangle(span,tick,new Rect(a,y-7,b-a,14));
                    }
                    Span(0);
                    if (move!=0) Span(move*spacing);
                }
                double previous=double.NegativeInfinity;
                var keys=row.GetProperty("keys");
                for (int i=0;i<keys.GetArrayLength();i+=3)
                {
                    int flags=keys[i+2].GetInt32();
                    double separation = (flags&1)==0 ? 3 : 1/dpi;
                    int stride = Math.Max(1,(int)Math.Ceiling(separation/spacing));
                    for (int at=keys[i].GetInt32(),last=keys[i+1].GetInt32();at<=last;)
                    {
                        double x=X(at);
                        if ((flags&1)==0 && x-previous<3) { at++; continue; }
                        previous=x;
                        bool picked=(flags&3)!=0;
                        if (picked) d.DrawRectangle(null, pickedPhysics, new Rect(x - 6, y - 6, 12, 12));
                        if ((flags&4)!=0)
                        {
                            var pen=picked ? pickedPhysics : physics;
                            d.DrawLine(pen,new Point(x-4,y-4),new Point(x+4,y+4));
                            d.DrawLine(pen,new Point(x-4,y+4),new Point(x+4,y-4));
                        }
                        else
                        {
                            d.PushTransform(new TranslateTransform(x,y));
                            if ((flags&8)!=0) d.DrawEllipse(disabled,null,new Point(),4,4);
                            else d.DrawGeometry(picked ? selected : key,null,diamond);
                            d.Pop();
                        }
                        at+=stride;
                    }
                }
            }
            if (s.TryGetProperty("selection",out var selection))
            {
                var a=new Point(selection[0].GetDouble(),selection[1].GetDouble());
                var b=new Point(selection[2].GetDouble(),selection[3].GetDouble());
                d.DrawRectangle(null,marquee,new Rect(a,b));
            }
        }
    }
}
