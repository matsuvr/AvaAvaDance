using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace AvaAvaDance.Desktop;

internal static class McpImages
{
    static readonly ushort[] FrameDigits =
    [
        0b111_101_101_101_111, 0b010_110_010_010_111, 0b111_001_111_100_111, 0b111_001_111_001_111,
        0b101_101_111_001_001, 0b111_100_111_001_111, 0b111_100_111_101_111, 0b111_001_010_010_010,
        0b111_101_111_101_111, 0b111_101_111_001_111
    ];

    static void DrawFrameNumber(DrawingContext drawing, int frame, int x, int y)
    {
        const int pixel = 2;
        foreach (char digit in frame.ToString(CultureInfo.InvariantCulture))
        {
            ushort bits = FrameDigits[digit - '0'];
            for (int row = 0; row < 5; row++)
                for (int column = 0; column < 3; column++)
                    if ((bits & (1 << (14 - row * 3 - column))) != 0)
                        drawing.DrawRectangle(Brushes.White, null, new Rect(x + column * pixel, y + row * pixel, pixel, pixel));
            x += 4 * pixel;
        }
    }

    internal static string ContactSheet(IReadOnlyList<int> frames, IReadOnlyList<string> pictures)
    {
        if (frames.Count != pictures.Count)
            throw new InvalidDataException("Motion preview frame and image counts differ.");

        var cells = pictures.Select(data =>
        {
            using var stream = new MemoryStream(Convert.FromBase64String(data));
            return BitmapFrame.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        }).ToArray();
        const int labelHeight = 22;
        int columns = Math.Min(4, cells.Length);
        int rows = (cells.Length + columns - 1) / columns;
        int width = cells[0].PixelWidth, height = cells[0].PixelHeight;
        int sheetWidth = columns * width, sheetHeight = rows * (height + labelHeight);
        var visual = new DrawingVisual();
        using (var drawing = visual.RenderOpen())
        {
            drawing.DrawRectangle(new SolidColorBrush(Color.FromRgb(24, 33, 41)), null,
                new Rect(0, 0, sheetWidth, sheetHeight));
            for (int index = 0; index < cells.Length; index++)
            {
                int x = index % columns * width, y = index / columns * (height + labelHeight);
                DrawFrameNumber(drawing, frames[index], x + 7, y + 6);
                drawing.DrawImage(cells[index], new Rect(x, y + labelHeight, cells[index].PixelWidth, cells[index].PixelHeight));
            }
        }
        var sheet = new RenderTargetBitmap(sheetWidth, sheetHeight, 96, 96, PixelFormats.Pbgra32);
        sheet.Render(visual);
        return Encode(sheet);
    }

    internal static string Encode(BitmapSource bitmap)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return Convert.ToBase64String(stream.GetBuffer(), 0, (int)stream.Length);
    }
}

