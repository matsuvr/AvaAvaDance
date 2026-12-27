using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace AvaAvaDance.Desktop;

internal sealed partial class WorkspaceView
{
    private sealed partial class Item(int id, string kind, FrameworkElement element)
    {
        internal readonly int Id = id;
        internal readonly string Kind = kind;
        internal readonly FrameworkElement Element = element;
        internal FrameworkElement Layout = element;
        internal TextBlock? Placeholder;
        internal long Document;
        internal long? TimeHitMap;
        internal string Previous = "";
        internal bool Delayed, Integer, Dirty, Composing, ChannelMenu, ViewportInput, FileDrop, KeyCapture;
        internal string ModelValue = "";
        internal string LastText = "";
        internal string[] Choices = [];
    }

    private sealed class WorkspaceBorder : Border
    {
        internal Action? Invoke;

        internal WorkspaceBorder(bool isLabel = false)
        {
            if (isLabel) Child = new TextBlock { VerticalAlignment = VerticalAlignment.Center };
        }

        protected override AutomationPeer? OnCreateAutomationPeer() => Invoke != null
            ? new CellPeer(this) : Child is TextBlock
            ? new WorkspaceNodePeer(this, AutomationControlType.Text, nameof(TextBlock))
            : NamedGroupPeer(this, nameof(Border));
    }

