using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using HostWindowState = AvaAvaDance.Desktop.WindowState;

namespace AvaAvaDance.Desktop;

internal sealed class PanelWindow : Window
{
    private long document, activation;
    private bool closing;
    private readonly PanelPlacement placement;
    internal int Instance { get; }
    internal WorkspaceView View { get; }

    internal PanelWindow(EngineBridge bridge, string name, JsonElement model, long generation, nint main)
    {
        Instance = model.GetProperty("id").GetInt32();
        document = generation;
        Title = model.GetProperty("title").GetString() ?? name;
        if (App.AppIcon is { } icon) Icon = icon;
        FontFamily = new FontFamily("Segoe UI");
        FontSize = 14;
        var stage = new Canvas { Background = new SolidColorBrush(Color.FromRgb(39, 42, 46)), ClipToBounds = true };
        View = new WorkspaceView(stage, bridge, name, Instance);
        Content = stage;
        nint hwnd = new WindowInteropHelper(this) { Owner = main }.EnsureHandle();
        HostWindowState.UseStandardCaption(hwnd);
        placement = new PanelPlacement(hwnd, model.TryGetProperty("placementDirectory", out var directory)
            ? directory.GetString() ?? HostWindowState.DirectoryPath() : HostWindowState.DirectoryPath(), Title);
        HostWindowState.ResizeClient(hwnd, model.GetProperty("width").GetDouble(), model.GetProperty("height").GetDouble());
        stage.SizeChanged += (_, e) =>
        {
            if (!closing && e.NewSize.Width >= 1 && e.NewSize.Height >= 1)
                bridge.Send(new { document, window = name, windowId = Instance, id = Instance, action = "window.resize",
                    width = (int)Math.Round(e.NewSize.Width), height = (int)Math.Round(e.NewSize.Height) }, $"resize-{Instance}");
        };
        Closing += (_, args) =>
        {
            if (closing) return;
            args.Cancel = true;
            View.CommitPendingEdits();
            bridge.Send(new { document, window = name, windowId = Instance, id = Instance, action = "window.close" });
        };
        Deactivated += (_, _) =>
        {
            if (!closing) View.Blur();
        };
        placement.Restore();
        Show();
    }

    internal void Apply(JsonElement model, long generation)
    {
        document = generation;
        if (model.TryGetProperty("top", out var top)) Topmost = top.ValueKind == JsonValueKind.True;
        View.Apply(model, generation);
        Language = View.Locale.Language;
        string title = View.Locale.Message(model.GetProperty("title").GetString() ?? "");
        if (Title != title) Title = title;
        if (model.TryGetProperty("activation", out var request) && request.GetInt64() != activation)
        {
            activation = request.GetInt64();
            if (WindowState == System.Windows.WindowState.Minimized) WindowState = System.Windows.WindowState.Normal;
            Activate();
        }
    }

    internal void Dismiss()
    {
        if (closing) return;
        closing = true;
        placement.Save();
        Close();
    }
}
