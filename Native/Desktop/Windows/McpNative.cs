using System.ComponentModel;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Automation;

namespace AvaAvaDance.Desktop;

internal static partial class McpNative
{
    const uint WmClose = 0x0010, WmKeyDown = 0x0100, WmKeyUp = 0x0101, WmChar = 0x0102;
    const uint WmMouseMove = 0x0200, WmLeftDown = 0x0201, WmLeftUp = 0x0202, WmLeftDoubleClick = 0x0203;
    const uint WmRightDown = 0x0204, WmRightUp = 0x0205, WmMiddleDown = 0x0207, WmMiddleUp = 0x0208, WmWheel = 0x020A;
    const uint MouseLeft = 1, MouseRight = 2, MouseShift = 4, MouseControl = 8, MouseMiddle = 16;

    sealed record WindowInfo(long window, string title, string @class);

    internal static object Inspect(int pid, long? window, int offset, int limit)
    {
        if (!window.HasValue)
            return new { windows = Windows(pid) };

        var hwnd = RequireWindow(pid, window.Value);
        var page = Elements(pid, hwnd).Skip(offset).Take(limit + 1).ToArray();
        return new
        {
            items = page.Take(limit).Select(entry => Describe(entry.Id, entry.Element)).ToArray(),
            nextOffset = page.Length > limit ? (long?)offset + limit : null
        };
    }

    internal static object Operate(int pid, long window, string control, string action, string value, int? x, int? y)
    {
        var hwnd = RequireWindow(pid, window);
        var element = RequireControl(pid, hwnd, control);
        switch (action)
        {
            case "click":
            case "doubleClick":
                Click(pid, hwnd, element, action == "doubleClick", x, y);
                break;
            case "close" when control == "root":
                Send(hwnd, WmClose, 0, 0);
                break;
            case "set" when Pattern<ValuePattern>(element, ValuePattern.Pattern) is { } setter:
                setter.SetValue(value);
                break;
            case "set":
                RequirePattern<RangeValuePattern>(element, RangeValuePattern.Pattern).SetValue(
                    double.Parse(value, CultureInfo.InvariantCulture));
                break;
            case "invoke":
                RequirePattern<InvokePattern>(element, InvokePattern.Pattern).Invoke();
                break;
            case "select":
                RequirePattern<SelectionItemPattern>(element, SelectionItemPattern.Pattern).Select();
                break;
            case "toggle":
                RequirePattern<TogglePattern>(element, TogglePattern.Pattern).Toggle();
                break;
            case "expand":
                RequirePattern<ExpandCollapsePattern>(element, ExpandCollapsePattern.Pattern).Expand();
                break;
            case "collapse":
                RequirePattern<ExpandCollapsePattern>(element, ExpandCollapsePattern.Pattern).Collapse();
                break;
            default:
                throw new ArgumentException("Unsupported action for this control.");
        }
        return new { window, control, action };
    }

    internal static object Input(int pid, long window, string control, string kind, int x, int y, string button,
        int wheel, int virtualKey, string text, bool ctrl, bool shift)
    {
        var hwnd = RequireWindow(pid, window);
        var element = RequireControl(pid, hwnd, control);
        var target = TargetHandle(pid, hwnd, element);
        switch (kind)
        {
            case "keyDown":
            case "keyUp":
                if (virtualKey is < 1 or > 254)
                    throw new ArgumentException("Supply a Windows virtual-key code in 1..254.");
                uint scan = MapVirtualKey((uint)virtualKey, 0);
                uint flags = 1 | ((scan & 255) << 16);
                if (kind == "keyUp")
                    flags |= 3u << 30;
                Send(target, kind == "keyDown" ? WmKeyDown : WmKeyUp, (uint)virtualKey, (nint)flags);
                break;
            case "text":
                foreach (char unit in text)
                    Send(target, WmChar, unit, 1);
                break;
            default:
                InputPointer(target, element.Current.BoundingRectangle, kind, x, y, button, wheel, ctrl, shift);
                break;
        }
        return new { window, control, kind };
    }

    static List<WindowInfo> Windows(int pid)
    {
        var windows = new List<WindowInfo>();
        if (!EnumWindows((hwnd, _) =>
        {
            if (ProcessOf(hwnd) == pid && IsWindowVisible(hwnd))
            {
                var title = new StringBuilder(GetWindowTextLength(hwnd) + 1);
                GetWindowText(hwnd, title, title.Capacity);
                windows.Add(new WindowInfo(hwnd, title.ToString(), ClassName(hwnd)));
            }
            return true;
        }, 0))
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Could not enumerate native windows.");
        return windows;
    }

