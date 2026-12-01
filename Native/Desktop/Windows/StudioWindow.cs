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
    private readonly TextBlock status = new() { Text = "AvaAvaDance を起動しています…", Margin = new Thickness(14), TextWrapping = TextWrapping.Wrap };
    private readonly EngineBridge bridge;
    private readonly WorkspaceView view;
    private readonly Dictionary<string, PanelWindow> panels = new();
    private readonly WindowState placement;
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(16) };
    private readonly nint hwnd;
    private bool finished, receivedWorkspace, attached;
    private long shownDocument = -1, shownLayout = -1;
    private (double width, double height, double scale) lastSize;

    public StudioWindow(EngineBridge bridge)
    {
        this.bridge = bridge;
        Title = "AvaAvaDance";
        FontFamily = new FontFamily("Segoe UI");
        FontSize = 14;
        var root = new Grid();
        root.Children.Add(stage);
        root.Children.Add(status);
        Content = root;
        view = new WorkspaceView(stage, bridge);
        hwnd = new WindowInteropHelper(this).EnsureHandle();
        AvaAvaDance.Desktop.WindowState.UseStandardCaption(hwnd);
        placement = new WindowState(hwnd);
        if (placement.Restore()) WindowState = System.Windows.WindowState.Maximized;
        Environment.SetEnvironmentVariable("AVA_DESKTOP_HWND", hwnd.ToString("X"));
        ExportInitialSize();
        Deactivated += (_, _) =>
        {
            if (receivedWorkspace && !finished) view.Blur();
        };
        Closing += (_, args) =>
        {
            placement.Save();
            if (finished)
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
                // Also allows dismissal of a version-mismatched or failed engine startup.
                nint parent = bridge.UnityParent;
                nint child = parent != 0 ? FindWindowEx(parent, 0, "UnityWndClass", null) : 0;
                if (child != 0) PostMessage(child, 0x10, 0, 0);
            }
        };
        stage.Loaded += (_, _) => { StartEngine(); Resize(); };
        stage.SizeChanged += (_, _) => Resize();
        DpiChanged += (_, _) => Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(Resize));
        timer.Tick += (_, _) => Present();
        StartEngine();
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
            bridge.Attach(RequestCapture, (exit, error) => Dispatcher.InvokeAsync(() =>
            {
                finished = true;
                if (exit == 0 && error == null) Close();
                else ShowError(error ?? $"Unity が終了しました（{exit}）。");
            }), () => Dispatcher.BeginInvoke(new Action(Present)));
            timer.Start();
        }
        catch (Exception error) { finished = true; ShowError(error.Message); }
    }

    private Task<byte[]> RequestCapture(int maxDimension)
    {
        return Dispatcher.InvokeAsync(() =>
        {
            if (finished || stage.ActualWidth <= 0 || stage.ActualHeight <= 0)
                throw new InvalidOperationException("Workspace is unavailable.");
            double scale = Math.Min(VisualTreeHelper.GetDpi(stage).DpiScaleX,
                maxDimension / Math.Max(stage.ActualWidth, stage.ActualHeight));
            int width = Math.Max(1, (int)Math.Round(stage.ActualWidth * scale));
            int height = Math.Max(1, (int)Math.Round(stage.ActualHeight * scale));
            var image = new RenderTargetBitmap(width, height, 96 * scale, 96 * scale, PixelFormats.Pbgra32);
            image.Render(stage);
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
                    view.Apply(snapshot);
                    if (snapshot.TryGetProperty("title", out var caption) && caption.GetString() is string title && Title != title)
                        Title = title;
                    UpdateWindows(snapshot);
                    shownDocument = doc;
                    shownLayout = layout;
                    if (!receivedWorkspace) bridge.EnsureParented(hwnd);
                    receivedWorkspace = true;
                    status.Visibility = Visibility.Collapsed;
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

    private void ShowError(string message)
    {
        status.Text = message;
        status.Visibility = Visibility.Visible;
        status.VerticalAlignment = VerticalAlignment.Top;
    }

    [StructLayout(LayoutKind.Sequential)] private struct NativeRect { public int left, top, right, bottom; }
    [DllImport("user32")] private static extern bool GetClientRect(nint hwnd, out NativeRect rect);
    [DllImport("user32")] private static extern uint GetDpiForWindow(nint hwnd);
    [DllImport("user32", CharSet = CharSet.Unicode)] private static extern nint FindWindowEx(nint parent, nint after, string cls, string? title);
    [DllImport("user32")] private static extern bool PostMessage(nint window, uint message, nuint w, nint l);
}
