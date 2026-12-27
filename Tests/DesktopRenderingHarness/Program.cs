using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices;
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
using AvaAvaDance.Desktop;
using Shape = System.Windows.Shapes.Path;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        CheckInputQueue();
        CheckChannelFocus();
        CheckPixels();
        CheckPaths();
        CheckNativeLayout();
        CheckAccessibility();
        CheckWorkspaceLanguages();
        CheckTimelineDrawing();
        CheckNativePlots();
        BenchmarkPixels();
        Console.WriteLine("Desktop rendering PASS (pixels, path changes, removals, document replacement, native layout and styles)");
    }

    private static void Check(bool value, string message)
    {
        if (!value) throw new InvalidOperationException(message);
    }

    private static unsafe void CheckInputQueue()
    {
        var bridge = new EngineBridge();
        Span<byte> buffer = stackalloc byte[32];
        fixed (byte* destination = buffer)
        {
            void Send(int serial, string? group = null) => bridge.Send(serial, group);
            Send(1, "hover-1");
            Send(2, "hover-1");
            Send(3);
            Send(4, "hover-1");
            Send(5, "hover-2");
            Send(6, "resize");
            Send(7, "resize");
            Send(8);
            Send(9);
            foreach (int expected in new[] { 2, 3, 4, 5, 7, 8, 9 })
            {
                int required = -bridge.ReadCommand(0, 0);
                Check(required > 0 && required <= buffer.Length, "Missing command");
                Check(bridge.ReadCommand((nint)destination, required - 1) == -required, "Short read consumed a command");
                int size = bridge.ReadCommand((nint)destination, buffer.Length);
                Check(size == required && JsonSerializer.Deserialize<int>(buffer[..size]) == expected, "Input order or payload changed");
                if (expected == 7) Send(10, "resize");
            }
            int last = bridge.ReadCommand((nint)destination, buffer.Length);
            Check(last > 0 && JsonSerializer.Deserialize<int>(buffer[..last]) == 10, "Lost late resize");
            Check(bridge.ReadCommand((nint)destination, buffer.Length) == 0, "Queue did not drain");
        }
    }

    private static unsafe void CheckChannelFocus()
    {
        var stage = Canvas();
        var bridge = new EngineBridge();
        var view = new WorkspaceView(stage, bridge);
        view.Apply(JsonSerializer.SerializeToElement(new
        {
            document = 1,
            nodes = new[] { new { id = 123, kind = "number", channelMenu = true, delayed = true, value = 1,
                bounds = new[] { 0, 0, 120, 24 } } }
        }));
        var field = (TextBox)stage.Children[0];
        field.RaiseEvent(new KeyboardFocusChangedEventArgs(Keyboard.PrimaryDevice, 1, null, field)
            { RoutedEvent = Keyboard.GotKeyboardFocusEvent });
        field.Text = "2";
        field.RaiseEvent(new KeyboardFocusChangedEventArgs(Keyboard.PrimaryDevice, 2, field, null)
            { RoutedEvent = Keyboard.LostKeyboardFocusEvent });
        var actions = new List<string>();
        while (bridge.ReadCommand(0, 0) is int size && size < 0)
        {
            var buffer = new byte[-size];
            fixed (byte* destination = buffer)
                Check(bridge.ReadCommand((nint)destination, buffer.Length) == buffer.Length, "Cannot read channel input");
            using var json = JsonDocument.Parse(buffer);
            var command = json.RootElement;
            if (command.TryGetProperty("id", out var id) && id.GetInt32() == 123)
                actions.Add(command.GetProperty("action").GetString()!);
        }
        Check(actions.SequenceEqual(new[] { "focus", "set", "unfocus" }), "Channel focus must precede its edit");
    }

    private static void CheckPixels()
    {
        var random = new Random(9083);
        foreach (int count in Enumerable.Range(0, Vector<uint>.Count * 3 + 1).Append(1920 * 1080 + 1))
        foreach (int offset in new[] { 0, 1, 3 })
        {
            byte[] actual = new byte[offset + count * 4 + 19];
            random.NextBytes(actual);
            byte[] expected = (byte[])actual.Clone();
            for (int p = offset; p < offset + count * 4; p += 4)
                (expected[p], expected[p + 2]) = (expected[p + 2], expected[p]);
            PixelConversion.RgbaToBgra(actual.AsSpan(offset, count * 4));
            Check(actual.SequenceEqual(expected), $"Pixel conversion mismatch: {count} pixels, offset {offset}");
        }
    }

    private static object Path(object[][] commands, bool fill, string color, double width = 1) =>
        new { commands, fill, color, width };

    private static object[] Paths(int frame) =>
    [
        Path([["M", 8, 8], ["L", 80, 8], ["L", 80, 80], ["Z"]], true, "#FFD02040"),
        Path([["M", 20 + frame, 15], ["C", 28, 120, 130, 20, 145, 80], ["L", 150, 30]], false, "#FF80C040", 3),
        Path([["M", 120, 120], ["L", 190, 140], ["L", 160, 185], ["Z"], ["M", 145, 140], ["L", 165, 150]], true, "#A04060FF")
    ];

    private static void Apply(WorkspaceView view, long document, object[] paths, int x = 0)
    {
        using var json = JsonDocument.Parse(JsonSerializer.Serialize(new
        {
            document,
            nodes = new[] { new { id = 1, kind = "canvas", bounds = new[] { x, 0, 256, 256 }, paths } }
        }));
        view.Apply(json.RootElement);
    }

    private static Canvas Canvas() => new() { Width = 256, Height = 256 };

    private static byte[] Render(Canvas canvas)
    {
        canvas.Measure(new Size(256, 256));
        canvas.Arrange(new Rect(0, 0, 256, 256));
        canvas.UpdateLayout();
        var image = new RenderTargetBitmap(256, 256, 96, 96, PixelFormats.Pbgra32);
        image.Render(canvas);
        byte[] result = new byte[256 * 256 * 4];
        image.CopyPixels(result, 256 * 4, 0);
        return result;
    }

    private static Shape ReferencePath(string data, bool fill, Color color, double width = 1) => new()
    {
        Data = Geometry.Parse(data), Fill = fill ? new SolidColorBrush(color) : null,
        Stroke = fill ? null : new SolidColorBrush(color), StrokeThickness = width
    };

    private static void CheckPaths()
    {
        var stage = Canvas();
        var view = new WorkspaceView(stage, new EngineBridge());
        Apply(view, 1, Paths(0));
        var canvas = (Canvas)stage.Children[0];
        var first = (Shape)canvas.Children[0];
        var firstGeometry = first.Data;
        var moving = (Shape)canvas.Children[1];
        var movingGeometry = moving.Data;
        Check(first.Data.IsFrozen && moving.Data.IsFrozen, "Geometry should be immutable after publication");
        var expected = Canvas();
        expected.Children.Add(ReferencePath("M8,8 L80,8 80,80 Z", true, Color.FromRgb(208, 32, 64)));
        expected.Children.Add(ReferencePath("M20,15 C28,120 130,20 145,80 L150,30", false, Color.FromRgb(128, 192, 64), 3));
        expected.Children.Add(ReferencePath("M120,120 L190,140 160,185 Z M145,140 L165,150", true, Color.FromArgb(160, 64, 96, 255)));
        Check(Render(stage).SequenceEqual(Render(expected)), "Initial pixels differ from reference paths");

        Apply(view, 1, Paths(4));
        Check(ReferenceEquals(first, canvas.Children[0]) && ReferenceEquals(firstGeometry, first.Data), "Unchanged path was recreated");
        Check(ReferenceEquals(moving, canvas.Children[1]) && !ReferenceEquals(movingGeometry, moving.Data), "Changed path was not updated in place");
        ((Shape)expected.Children[1]).Data = Geometry.Parse("M24,15 C28,120 130,20 145,80 L150,30");
        Check(Render(stage).SequenceEqual(Render(expected)), "Changed path pixels differ");

        var resized = Paths(4);
        resized[0] = Path([["M", 8, 8], ["L", 80, 8], ["L", 80, 80], ["Z"]], false, "#FF2040D0", 5);
        Apply(view, 1, resized.Reverse().ToArray());
        expected.Children.Clear();
        expected.Children.Add(ReferencePath("M120,120 L190,140 160,185 Z M145,140 L165,150", true, Color.FromArgb(160, 64, 96, 255)));
        expected.Children.Add(ReferencePath("M24,15 C28,120 130,20 145,80 L150,30", false, Color.FromRgb(128, 192, 64), 3));
        expected.Children.Add(ReferencePath("M8,8 L80,8 80,80 Z", false, Color.FromRgb(32, 64, 208), 5));
        Check(Render(stage).SequenceEqual(Render(expected)), "Reordered/restyled path pixels differ");

        Apply(view, 1, [resized[0]]);
        expected.Children.RemoveRange(0, 2);
        Check(canvas.Children.Count == 1 && Render(stage).SequenceEqual(Render(expected)), "Removed paths remained visible");
        Apply(view, 1, []);
        Check(canvas.Children.Count == 0, "Empty paths were not cleared");
        Apply(view, 2, Paths(0));
        Check(!ReferenceEquals(canvas, stage.Children[0]), "Old document canvas was retained");
    }

    private static void CheckNativeLayout()
    {
        var stage = Canvas();
        var view = new WorkspaceView(stage, new EngineBridge());
        void ApplyLayout(string direction, bool reverse = false, bool hideButton = false)
        {
            object Node(int id, int parent, string kind, string type, string name, string[] classes, object style) =>
                new { id, parent, kind, type, name, classes, style, text = name, wheel = kind == "viewport" };
            var nodes = new List<object> {
                Node(1,0,"panel","VisualElement","root",["root"],new Dictionary<string,string> { ["flex-direction"] = direction }),
                Node(3,1,"viewport","VisualElement","view",[],new Dictionary<string,string> { ["flex-grow"]="1", ["flex-basis"]="0" })
            };
            if (!hideButton)
                nodes.Insert(reverse ? 2 : 1, Node(2,1,"button","Button","shader-add",["missing-shaders"],new { width = "70px", height = "24px" }));
            using var snapshot = JsonDocument.Parse(JsonSerializer.Serialize(new
            {
                document = 1, layout = 1, nodes
            }));
            view.Apply(snapshot.RootElement);
            Render(stage);
        }
        ApplyLayout("row");
        var children = (Panel)((Border)stage.Children[0]).Child;
        var buttonBox = (Border)children.Children[0];
        var button = (Button)buttonBox.Child;
        var viewBox = (Border)children.Children[1];
        Check(button.Background is SolidColorBrush brush && brush.Color == Color.FromRgb(255,213,111),
            "The host must apply the missing shader style");
        Check(viewBox.TranslatePoint(new Point(),stage).X >= 70 && viewBox.ActualWidth > 60 && viewBox.ActualHeight == 256,
            $"Unexpected WPF row layout {viewBox.TranslatePoint(new Point(),stage)}, {viewBox.RenderSize}, button {buttonBox.RenderSize} and root {children.RenderSize}");
        bool Wheel(FrameworkElement target)
        {
            var wheel = new System.Windows.Input.MouseWheelEventArgs(System.Windows.Input.Mouse.PrimaryDevice, Environment.TickCount, 120)
                { RoutedEvent = UIElement.PreviewMouseWheelEvent };
            target.RaiseEvent(wheel);
            return wheel.Handled;
        }
        Check(Wheel(viewBox), "Viewport zoom must consume the wheel before a parent scrolls");
        Check(!Wheel(button), "A toolbar button must leave the wheel available for native scrolling");
        ApplyLayout("column");
        Check(ReferenceEquals(viewBox,children.Children[1]) && viewBox.ActualWidth == 256 &&
            viewBox.TranslatePoint(new Point(),stage).Y >= 24, "Reflow should preserve controls and update their measured position");
        ApplyLayout("column", reverse: true);
        Check(ReferenceEquals(viewBox, children.Children[0]) && ReferenceEquals(buttonBox, children.Children[1]),
            "Reordering siblings must preserve both controls");
        ApplyLayout("column", hideButton: true);
        Check(children.Children.Count == 1 && ReferenceEquals(viewBox, children.Children[0]),
            "Removing a sibling must leave the remaining control in place");
    }

    private static void CheckAccessibility()
    {
        var stage = Canvas();
        var view = new WorkspaceView(stage, new EngineBridge());
        void Apply(bool active)
        {
            view.Apply(JsonSerializer.SerializeToElement(new
            {
                document = 1, language = "en",
                nodes = new object[]
                {
                    new { id = 1, parent = 0, kind = "panel", type = "VisualElement", classes = new[] { "root" } },
                    new { id = 2, parent = 1, kind = "button", type = "Button", active, focusable = true,
                        text = ">", tip = "次のフレーム", classes = new[] { "active-tool" }, shortcut = "Alt+." },
                    new { id = 3, parent = 1, kind = "slider", type = "Slider", name = "lens", tip = "画角",
                        active, focusable = true, showInputField = true, min = 0, max = 1, value = .5 },
                    new { id = 4, parent = 1, kind = "label", type = "Label", name = "status", text = "準備完了" },
                    new { id = 5, parent = 1, kind = "number", type = "FloatField", fieldLabel = "距離",
                        active, focusable = true, accessibleName = "距離", classes = new[] { "channel-key" }, value = 0 }
                }
            }));
            Render(stage);
        }
        Apply(true);
        var panel = (Panel)((Border)stage.Children[0]).Child;
        var button = (Button)((Border)panel.Children[0]).Child;
        var peer = UIElementAutomationPeer.CreatePeerForElement(button);
        Check(button.Focusable && peer.GetName() == "Next Frame" && peer.GetAcceleratorKey() == "Alt+." &&
            peer.GetItemStatus() == "Selected" && button.BorderThickness.Bottom > 1, "Button name, shortcut and selection");
        var fields = (DockPanel)((Border)panel.Children[1]).Child;
        var precision = fields.Children.OfType<TextBox>().Single();
        var slider = fields.Children.OfType<Slider>().Single();
        Check(AutomationProperties.GetName(precision) == "Angle of view" && AutomationProperties.GetAutomationId(precision) == "lens-value" &&
            KeyboardNavigation.GetTabIndex(slider) < KeyboardNavigation.GetTabIndex(precision) && slider.SmallChange == .001,
            "The slider must precede its named numeric input and permit fine adjustments");
        Check(AutomationProperties.GetLiveSetting(((Border)panel.Children[2]).Child) == AutomationLiveSetting.Polite,
            "Status updates must be announced");
        var channel = (DockPanel)((Border)panel.Children[3]).Child;
        Check(((TextBlock)channel.Children[0]).Text.StartsWith("◆") &&
            AutomationProperties.GetItemStatus(channel.Children[1]) == "Registered", "Key state must not depend on color");
        Apply(false);
        Check(!button.Focusable && !slider.IsEnabled && !precision.IsEnabled, "Modal background must not accept keyboard input");
        Apply(true);
        Check(button.Focusable && precision.IsEnabled, "Re-enable the controls when the dialog closes");

        var range = new WorkspaceRange();
        range.ApplyLanguage(view.Locale);
        range.Apply(0, 100, 10, 10);
        var thumbs = range.Children.OfType<Thumb>().ToArray();
        Check(thumbs[0].Visibility == Visibility.Collapsed, "A zero-width range has no movable span");
        var end = UIElementAutomationPeer.CreatePeerForElement(thumbs[2]);
        var provider = (IRangeValueProvider)end.GetPattern(PatternInterface.RangeValue);
        Check(provider.Minimum == 10 && provider.Maximum == 100 && provider.Value == 10, "Range endpoint limits");
        provider.SetValue(25);
        Check(provider.Value == 25 && thumbs[0].Visibility == Visibility.Visible, "Set a range through UI Automation");

        for (int gray = 0; gray < 256; gray++)
        {
            var background = Color.FromRgb((byte)gray, (byte)gray, (byte)gray);
            var foreground = WorkspaceView.Readable(new SolidColorBrush(background), background).Color;
            double light = background.ScR + .05, dark = foreground.ScR + .05;
            Check(Math.Max(light, dark) / Math.Min(light, dark) >= 4.5, "Contrast below 4.5 on gray " + gray);
        }
    }

    private static void CheckWorkspaceLanguages()
    {
        var stage = Canvas();
        var view = new WorkspaceView(stage, new EngineBridge());
        using var resource = typeof(WorkspaceLocale).Assembly.GetManifestResourceStream("WorkspaceStrings.json")!;
        using var catalog = JsonDocument.Parse(resource);
        var languages = catalog.RootElement.GetProperty("languages").EnumerateArray().Select(x => x.GetString()!).ToArray();
        Check(languages.SequenceEqual(new[] { "ja", "zh-Hans", "zh-Hant", "ko", "en", "es", "fr", "de", "ar", "ru" }),
            "The catalog must contain the ten display languages in picker order");
        foreach (var property in new[] { "text", "patterns" })
            foreach (var row in catalog.RootElement.GetProperty(property).EnumerateObject())
                Check(row.Value.GetArrayLength() == languages.Length &&
                    row.Value.EnumerateArray().All(v => !string.IsNullOrWhiteSpace(v.GetString())),
                    "Incomplete translation: " + row.Name);

        string[] outliner = [ "アウトライナ", "大纲视图", "大綱檢視", "아웃라이너", "Outliner", "Esquematizador",
            "Outliner", "Outliner", "مخطط المشهد", "Структура сцены" ];
        for (int index = 0; index < languages.Length; index++)
        {
            string language = languages[index];
            view.Apply(JsonSerializer.SerializeToElement(new
            {
                language, document = 1, layout = 1,
                nodes = new object[] {
                    new { id = 1, kind = "label", text = "Outliner", bounds = new[] { 2, 4, 130, 24 } },
                    new { id = 2, kind = "label", text = "Outliner", authoredText = true, bounds = new[] { 2, 28, 130, 24 } },
                    new { id = 3, kind = "choice", value = "選択", choices = new[] { "Outliner", "選択" },
                        authoredChoiceStart = 1, bounds = new[] { 2, 52, 130, 24 } },
                    new { id = 4, kind = "number", value = 12, bounds = new[] { 2, 76, 130, 24 } },
                    new { id = 5, kind = "button", text = "|◀", bounds = new[] { 2, 100, 130, 24 } }
                }
            }));
            Render(stage);
            var label = (TextBlock)((Border)stage.Children[0]).Child;
            var authored = (TextBlock)((Border)stage.Children[1]).Child;
            var choice = (ComboBox)((Grid)stage.Children[2]).Children[0];
            var number = (TextBox)stage.Children[3];
            var transport = (Button)stage.Children[4];
            Check(label.Text == outliner[index] && authored.Text == "Outliner", "Localize captions in " + language);
            Check(AutomationProperties.GetName((Border)stage.Children[0]) == outliner[index], "Localize accessibility");
            Check(((string[])choice.ItemsSource).SequenceEqual(new[] { outliner[index], "選択" }) && choice.SelectedIndex == 1,
                "The display strings must not change choice identity");
            Check(label.FlowDirection == (language == "ar" ? FlowDirection.RightToLeft : FlowDirection.LeftToRight) &&
                number.FlowDirection == FlowDirection.LeftToRight && transport.FlowDirection == FlowDirection.LeftToRight &&
                stage.FlowDirection == FlowDirection.LeftToRight,
                "Right-to-left captions must preserve numeric, transport and viewport direction");
            Check(view.Locale.Message("プロジェクト保存　保存.avaproject").Contains("保存.avaproject", StringComparison.Ordinal),
                "The filename must survive localized status formatting");
        }
    }

    private static void CheckTimelineDrawing()
    {
        var stage = Canvas();
        var view = new WorkspaceView(stage, new EngineBridge());
        byte[] Draw(object timelinePlot)
        {
            using var snapshot = JsonDocument.Parse(JsonSerializer.Serialize(new {
                document = 1, layout = 1, nodes = new[] { new {
                    id = 1, parent = 0, kind = "canvas", name = "sheet", type = "VisualElement", timelinePlot
                } }
            }));
            view.Apply(snapshot.RootElement);
            return Render(stage);
        }
        static bool Pixel(byte[] image, int x, int y, byte red, byte green, byte blue)
        {
            int offset = (y * 256 + x) * 4;
            return image[offset] == blue && image[offset+1] == green && image[offset+2] == red;
        }
        var sheet = Draw(new {
            kind = "sheet", first = 10, frame = 14, columns = 10, rows = 2, availableRows = 2,
            nameWidth = 50, spacing = 20, rowHeight = 20, frameLimit = 600000, move = 0,
            bookmarks = new[] { 12 }, tracks = new object[] {
                new { active = false, keys = new[] { 11,11,0, 12,12,1, 13,13,8 } },
                new { active = true, keys = Array.Empty<int>(), lyrics = new[] { new object[] { 8, 13, "ひかり" } } }
            }
        });
        Check(Pixel(sheet,80,30,222,117,96) && Pixel(sheet,100,30,255,215,124) && Pixel(sheet,120,30,143,151,164),
            "Dope sheet must place ordinary, selected and disabled keys at their frame and row");
        Check(Pixel(sheet,52,55,70,105,89) && Pixel(sheet,119,55,70,105,89) && Pixel(sheet,122,55,51,68,83),
            "A lyric starting before the visible frames must extend from the gutter to its end, not beyond it");
        Check(Pixel(sheet,140,53,238,100,107) && Pixel(sheet,132,51,51,68,83),
            "The playhead and active row must use the WPF-arranged time axis");
        static IEnumerable<TextBlock> Labels(DependencyObject owner)
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(owner); i++)
            {
                var child = VisualTreeHelper.GetChild(owner,i);
                if (child is TextBlock label) yield return label;
                foreach (var descendant in Labels(child)) yield return descendant;
            }
        }
        var label15 = Labels(stage).Single(label =>
            System.Windows.Automation.AutomationProperties.GetAutomationId(label) == "timeline-tick-15");
        var origin = label15.TranslatePoint(new Point(),stage);
        Check(label15.Text == "15" && label15.ActualWidth > 0 && origin.X == 150 &&
            origin.Y >= 0 && origin.Y + label15.ActualHeight <= 20, "Tick caption and hit region must agree");
        var ruler = Draw(new { kind = "transport", frame = 50, end = 100, keyRuns = new[] { 10,12, 19,19 } });
        Check(!sheet.SequenceEqual(ruler) && ruler.Any(channel => channel != 0), "Transport ruler must draw from frame ranges");
        Check(!Labels(stage).Any(), "Removed time-axis captions must leave the WPF visual tree");
        var shots = Draw(new {
            kind = "shots", first = 10, frame = 14, nameWidth = 50, spacing = 20,
            output = "B", drag = -1,
            segments = new[] { new object[] { 10, 13, "A", "A  Intro", 0, true, false }, new object[] { 13, 21, "B", "B", 13, false, true } }
        });
        Check(Pixel(shots,65,30,54,87,112) && Pixel(shots,120,30,103,80,117) &&
            Pixel(shots,140,53,238,100,107), "Shot cuts and the sheet share a frame axis");
        Check(Pixel(shots, 75, 1, 255, 215, 124), "Offscreen origins retain the selection outline");
        var trim = Draw(new {
            kind = "shots", first = 10, frame = 14, nameWidth = 50, spacing = 20, output = "B", drag = 15,
            segments = new[] { new object[] { 10, 15, "A", "A", 0, false, true }, new object[] { 15, 21, "B", "B", 15, true, false } }
        });
        Check(Pixel(trim, 120, 30, 54, 87, 112) && Pixel(trim, 150, 30, 255, 215, 124) &&
              Pixel(trim, 160, 30, 103, 80, 117), "Dragged boundary follows the shared frame axis");
        var graph = Draw(new { kind = "values", first = 10, frame = 14, spacing = 20,
            values = new[] { 0, 1, 1, 0, 0, 1 } });
        Check(Pixel(graph,40,6,117,212,188) && Pixel(graph,90,53,238,100,107),
            "Value graph must draw sample magnitudes and the playhead in frame coordinates");
        var shaded = Draw(new {
            kind = "sheet", first = 10, frame = 14, columns = 10, rows = 1, availableRows = 1,
            nameWidth = 50, spacing = 20, rowHeight = 20, frameLimit = 600000, move = 0,
            playRange = new[] { 12, 13 }, bookmarks = Array.Empty<int>(), tracks = Array.Empty<object>()
        });
        Check(Pixel(shaded,85,27,43,46,51) && !Pixel(shaded,95,27,43,46,51) &&
            !Pixel(shaded,125,27,43,46,51) && Pixel(shaded,135,27,43,46,51),
            "The range must shade both endpoints and stop at the next frame");

        var beatSheet = Draw(new {
            kind = "sheet", first = 10, frame = 14, columns = 10, rows = 2, availableRows = 2,
            nameWidth = 50, spacing = 20, rowHeight = 20, frameLimit = 600000, move = 0,
            bookmarks = Array.Empty<int>(),
            beats = new[] { 10, 2, 12, 1, 13, 0 },
            beatTicks = new[] { new object[] { 10, "1.1" }, new object[] { 12, "1.2" } },
            tracks = new object[] { new { active = false, keys = Array.Empty<int>() } }
        });
        int beatOffset = (25 * 256 + 100) * 4;
        Check(Pixel(beatSheet, 60, 25, 103, 183, 214) &&
            beatSheet[beatOffset] > 51 && beatSheet[beatOffset] > beatSheet[beatOffset + 2],
            "BPM mode must draw bar and beat lines at their frames");
        var beatLabel = Labels(stage).Single(label =>
            AutomationProperties.GetAutomationId(label) == "timeline-tick-10");
        Check(beatLabel.Text == "1.1", "BPM mode must replace frame numbers with bar.beat tick labels");
        Draw(new {
            kind = "sheet", first = 10, frame = 14, columns = 10, rows = 2, availableRows = 2,
            nameWidth = 50, spacing = 20, rowHeight = 20, frameLimit = 600000, move = 0,
            bookmarks = Array.Empty<int>(), tracks = new object[] { new { active = false, keys = Array.Empty<int>() } }
        });
        var frameLabel = Labels(stage).Single(label =>
            AutomationProperties.GetAutomationId(label) == "timeline-tick-10");
        Check(frameLabel.Text == "10", "Switching back to frame mode must restore numeric frame tick labels");
    }

    private static void CheckNativePlots()
    {
        var stage = Canvas();
        var plot = new WorkspacePlot { Width = 256, Height = 256 };
        stage.Children.Add(plot);
        int Painted(object data)
        {
            plot.SetData(JsonSerializer.SerializeToElement(data));
            return Render(stage).Where((component, i) => i % 4 == 3 && component != 0).Count();
        }
        Check(Painted(new { type = "wave", header = 0, spacing = 10, gutter = 0, start = 0, step = 1,
            peaks = new double[] { -.8, .8, -.6, .9 }, playhead = 3 }) > 650, "Native waveform draws the envelope and playhead");
        plot.SetData(JsonSerializer.SerializeToElement(new { type = "wave", header = 0, spacing = 20, gutter = 50,
            start = 0, step = 1, peaks = new[] { -.8, .8 }, playhead = 4 }));
        byte[] compact = Render(stage);
        int head = (53 * 256 + 140) * 4;
        Check(compact[head + 2] == 238 && compact[head + 1] == 100 && compact[head] == 107,
            "The compact waveform and the dope sheet must place frame 14 at the same pixel");
        int withoutBeats = Painted(new { type = "wave", header = 0, spacing = 20, gutter = 50,
            start = 0, step = 1, first = 10, peaks = Array.Empty<double>(), playhead = -5 });
        int withBeats = Painted(new { type = "wave", header = 0, spacing = 20, gutter = 50,
            start = 0, step = 1, first = 10, peaks = Array.Empty<double>(), playhead = -5,
            beats = new[] { 10, 2, 12, 1 } });
        Check(withBeats > withoutBeats, "Waveform plot must draw beat grid lines when provided");
        Check(Painted(new { type = "curves", segments = new[] { new double[] { 8, 8, 230, 220, .2, .9, .8, .1 } } }) > 500,
            "Native curve draws its handles and interpolation");
        Check(Painted(new { type = "curves", segments = Array.Empty<double[]>() }) == 0, "Native curve clears after selection loss");
        Check(Painted(new { type = "rig", bodies = new[] { new object[] { 20, 20, 90, 30, 10, true } },
            joints = new[] { new object[] { 130, 80, true, "selected", 90, 30 } },
            axes = new[] { new[] { 130, 80, 170, 90 } }, tips = new[] { new[] { 180, 90 } },
            rotate = false, extended = true }) > 300, "Native rig draws bodies, joints and motion handles");
        Check(Painted(new { type = "orientation", axes = new[] { new[] { 1, 0 }, new[] { 0, -1 }, new[] { -1, 1 } } }) > 80,
            "Native orientation axes draw with projected directions");
    }

    private static void Scalar(byte[] buffer)
    {
        var pixels = MemoryMarshal.Cast<byte, uint>(buffer.AsSpan());
        for (int i = 0; i < pixels.Length; i++)
        {
            uint p = pixels[i];
            pixels[i] = (p & 0xff00ff00) | ((p & 0xff) << 16) | ((p >> 16) & 0xff);
        }
    }

    private static double Measure(Action action)
    {
        for (int i = 0; i < 50; i++) action();
        double[] elapsed = new double[5];
        for (int sample = 0; sample < elapsed.Length; sample++)
        {
            var timer = Stopwatch.StartNew();
            for (int i = 0; i < 100; i++) action();
            elapsed[sample] = timer.Elapsed.TotalMilliseconds / 100;
        }
        Array.Sort(elapsed);
        return elapsed[elapsed.Length / 2];
    }

    private static void BenchmarkPixels()
    {
        byte[] pixels = new byte[1920 * 1080 * 4];
        new Random(510).NextBytes(pixels);
        double scalar = Measure(() => Scalar(pixels));
        double vector = Measure(() => PixelConversion.RgbaToBgra(pixels));
        Console.WriteLine($"RGBA/BGRA 1920x1080: scalar {scalar:F3} ms, optimized {vector:F3} ms ({scalar / vector:F2}x), SIMD={System.Numerics.Vector.IsHardwareAccelerated}");
    }
}
