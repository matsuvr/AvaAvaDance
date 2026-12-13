using System.Buffers;
using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace AvaAvaDance.Desktop;

internal sealed unsafe class EngineBridge
{
    internal sealed record Frame(byte[] Pixels, int Width, int Height, long Document, long Layout)
    {
        public void Release() => ArrayPool<byte>.Shared.Return(Pixels);
    }

    private static EngineBridge? active;
    private readonly object gate = new();
    private readonly LinkedList<(byte[] bytes, string? merge)> commands = new();
    private byte[]? snapshot;
    private Frame? frame;
    private Func<int, int, long, long, Task<byte[]>>? capture;
    private Action? onFirstSnapshot;
    private bool notifiedFirstSnapshot;
    private volatile bool splashAttached;
    private nint startupArea, parkingWindow;
    private int splashWidth, splashHeight;
    private string? startupError;
    private nint unityParent;
    private McpApplicationHost? mcpHost;
    private readonly MotionSuggestionHost motionSuggestion = new();

    internal nint UnityParent
    {
        get { lock (gate) return unityParent; }
    }

    internal void Send(object message, string? merge = null)
    {
        byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(message);
        lock (gate)
        {
            if (merge != null && commands.Last?.Value.merge == merge) commands.RemoveLast();
            commands.AddLast((bytes, merge));
        }
    }

    internal (byte[]?, Frame?) Take()
    {
        lock (gate)
        {
            if (splashAttached) return (null, null);
            var result = (snapshot, frame);
            snapshot = null;
            frame = null;
            return result;
        }
    }

