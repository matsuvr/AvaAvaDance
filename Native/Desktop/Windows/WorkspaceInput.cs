using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using WpfKey = System.Windows.Input.Key;

namespace AvaAvaDance.Desktop;

internal sealed partial class WorkspaceView
{
    private Item? capture;
    private Item? sliderGesture;
    private Track? sliderTrack;
    private ToolTip? sliderToolTip;
    private Point lastPoint, lastPressPoint;
    private int pressedButton, clickCount, lastPressId;
    private long lastPressTime;
    private const int ShiftKey = 0x10, ControlKey = 0x11, AltKey = 0x12, LeftMouseButton = 0x01;

    private void ListenForInput()
    {
        stage.PreviewMouseDown += (_, e) =>
        {
            if (e.ChangedButton is not (MouseButton.Left or MouseButton.Right or MouseButton.Middle)) return;
            int button = e.ChangedButton == MouseButton.Right ? 1 : e.ChangedButton == MouseButton.Middle ? 2 : 0;
            if (Pointer("down", e.OriginalSource, e.GetPosition(stage), button)) e.Handled = true;
        };
        stage.AddHandler(UIElement.MouseMoveEvent, new MouseEventHandler((_, e) =>
        {
            if (Pointer("move", e.OriginalSource, e.GetPosition(stage))) e.Handled = true;
        }), true);
        stage.PreviewMouseUp += (_, e) =>
        {
            if (e.ChangedButton is not (MouseButton.Left or MouseButton.Right or MouseButton.Middle)) return;
            if (Pointer("up", e.OriginalSource, e.GetPosition(stage))) e.Handled = true;
        };
        stage.AddHandler(UIElement.LostMouseCaptureEvent, new MouseEventHandler((_, e) =>
        {
            if (ReferenceEquals(e.OriginalSource, stage))
            {
                EndSlider();
                Pointer("up", stage, e.GetPosition(stage));
            }
            else if (sliderGesture != null && Target(e.OriginalSource) == sliderGesture) EndSlider();
        }), true);
        stage.AddHandler(UIElement.MouseWheelEvent, new MouseWheelEventHandler((_, e) =>
        {
            if (Pointer("wheel", e.OriginalSource, e.GetPosition(stage), wheelY: -e.Delta / 120d)) e.Handled = true;
        }), true);
        // WPF routes vertical wheel events only. Keep native horizontal scrolling as well.
        PresentationSource.AddSourceChangedHandler(stage, (_, e) =>
        {
            (e.OldSource as HwndSource)?.RemoveHook(HorizontalWheel);
            (e.NewSource as HwndSource)?.AddHook(HorizontalWheel);
        });
        stage.AddHandler(UIElement.KeyDownEvent, new KeyEventHandler((_, e) => Key("keyDown", e)), true);
        stage.AddHandler(UIElement.KeyUpEvent, new KeyEventHandler((_, e) => Key("keyUp", e)), true);
        stage.Focusable = true;
        stage.Loaded += (_, _) => stage.Focus();
        stage.AllowDrop = true;
        void SetDropEffect(object _, DragEventArgs e)
        {
            bool accepts = e.Data.GetDataPresent(DataFormats.FileDrop) && (dropRevision.HasValue || DropTarget(e) != null);
            e.Effects = accepts ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        }
        stage.PreviewDragEnter += SetDropEffect;
        stage.PreviewDragOver += SetDropEffect;
        stage.PreviewDrop += (_, e) =>
        {
            e.Handled = true;
            if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
            var item = DropTarget(e);
            long? revision = dropRevision;
            long generation = document;
            if (item == null && !revision.HasValue) return;
            try
            {
                if (e.Data.GetData(DataFormats.FileDrop) is not string[] files) return;
                var paths = files.Where(path => Path.IsPathFullyQualified(path) && File.Exists(path)).ToArray();
                if (paths.Length != 0 && revision.HasValue && revision == dropRevision && generation == document)
                    bridge.Send(new { document = generation, window, windowId, id = windowId, action = "window.drop", revision, path = paths[0] });
                else if (paths.Length != 0 && item != null && item.Document == document)
                    bridge.Send(new { document = item.Document, window, windowId, id = item.Id, action = "drop", paths });
            }
            catch (COMException error) { System.Diagnostics.Debug.WriteLine(error); }
        };
    }

