using System.Globalization;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace AvaAvaDance.Desktop;

internal sealed partial class WorkspaceView
{
    private sealed partial class Item
    {
        internal WorkspacePanel? ChildPanel;
        internal WorkspaceStyle? Rules;
        internal Border? Decoration;
        internal TextBlock? Caption;
        internal TextBox? Precision;
        internal ScrollViewer? ScrollViewport;
        internal string PrecisionValue = "";
        internal string StyleKey = "";
        internal long ScrollRevision = -1;
        internal bool Wheel, Hit = true;
    }

    private sealed class Surface : Decorator
    {
        protected override Size MeasureOverride(Size constraint)
        {
            Child?.Measure(new Size(0, 0));
            return new Size(0, 0);
        }
    }

    private void BuildNativeItem(Item item, JsonElement row)
    {
        var children = new WorkspacePanel();
        item.ChildPanel = children;
        var element = item.Element;
        if (element is WorkspaceBorder panel && item.Kind == "panel")
        {
            panel.Child = children;
            item.Decoration = panel;
            return;
        }
        var shell = new Border { Tag = item };
        item.Decoration = shell;
        var presented = item.Layout;
        item.Layout = shell;
        switch (element)
        {
            case ScrollViewer scroll:
                scroll.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                scroll.VerticalContentAlignment = VerticalAlignment.Stretch;
                scroll.Padding = new Thickness(0);
                scroll.BorderThickness = new Thickness(0);
                scroll.ScrollChanged += (_, change) =>
                {
                    if (ReferenceEquals(change.OriginalSource, scroll)) QueueGeometry();
                };
                if (window == "main" && String(row, "scrollMode") == "VerticalAndHorizontal")
                    scroll.SizeChanged += (_,_) => FitWorkspaceScroll(scroll);
                scroll.Content = children;
                shell.Child = scroll;
                break;
            case Expander foldout:
                foldout.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                foldout.Content = children;
                shell.Child = foldout;
                break;
            case Image or WorkspaceCanvas or WorkspacePlot:
                var layers = new Grid();
                layers.Children.Add(new Surface { Child = element });
                layers.Children.Add(children);
                shell.Child = layers;
                break;
            case Button:
                shell.Child = element;
                break;
            case TextBox or Slider or ComboBox:
                var fields = new DockPanel { LastChildFill = true };
                item.Caption = new TextBlock
                {
                    VerticalAlignment = VerticalAlignment.Center,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    Margin = new Thickness(2, 0, 4, 0)
                };
                DockPanel.SetDock(item.Caption, Dock.Left);
                fields.Children.Add(item.Caption);
                if (element is Slider && Flag(row, "showInputField"))
                {
                    var precision = new TextBox { Width = 48, Padding = new Thickness(2, 0, 2, 0), Tag = item };
                    item.Precision = precision;
                    KeyboardNavigation.SetTabNavigation(fields, KeyboardNavigationMode.Local);
                    KeyboardNavigation.SetTabIndex(presented, 0);
                    KeyboardNavigation.SetTabIndex(precision, 1);
                    DockPanel.SetDock(precision, Dock.Right);
                    fields.Children.Add(precision);
                    precision.LostKeyboardFocus += (_, _) => { if (!applying) CommitPrecision(item); };
                    precision.PreviewKeyDown += (_, e) =>
                    {
                        if (e.Key == System.Windows.Input.Key.Enter) { CommitPrecision(item); e.Handled = true; }
                    };
                }
                fields.Children.Add(presented);
                shell.Child = fields;
                break;
            default:
                shell.Child = presented;
                break;
        }
    }

    private void FitWorkspaceScroll(ScrollViewer scroll)
    {
        double width = double.IsFinite(stage.Width) ? stage.Width : stage.ActualWidth;
        scroll.HorizontalScrollBarVisibility = width > 0 && width < 320
            ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled;
    }

    private void CommitPrecision(Item item)
    {
        var field = item.Precision!;
        if (field.Text == item.PrecisionValue || item.Element is not Slider slider) return;
        if (double.TryParse(field.Text, NumberStyles.Float, CultureInfo.CurrentCulture, out double value) && double.IsFinite(value))
            slider.Value = Math.Clamp(item.Integer ? Math.Round(value) : value, slider.Minimum, slider.Maximum);
        field.Text = item.PrecisionValue = slider.Value.ToString(CultureInfo.CurrentCulture);
    }

