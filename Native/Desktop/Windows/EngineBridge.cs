using System.Buffers;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace AvaAvaDance.Desktop;

// Unity runs Mono on its own thread. Only owned copies cross into the WPF dispatcher.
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
    private Thread? engine;
    private Func<int, Task<byte[]>>? capture;
    private Action<int, string?>? onExited;
    private Action? onFirstSnapshot;
    private bool started, hasExited, reparented, notifiedFirstSnapshot;
    private int exitCode;
    private string? exitError;
    private nint unityParent;

    internal nint UnityParent
    {
        get { lock (gate) return unityParent; }
    }

    internal void Send(object message, string? merge = null)
    {
        byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(message);
        lock (gate)
        {
            // Only adjacent motion/resize updates can supersede each other. Presses, commits and
            // releases remain ordered even if Unity is busy importing a model.
            if (merge != null && commands.Last?.Value.merge == merge) commands.RemoveLast();
            commands.AddLast((bytes, merge));
        }
    }

    internal (byte[]?, Frame?) Take()
    {
        lock (gate)
        {
            var result = (snapshot, frame);
            snapshot = null;
            frame = null;
            return result;
        }
    }

    internal void StartEarly()
    {
        lock (gate)
        {
            if (started) return;
            if (active != null) throw new InvalidOperationException("Unity is already running.");
            active = this;
            started = true;
        }
        Environment.SetEnvironmentVariable("AVA_DESKTOP_PID", Environment.ProcessId.ToString());
        Export("AVA_DESKTOP_POLL", (nint)(delegate* unmanaged[Cdecl]<nint, int, int>)&Poll);
        Export("AVA_DESKTOP_PUBLISH", (nint)(delegate* unmanaged[Cdecl]<nint, int, void>)&Publish);
        Export("AVA_DESKTOP_FRAME", (nint)(delegate* unmanaged[Cdecl]<nint, int, int, long, long, void>)&PublishFrame);
        Export("AVA_DESKTOP_CAPTURE", (nint)(delegate* unmanaged[Cdecl]<nint, int, int, int>)&Capture);
        // UnityMain owns a Win32 message loop for the lifetime of the engine.
        // Host its hidden WS_CHILD container inside an unshown wrapper window on the
        // same thread so startup never blocks waiting on the WPF dispatcher, Unity
        // cannot make the container visible or claim MainWindowHandle, and we can
        // reparent the container cleanly under StudioWindow once running.
        engine = new Thread(() =>
        {
            int result = -1;
            string? error = null;
            nint wrapper = 0, host = 0;
            try
            {
                const int WS_POPUP = unchecked((int)0x80000000);
                const int WS_CHILD = 0x40000000;
                const int WS_DISABLED = 0x08000000;
                const int WS_EX_TOOLWINDOW = 0x00000080;
                const int WS_EX_NOACTIVATE = 0x08000000;
                wrapper = CreateWindowEx(WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE, "STATIC", "",
                    WS_POPUP | WS_DISABLED, 0, 0, 640, 480, 0, 0, 0, 0);
                if (wrapper == 0) throw new System.ComponentModel.Win32Exception();
                host = CreateWindowEx(0, "STATIC", "", WS_CHILD,
                    0, 0, 640, 480, wrapper, 0, 0, 0);
                if (host == 0) throw new System.ComponentModel.Win32Exception();
                lock (gate) unityParent = host;
                result = RunUnity($"-parentHWND {host} -screen-fullscreen 0 -screen-width 640 -screen-height 480 ");
            }
            catch (Exception e) { error = e.Message; }
            finally
            {
                lock (gate) unityParent = 0;
                if (host != 0) DestroyWindow(host);
                if (wrapper != 0) DestroyWindow(wrapper);
                Action<int, string?>? callback;
                lock (gate)
                {
                    hasExited = true;
                    exitCode = result;
                    exitError = error;
                    callback = onExited;
                }
                callback?.Invoke(result, error);
            }
        }) { Name = "Unity Player" };
        engine.SetApartmentState(ApartmentState.STA);
        engine.Start();
    }

    internal void Attach(Func<int, Task<byte[]>> capture, Action<int, string?> exited, Action? firstSnapshot = null)
    {
        bool alreadyExited, alreadyHasSnapshot;
        int code;
        string? error;
        lock (gate)
        {
            this.capture = capture;
            onExited = exited;
            onFirstSnapshot = firstSnapshot;
            alreadyExited = hasExited;
            alreadyHasSnapshot = snapshot != null && !notifiedFirstSnapshot;
            if (alreadyHasSnapshot) notifiedFirstSnapshot = true;
            code = exitCode;
            error = exitError;
        }
        if (!started) StartEarly();
        if (alreadyHasSnapshot) firstSnapshot?.Invoke();
        if (alreadyExited) exited(code, error);
    }

    internal void EnsureParented(nint owner)
    {
        nint host;
        lock (gate)
        {
            if (reparented || unityParent == 0) return;
            host = unityParent;
            reparented = true;
        }
        ShowWindow(host, 0);
        SetParent(host, owner);
    }

    internal static int RunUnity(string prefix = "")
    {
        string folder = Path.GetDirectoryName(Environment.ProcessPath!)!;
        string dll = Path.Combine(folder, "UnityPlayer.dll");
        if (!File.Exists(dll) || !File.Exists(Path.Combine(folder, "AvaAvaDance_Data", "globalgamemanagers")))
            throw new FileNotFoundException("Unity Player のデータがありません。Windows ホストを build.ps1 でビルドしてください。");
        nint module = NativeLibrary.Load(dll);
        var entry = Marshal.GetDelegateForFunctionPointer<UnityEntry>(NativeLibrary.GetExport(module, "UnityMain"));
        string forwarded = string.Join(" ", Environment.GetCommandLineArgs().Skip(1).Select(Quote));
        return entry(GetModuleHandle(null), 0, prefix + forwarded, 0);
    }

    // Windows command-line quoting, including quoted paths ending in backslashes.
    private static string Quote(string value) => "\"" +
        System.Text.RegularExpressions.Regex.Replace(value, "(\\\\*)(\"|$)", m =>
            new string('\\', m.Groups[1].Length * 2) + (m.Groups[2].Length == 0 ? "" : "\\\"")) + "\"";

    private static void Export(string name, nint value) =>
        Environment.SetEnvironmentVariable(name, value.ToString("X"));

    [UnmanagedFunctionPointer(CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private delegate int UnityEntry(nint instance, nint previous, string arguments, int show);

    [DllImport("kernel32", CharSet = CharSet.Unicode)]
    private static extern nint GetModuleHandle(string? module);
    [DllImport("user32", EntryPoint = "CreateWindowExW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint CreateWindowEx(int exStyle, string cls, string title, int style,
        int x, int y, int w, int h, nint parent, nint menu, nint instance, nint data);
    [DllImport("user32")] private static extern bool DestroyWindow(nint window);
    [DllImport("user32")] private static extern bool ShowWindow(nint window, int command);
    [DllImport("user32")] private static extern nint SetParent(nint child, nint newParent);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int Capture(nint dest, int capacity, int maxDimension)
    {
        if (dest == 0 || capacity <= 0 || maxDimension <= 0) return -1;
        try
        {
            // Only this calling thread sees dest. If the dispatcher is shutting down
            // or busy, the pending render owns its data and can finish independently.
            var handler = active?.capture;
            if (handler == null) return -1;
            byte[] png = handler(maxDimension).WaitAsync(TimeSpan.FromSeconds(8)).GetAwaiter().GetResult();
            if (png.Length == 0 || png.Length > capacity) return -1;
            Marshal.Copy(png, 0, dest, png.Length);
            return png.Length;
        }
        catch (Exception) { return -1; }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int Poll(nint destination, int capacity)
    {
        var bridge = active!;
        lock (bridge.gate)
        {
            if (bridge.commands.First is not { } head) return 0;
            byte[] bytes = head.Value.bytes;
            if (bytes.Length > capacity || destination == 0) return -bytes.Length;
            Marshal.Copy(bytes, 0, destination, bytes.Length);
            bridge.commands.RemoveFirst();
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
            // A snapshot can change the document or layout before the next UI tick.
            // Deliver only frames received after it alongside that snapshot.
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