    private Item? DropTarget(DragEventArgs e)
    {
        var p = e.GetPosition(stage);
        foreach (var item in items.Values)
        {
            var el = item.Element;
            if (item.Kind == "viewport" && el.IsHitTestVisible &&
                new Rect(Canvas.GetLeft(el), Canvas.GetTop(el), el.Width, el.Height).Contains(p)) return item;
        }
        return null;
    }

    private static Item? Target(object? source)
    {
        for (var parent = source as DependencyObject; parent != null;
            parent = parent is Visual or Visual3D ? VisualTreeHelper.GetParent(parent) : LogicalTreeHelper.GetParent(parent))
            if (parent is FrameworkElement { Tag: Item item }) return item;
        return null;
    }

    private nint HorizontalWheel(nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
    {
        const int WM_MOUSEHWHEEL = 0x020e;
        if (message != WM_MOUSEHWHEEL || !stage.IsVisible) return 0;
        var p = stage.PointFromScreen(new Point((short)(long)lParam, (short)((long)lParam >> 16)));
        double delta = (short)((long)wParam >> 16) / 120d;
        handled = Pointer("wheel", stage.InputHitTest(p), p, wheelX: delta);
        return 0;
    }

    private void BeginSlider(Item item)
    {
        if (sliderGesture == item) return;
        EndSlider();
        sliderGesture = item;
        Action(item, "begin");
    }

    private void EndSlider()
    {
        if (sliderGesture == null) return;
        Action(sliderGesture, "end");
        ResetSlider();
    }

    private void ResetSlider()
    {
        if (sliderToolTip != null) sliderToolTip.IsOpen = false;
        sliderGesture = null;
        sliderTrack = null;
        sliderToolTip = null;
    }

    private bool Pointer(string kind, object? source, Point p, int? changedButton = null, double wheelX = 0, double wheelY = 0)
    {
        if (applying) return false;
        if (sliderTrack != null && sliderGesture?.Element is Slider activeSlider && kind is "move" or "up")
        {
            MoveSlider(activeSlider, sliderTrack, p);
            if (kind == "up")
            {
                EndSlider();
                stage.ReleaseMouseCapture();
            }
            return true;
        }
        if (kind == "up") EndSlider();
        var item = capture ?? Target(source);
        if (item == null || item.Document != document) return false;
        bool ctrl = Held(ControlKey), shift = Held(ShiftKey), alt = Held(AltKey);
        int button = changedButton ?? (Mouse.RightButton == MouseButtonState.Pressed ? 1 : Mouse.MiddleButton == MouseButtonState.Pressed ? 2 : 0);
        bool custom = item.Kind is "viewport" or "panel" or "canvas" or "label";
        if (kind == "down" && item.Element is Slider slider && button == 0 && !ctrl && !shift && !alt)
        {
            BeginSlider(item);
            // A track press must continue to update the slider until release.
            // WPF's move-to-point behavior only handles the initial press.
            if (slider.Template?.FindName("PART_Track", slider) is not Track { Thumb: { IsMouseOver: false } thumb } track ||
                !stage.CaptureMouse()) return false;
            sliderTrack = track;
            slider.Focus();
            sliderToolTip = new ToolTip
            {
                PlacementTarget = thumb,
                Placement = slider.Orientation == Orientation.Vertical ? PlacementMode.Left : PlacementMode.Top
            };
            MoveSlider(slider, track, p);
            sliderToolTip.IsOpen = true;
            return true;
        }
        if (kind == "down")
        {
            if (!custom && button == 0 && !ctrl && !shift && !alt) return false;
            if (capture != null) return false;
            capture = item;
            pressedButton = button;
            long now = Environment.TickCount64;
            clickCount = lastPressId == item.Id && now - lastPressTime <= GetDoubleClickTime() &&
                Math.Abs(p.X - lastPressPoint.X) < 4 && Math.Abs(p.Y - lastPressPoint.Y) < 4 ? 2 : 1;
            lastPressId = item.Id; lastPressTime = now; lastPressPoint = p;
            lastPoint = p;
            stage.CaptureMouse();
            stage.Focus();
        }
        if (kind == "up" && capture == null) return false;
        if (kind == "move" && capture != null) kind = "drag";
        if (capture != null) button = pressedButton;
        double dx = p.X - lastPoint.X, dy = p.Y - lastPoint.Y;
        lastPoint = p;
        if (kind == "wheel")
        {
            dx = wheelX;
            dy = wheelY;
        }
        bridge.Send(new { document = item.Document, window, windowId, id = item.Id, action = "input", kind,
            x = p.X - Canvas.GetLeft(item.Layout), y = p.Y - Canvas.GetTop(item.Layout),
            dx, dy, button, clicks = Math.Max(1, clickCount), shift, ctrl, alt },
            kind == "move" ? $"hover-{item.Id}" : null);
        if (kind == "up")
        {
            capture = null;
            stage.ReleaseMouseCapture();
        }
        return kind != "move";
    }

    private void MoveSlider(Slider slider, Track track, Point position)
    {
        var offset = stage.TranslatePoint(position, track);
        bool vertical = track.Orientation == Orientation.Vertical;
        double thumb = vertical ? track.Thumb.ActualHeight : track.Thumb.ActualWidth;
        double travel = (vertical ? track.ActualHeight : track.ActualWidth) - thumb;
        if (travel <= 0) return;
        double fraction = Math.Clamp(((vertical ? offset.Y : offset.X) - thumb / 2) / travel, 0, 1);
        if (vertical != track.IsDirectionReversed) fraction = 1 - fraction;
        double value = slider.Minimum + fraction * (slider.Maximum - slider.Minimum);
        double step = slider.TickFrequency;
        double lower = slider.Minimum + Math.Floor((value - slider.Minimum) / step) * step;
        double upper = Math.Min(slider.Maximum, lower + step);
        slider.Value = value - lower < upper - value ? lower : upper;
        if (sliderToolTip != null) sliderToolTip.Content = slider.Value.ToString("0.######");
    }

    private void Key(string kind, KeyEventArgs e)
    {
        var target = Target(e.OriginalSource);
        if (target?.Element is TextBox { IsReadOnly: false }) return;
        string? name = KeyName(e.Key == WpfKey.System ? e.SystemKey : e.Key);
        if (name == null) return;
        bridge.Send(new { document, window, windowId, id = target?.Id ?? 0, action = "input", kind, key = name,
            shift = Held(ShiftKey), ctrl = Held(ControlKey), alt = Held(AltKey) });
    }

    private static string? KeyName(WpfKey key)
    {
        int k = KeyInterop.VirtualKeyFromKey(key);
        if (k >= 'A' && k <= 'Z' || key >= WpfKey.F1 && key <= WpfKey.F15) return key.ToString();
        if (k >= '0' && k <= '9') return $"Alpha{k - '0'}";
        if (k >= 0x60 && k <= 0x69) return $"Keypad{k - 0x60}";
        return k switch
        {
            8 => "Backspace", 9 => "Tab", 13 => "Return", 16 or 0xa0 or 0xa1 => "LeftShift", 17 or 0xa2 or 0xa3 => "LeftControl",
            18 or 0xa4 or 0xa5 => "LeftAlt", 19 => "Pause", 27 => "Escape", 32 => "Space", 33 => "PageUp", 34 => "PageDown",
            35 => "End", 36 => "Home", 37 => "LeftArrow", 38 => "UpArrow", 39 => "RightArrow", 40 => "DownArrow",
            45 => "Insert", 46 => "Delete", 106 => "KeypadMultiply", 107 => "KeypadPlus", 109 => "KeypadMinus",
            110 => "KeypadPeriod", 111 => "KeypadDivide", 0xba => "Semicolon", 0xbb => "Equals",
            0xbc => "Comma", 0xbd => "Minus", 0xbe => "Period", 0xbf => "Slash", 0xc0 => "BackQuote",
            0xdb => "LeftBracket", 0xdc => "Backslash", 0xdd => "RightBracket", 0xde => "Quote", 0xe2 => "Backslash",
            _ => null
        };
    }

    private static bool Held(int key) => GetKeyState(key) < 0;
    [DllImport("user32")] private static extern short GetKeyState(int key);
    [DllImport("user32")] private static extern uint GetDoubleClickTime();
}
