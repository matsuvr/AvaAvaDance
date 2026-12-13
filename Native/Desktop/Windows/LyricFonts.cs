using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace AvaAvaDance.Desktop;

internal static unsafe class LyricFonts
{
    internal static nint ListCallback => (nint)(delegate* unmanaged[Cdecl]<nint>)&ListFonts;
    internal static nint RenderCallback => (nint)(delegate* unmanaged[Cdecl]<char*, char*, int, int, int*, int*, nint>)&Render;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static nint ListFonts()
    {
        try
        {
            var names = Fonts.SystemFontFamilies.Select(f => f.Source).Distinct(StringComparer.OrdinalIgnoreCase)
                .Order(StringComparer.CurrentCultureIgnoreCase);
            return Marshal.StringToCoTaskMemUni(string.Join('\n', names));
        }
        catch (Exception error)
        {
            System.Diagnostics.Trace.WriteLine(error);
            return 0;
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static nint Render(char* family, char* text, int size, int wrap, int* width, int* height)
    {
        try
        {
            var line = new FormattedText(new string(text), CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                new Typeface(new string(family)), size, Brushes.White, 1)
            {
                TextAlignment = TextAlignment.Center,
                MaxTextWidth = Math.Clamp(wrap, 1, 8192),
                MaxTextHeight = 8192,
                Trimming = TextTrimming.None
            };
            int padding = size / 2;
            int w = Math.Min(8192, (int)Math.Ceiling(line.Width) + 2 * padding);
            int h = Math.Min(8192, (int)Math.Ceiling(line.Height) + 2 * padding);
            var visual = new DrawingVisual();
            using (var drawing = visual.RenderOpen())
                drawing.DrawText(line, new Point((w - line.MaxTextWidth) / 2, padding));
            var bitmap = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(visual);
            var pixels = new byte[w * h * 4];
            bitmap.CopyPixels(pixels, w * 4, 0);
            var alpha = (byte*)Marshal.AllocCoTaskMem(w * h);
            for (int i = 0; i < w * h; i++) alpha[i] = pixels[4 * i + 3];
            *width = w;
            *height = h;
            return (nint)alpha;
        }
        catch (Exception error)
        {
            System.Diagnostics.Trace.WriteLine(error);
            return 0;
        }
    }
}
