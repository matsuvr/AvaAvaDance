using System.Runtime.InteropServices;
using System.Windows.Controls;
using System.Windows.Interop;

namespace AvaAvaDance.Desktop;

internal sealed class UnitySplashHost : HwndHost
{
    private HwndSource? surface;

    protected override HandleRef BuildWindowCore(HandleRef parent)
    {
        const int WS_CHILD = 0x40000000, WS_VISIBLE = 0x10000000, WS_CLIPCHILDREN = 0x02000000;
        surface = new HwndSource(new HwndSourceParameters("UnitySplash", 1, 1)
        {
            ParentWindow = parent.Handle,
            WindowStyle = WS_CHILD | WS_VISIBLE | WS_CLIPCHILDREN
        });
        surface.CompositionTarget.BackgroundColor = StartupSplash.BaseColor;
        surface.RootVisual = new Border();
        return new HandleRef(this, surface.Handle);
    }

    protected override void DestroyWindowCore(HandleRef window)
    {
        surface?.Dispose();
        surface = null;
    }
}
