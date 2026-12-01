using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows.Interop;

namespace AvaAvaDance.Desktop;

// WPF arranges, clips and hides this child HWND with the launch window. The
// Player draws its built-in splash into a descendant owned by its own STA.
internal sealed class UnitySplashHost : HwndHost
{
    protected override HandleRef BuildWindowCore(HandleRef parent)
    {
        const int WS_CHILD = 0x40000000, WS_VISIBLE = 0x10000000, WS_CLIPCHILDREN = 0x02000000;
        const int SS_BLACKRECT = 4;
        nint window = CreateWindowEx(0, "STATIC", "", WS_CHILD | WS_VISIBLE | WS_CLIPCHILDREN | SS_BLACKRECT,
            0, 0, 1, 1, parent.Handle, 0, 0, 0);
        if (window == 0) throw new Win32Exception();
        return new HandleRef(this, window);
    }

    protected override void DestroyWindowCore(HandleRef window) => DestroyWindow(window.Handle);

    [DllImport("user32", EntryPoint = "CreateWindowExW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint CreateWindowEx(int exStyle, string cls, string title, int style,
        int x, int y, int w, int h, nint parent, nint menu, nint instance, nint data);
    [DllImport("user32")] private static extern bool DestroyWindow(nint window);
}