    private sealed class CellPeer(WorkspaceBorder cell) : FrameworkElementAutomationPeer(cell), IInvokeProvider
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Button;
        protected override string GetClassNameCore() => nameof(Button);
        protected override List<AutomationPeer>? GetChildrenCore() => null;
        public override object? GetPattern(PatternInterface pattern) =>
            pattern == PatternInterface.Invoke ? this : base.GetPattern(pattern);
        public void Invoke()
        {
            if (!cell.IsEnabled) throw new ElementNotEnabledException();
            cell.Invoke?.Invoke();
        }
    }

    private sealed partial class WorkspaceCanvas : Canvas
    {
        protected override AutomationPeer? OnCreateAutomationPeer() => NamedGroupPeer(this, nameof(Canvas));
    }

    private static AutomationPeer? NamedGroupPeer(FrameworkElement element, string className) =>
        string.IsNullOrEmpty(AutomationProperties.GetAutomationId(element)) ? null
            : new WorkspaceNodePeer(element, AutomationControlType.Group, className);

    private sealed class WorkspaceNodePeer(FrameworkElement owner, AutomationControlType type, string className)
        : FrameworkElementAutomationPeer(owner)
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => type;
        protected override string GetClassNameCore() => className;
        protected override bool IsControlElementCore() => !string.IsNullOrWhiteSpace(GetNameCore());
        protected override bool IsContentElementCore() => IsControlElementCore();
        protected override List<AutomationPeer>? GetChildrenCore() => type == AutomationControlType.Group ? base.GetChildrenCore() : null;
    }

    private readonly Canvas stage;
    private readonly EngineBridge bridge;
    private readonly string window;
    private readonly int windowId;
    private readonly Dictionary<int, Item> items = new();
    private readonly Dictionary<string, SolidColorBrush> brushes = new();
    private long document;
    private bool applying;
    private TextBlock? hoverHint;
    private WriteableBitmap? bitmap;

    internal WorkspaceView(Canvas stage, EngineBridge bridge, string window = "main", int windowId = 0)
    {
        this.stage = stage;
        this.bridge = bridge;
        this.window = window;
        this.windowId = windowId;
        ListenForInput();
        stage.Loaded += (_, _) => SystemParameters.StaticPropertyChanged += SystemSettingsChanged;
        stage.Unloaded += (_, _) => SystemParameters.StaticPropertyChanged -= SystemSettingsChanged;
        stage.SizeChanged += (_, _) =>
        {
            foreach (var root in stage.Children.OfType<FrameworkElement>())
                if (root.Tag is Item { Rules: not null }) SizeRoot(root);
            QueueGeometry();
        };
    }

    private long? dropRevision;
    internal WorkspaceLocale Locale { get; private set; } = WorkspaceLocale.For(WorkspaceLanguages.Startup);

    internal void Apply(JsonElement snapshot, long? ownerDocument = null)
    {
        var nextLocale = WorkspaceLocale.For(String(snapshot, "language"));
        bool languageChanged = nextLocale != Locale;
        Locale = nextLocale;
        stage.Language = Locale.Language;
        if (!snapshot.TryGetProperty("nodes", out var rows) || rows.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException(Locale.Text("Unity から受信した画面データの形式が異なります。"));
        dropRevision = snapshot.TryGetProperty("acceptsFiles", out var accepts) && accepts.GetBoolean()
            ? snapshot.GetProperty("revision").GetInt64() : null;
        long nextDocument = ownerDocument ?? snapshot.GetProperty("document").GetInt64();
        Item? dialog = null;
        bool newDocument = document != nextDocument;
        var focused = stage.IsKeyboardFocusWithin ? Keyboard.FocusedElement as UIElement : null;
        bool hadMenu = commandMenuId != 0;
        applying = true;
        try
        {
            if (languageChanged) CancelContext();
            if (document != nextDocument)
            {
                CancelContext();
                rightPress = keyboardTarget = null;
                capture = null;
                ResetSlider();
                stage.ReleaseMouseCapture();
                stage.Focus();
                stage.Children.Clear();
                ResetGeometry();
                items.Clear();
                hoverHint = null;
                document = nextDocument;
                bitmap = null;
            }
            var visible = new HashSet<int>();
            int index = 0;
            var siblingIndices = new Dictionary<int,int>();
            if (snapshot.TryGetProperty("layout", out var generation))
                layoutGeneration = generation.GetInt64();
            foreach (var row in rows.EnumerateArray())
            {
                int id = row.GetProperty("id").GetInt32();
                string kind = String(row, "kind");
                visible.Add(id);
                bool semantic = row.TryGetProperty("parent", out var parentId);
                int parent = semantic ? parentId.GetInt32() : 0;
                if (!items.TryGetValue(id, out var item) || item.Kind != kind)
                {
                    if (item != null) Remove(item);
                    item = Create(id, kind);
                    item.Document = nextDocument;
                    items[id] = item;
                    if (semantic) BuildNativeItem(item, row);
                    else stage.Children.Add(item.Layout);
                }
                bool styleChanged = false;
                if (semantic)
                {
                    int ordinal = siblingIndices.GetValueOrDefault(parent);
                    siblingIndices[parent] = ordinal + 1;
                    styleChanged = PlaceNativeItem(item, parent, ordinal, row);
                    if (item.Rules!.HasClass("modal") || item.Rules.HasClass("import-dialog")) dialog = item;
                }
                else Panel.SetZIndex(item.Layout, index++);
                string raw = row.GetRawText();
                if (raw == item.Previous && !styleChanged && !languageChanged) continue;
                Update(item, row);
                if (semantic) UpdateNativeItem(item, row);
                item.Previous = raw;
            }
            if (items.Count != visible.Count)
            {
                foreach (int id in items.Keys.Where(id => !visible.Contains(id)).ToArray())
                {
                    Remove(items[id]);
                    items.Remove(id);
                }
            }
            ApplyContext(snapshot);
            ApplyCommandMenu(snapshot, languageChanged);
            QueueGeometry();
        }
        finally { applying = false; }
        UpdateDialogFocus(dialog, newDocument, hadMenu, focused);
    }

    private void Remove(Item item)
    {
        if (contextTarget == item) CancelContext();
        if (keyboardTarget == item) keyboardTarget = null;
        if (rightPress == item) { rightPress = null; stage.ReleaseMouseCapture(); }
        if (sliderGesture == item || capture == item)
        {
            ResetSlider();
            capture = null;
            stage.ReleaseMouseCapture();
        }
        if (item.Element is WorkspaceBorder hint && ReferenceEquals(hint.Child, hoverHint)) hoverHint = null;
        (VisualTreeHelper.GetParent(item.Layout) as Panel)?.Children.Remove(item.Layout);
    }

    private Item Create(int id, string kind)
    {
        FrameworkElement element = kind switch
        {
            "scroll" => new ScrollViewer { CanContentScroll = false, Padding = new Thickness(0) },
            "foldout" => new Expander(),
            "radioGroup" => new StackPanel(),
            "range" => new WorkspaceRange(),
            "button" => new Button(),
            "toggle" => new CheckBox(),
            "choice" => new ComboBox(),
            "text" or "integer" or "number" or "multiline" => new TextBox
                { AcceptsReturn = kind == "multiline",
                  TextWrapping = kind == "multiline" ? TextWrapping.Wrap : TextWrapping.NoWrap },
            "slider" => new Slider
                { IsMoveToPointEnabled = true, IsSnapToTickEnabled = true, SmallChange = 1, LargeChange = 10,
                  AutoToolTipPlacement = AutoToolTipPlacement.TopLeft },
            "icon" => new Image { Stretch = Stretch.Uniform },
            "image" => new Image { Stretch = Stretch.Uniform, FlowDirection = FlowDirection.LeftToRight },
            "viewport" => new Image { Stretch = window == "preview" ? Stretch.Uniform : Stretch.Fill, Source = bitmap },
            "plot" => new WorkspacePlot(),
            "canvas" => new WorkspaceCanvas(),
            "label" => new WorkspaceBorder(isLabel: true),
            _ => new WorkspaceBorder()
        };
        var item = new Item(id, kind, element);
        element.Tag = item;
        element.SetResourceReference(FrameworkElement.FocusVisualStyleProperty, SystemParameters.FocusVisualStyleKey);
        if (element is Control control)
        {
            control.MinHeight = control.MinWidth = 0;
            control.Padding = new Thickness(2, 0, 2, 0);
            control.SetValue(Border.CornerRadiusProperty, new CornerRadius(2));
            control.VerticalContentAlignment = VerticalAlignment.Center;
        }
        switch (element)
        {
            case WorkspaceRange range:
                range.Changed += (low, high) => Action(item, "set", new[] { low, high });
                break;
            case Expander foldout:
                foldout.Expanded += (_, e) => { if (ReferenceEquals(e.OriginalSource, foldout)) Action(item, "set", true); };
                foldout.Collapsed += (_, e) => { if (ReferenceEquals(e.OriginalSource, foldout)) Action(item, "set", false); };
                break;
            case Button button:
                button.Click += (_, _) => Action(item, "activate");
                break;
            case CheckBox toggle:
                toggle.Checked += (_, _) => Action(item, "set", true);
                toggle.Unchecked += (_, _) => Action(item, "set", false);
                break;
            case ComboBox choice:
                choice.HorizontalAlignment = HorizontalAlignment.Stretch;
                choice.VerticalAlignment = VerticalAlignment.Stretch;
                var placeholder = new TextBlock
                {
                    IsHitTestVisible = false, VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(2, 0, 38, 0), TextTrimming = TextTrimming.CharacterEllipsis
                };
                item.Placeholder = placeholder;
                item.Layout = new Grid { Tag = item, Children = { choice, placeholder } };
                choice.SelectionChanged += (_, _) =>
                {
                    placeholder.Visibility = choice.SelectedIndex < 0 && placeholder.Text.Length > 0
                        ? Visibility.Visible : Visibility.Collapsed;
                    int index = choice.SelectedIndex;
                    if (index >= 0 && index < item.Choices.Length) Action(item, "set", item.Choices[index]);
                };
                break;
            case Slider slider:
                slider.ValueChanged += (_, e) =>
                {
                    if (!applying && Held(LeftMouseButton)) BeginSlider(item);
                    if (item.Integer) Action(item, "set", (int)Math.Round(e.NewValue));
                    else Action(item, "set", e.NewValue);
                };
                break;
            case TextBox field:
                field.GotKeyboardFocus += (_, _) => Action(item, "focus");
                field.TextChanged += (_, _) =>
                {
                    if (field.IsReadOnly) return;
                    item.Dirty = field.Text != item.LastText;
                    if (item.Dirty && !item.Delayed && !item.Composing) Commit(item, field);
                };
                TextCompositionManager.AddPreviewTextInputStartHandler(field, (_, e) =>
                {
                    if (e.TextComposition.AutoComplete == TextCompositionAutoComplete.Off) item.Composing = true;
                });
                field.AddHandler(TextCompositionManager.TextInputEvent,
                    new TextCompositionEventHandler((_, e) =>
                    {
                        if (!item.Composing || e.TextComposition.AutoComplete != TextCompositionAutoComplete.Off) return;
                        item.Composing = false;
                        if (!item.Delayed) Commit(item, field);
                    }), true);
                field.LostKeyboardFocus += (_, _) =>
                {
                    if (field.IsKeyboardFocusWithin || applying || item.Composing || item.Document != document) return;
                    if (field.Text != item.LastText) item.Dirty = true;
                    if (!item.Dirty || !Commit(item, field))
                    {
                        RestoreText(item, field);
                    }
                    Action(item, "unfocus");
                };
                field.PreviewKeyDown += (_, e) =>
                {
                    if (e.Key != System.Windows.Input.Key.Return || item.Composing) return;
                    if (!field.AcceptsReturn) Commit(item, field);
                    else if (!Held(ShiftKey))
                    {
                        Action(item, "submit", field.Text);
                        e.Handled = true;
                    }
                };
                break;
        }
        return item;
    }

    internal void Blur()
    {
        CancelContext();
        rightPress = null;
        CommitPendingEdits();
        if (sliderGesture != null) EndSlider();
        capture = null;
        stage.ReleaseMouseCapture();
        bridge.Send(new { document, id = 0, window, windowId, action = "blur" });
    }

    internal void CommitPendingEdits()
    {
        if (applying) return;
        foreach (var item in items.Values)
        {
            if (item.Precision != null) CommitPrecision(item);
            if (item.Element is not TextBox { IsReadOnly: false } field || item.Composing) continue;
            if (field.Text != item.LastText) item.Dirty = true;
            if (item.Dirty && !Commit(item, field)) RestoreText(item, field);
        }
    }

    private static void RestoreText(Item item, TextBox field)
    {
        item.LastText = item.ModelValue;
        item.Dirty = false;
        if (field.Text != item.ModelValue) field.Text = item.ModelValue;
    }

    private void Action(Item item, string action, object? value = null)
    {
        if (!applying && item.Document == document)
        {
            if (action == "activate") CommitPendingEdits();
            bridge.Send(new { document = item.Document, window, windowId, id = item.Id, action, value });
        }
    }

    private bool Commit(Item item, TextBox field)
    {
        if (applying || !item.Dirty) return true;
        object value = field.Text;
        if (item.Kind == "integer")
        {
            if (!int.TryParse(field.Text, NumberStyles.Integer, CultureInfo.CurrentCulture, out int number)) return false;
            value = number;
        }
        else if (item.Kind == "number")
        {
            if (!double.TryParse(field.Text, NumberStyles.Float, CultureInfo.CurrentCulture, out double number) &&
                !double.TryParse(field.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out number)) return false;
            if (!double.IsFinite(number)) return false;
            value = number;
        }
        Action(item, "set", value);
        item.LastText = field.Text;
        item.Dirty = false;
        return true;
    }

    private void Update(Item item, JsonElement row)
    {
        var e = item.Element;
        item.FileDrop = Flag(row, "fileDrop", false);
        item.TimeHitMap = row.TryGetProperty("timeHitMap", out var map) ? map.GetInt64() : null;
        var layout = item.Layout;
        if (row.TryGetProperty("bounds", out var rect))
        {
            var bounds = RectOf(rect);
            layout.Width = bounds.Width;
            layout.Height = bounds.Height;
            Canvas.SetLeft(layout, bounds.X);
            Canvas.SetTop(layout, bounds.Y);
            var clip = row.TryGetProperty("clip", out var c) ? RectOf(c) : bounds;
            layout.Clip = clip == bounds ? null : new RectangleGeometry
            {
                Rect = new Rect(clip.X - bounds.X, clip.Y - bounds.Y, clip.Width, clip.Height)
            };
        }
        bool disabledTip = Flag(row, "disabledTip", false);
        item.ChannelMenu = Flag(row, "channelMenu");
        item.ViewportInput = Flag(row, "viewportInput");
        item.Wheel = Flag(row, "wheel");
        if (item.Rules == null) layout.IsHitTestVisible = Flag(row, "hit", true) && (Flag(row, "enabled", true) || disabledTip);
        string label = String(row, "text"), tip = String(row, "tip"), name = String(row, "name");
        if (!Flag(row, "authoredText"))
        {
            label = Locale.Message(label);
            tip = Locale.Message(tip);
        }
        if (ToolTipService.GetToolTip(e) is not string oldTip || oldTip != tip)
            ToolTipService.SetToolTip(e, tip.Length == 0 ? null : tip);
        ToolTipService.SetShowOnDisabled(e, disabledTip);
        item.KeyCapture = Flag(row, "keyCapture");
        if (e is WorkspaceBorder cell && item.Kind == "label" && item.Rules == null && Flag(row, "hit"))
        {
            cell.Invoke ??= () => Action(item, "activate");
            cell.Focusable = true;
        }
        SetAccessibility(item, row, name, label, tip);
        var background = Brush(String(row, "background"), "#00000000");
        var foreground = Brush(String(row, "color"), "#FFFFFFFF");
        double font = Math.Max(1, Number(row, "fontSize", 12));
        string align = String(row, "align");
        row.TryGetProperty("value", out var value);
        e.IsEnabled = Flag(row, "enabled", true);
        if (e is Control control)
        {
            if (item.Rules == null)
            {
                control.Background = SystemParameters.HighContrast ? SystemColors.WindowBrush : background;
                control.Foreground = SystemParameters.HighContrast ? SystemColors.WindowTextBrush : foreground;
                control.FontSize = font;
            }
        }
        switch (e)
        {
            case Image icon when item.Kind == "icon":
                icon.Source = WorkspaceRibbonIcon.ImageFor(String(row,"icon"));
                break;
            case Image image when item.Kind == "image":
                using (var source = new MemoryStream(Convert.FromBase64String(String(row, "png"))))
                {
                    var preview = new BitmapImage();
                    preview.BeginInit();
                    preview.CacheOption = BitmapCacheOption.OnLoad;
                    preview.StreamSource = source;
                    preview.EndInit();
                    preview.Freeze();
                    image.Source = preview;
                }
                break;
            case Button button:
                if (item.ChildPanel == null || item.ChildPanel.Children.Count == 0)
                {
                    button.Content = label;
                    button.FlowDirection = label.AsSpan().IndexOfAny("◀▶‹›<>") >= 0
                        ? FlowDirection.LeftToRight : Locale.Direction;
                }
                break;
            case CheckBox toggle:
                toggle.Content = label;
                toggle.FlowDirection = Locale.Direction;
                toggle.IsChecked = value.ValueKind == JsonValueKind.True;
                break;
            case ComboBox choice:
                string[] labels = row.TryGetProperty("choiceLabels", out var captions) && captions.ValueKind == JsonValueKind.Array
                    ? captions.EnumerateArray().Select(j => j.ToString()).ToArray() : [];
                item.Choices = row.GetProperty("choices").EnumerateArray().Select(j => j.ToString()).ToArray();
                if (labels.Length != item.Choices.Length) labels = item.Choices;
                int authoredStart = (int)Number(row, "authoredChoiceStart", labels.Length);
                labels = labels.Select((display, index) => index < authoredStart ? Locale.ChoiceLabel(display) : display).ToArray();
                choice.FlowDirection = Locale.Direction;
                if (choice.ItemsSource is not string[] old || !old.SequenceEqual(labels)) choice.ItemsSource = labels;
                choice.SelectedIndex = Array.IndexOf(item.Choices, value.ToString());
                var placeholder = item.Placeholder!;
                placeholder.Text = Locale.ChoiceLabel(String(row, "selectedLabel"));
                placeholder.FlowDirection = Locale.Direction;
                placeholder.FontSize = font;
                placeholder.Foreground = foreground;
                placeholder.Visibility = choice.SelectedIndex < 0 && placeholder.Text.Length > 0
                    ? Visibility.Visible : Visibility.Collapsed;
                break;
            case Slider slider:
                item.Integer = Flag(row, "integer");
                slider.Orientation = Flag(row, "vertical") ? Orientation.Vertical : Orientation.Horizontal;
                double min = Number(row, "min", 0), max = Number(row, "max", 1);
                slider.Minimum = Math.Min(min, max); slider.Maximum = Math.Max(min, max);
                slider.TickFrequency = item.Integer ? 1 : Math.Max(0.000001, (max - min) / 1000);
                slider.SmallChange = slider.TickFrequency;
                slider.LargeChange = slider.SmallChange * 10;
                slider.AutoToolTipPrecision = item.Integer ? 0 : Math.Clamp((int)Math.Ceiling(-Math.Log10(slider.TickFrequency)), 0, 6);
                slider.Value = Number(row, "value", min);
                break;
            case TextBox field:
                field.FlowDirection = item.Kind is "text" or "multiline" ? Locale.Direction : FlowDirection.LeftToRight;
                item.Delayed = Flag(row, "delayed");
                field.IsReadOnly = Flag(row, "readOnly");
                field.MaxLength = (int)Number(row, "maxLength", 0);
                item.ModelValue = value.ValueKind == JsonValueKind.Null ? "" : value.ToString();
                if (item.Kind == "number" && value.ValueKind == JsonValueKind.Number)
                    item.ModelValue = value.GetDouble().ToString(String(row, "format"), CultureInfo.CurrentCulture);
                if ((!field.IsKeyboardFocusWithin || item.KeyCapture) && field.Text != item.ModelValue)
                {
                    RestoreText(item, field);
                }
                break;
            case WorkspacePlot plot:
                plot.SetData(row.GetProperty("plot"));
                break;
            case Canvas canvas:
                canvas.Background = background;
                if (canvas is WorkspaceCanvas workspaceCanvas && workspaceCanvas.SetTimeline(row)) break;
                UpdatePaths(canvas, row);
                break;
            case Border border:
                border.Background = item.Rules == null && SystemParameters.HighContrast ? SystemColors.WindowBrush : background;
                if (border.Child is TextBlock text)
                {
                    if (name == "hover-help") hoverHint = text; else text.Text = label;
                    text.FlowDirection = Locale.Direction;
                    text.FontSize = font; text.Foreground = SystemParameters.HighContrast ? SystemColors.WindowTextBrush : foreground;
                    text.TextWrapping = Flag(row, "wrap") ? TextWrapping.Wrap : TextWrapping.NoWrap;
                    text.TextTrimming = Flag(row, "wrap") ? TextTrimming.None : TextTrimming.CharacterEllipsis;
                    text.TextAlignment = align == "center" ? TextAlignment.Center : align == "right" ? TextAlignment.Right : TextAlignment.Left;
                }
                break;
        }
    }

    private static Rect RectOf(JsonElement a) => new(a[0].GetDouble(), a[1].GetDouble(),
        Math.Max(0, a[2].GetDouble()), Math.Max(0, a[3].GetDouble()));
    private static string String(JsonElement row, string key) =>
        row.TryGetProperty(key, out var property) ? property.ToString() : "";
    private static bool Flag(JsonElement row, string key, bool fallback = false) =>
        row.TryGetProperty(key, out var property) ? property.ValueKind == JsonValueKind.True : fallback;
    private static double Number(JsonElement row, string key, double fallback) =>
        row.TryGetProperty(key, out var property) && property.ValueKind == JsonValueKind.Number ? property.GetDouble() : fallback;

    private SolidColorBrush Brush(string code, string fallback)
    {
        if (code.Length != 9 || code[0] != '#') code = fallback;
        if (brushes.TryGetValue(code, out var brush)) return brush;
        uint rgba = uint.Parse(code.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        brush = new SolidColorBrush(Color.FromArgb((byte)(rgba >> 24), (byte)(rgba >> 16), (byte)(rgba >> 8), (byte)rgba));
        brush.Freeze();
        if (brushes.Count < 1024) brushes.Add(code, brush);
        return brush;
    }

    private void UpdatePaths(Canvas canvas, JsonElement row)
    {
        if (!row.TryGetProperty("paths", out var paths) || paths.ValueKind != JsonValueKind.Array)
        {
            canvas.Children.Clear();
            return;
        }
        int index = 0;
        foreach (var path in paths.EnumerateArray())
        {
            string raw = path.GetRawText();
            var shape = index < canvas.Children.Count ? (System.Windows.Shapes.Path)canvas.Children[index] : null;
            index++;
            if (shape?.Tag is string previous && previous == raw) continue;
            var geometry = new PathGeometry();
            PathFigure? figure = null;
            foreach (var cmd in path.GetProperty("commands").EnumerateArray())
            {
                Point PointAt(int i) => new(cmd[i].GetDouble(), cmd[i + 1].GetDouble());
                switch (cmd[0].GetString())
                {
                    case "M": figure = new PathFigure { StartPoint = PointAt(1) }; geometry.Figures.Add(figure); break;
                    case "L": figure?.Segments.Add(new LineSegment { Point = PointAt(1) }); break;
                    case "C": figure?.Segments.Add(new BezierSegment { Point1 = PointAt(1), Point2 = PointAt(3), Point3 = PointAt(5) }); break;
                    case "Z": if (figure != null) figure.IsClosed = true; break;
                }
            }
            geometry.Freeze();
            var color = Brush(String(path, "color"), "#FFFFFFFF");
            bool fill = Flag(path, "fill");
            if (shape == null)
            {
                shape = new System.Windows.Shapes.Path { IsHitTestVisible = false };
                canvas.Children.Add(shape);
            }
            shape.Data = geometry;
            shape.Fill = fill ? color : null;
            shape.Stroke = fill ? null : color;
            shape.StrokeThickness = Number(path, "width", 1);
            shape.Tag = raw;
        }
        if (canvas.Children.Count > index) canvas.Children.RemoveRange(index, canvas.Children.Count - index);
    }

    internal void SetBitmap(WriteableBitmap? source)
    {
        if (ReferenceEquals(bitmap, source)) return;
        bitmap = source;
        foreach (var item in items.Values)
            if (item.Kind == "viewport" && item.Element is Image image) image.Source = source;
    }

    internal WriteableBitmap Present(EngineBridge.Frame frame)
    {
        if (bitmap == null || bitmap.PixelWidth != frame.Width || bitmap.PixelHeight != frame.Height)
            SetBitmap(new WriteableBitmap(frame.Width, frame.Height, 96, 96, PixelFormats.Bgra32, null));
        int stride = frame.Width * 4;
        PixelConversion.RgbaToBgra(frame.Pixels.AsSpan(0, stride * frame.Height));
        bitmap!.WritePixels(new Int32Rect(0, 0, frame.Width, frame.Height), frame.Pixels, stride, 0);
        return bitmap;
    }
}
