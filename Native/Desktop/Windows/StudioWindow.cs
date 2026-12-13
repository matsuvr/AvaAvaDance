using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace AvaAvaDance.Desktop;

internal sealed class StudioWindow : Window
{
    private readonly Canvas stage = new() { Background = new SolidColorBrush(Color.FromRgb(39, 42, 46)), ClipToBounds = true };
    private readonly Grid root = new();
    private StartupSplash? splash = new();
    private readonly TextBlock status = new() { Visibility = Visibility.Collapsed, Margin = new Thickness(14),
        VerticalAlignment = VerticalAlignment.Top, TextWrapping = TextWrapping.Wrap };
    private readonly EngineBridge bridge;
    private readonly WorkspaceView view;
    private readonly Dictionary<string, PanelWindow> panels = new();
    private readonly WindowState placement;
    private readonly DispatcherTimer timer = new(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(16) };
    private readonly nint hwnd;
    private bool finished, receivedWorkspace, attached;
    private long shownDocument = -1, shownLayout = -1;
    private (double width, double height, double scale) lastSize;
    private Size? requestedSmokeSize, originalSmokeSize;

    public StudioWindow(EngineBridge bridge)
    {
        this.bridge = bridge;
        Title = "AvaAvaDance";
        if (App.AppIcon is { } icon) Icon = icon;
        FontFamily = new FontFamily("Segoe UI");
        FontSize = 14;
        var startupColor = StartupSplash.BaseColor;
        Background = new SolidColorBrush(startupColor);
        root.Children.Add(stage);
        root.Children.Add(splash);
        root.Children.Add(status);
        Content = root;
        view = new WorkspaceView(stage, bridge);
        hwnd = new WindowInteropHelper(this).EnsureHandle();
        if (HwndSource.FromHwnd(hwnd)?.CompositionTarget is { } target) target.BackgroundColor = startupColor;
        AvaAvaDance.Desktop.WindowState.UseStandardCaption(hwnd);
        placement = new WindowState(hwnd);
        if (placement.Restore()) WindowState = System.Windows.WindowState.Maximized;
        ExportInitialSize();
        Deactivated += (_, _) =>
        {
            if (receivedWorkspace && !finished) view.Blur();
        };
        Closing += (_, args) =>
        {
            placement.Save();
            if (finished || !attached)
            {
                timer.Stop();
                foreach (var panel in panels.Values) panel.Dismiss();
                return;
            }
            args.Cancel = true;
            view.CommitPendingEdits();
            foreach (var panel in panels.Values) panel.View.CommitPendingEdits();
            bridge.Send(new { type = "close" });
            if (!receivedWorkspace)
            {
                nint parent = bridge.UnityParent;
                nint child = parent != 0 ? FindWindowEx(parent, 0, "UnityWndClass", null) : 0;
                if (child != 0) PostMessage(child, 0x10, 0, 0);
            }
        };
        ContentRendered += (_, _) => StartEngine();
        stage.Loaded += (_, _) => Resize();
        stage.SizeChanged += (_, _) => Resize();
        DpiChanged += (_, _) => Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(Resize));
        timer.Tick += (_, _) => Present();
    }

    private void ExportInitialSize()
    {
        if (!GetClientRect(hwnd, out var rect) || rect.right <= 0 || rect.bottom <= 0) return;
        double scale = Math.Max(0.25, GetDpiForWindow(hwnd) / 96.0);
        double width = rect.right / scale;
        double height = rect.bottom / scale;
        Environment.SetEnvironmentVariable("AVA_DESKTOP_SIZE",
            string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0:F2},{1:F2},{2:F4}", width, height, scale));
    }

    private void StartEngine()
    {
        if (attached || finished) return;
        attached = true;
        try
        {
            bridge.Start(splash!.EngineSurface.Handle, RequestCapture, (exit, error) => Dispatcher.InvokeAsync(() =>
            {
                timer.Stop();
                finished = true;
                if (exit == 0 && error == null) Close();
                else ShowError(error ?? $"Unity が終了しました（{exit}）。");
            }), () => Dispatcher.BeginInvoke(new Action(Present)));
            timer.Start();
        }
        catch (Exception error) { finished = true; ShowError(error.Message); }
    }

    private Task<byte[]> RequestCapture(int maxDimension, int windowId, long document, long layout)
    {
        return Dispatcher.InvokeAsync(() =>
        {
            Present();
            if (finished || !receivedWorkspace || status.IsVisible || document != shownDocument || layout != shownLayout)
                throw new InvalidOperationException("Workspace is unavailable.");
            var workspace = windowId == 0 ? view : panels.Values
                .FirstOrDefault(panel => panel.Instance == windowId && panel.IsVisible)?.View;
            if (workspace == null) throw new InvalidOperationException("Window is unavailable.");
            var image = workspace.Capture(maxDimension);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(image));
            using var stream = new MemoryStream();
            encoder.Save(stream);
            return stream.ToArray();
        }).Task;
    }

    private void Resize()
    {
        var size = (width: stage.ActualWidth, height: stage.ActualHeight, scale: VisualTreeHelper.GetDpi(stage).DpiScaleX);
        if (size.width <= 0 || size.height <= 0 || size == lastSize) return;
        lastSize = size;
        bridge.Send(new { type = "resize", size.width, size.height, size.scale }, "resize");
    }

    private void Present()
    {
        if (finished) return;
        var (bytes, frame) = bridge.Take();
        try
        {
            if (bytes != null)
            {
                using var message = JsonDocument.Parse(bytes);
                var snapshot = message.RootElement;
                if (snapshot.TryGetProperty("error", out var error)) ShowError(error.ToString());
                else
                {
                    long layout = snapshot.GetProperty("layout").GetInt64(), doc = snapshot.GetProperty("document").GetInt64();
                    if (shownDocument != doc || shownLayout != layout)
                    {
                        view.SetBitmap(null);
                        foreach (var panel in panels.Values) panel.View.SetBitmap(null);
                    }
                    if (snapshot.TryGetProperty("smokeWorkspaceSize", out var size))
                    {
                        var requestedSize = new Size(size[0].GetDouble(), size[1].GetDouble());
                        if (requestedSize != requestedSmokeSize)
                        {
                            originalSmokeSize ??= stage.RenderSize;
                            requestedSmokeSize = requestedSize;
                            AvaAvaDance.Desktop.WindowState.ResizeClient(hwnd, requestedSize.Width, requestedSize.Height);
                        }
                    }
                    else if (originalSmokeSize is Size previous)
                    {
                        originalSmokeSize = requestedSmokeSize = null;
                        AvaAvaDance.Desktop.WindowState.ResizeClient(hwnd, previous.Width, previous.Height);
                    }
                    view.Apply(snapshot);
                    Language = view.Locale.Language;
                    if (snapshot.TryGetProperty("title", out var caption) && caption.GetString() is string title)
                    {
                        if (snapshot.TryGetProperty("untitled", out var untitled) && untitled.ValueKind == JsonValueKind.True)
                            title = view.Locale.Message(title);
                        if (Title != title) Title = title;
                    }
                    UpdateWindows(snapshot);
                    shownDocument = doc;
                    shownLayout = layout;
                    receivedWorkspace = true;
                    status.Visibility = Visibility.Collapsed;
                    DismissSplash();
                }
            }
            if (frame != null && frame.Document == shownDocument && frame.Layout == shownLayout)
            {
                var bitmap = view.Present(frame);
                foreach (var panel in panels.Values) panel.View.SetBitmap(bitmap);
            }
        }
        catch (Exception error) { ShowError(error.Message); }
        finally { frame?.Release(); }
    }

    private void UpdateWindows(JsonElement snapshot)
    {
        bool full = snapshot.TryGetProperty("fullscreen", out var flag) && flag.ValueKind == JsonValueKind.True;
        placement.SetFullscreen(this, full);
        var present = new HashSet<string>();
        if (snapshot.TryGetProperty("windows", out var windows))
        {
            long generation = snapshot.GetProperty("document").GetInt64();
            foreach (var model in windows.EnumerateArray())
            {
                string name = model.GetProperty("name").GetString()!;
                present.Add(name);
                if (!panels.TryGetValue(name, out var panel) || panel.Instance != model.GetProperty("id").GetInt32())
                {
                    panel?.Dismiss();
                    panel = new PanelWindow(bridge, name, model, generation, hwnd);
                    panels[name] = panel;
                }
                panel.Apply(model, generation);
            }
        }
        foreach (string name in panels.Keys.Where(name => !present.Contains(name)).ToArray())
        {
            panels[name].Dismiss();
            panels.Remove(name);
        }
    }

    private void DismissSplash()
    {
        if (splash == null) return;
        root.Children.Remove(splash);
        splash.EngineSurface.Dispose();
        splash = null;
    }

    private void ShowError(string message)
    {
        DismissSplash();
        status.Text = view.Locale.Message(message);
        status.FlowDirection = view.Locale.Direction;
        status.Visibility = Visibility.Visible;
    }

    [StructLayout(LayoutKind.Sequential)] private struct NativeRect { public int left, top, right, bottom; }
    [DllImport("user32")] private static extern bool GetClientRect(nint hwnd, out NativeRect rect);
    [DllImport("user32")] private static extern uint GetDpiForWindow(nint hwnd);
    [DllImport("user32", CharSet = CharSet.Unicode)] private static extern nint FindWindowEx(nint parent, nint after, string cls, string? title);
    [DllImport("user32")] private static extern bool PostMessage(nint window, uint message, nuint w, nint l);
}