    private void SizeRoot(FrameworkElement root)
    {
        root.Width = stage.ActualWidth > 0 ? stage.ActualWidth : stage.Width;
        root.Height = stage.ActualHeight > 0 ? stage.ActualHeight : stage.Height;
    }

    private bool PlaceNativeItem(Item item, int parent, int index, JsonElement row)
    {
        var owner = parent == 0 ? null : items[parent];
        if (owner?.Element is ScrollViewer scroller && item.Kind == "panel")
            item.ScrollViewport = scroller;
        Panel panel = owner?.ChildPanel ?? (Panel)stage;
        if (owner?.Element is Button button && !ReferenceEquals(button.Content, panel))
            button.Content = panel;
        if (VisualTreeHelper.GetParent(item.Layout) != panel)
        {
            if (VisualTreeHelper.GetParent(item.Layout) is Panel old) old.Children.Remove(item.Layout);
            panel.Children.Insert(Math.Min(index, panel.Children.Count), item.Layout);
        }
        else if (panel.Children.IndexOf(item.Layout) != index)
        {
            panel.Children.Remove(item.Layout);
            panel.Children.Insert(Math.Min(index, panel.Children.Count), item.Layout);
        }
        if (parent == 0) SizeRoot(item.Layout);
        string key = String(row, "name") + "|" + String(row, "type") + "|" + String(row, "classes") + "|" + String(row, "style");
        if (item.Rules != null && key == item.StyleKey && ReferenceEquals(owner?.Rules, item.Rules.Parent)) return false;
        item.StyleKey = key;
        var style = new WorkspaceStyle(row, owner?.Rules);
        item.Rules = style;
        item.Layout.SetValue(WorkspacePanel.ItemStyleProperty, style);
        item.ChildPanel!.Rules = style;
        item.ChildPanel.InvalidateMeasure();
        return true;
    }

    private SolidColorBrush ThemeBrush(string? value, string fallback = "#00000000")
    {
        string code = value switch
        {
            { Length: 7 } when value[0] == '#' => "#FF" + value[1..],
            "white" => "#FFFFFFFF",
            "black" => "#FF000000",
            "transparent" => "#00000000",
            _ => value ?? fallback
        };
        return Brush(code, fallback);
    }