internal static partial class McpNative
{
    internal static string Picture(int pid, long window, CancellationToken cancellation)
    {
        var deadline = Stopwatch.StartNew();
        while (true)
        {
            cancellation.ThrowIfCancellationRequested();
            var hwnd = RequireWindow(pid, window);
            var pixels = Capture(hwnd, out var bounds);
            int width = bounds.Right - bounds.Left, height = bounds.Bottom - bounds.Top;
            if (!ClassName(hwnd).StartsWith("HwndWrapper[", StringComparison.Ordinal) ||
                !ClientIsUniform(hwnd, bounds, pixels) || deadline.Elapsed >= TimeSpan.FromSeconds(2))
            {
                var bitmap = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgr32, null, pixels, width * 4);
                double scale = 1600.0 / Math.Max(width, height);
                BitmapSource resized = scale < 1 ? new TransformedBitmap(bitmap, new ScaleTransform(scale, scale)) : bitmap;
                return McpImages.Encode(resized);
            }
            cancellation.WaitHandle.WaitOne(75);
        }
    }

    static byte[] Capture(nint hwnd, out RectI bounds)
    {
        if (!GetWindowRect(hwnd, out bounds) || IsIconic(hwnd))
            throw new InvalidOperationException("Window is minimized or unavailable for capture.");
        int width = bounds.Right - bounds.Left, height = bounds.Bottom - bounds.Top;
        if (width <= 0 || height <= 0 || (long)width * height > 16_777_216)
            throw new InvalidOperationException("Window is empty or too large to capture.");

        var source = GetWindowDC(hwnd);
        if (source == 0)
            throw new InvalidOperationException("Could not acquire the native window's device context.");
        nint target = 0, bitmap = 0, previous = 0;
        try
        {
            target = CreateCompatibleDC(source);
            bitmap = CreateCompatibleBitmap(source, width, height);
            if (target == 0 || bitmap == 0)
                throw new InvalidOperationException("Could not allocate the native window bitmap.");
            previous = SelectObject(target, bitmap);
            if (previous == 0 || previous == -1)
                throw new InvalidOperationException("Could not select the native window bitmap.");
            if (!PrintWindow(hwnd, target, 2))
                throw new InvalidOperationException("Window does not support PrintWindow.");
            SelectObject(target, previous);
            previous = 0;

            var pixels = new byte[width * height * 4];
            var info = new BitmapInfo
            {
                Size = (uint)Marshal.SizeOf<BitmapInfo>(),
                Width = width,
                Height = -height,
                Planes = 1,
                BitCount = 32
            };
            if (GetDIBits(target, bitmap, 0, (uint)height, pixels, ref info, 0) != height)
                throw new InvalidOperationException("Could not read the native window bitmap.");
            return pixels;
        }
        finally
        {
            if (previous != 0 && previous != -1) SelectObject(target, previous);
            if (target != 0) DeleteDC(target);
            if (bitmap != 0) DeleteObject(bitmap);
            ReleaseDC(hwnd, source);
        }
    }

    static bool ClientIsUniform(nint hwnd, RectI bounds, byte[] pixels)
    {
        if (!GetClientRect(hwnd, out var client)) return false;
        var origin = new PointI();
        if (!ClientToScreen(hwnd, ref origin)) return false;
        int width = bounds.Right - bounds.Left, height = bounds.Bottom - bounds.Top;
        int left = Math.Max(0, origin.X - bounds.Left) + 4;
        int top = Math.Max(0, origin.Y - bounds.Top) + 4;
        int right = Math.Min(width, origin.X - bounds.Left + client.Right) - 4;
        int bottom = Math.Min(height, origin.Y - bounds.Top + client.Bottom) - 4;
        if (right <= left || bottom <= top) return false;

        int start = (top * width + left) * 4;
        for (int y = top; y < bottom; y += Math.Max(1, (bottom - top) / 64))
        for (int x = left; x < right; x += Math.Max(1, (right - left) / 64))
        {
            int at = (y * width + x) * 4;
            if (pixels[at] != pixels[start] || pixels[at + 1] != pixels[start + 1] || pixels[at + 2] != pixels[start + 2])
                return false;
        }
        return true;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct RectI { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    struct BitmapInfo
    {
        public uint Size;
        public int Width, Height;
        public ushort Planes, BitCount;
        public uint Compression, SizeImage;
        public int XPelsPerMeter, YPelsPerMeter;
        public uint ClrUsed, ClrImportant;
    }

    [DllImport("user32.dll")] static extern bool GetWindowRect(nint hwnd, out RectI rect);
    [DllImport("user32.dll")] static extern bool GetClientRect(nint hwnd, out RectI rect);
    [DllImport("user32.dll")] static extern bool ClientToScreen(nint hwnd, ref PointI point);
    [DllImport("user32.dll")] static extern bool IsIconic(nint hwnd);
    [DllImport("user32.dll")] static extern nint GetWindowDC(nint hwnd);
    [DllImport("user32.dll")] static extern int ReleaseDC(nint hwnd, nint dc);
    [DllImport("user32.dll")] static extern bool PrintWindow(nint hwnd, nint dc, uint flags);
    [DllImport("gdi32.dll")] static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32.dll")] static extern nint CreateCompatibleBitmap(nint dc, int width, int height);
    [DllImport("gdi32.dll")] static extern nint SelectObject(nint dc, nint item);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(nint item);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(nint dc);
    [DllImport("gdi32.dll")] static extern int GetDIBits(nint dc, nint bitmap, uint start, uint count,
        [Out] byte[] pixels, ref BitmapInfo info, uint usage);
}