    static nint RequireWindow(int pid, long window)
    {
        var hwnd = (nint)window;
        if (ProcessOf(hwnd) != pid || !IsWindowVisible(hwnd) || GetAncestor(hwnd, 2) != hwnd)
            throw new ArgumentException("Window is closed or does not belong to this AvaAvaDance instance.");
        return hwnd;
    }

    static uint ProcessOf(nint hwnd)
    {
        GetWindowThreadProcessId(hwnd, out uint pid);
        return pid;
    }

    static string ClassName(nint hwnd)
    {
        var name = new StringBuilder(256);
        GetClassName(hwnd, name, name.Capacity);
        return name.ToString();
    }

    static IEnumerable<(string Id, AutomationElement Element)> Elements(int pid, nint hwnd)
    {
        var root = AutomationElement.FromHandle(hwnd);
        yield return ("root", root);
        var children = root.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ProcessIdProperty, pid));
        foreach (AutomationElement child in children)
            if (child.GetRuntimeId() is { Length: > 0 } id)
                yield return (string.Join(".", id), child);
    }

    static AutomationElement RequireControl(int pid, nint hwnd, string id)
    {
        var element = Elements(pid, hwnd).FirstOrDefault(entry => entry.Id == id).Element;
        if (element == null || !element.Current.IsEnabled)
            throw new ArgumentException("Native control is stale or disabled. Inspect the window again.");
        return element;
    }

    static T? Pattern<T>(AutomationElement element, AutomationPattern pattern) where T : class =>
        element.TryGetCurrentPattern(pattern, out var result) ? (T)result : null;

    static T RequirePattern<T>(AutomationElement element, AutomationPattern pattern) where T : class =>
        Pattern<T>(element, pattern) ?? throw new ArgumentException("Unsupported action for this control.");

    static object Describe(string id, AutomationElement element)
    {
        var info = element.Current;
        var bounds = info.BoundingRectangle;
        var actions = new List<string> { "click", "doubleClick" };
        if (id == "root") actions.Add("close");
        if (Pattern<InvokePattern>(element, InvokePattern.Pattern) != null) actions.Add("invoke");

        object? value = null;
        if (Pattern<SelectionItemPattern>(element, SelectionItemPattern.Pattern) is { } selection)
        {
            actions.Add("select");
            value = selection.Current.IsSelected;
        }
        if (Pattern<TogglePattern>(element, TogglePattern.Pattern) is { } toggle)
        {
            actions.Add("toggle");
            value = (int)toggle.Current.ToggleState;
        }
        if (Pattern<ExpandCollapsePattern>(element, ExpandCollapsePattern.Pattern) != null)
        {
            actions.Add("collapse");
            actions.Add("expand");
        }
        if (Pattern<ValuePattern>(element, ValuePattern.Pattern) is { } text)
        {
            value = text.Current.Value;
            if (!text.Current.IsReadOnly) actions.Add("set");
        }
        if (Pattern<RangeValuePattern>(element, RangeValuePattern.Pattern) is { } range)
        {
            value = range.Current.Value;
            if (!range.Current.IsReadOnly && !actions.Contains("set")) actions.Add("set");
        }

        return new
        {
            id,
            name = info.Name,
            automationId = info.AutomationId,
            type = info.ControlType.ProgrammaticName.Replace("ControlType.", "", StringComparison.Ordinal),
            enabled = info.IsEnabled,
            value,
            actions,
            bounds = bounds.IsEmpty ? new double[4] : [bounds.X, bounds.Y, bounds.Width, bounds.Height]
        };
    }

    static nint TargetHandle(int pid, nint hwnd, AutomationElement element)
    {
        nint target = 0;
        for (AutomationElement? node = element; node != null; node = TreeWalker.RawViewWalker.GetParent(node))
        {
            target = node.Current.NativeWindowHandle;
            if (target != 0) break;
        }
        if (ProcessOf(target) != pid || (target != hwnd && !IsChild(hwnd, target)))
            throw new ArgumentException("Target is outside the selected window.");
        return target;
    }

    static void Click(int pid, nint hwnd, AutomationElement element, bool twice, int? x, int? y)
    {
        var bounds = element.Current.BoundingRectangle;
        var point = ControlPoint(bounds, x ?? (int)(bounds.Width / 2), y ?? (int)(bounds.Height / 2));
        if (x == null && y == null && !twice && ClassName(hwnd).StartsWith("HwndWrapper[", StringComparison.Ordinal))
        {
            if (Pattern<TogglePattern>(element, TogglePattern.Pattern) is { } toggle) { toggle.Toggle(); return; }
            if (Pattern<SelectionItemPattern>(element, SelectionItemPattern.Pattern) is { } selection) { selection.Select(); return; }
            if (Pattern<InvokePattern>(element, InvokePattern.Pattern) is { } invoke) { invoke.Invoke(); return; }
        }

        PointI client;
        while (true)
        {
            client = ClientPoint(hwnd, point);
            nint child = ChildWindowFromPointEx(hwnd, client, 3);
            if (child == 0 || child == hwnd) break;
            if (ProcessOf(child) != pid)
                throw new ArgumentException("Point intersects another process.");
            hwnd = child;
        }
        uint position = Pack(client.X, client.Y);
        Send(hwnd, WmLeftDown, MouseLeft, (nint)position);
        Send(hwnd, WmLeftUp, 0, (nint)position);
        if (twice)
        {
            Send(hwnd, WmLeftDoubleClick, MouseLeft, (nint)position);
            Send(hwnd, WmLeftUp, 0, (nint)position);
        }
    }

    static void InputPointer(nint hwnd, Rect bounds, string kind, int x, int y, string button, int wheel, bool ctrl, bool shift)
    {
        var screen = ControlPoint(bounds, x, y);
        var point = kind == "wheel" ? screen : ClientPoint(hwnd, screen);
        var (down, up, pressed) = button switch
        {
            "right" => (WmRightDown, WmRightUp, MouseRight),
            "middle" => (WmMiddleDown, WmMiddleUp, MouseMiddle),
            _ => (WmLeftDown, WmLeftUp, MouseLeft)
        };
        var message = kind switch { "down" => down, "up" => up, "wheel" => WmWheel, _ => WmMouseMove };
        uint flags = (ctrl ? MouseControl : 0) | (shift ? MouseShift : 0);
        if (kind is "down" or "drag") flags |= pressed;
        if (kind == "wheel") flags = Pack((int)flags, wheel);
        Send(hwnd, message, flags, (nint)Pack(point.X, point.Y));
    }

    static PointI ControlPoint(Rect bounds, int x, int y)
    {
        if (bounds.IsEmpty || x < 0 || y < 0 || x >= bounds.Width || y >= bounds.Height)
            throw new ArgumentException("Point outside control.");
        return new PointI { X = (int)bounds.Left + x, Y = (int)bounds.Top + y };
    }

    static PointI ClientPoint(nint hwnd, PointI point)
    {
        if (!ScreenToClient(hwnd, ref point))
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Could not translate the native control coordinate.");
        return point;
    }

    static uint Pack(int low, int high) => (uint)((ushort)low | (high << 16));

    static void Send(nint hwnd, uint message, uint flags, nint value)
    {
        if (!PostMessage(hwnd, message, flags, value))
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Could not send input to the native window.");
    }

    [StructLayout(LayoutKind.Sequential)]
    struct PointI { public int X, Y; }

    delegate bool EnumWindow(nint hwnd, nint param);

    [DllImport("user32.dll", SetLastError = true)] static extern bool EnumWindows(EnumWindow callback, nint param);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(nint hwnd);
    [DllImport("user32.dll")] static extern bool IsChild(nint parent, nint hwnd);
    [DllImport("user32.dll")] static extern nint GetAncestor(nint hwnd, uint flags);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(nint hwnd, out uint pid);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowTextLength(nint hwnd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(nint hwnd, StringBuilder text, int capacity);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(nint hwnd, StringBuilder text, int capacity);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern uint MapVirtualKey(uint code, uint type);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool PostMessage(nint hwnd, uint message, nuint flags, nint value);
    [DllImport("user32.dll", SetLastError = true)] static extern bool ScreenToClient(nint hwnd, ref PointI point);
    [DllImport("user32.dll")] static extern nint ChildWindowFromPointEx(nint hwnd, PointI point, uint flags);
}