    private void UpdateNativeItem(Item item, JsonElement row)
    {
        var style = item.Rules!;
        var element = item.Element;
        var border = item.Decoration!;
        bool hit = Flag(row, "hit", true);
        bool active = Flag(row, "active", true);
        item.Hit = hit && active;
        bool enabled = Flag(row, "enabled", true);
        bool container = item.Kind is "scroll" or "panel" or "foldout" or "viewport" or "canvas" or "plot";
        border.IsHitTestVisible = container || (active && hit && (enabled || Flag(row, "disabledTip")));
        border.Visibility = style.Get("display") == "none" ? Visibility.Collapsed :
            style.Get("visibility") == "hidden" ? Visibility.Hidden : Visibility.Visible;
        border.ClipToBounds = style.Get("overflow") == "hidden" || item.Kind is "viewport" or "canvas" or "plot";
        var padding = style.Padding;
        var thickness = style.BorderThickness;
        string? color = style.Get("background-color");
        var background = color == null && (!hit || !active) ? null : ThemeBrush(color);
        var foreground = ThemeBrush(style.Inherit("color"), "#FFE3E8EF");
        var outline = ThemeBrush(style.Get("border-bottom-color") ?? style.Get("border-left-color"));
        bool field = element is TextBox or ComboBox;
        if (field && color == null) background = ThemeBrush("#24272C");
        if (style.HasClass("viewport-note") || style.HasClass("viewport-title")) background = ThemeBrush("#24272C");
        if (SystemParameters.HighContrast)
        {
            if (style.HasClass("workspace-splitter")) background = SystemColors.WindowTextBrush;
            else if (style.Selected) background = SystemColors.HighlightBrush;
            else if (background?.Color.A > 0 || field || element is Button || style.Parent == null)
                background = SystemColors.WindowBrush;
            foreground = style.Selected ? SystemColors.HighlightTextBrush : SystemColors.WindowTextBrush;
            outline = foreground;
        }
        style.Backdrop = Composite(background, style.Parent?.Backdrop ?? Color.FromRgb(39, 42, 46));
        foreground = Readable(foreground, style.Backdrop);
        double font = Math.Max(1, WorkspaceStyle.Length(style.Inherit("font-size"), double.NaN, 12));
        var weight = style.Inherit("font-weight") is "bold" or "Bold" ? FontWeights.Bold : FontWeights.Normal;
        border.Background = background;
        border.BorderBrush = outline;
        border.BorderThickness = thickness;
        border.CornerRadius = new CornerRadius(style.Metric("border-radius", fallback: 0));
        border.Padding = padding;
        TextElement.SetForeground(border, foreground);
        TextElement.SetFontSize(border, font);
        TextElement.SetFontWeight(border, weight);
        element.Focusable = active && enabled && element is not (Expander or WorkspaceRange or StackPanel) &&
            (Flag(row, "focusable") || item.Kind == "viewport");
        if (item.Kind == "panel" && !style.HasClass("workspace-splitter"))
            KeyboardNavigation.SetIsTabStop(element, false);
        if (element is WorkspaceRange or StackPanel) element.IsEnabled = active && enabled;
        if (element is Control control)
        {
            control.IsEnabled = enabled && (active || item.Kind == "scroll");
            control.FontSize = font;
            control.FontWeight = weight;
            control.Foreground = foreground;
            control.Background = background;
            if (element is Button)
            {
                control.HorizontalAlignment = HorizontalAlignment.Stretch;
                control.VerticalAlignment = VerticalAlignment.Stretch;
                control.Padding = padding;
                control.BorderThickness = style.Selected ? new Thickness(thickness.Left, thickness.Top, thickness.Right, 3) : thickness;
                control.BorderBrush = style.Selected ? foreground : outline;
                border.Padding = border.BorderThickness = new Thickness(0);
            }
            control.MinHeight = control.MinWidth = 0;
        }
        if (element is Button btn)
        {
            if (item.ChildPanel!.Children.Count > 0) btn.Content = item.ChildPanel;
            string? alignment = style.Get("text-align");
            btn.HorizontalContentAlignment = alignment?.EndsWith("left") == true ? HorizontalAlignment.Left :
                alignment?.EndsWith("right") == true ? HorizontalAlignment.Right : HorizontalAlignment.Center;
        }
        if (element is WorkspaceBorder { Child: TextBlock label })
        {
            if (style.Parent?.HasClass("channel-legend") == true) label.Text = style.Marker + label.Text;
            label.Foreground = foreground;
            label.TextDecorations = style.Selected ? TextDecorations.Underline : null;
            label.FontSize = font;
            label.FontWeight = weight;
            label.TextWrapping = style.Inherit("white-space") == "normal" ? TextWrapping.Wrap : TextWrapping.NoWrap;
            label.TextAlignment = style.Get("text-align")?.EndsWith("center") == true ? TextAlignment.Center :
                style.Get("text-align")?.EndsWith("right") == true ? TextAlignment.Right : TextAlignment.Left;
        }
        if (element is WorkspaceCanvas canvas) canvas.Background = item.Hit ? Brushes.Transparent : null;
        if (item.Caption != null)
        {
            item.Caption.Text = style.Marker + Locale.Text(String(row, "fieldLabel"));
            item.Caption.TextDecorations = style.Selected ? TextDecorations.Underline : null;
            item.Caption.FlowDirection = Locale.Direction;
            item.Caption.Width = Number(row, "labelWidth", double.NaN);
            item.Caption.Visibility = item.Caption.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        if (item.Precision is { } precision && element is Slider slider)
        {
            precision.IsEnabled = slider.IsEnabled;
            precision.Background = SystemParameters.HighContrast ? SystemColors.WindowBrush : ThemeBrush("#24272C");
            precision.Foreground = SystemParameters.HighContrast ? SystemColors.WindowTextBrush : Brushes.White;
            if (!precision.IsKeyboardFocusWithin)
                precision.Text = item.PrecisionValue = slider.Value.ToString(CultureInfo.CurrentCulture);
        }
        if (item.Placeholder != null) item.Placeholder.Foreground = foreground;
        switch (element)
        {
            case ScrollViewer scroll:
                string mode = String(row, "scrollMode");
                scroll.HorizontalScrollBarVisibility = mode.Contains("Horizontal") ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled;
                scroll.VerticalScrollBarVisibility = mode.Contains("Vertical") ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled;
                if (window == "main" && mode == "VerticalAndHorizontal") FitWorkspaceScroll(scroll);
                long revision = (long)Number(row, "scrollRevision", 0);
                if (item.ScrollRevision != revision)
                {
                    item.ScrollRevision = revision;
                    double x = Number(row, "scrollX", 0), y = Number(row, "scrollY", 0);
                    int reveal = (int)Number(row, "reveal", 0);
                    stage.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
                    {
                        if (item.Document != document || item.ScrollRevision != revision || !scroll.IsLoaded) return;
                        if (reveal != 0 && items.TryGetValue(reveal, out var target)) target.Layout.BringIntoView();
                        else { scroll.ScrollToHorizontalOffset(x); scroll.ScrollToVerticalOffset(y); }
                    }));
                }
                break;
            case Expander expander:
                expander.FlowDirection = Locale.Direction;
                expander.Header = Locale.Text(String(row, "text"));
                expander.IsExpanded = Flag(row, "value");
                break;
            case WorkspaceRange range:
                var values = row.GetProperty("value");
                range.ApplyLanguage(Locale);
                range.Apply(Number(row, "min", 0), Number(row, "max", 1), values[0].GetDouble(), values[1].GetDouble());
                break;
            case StackPanel radios when item.Kind == "radioGroup":
                var choices = row.GetProperty("choices").EnumerateArray().Select(j => Locale.Text(j.ToString())).ToArray();
                radios.FlowDirection = Locale.Direction;
                if (!choices.SequenceEqual(item.Choices))
                {
                    item.Choices = choices;
                    radios.Children.Clear();
                    for (int i = 0; i < choices.Length; i++)
                    {
                        int index = i;
                        var radio = new RadioButton { Content = choices[i], Margin = new Thickness(2) };
                        AutomationProperties.SetName(radio, choices[i]);
                        radio.Checked += (_, _) => Action(item, "set", index);
                        radios.Children.Add(radio);
                    }
                }
                for (int i = 0; i < radios.Children.Count; i++)
                    ((RadioButton)radios.Children[i]).IsChecked = i == (int)Number(row, "value", -1);
                break;
        }
    }

    private long layoutGeneration = -1, sentGeneration = -1;
    private bool geometryScheduled;
    private readonly Dictionary<int, (Rect bounds, double x, double y)> measured = new();
    private Size measuredSize;
    private void ResetGeometry() { measured.Clear(); sentGeneration = -1; }
    private void QueueGeometry()
    {
        if (layoutGeneration < 0 || geometryScheduled || !stage.IsLoaded || stage.ActualWidth <= 0 || stage.ActualHeight <= 0) return;
        geometryScheduled = true;
        stage.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(PublishGeometry));
    }
    private void PublishGeometry()
    {
        geometryScheduled = false;
        if (!stage.IsLoaded || layoutGeneration < 0) return;
        stage.UpdateLayout();
        bool changed = sentGeneration != layoutGeneration || measuredSize != stage.RenderSize;
        var rows = new List<double[]>();
        foreach (var item in items.Values)
        {
            if (item.Rules == null) continue;
            var el = item.Layout;
            var r = !el.IsVisible || !el.IsDescendantOf(stage) ? new Rect() : new Rect(el.TranslatePoint(new Point(), stage), el.RenderSize);
            if (item.ScrollViewport is { } viewport && el.IsVisible)
            {
                if (viewport.Template?.FindName("PART_ScrollContentPresenter", viewport) is FrameworkElement presenter)
                    r = new Rect(presenter.TranslatePoint(new Point(), stage), presenter.RenderSize);
                else if (viewport.ViewportWidth > 0 && viewport.ViewportHeight > 0)
                    r = new Rect(viewport.TranslatePoint(new Point(), stage), new Size(viewport.ViewportWidth, viewport.ViewportHeight));
            }
            var scroll = item.Element as ScrollViewer;
            var state = (r, scroll?.HorizontalOffset ?? 0, scroll?.VerticalOffset ?? 0);
            changed |= !measured.TryGetValue(item.Id, out var old) || old != state;
            measured[item.Id] = state;
            rows.Add(scroll != null ? [item.Id, r.X, r.Y, r.Width, r.Height, state.Item2, state.Item3] : [item.Id, r.X, r.Y, r.Width, r.Height]);
        }
        if (!changed || rows.Count == 0) return;
        foreach (var id in measured.Keys.Where(id => !items.ContainsKey(id)).ToArray()) measured.Remove(id);
        sentGeneration = layoutGeneration; measuredSize = stage.RenderSize;
        bridge.Send(new
        {
            type = "geometry",
            document,
            window,
            windowId,
            layout = layoutGeneration,
            width = stage.ActualWidth,
            height = stage.ActualHeight,
            rows
        }, "geometry-" + window);
    }
}
