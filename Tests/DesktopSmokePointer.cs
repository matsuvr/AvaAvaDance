using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;

public static class DesktopSmokePointer
{
    private enum Gesture { LeftClick, RightClick, RightDragAfterClick, AltRightDrag }
    [StructLayout(LayoutKind.Sequential)] private struct Point { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct Rect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct Monitor { public int Size; public Rect Screen, Work; public uint Flags; }
    private delegate bool MonitorCallback(IntPtr monitor, IntPtr dc, IntPtr rect, IntPtr data);
    [DllImport("user32")] private static extern bool EnumDisplayMonitors(IntPtr dc, IntPtr clip, MonitorCallback callback, IntPtr data);
    [DllImport("user32")] private static extern bool GetMonitorInfoW(IntPtr monitor, ref Monitor info);
    [DllImport("user32")] private static extern IntPtr SetThreadDpiAwarenessContext(IntPtr dpi);
    [DllImport("user32")] private static extern bool ScreenToClient(IntPtr hwnd, ref Point point);
    [DllImport("user32")] private static extern bool ClientToScreen(IntPtr hwnd, ref Point point);
    [DllImport("user32")] private static extern bool GetWindowRect(IntPtr hwnd, out Rect rect);
    [DllImport("user32")] private static extern int GetWindowLongW(IntPtr hwnd, int property);
    [DllImport("user32")] private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int w, int h, int flags);
    [DllImport("user32")] private static extern bool SetForegroundWindow(IntPtr hwnd);
    [DllImport("user32")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32")] private static extern uint GetDpiForWindow(IntPtr hwnd);
    [DllImport("user32")] private static extern IntPtr WindowFromPhysicalPoint(Point point);
    [DllImport("user32")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
    [DllImport("user32")] private static extern bool GetPhysicalCursorPos(out Point pos);
    [DllImport("user32")] private static extern bool SetPhysicalCursorPos(int x, int y);
    [DllImport("user32")] private static extern void mouse_event(uint flags, int x, int y, int data, UIntPtr extra);
    [DllImport("user32")] private static extern short GetAsyncKeyState(int key);
    [DllImport("user32")] private static extern void keybd_event(byte key, byte scan, uint flags, UIntPtr extra);

    private static bool OwnPoint(Point point, uint pid)
    {
        uint hit;
        return GetWindowThreadProcessId(WindowFromPhysicalPoint(point), out hit) != 0 && hit == pid;
    }

    public static void Click(IntPtr top, int physicalX, int physicalY)
    {
        Click(top, physicalX, physicalY, 1);
    }

    public static void Click(IntPtr top, int physicalX, int physicalY, int count)
    {
        if (count != 1 && count != 2) throw new ArgumentOutOfRangeException("count");
        Send(top, physicalX, physicalY, count, Gesture.LeftClick);
    }

    public static void RightClick(IntPtr top, int physicalX, int physicalY)
    {
        Send(top, physicalX, physicalY, 1, Gesture.RightClick);
    }

    public static void RightDrag(IntPtr top, int physicalX, int physicalY, bool alt)
    {
        Send(top, physicalX, physicalY, 1, alt ? Gesture.AltRightDrag : Gesture.RightDragAfterClick);
    }

    private static void Send(IntPtr top, int physicalX, int physicalY, int count, Gesture gesture)
    {
        using (var mutex = new Mutex(false, @"Local\AvaAvaDance.DesktopSmokePointer"))
        {
            try
            {
                if (!mutex.WaitOne(TimeSpan.FromSeconds(20))) throw new TimeoutException("Another pointer test is busy.");
            }
            catch (AbandonedMutexException) { }
            try { SendAt(top, physicalX, physicalY, count, gesture); }
            finally { mutex.ReleaseMutex(); }
        }
    }

    private static void DragAt(uint pid, Point start, bool alt)
    {
        uint foreground;
        if (!OwnPoint(start, pid) || GetWindowThreadProcessId(GetForegroundWindow(), out foreground) == 0 ||
            foreground != pid || GetAsyncKeyState(0x12) < 0)
            throw new InvalidOperationException("Cannot start a drag in the test foreground window.");
        if (!alt)
        {
            mouse_event(2, 0, 0, 0, UIntPtr.Zero);
            mouse_event(4, 0, 0, 0, UIntPtr.Zero);
            Thread.Sleep(35);
        }
        if (alt) keybd_event(0x12, 0x38, 0, UIntPtr.Zero);
        try
        {
            mouse_event(8, 0, 0, 0, UIntPtr.Zero);
            try
            {
                for (int i = 1; i <= 3; i++)
                {
                    Thread.Sleep(40);
                    Point p = new Point { X = start.X + i * 14, Y = start.Y + i * 3 };
                    if (!OwnPoint(p, pid) || GetWindowThreadProcessId(GetForegroundWindow(), out foreground) == 0 ||
                        foreground != pid || !SetPhysicalCursorPos(p.X, p.Y))
                        throw new InvalidOperationException("The drag left the test window.");
                }
                Thread.Sleep(50);
            }
            finally { mouse_event(0x10, 0, 0, 0, UIntPtr.Zero); }
        }
        finally { if (alt) keybd_event(0x12, 0x38, 2, UIntPtr.Zero); }
    }

    private static void SendAt(IntPtr top, int physicalX, int physicalY, int count, Gesture gesture)
    {
        uint pid;
        if (GetWindowThreadProcessId(top, out pid) == 0) throw new ArgumentException("Invalid test window.");
        var previous = SetThreadDpiAwarenessContext(new IntPtr(-4));
        Rect original;
        Point cursor;
        bool moved = false;
        bool topmost = (GetWindowLongW(top, -20) & 8) != 0;
        try
        {
            if (!GetWindowRect(top, out original) || !GetPhysicalCursorPos(out cursor))
                throw new InvalidOperationException("Cannot read the test window or cursor.");
            try
            {
                Point target = new Point { X = physicalX, Y = physicalY }, local = target;
                if (!ScreenToClient(top, ref local)) throw new InvalidOperationException("Cannot resolve native client coordinates.");
                double dpi = GetDpiForWindow(top);
                var displays = new List<Rect>();
                EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, delegate(IntPtr display, IntPtr dc, IntPtr rect, IntPtr data)
                {
                    var info = new Monitor { Size = Marshal.SizeOf(typeof(Monitor)) };
                    if (GetMonitorInfoW(display, ref info)) displays.Add(info.Work);
                    return true;
                }, IntPtr.Zero);
                SetWindowPos(top, new IntPtr(-1), 0, 0, 0, 0, 3);
                SetForegroundWindow(top);
                foreach (var area in displays)
                {
                    if (OwnPoint(target, pid)) break;
                    moved = true;
                    SetWindowPos(top, new IntPtr(-1), area.Left + 8, area.Top + 8, 0, 0, 1);
                    Thread.Sleep(300);
                    double ratio = GetDpiForWindow(top) / dpi;
                    target = new Point { X = (int)Math.Round(local.X * ratio), Y = (int)Math.Round(local.Y * ratio) };
                    ClientToScreen(top, ref target);
                }
                if (!OwnPoint(target, pid) || !SetPhysicalCursorPos(target.X, target.Y) || !OwnPoint(target, pid))
                    throw new InvalidOperationException("The desktop covers the test window on every reachable display.");
                for (int i = 0; i < count; i++)
                {
                    Point actual;
                    if (!GetPhysicalCursorPos(out actual) || actual.X != target.X || actual.Y != target.Y || !OwnPoint(target, pid))
                        throw new InvalidOperationException("The test point moved or is covered.");
                    if (gesture == Gesture.RightDragAfterClick || gesture == Gesture.AltRightDrag)
                        DragAt(pid, target, gesture == Gesture.AltRightDrag);
                    else
                    {
                        bool right = gesture == Gesture.RightClick;
                        mouse_event(right ? 0x08u : 0x02u, 0, 0, 0, UIntPtr.Zero);
                        mouse_event(right ? 0x10u : 0x04u, 0, 0, 0, UIntPtr.Zero);
                    }
                    if (i + 1 < count) Thread.Sleep(40);
                }
                Thread.Sleep(200);
            }
            finally
            {
                SetPhysicalCursorPos(cursor.X, cursor.Y);
                if (moved) SetWindowPos(top, IntPtr.Zero, original.Left, original.Top,
                    original.Right - original.Left, original.Bottom - original.Top, 0x14);
                if (!topmost) SetWindowPos(top, new IntPtr(-2), 0, 0, 0, 0, 3);
            }
        }
        finally { if (previous != IntPtr.Zero) SetThreadDpiAwarenessContext(previous); }
    }
}
