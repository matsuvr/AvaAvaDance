using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;

namespace AvaAvaDance.Desktop;

// Shares the placement file and the DPI rounding rule with the original Windows player.
internal sealed class WindowState(nint hwnd)
{
    private sealed record Saved(string monitor, int x, int y, int width, int height, int dpi, bool maximized);
    [StructLayout(LayoutKind.Sequential)] private struct Rect { public int left, top, right, bottom; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct Display
    {
        public int size;
        public Rect screen, work;
        public uint flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string device;
    }
    [StructLayout(LayoutKind.Sequential)] private struct Placement
    {
        public int length, flags, show, minX, minY, maxX, maxY;
        public Rect normal;
    }

    internal static string DirectoryPath()
    {
        string[] args = Environment.GetCommandLineArgs();
        int index = Array.IndexOf(args, "-avaSmokeOutput");
        string root = index >= 0 && index + 1 < args.Length ? Path.Combine(args[index + 1], "settings") :
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AvaAvaDance");
        return Path.Combine(root, "Windows");
    }

    private static string SettingsPath() => Path.Combine(DirectoryPath(), "MainWindow.json");

    private const uint PreserveOrder = 0x0014; // SWP_NOZORDER | SWP_NOACTIVATE
    private const uint FrameChanged = 0x0020;
    private (Placement placement, WindowStyle style, ResizeMode resizeMode)? fullscreen;
    private bool ready;
    private static bool Info(nint monitor, out Display info)
    {
        info = new Display { size = Marshal.SizeOf<Display>() };
        return GetMonitorInfoW(monitor, ref info) && info.work.right > info.work.left && info.work.bottom > info.work.top;
    }

    internal bool Restore()
    {
        Saved? saved = null;
        try { saved = JsonSerializer.Deserialize<Saved>(File.ReadAllText(SettingsPath())); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { }
        if (saved is { } s && (string.IsNullOrEmpty(s.monitor) || s.width <= 0 || s.height <= 0 || s.dpi <= 0)) saved = null;
        nint initialMonitor = MonitorFromWindow(hwnd, 2);
        nint target = initialMonitor;
        if (saved != null)
            EnumDisplayMonitors(0, 0, (monitor, _, _, _) =>
            {
                if (!Info(monitor, out var d) || saved.monitor != d.device) return true;
                target = monitor;
                return false;
            }, 0);
        if (!Info(target, out var display)) return false;
        int dpi = GetDpiForMonitor(target, 0, out uint xDpi, out _) == 0 ? (int)xDpi : (int)GetDpiForWindow(hwnd);
        if (dpi <= 0) return false;
        GetWindowRect(hwnd, out var outer);
        GetClientRect(hwnd, out var client);
        int desiredWidth = saved?.width ?? (int)Math.Ceiling(1280 * dpi / 96d) + outer.right - outer.left - client.right;
        int desiredHeight = saved?.height ?? (int)Math.Ceiling(900 * dpi / 96d) + outer.bottom - outer.top - client.bottom;
        bool center = saved?.monitor != display.device;
        var x = WindowPlacement.Fit(display.work.right - display.work.left, saved?.x ?? 0, desiredWidth, saved?.dpi ?? dpi, dpi, center);
        var y = WindowPlacement.Fit(display.work.bottom - display.work.top, saved?.y ?? 0, desiredHeight, saved?.dpi ?? dpi, dpi, center);
        // Crossing monitors can make WPF apply WM_DPICHANGED's suggested size
        // during the move. Set the final pixel bounds after the HWND changes DPI.
        bool Position() => SetWindowPos(hwnd, 0, display.work.left + x.position, display.work.top + y.position,
            x.size, y.size, PreserveOrder);
        if (target != initialMonitor) Position();
        // WPF applies the saved maximized state when it shows the window.
        ready = Position();
        return ready && saved?.maximized == true;
    }

    internal void Save()
    {
        if (!ready || fullscreen.HasValue || !Info(MonitorFromWindow(hwnd, 2), out var display)) return;
        var p = new Placement { length = Marshal.SizeOf<Placement>() };
        if (!GetWindowPlacement(hwnd, ref p)) return;
        var rect = p.normal;
        int x = rect.left - display.screen.left, y = rect.top - display.screen.top;
        if (p.show == 1 && GetWindowRect(hwnd, out var current))
        {
            rect = current;
            x = rect.left - display.work.left;
            y = rect.top - display.work.top;
        }
        var saved = new Saved(display.device, x, y, rect.right - rect.left, rect.bottom - rect.top,
            (int)GetDpiForWindow(hwnd), p.show == 3 || (p.show == 2 && (p.flags & 2) != 0));
        if (saved.width <= 0 || saved.height <= 0 || saved.dpi <= 0) return;
        string path = SettingsPath(), temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(temporary, JsonSerializer.Serialize(saved));
            File.Move(temporary, path, true);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { System.Diagnostics.Debug.WriteLine(error); }
        finally { try { File.Delete(temporary); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
    }

    internal static void ResizeClient(nint window, double width, double height)
    {
        const uint NoMove = 0x0002;
        double scale = GetDpiForWindow(window) / 96d;
        GetWindowRect(window, out var outer);
        GetClientRect(window, out var client);
        int w = (int)Math.Ceiling(width * scale) + outer.right - outer.left - client.right;
        int h = (int)Math.Ceiling(height * scale) + outer.bottom - outer.top - client.bottom;
        SetWindowPos(window, 0, 0, 0, w, h, PreserveOrder | NoMove);
    }

    internal static void UseStandardCaption(nint window)
    {
        // The dark workspace has always used the standard Windows caption.
        const int UseImmersiveDarkMode = 20;
        int disabled = 0;
        DwmSetWindowAttribute(window, UseImmersiveDarkMode, ref disabled, sizeof(int));
    }

    internal void SetFullscreen(Window window, bool enabled)
    {
        if (enabled == fullscreen.HasValue) return;
        if (!enabled)
        {
            LeaveFullscreen(window);
            return;
        }

        var previous = new Placement { length = Marshal.SizeOf<Placement>() };
        if (!GetWindowPlacement(hwnd, ref previous) || !Info(MonitorFromWindow(hwnd, 2), out var display))
            throw new Win32Exception();
        Save();
        fullscreen = (previous, window.WindowStyle, window.ResizeMode);
        window.WindowState = System.Windows.WindowState.Normal;
        window.WindowStyle = WindowStyle.None;
        window.ResizeMode = ResizeMode.NoResize;
        var screen = display.screen;
        if (!SetWindowPos(hwnd, 0, screen.left, screen.top, screen.right - screen.left, screen.bottom - screen.top,
                PreserveOrder | FrameChanged))
        {
            var error = new Win32Exception();
            LeaveFullscreen(window);
            throw error;
        }
    }

    private void LeaveFullscreen(Window window)
    {
        if (fullscreen is not { } previous) return;
        window.WindowStyle = previous.style;
        window.ResizeMode = previous.resizeMode;
        if (!SetWindowPlacement(hwnd, ref previous.placement)) throw new Win32Exception();
        fullscreen = null;
    }

    private delegate bool MonitorVisitor(nint monitor, nint dc, nint rect, nint data);
    [DllImport("user32")] private static extern bool EnumDisplayMonitors(nint dc, nint clip, MonitorVisitor visitor, nint data);
    [DllImport("user32", CharSet = CharSet.Unicode, SetLastError = true)] private static extern bool GetMonitorInfoW(nint monitor, ref Display info);
    [DllImport("user32")] private static extern nint MonitorFromWindow(nint hwnd, uint flags);
    [DllImport("user32")] private static extern uint GetDpiForWindow(nint hwnd);
    [DllImport("shcore")] private static extern int GetDpiForMonitor(nint monitor, int type, out uint x, out uint y);
    [DllImport("dwmapi")] private static extern int DwmSetWindowAttribute(nint window, int attribute, ref int value, int size);
    [DllImport("user32")] private static extern bool GetWindowRect(nint hwnd, out Rect rect);
    [DllImport("user32")] private static extern bool GetClientRect(nint hwnd, out Rect rect);
    [DllImport("user32", SetLastError = true)] private static extern bool GetWindowPlacement(nint hwnd, ref Placement placement);
    [DllImport("user32", SetLastError = true)] private static extern bool SetWindowPlacement(nint hwnd, ref Placement placement);
    [DllImport("user32", SetLastError = true)] private static extern bool SetWindowPos(nint hwnd, nint after, int x, int y, int w, int h, uint flags);
}