    internal void Start(nint surface, Func<int, int, long, long, Task<byte[]>> capture,
        Action<int, string?> exited, Action firstSnapshot)
    {
        if (surface == 0 || !GetClientRect(surface, out var bounds))
            throw new InvalidOperationException("起動画面を準備できませんでした。");
        if (active != null) throw new InvalidOperationException("Unity is already running.");
        active = this;
        this.capture = capture;
        onFirstSnapshot = firstSnapshot;
        startupArea = surface;
        splashAttached = true;
        Environment.SetEnvironmentVariable("AVA_DESKTOP_PID", Environment.ProcessId.ToString());
        Environment.SetEnvironmentVariable(WorkspaceLanguages.HostVariable, WorkspaceLanguages.Startup);
        Export("AVA_DESKTOP_CHOOSE_FILE", WorkspaceFileDialog.Callback);
        Export("AVA_DESKTOP_FONTS", LyricFonts.ListCallback);
        Export("AVA_DESKTOP_RENDER_TEXT", LyricFonts.RenderCallback);
        Export("AVA_DESKTOP_POLL", (nint)(delegate* unmanaged[Cdecl]<nint, int, int>)&Poll);
        Export("AVA_DESKTOP_PUBLISH", (nint)(delegate* unmanaged[Cdecl]<nint, int, void>)&Publish);
        Export("AVA_DESKTOP_FRAME", (nint)(delegate* unmanaged[Cdecl]<nint, int, int, long, long, void>)&PublishFrame);
        Export("AVA_DESKTOP_CAPTURE", (nint)(delegate* unmanaged[Cdecl]<long, int, int, long, long, nint, int, int>)&Capture);
        Export("AVA_DESKTOP_MCP", (nint)(delegate* unmanaged[Cdecl]<int, nint, int>)&ConfigureMcp);
        Export(MotionSuggestionProtocol.Callback, (nint)(delegate* unmanaged[Cdecl]<int, nint, int, int, long, int, int*, int>)&SuggestMotion);
        var engine = new Thread(() =>
        {
            int result = -1;
            string? error = null;
            nint host = 0;
            try
            {
                const int WS_POPUP = unchecked((int)0x80000000);
                const int WS_CHILD = 0x40000000;
                const int WS_CLIPCHILDREN = 0x02000000;
                const int WS_DISABLED = 0x08000000;
                const int WS_EX_TOOLWINDOW = 0x00000080;
                const int WS_EX_NOACTIVATE = 0x08000000;
                parkingWindow = CreateWindowEx(WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE, "STATIC", "",
                    WS_POPUP | WS_DISABLED, 0, 0, 640, 480, 0, 0, 0, 0);
                if (parkingWindow == 0) throw new Win32Exception();
                int width = Math.Max(1, bounds.Right), height = Math.Max(1, bounds.Bottom);
                host = CreateWindowEx(WS_EX_NOACTIVATE, "STATIC", "", WS_CHILD | WS_CLIPCHILDREN,
                    0, 0, width, height, surface, 0, 0, 0);
                if (host == 0) throw new Win32Exception();
                lock (gate) unityParent = host;
                if (SetTimer(parkingWindow, 1, 16, &SplashTimer) == 0) throw new Win32Exception();
                const int SW_SHOWNOACTIVATE = 4;
                result = RunUnity($"-parentHWND {host} -screen-fullscreen 0 -screen-width {width} -screen-height {height} ", SW_SHOWNOACTIVATE);
            }
            catch (Exception e) { error = e.Message; }
            finally
            {
                motionSuggestion.Dispose();
                StopMcp();
                lock (gate) unityParent = 0;
                if (parkingWindow != 0) KillTimer(parkingWindow, 1);
                if (host != 0) DestroyWindow(host);
                if (parkingWindow != 0) DestroyWindow(parkingWindow);
                splashAttached = false;
                exited(result, error ?? startupError);
            }
        }) { Name = "Unity Player" };
        engine.SetApartmentState(ApartmentState.STA);
        engine.Start();
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int SuggestMotion(int operation, nint data, int size, int frames, long request, int japaneseContext, int* progress)
    {
        if (active == null || progress == null)
            return MotionSuggestionProtocol.Unavailable;
        try { return active.motionSuggestion.Invoke(operation, data, size, frames, request, out *progress, japaneseContext != 0); }
        catch (Exception) { return MotionSuggestionProtocol.Unavailable; }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static void SplashTimer(nint window, uint message, nuint timer, uint time) => active?.UpdateSplashWindow();

    private void UpdateSplashWindow()
    {
        if (!splashAttached || unityParent == 0 || startupError != null) return;
        nint player = FindWindowEx(unityParent, 0, "UnityWndClass", null);
        if (player == 0) return;
        nint flags = GetWindowLongPtr(player, -21);
        if ((flags & 2) != 0)
        {
            KillTimer(parkingWindow, 1);
            if (SetParent(unityParent, parkingWindow) == 0)
            {
                startupError = new Win32Exception().Message;
                PostMessage(player, 0x10, 0, 0);
            }
            else splashAttached = false;
            return;
        }
        if ((flags & 1) == 0 || !GetClientRect(startupArea, out var bounds) ||
            bounds.Right <= 0 || bounds.Bottom <= 0 ||
            (bounds.Right == splashWidth && bounds.Bottom == splashHeight)) return;
        const uint SWP_NOZORDER = 4, SWP_NOACTIVATE = 0x10, SWP_SHOWWINDOW = 0x40;
        if (SetWindowPos(player, 0, 0, 0, bounds.Right, bounds.Bottom, SWP_NOZORDER | SWP_NOACTIVATE) &&
            SetWindowPos(unityParent, 0, 0, 0, bounds.Right, bounds.Bottom, SWP_NOZORDER | SWP_NOACTIVATE | SWP_SHOWWINDOW))
        {
            splashWidth = bounds.Right;
            splashHeight = bounds.Bottom;
        }
    }

    internal static int RunUnity(string prefix = "", int show = 0)
    {
        string folder = Path.GetDirectoryName(Environment.ProcessPath!)!;
        string dll = Path.Combine(folder, "UnityPlayer.dll");
        if (!File.Exists(dll) || !File.Exists(Path.Combine(folder, "AvaAvaDance_Data", "globalgamemanagers")))
            throw new FileNotFoundException("Unity Player のデータがありません。Windows ホストを build.ps1 でビルドしてください。");
        nint module = NativeLibrary.Load(dll);
        var entry = Marshal.GetDelegateForFunctionPointer<UnityEntry>(NativeLibrary.GetExport(module, "UnityMain"));
        var arguments = Environment.GetCommandLineArgs().Skip(1).ToArray();
        if (!arguments.Contains("-force-driver-type-warp", StringComparer.OrdinalIgnoreCase) &&
            !arguments.Contains("-force-device-index", StringComparer.OrdinalIgnoreCase) && !HardwareRenderingAvailable())
            prefix += "-force-driver-type-warp ";
        string forwarded = string.Join(" ", arguments.Select(Quote));
        return entry(GetModuleHandle(null), 0, prefix + forwarded, show);
    }

    private static bool HardwareRenderingAvailable()
    {
        const int hardware = 1, sdkVersion = 7;
        const int level11 = 0xb000, level10_1 = 0xa100, level10 = 0xa000;
        int* levels = stackalloc int[] { level11, level10_1, level10 };
        return D3D11CreateDevice(0, hardware, 0, 0, levels, 3, sdkVersion, 0, out _, 0) >= 0;
    }

    [DllImport("d3d11.dll", ExactSpelling = true)]
    private static extern int D3D11CreateDevice(nint adapter, int driverType, nint software, uint flags,
        int* featureLevels, uint count, uint sdkVersion, nint device, out int selectedLevel, nint context);

    private static string Quote(string value) => "\"" +
        System.Text.RegularExpressions.Regex.Replace(value, "(\\\\*)(\"|$)", m =>
            new string('\\', m.Groups[1].Length * 2) + (m.Groups[2].Length == 0 ? "" : "\\\"")) + "\"";

    private static void Export(string name, nint value) =>
        Environment.SetEnvironmentVariable(name, value.ToString("X"));

    private void StopMcp()
    {
        mcpHost?.Dispose();
        mcpHost = null;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int ConfigureMcp(int port, nint secret)
    {
        if (active is not { } host) return 0;
        try
        {
            host.StopMcp();
            if (port != 0)
                host.mcpHost = new McpApplicationHost(port, Marshal.PtrToStringAnsi(secret, 64));
            return 1;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine($"AvaAvaDance MCP: {error.Message}");
            return 0;
        }
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private delegate int UnityEntry(nint instance, nint previous, string arguments, int show);

    [DllImport("kernel32", CharSet = CharSet.Unicode)]
    private static extern nint GetModuleHandle(string? module);
    [DllImport("user32", EntryPoint = "CreateWindowExW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint CreateWindowEx(int exStyle, string cls, string title, int style,
        int x, int y, int w, int h, nint parent, nint menu, nint instance, nint data);
    [DllImport("user32")] private static extern bool DestroyWindow(nint window);
    [StructLayout(LayoutKind.Sequential)] private struct Rect { public int Left, Top, Right, Bottom; }
    [DllImport("user32")] private static extern bool GetClientRect(nint window, out Rect rect);
    [DllImport("user32", EntryPoint = "GetWindowLongPtrW")] private static extern nint GetWindowLongPtr(nint window, int index);
    [DllImport("user32", CharSet = CharSet.Unicode)] private static extern nint FindWindowEx(nint parent, nint after, string cls, string? title);
    [DllImport("user32", SetLastError = true)] private static extern nint SetParent(nint child, nint parent);
    [DllImport("user32")] private static extern bool SetWindowPos(nint window, nint after, int x, int y, int w, int h, uint flags);
    [DllImport("user32")] private static extern bool PostMessage(nint window, uint message, nuint w, nint l);
    [DllImport("user32", SetLastError = true)] private static extern nuint SetTimer(nint window, nuint id, uint interval,
        delegate* unmanaged[Stdcall]<nint, uint, nuint, uint, void> callback);
    [DllImport("user32")] private static extern bool KillTimer(nint window, nuint id);

    private readonly Dictionary<long, Task<byte[]>> captures = new();

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int Capture(long request, int maxDimension, int windowId, long document, long layout,
        nint destination, int capacity)
    {
        var bridge = active!;
        try
        {
            if (maxDimension < 0)
            {
                bridge.captures.Remove(request);
                return 0;
            }
            if (maxDimension > 0)
            {
                if (bridge.capture == null || bridge.captures.ContainsKey(request)) return -1;
                bridge.captures.Add(request, bridge.capture(maxDimension, windowId, document, layout));
                return 0;
            }
            if (!bridge.captures.TryGetValue(request, out var task)) return -1;
            if (!task.IsCompleted) return 0;
            byte[] png = task.GetAwaiter().GetResult();
            if (png.Length == 0) return -1;
            if (destination != 0)
            {
                if (png.Length > capacity) return -1;
                Marshal.Copy(png, 0, destination, png.Length);
            }
            return png.Length;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error);
            return -1;
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int Poll(nint destination, int capacity)
    {
        var bridge = active!;
        bridge.UpdateSplashWindow();
        return bridge.ReadCommand(destination, capacity);
    }

    internal int ReadCommand(nint destination, int capacity)
    {
        lock (gate)
        {
            if (commands.First is not { } head) return 0;
            byte[] bytes = head.Value.bytes;
            if (bytes.Length > capacity || destination == 0) return -bytes.Length;
            Marshal.Copy(bytes, 0, destination, bytes.Length);
            commands.RemoveFirst();
            return bytes.Length;
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void Publish(nint json, int count)
    {
        if (json == 0 || count <= 0) return;
        byte[] copy = new byte[count];
        Marshal.Copy(json, copy, 0, count);
        var bridge = active!;
        Action? wake = null;
        lock (bridge.gate)
        {
            bridge.snapshot = copy;
            bridge.frame?.Release();
            bridge.frame = null;
            if (!bridge.notifiedFirstSnapshot && bridge.onFirstSnapshot != null)
            {
                bridge.notifiedFirstSnapshot = true;
                wake = bridge.onFirstSnapshot;
            }
        }
        wake?.Invoke();
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void PublishFrame(nint rgba, int width, int height, long document, long layout)
    {
        if (rgba == 0 || width <= 0 || height <= 0 || (long)width * height > int.MaxValue / 4) return;
        int count = width * height * 4;
        byte[] copy = ArrayPool<byte>.Shared.Rent(count);
        Marshal.Copy(rgba, copy, 0, count);
        var bridge = active!;
        lock (bridge.gate)
        {
            bridge.frame?.Release();
            bridge.frame = new Frame(copy, width, height, document, layout);
        }
    }
}
