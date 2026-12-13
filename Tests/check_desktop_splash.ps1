Add-Type -AssemblyName System.Drawing
Add-Type -ReferencedAssemblies System.Drawing -TypeDefinition @"
using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

public static class DesktopSplashCapture {
    [StructLayout(LayoutKind.Sequential)] private struct Rect { public int left, top, right, bottom; }
    [DllImport("user32")] private static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
    [DllImport("user32")] private static extern bool GetClientRect(IntPtr hwnd, out Rect rect);
    [DllImport("user32")] private static extern bool ClientToScreen(IntPtr hwnd, ref Point point);
    [DllImport("user32")] private static extern bool PrintWindow(IntPtr hwnd, IntPtr dc, uint flags);

    [DllImport("user32", EntryPoint="GetWindowLongPtrW")] private static extern IntPtr GetWindowLongPtr(IntPtr hwnd, int index);
    [DllImport("user32")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint process);
    [DllImport("user32")] private static extern IntPtr WindowFromPoint(Point point);
    [DllImport("user32")] private static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32", CharSet=CharSet.Unicode)] private static extern int GetClassName(IntPtr hwnd, System.Text.StringBuilder name, int capacity);
    private delegate bool EnumWindow(IntPtr hwnd, IntPtr data);
    [DllImport("user32")] private static extern bool EnumChildWindows(IntPtr parent, EnumWindow callback, IntPtr data);

    public static IntPtr Renderer(IntPtr parent) {
        IntPtr renderer = IntPtr.Zero;
        var cls = new System.Text.StringBuilder(128);
        EnumChildWindows(parent, delegate(IntPtr hwnd, IntPtr data) {
            if (GetClassName(hwnd,cls,cls.Capacity) > 0 && cls.ToString() == "UnityWndClass") {
                renderer = hwnd;
                return false;
            }
            return true;
        }, IntPtr.Zero);
        return renderer;
    }

    [DllImport("user32")] private static extern bool EnumWindows(EnumWindow callback, IntPtr data);
    public static IntPtr PrivateRenderer(uint pid) {
        IntPtr renderer = IntPtr.Zero;
        EnumWindows(delegate(IntPtr wrapper, IntPtr data) {
            uint owner;
            GetWindowThreadProcessId(wrapper,out owner);
            if (owner == pid && !IsWindowVisible(wrapper)) renderer = Renderer(wrapper);
            return renderer == IntPtr.Zero;
        }, IntPtr.Zero);
        return renderer;
    }

    public static int PlayerState(IntPtr renderer) {
        return (int)(GetWindowLongPtr(renderer,-21).ToInt64() & 3);
    }

    private static bool ContainsArtwork(Bitmap image, Rectangle area) {
        area.Intersect(new Rectangle(Point.Empty,image.Size));
        if (area.Width < 12 || area.Height < 12) return false;
        int low = 255, high = 0;
        for (int y=area.Top;y<area.Bottom;y+=Math.Max(1,area.Height/48))
        for (int x=area.Left;x<area.Right;x+=Math.Max(1,area.Width/96)) {
            var color = image.GetPixel(x,y);
            int level = (color.R+2*color.G+color.B)/4;
            low = Math.Min(low,level); high = Math.Max(high,level);
        }
        return high-low >= 40;
    }

    private static void CheckBackground(Bitmap image, int y) {
        foreach (int x in new[]{ image.Width/4, image.Width/2, image.Width*3/4 }) {
            Color color = image.GetPixel(x,y);
            if (Math.Abs(color.R-12) > 2 || Math.Abs(color.G-24) > 2 || Math.Abs(color.B-33) > 2)
                throw new InvalidOperationException("Expected splash background #0C1821 at " + x + "," + y + ", got " + color);
        }
    }

    public static bool Save(IntPtr hwnd, string file, Rectangle mark) {
        var oldDpi = SetThreadDpiAwarenessContext(new IntPtr(-4));
        try {
            Rect client;
            var origin = Point.Empty;
            if (!GetClientRect(hwnd,out client) || !ClientToScreen(hwnd,ref origin) ||
                client.right <= 0 || client.bottom <= 0) return false;
            using (var bitmap = new Bitmap(client.right,client.bottom,PixelFormat.Format32bppRgb)) {
                using (var graphics = Graphics.FromImage(bitmap)) {
                    var dc = graphics.GetHdc();
                    try { if (!PrintWindow(hwnd,dc,3)) return false; }
                    finally { graphics.ReleaseHdc(dc); }
                }
                mark.Offset(-origin.X,-origin.Y);
                if (!ContainsArtwork(bitmap,mark)) return false;
                IntPtr renderer = Renderer(hwnd);
                if (renderer == IntPtr.Zero || !IsWindowVisible(renderer)) CheckBackground(bitmap,bitmap.Height-4);
                bitmap.Save(file,ImageFormat.Png);
                return true;
            }
        } finally { SetThreadDpiAwarenessContext(oldDpi); }
    }
    public static bool SaveNative(IntPtr renderer, string file) {
        var oldDpi = SetThreadDpiAwarenessContext(new IntPtr(-4));
        try {
            Rect client;
            var origin = Point.Empty;
            if (!IsWindowVisible(renderer) || PlayerState(renderer) != 1 ||
                !GetClientRect(renderer,out client) || !ClientToScreen(renderer,ref origin) ||
                client.right < 32 || client.bottom < 24) return false;
            uint owner;
            GetWindowThreadProcessId(renderer,out owner);
            const int seam = 3;
            foreach (int x in new[]{ 1,client.right/2,client.right-2 })
            foreach (int y in new[]{ -seam,1,client.bottom/2,client.bottom-2 }) {
                uint visible;
                GetWindowThreadProcessId(WindowFromPoint(new Point(origin.X+x,origin.Y+y)),out visible);
                if (visible != owner) return false;
            }
            origin.Y -= seam;
            using (var bitmap = new Bitmap(client.right,client.bottom+seam,PixelFormat.Format32bppRgb)) {
                using (var graphics = Graphics.FromImage(bitmap))
                    graphics.CopyFromScreen(origin,Point.Empty,bitmap.Size);
                if (!IsWindowVisible(renderer) || PlayerState(renderer) != 1 ||
                    !ContainsArtwork(bitmap,new Rectangle(0,seam,client.right,client.bottom))) return false;
                CheckBackground(bitmap,0);
                CheckBackground(bitmap,seam+2);
                bitmap.Save(file,ImageFormat.Png);
                return true;
            }
        } finally { SetThreadDpiAwarenessContext(oldDpi); }
    }
}
"@

function Save-StartupArtwork($window, $splash, $path) {
    $icon = Find-Control $splash 'StartupAppIcon'
    if (!$icon -or !(Find-Control $splash 'StartupActivity')) { return $false }
    $bounds = $icon.Current.BoundingRectangle
    if ($bounds.IsEmpty) { return $false }
    $area = [Drawing.Rectangle]::new([int]$bounds.Left,[int]$bounds.Top,[int]$bounds.Width,[int]$bounds.Height)
    [DesktopSplashCapture]::Save($window,$path,$area)
}

function Confirm-FailedStartup {
    $folder = [IO.Directory]::CreateDirectory((Join-Path $resultsDir 'missing-engine')).FullName
    $hostApp = Join-Path $folder ([IO.Path]::GetFileName($exe))
    [IO.File]::Copy($exe,$hostApp)
    Get-ChildItem -LiteralPath (Split-Path -Parent $exe) -File -Filter '*.dll' |
        Where-Object Name -ne 'UnityPlayer.dll' | Copy-Item -Destination $folder
    try {
        $process = Start-Process -FilePath $hostApp -WorkingDirectory $folder -WindowStyle Hidden -PassThru -ArgumentList @(
            '-avaSmokeOutput', ('"{0}"' -f $folder))
        try {
            $null = Wait-For 'startup error replacing the splash' {
                $window = Find-MainWindow
                if ($window -eq [IntPtr]::Zero) { return $false }
                $tree = [Windows.Automation.AutomationElement]::FromHandle($window)
                $errorText = $tree.FindFirst([Windows.Automation.TreeScope]::Descendants,
                    [Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::NameProperty,
                        'Unity Player のデータがありません。Windows ホストを build.ps1 でビルドしてください。'))
                $errorText -and !$errorText.Current.IsOffscreen -and !(Find-Control $tree 'StartupSplash')
            }
            $window = Find-MainWindow
            if (![DesktopSmokeInput]::PostMessage($window,0x10,[IntPtr]::Zero,[IntPtr]::Zero) -or !$process.WaitForExit(15000)) {
                throw 'The failed startup window could not be closed.'
            }
        } finally {
            if (!$process.HasExited) { $process.Kill(); $process.WaitForExit() }
            $process.Dispose()
        }
    } finally { [IO.File]::Delete($hostApp) }
}
