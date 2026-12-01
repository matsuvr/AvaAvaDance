using System.Numerics;
using System.Runtime.InteropServices;

namespace AvaAvaDance.Desktop;

internal static class PixelConversion
{
    // Both formats have the same alpha and green channels. Operate on whole pixels,
    // leaving any unused bytes in the pooled buffer outside the supplied span alone.
    internal static void RgbaToBgra(Span<byte> bytes)
    {
        var pixels = MemoryMarshal.Cast<byte, uint>(bytes);
        int i = 0;
        if (Vector.IsHardwareAccelerated)
        {
            var alphaGreen = new Vector<uint>(0xff00ff00);
            var channel = new Vector<uint>(0xff);
            int end = pixels.Length - Vector<uint>.Count;
            for (; i <= end; i += Vector<uint>.Count)
            {
                var value = new Vector<uint>(pixels.Slice(i));
                ((value & alphaGreen) | ((value & channel) << 16) | ((value >> 16) & channel))
                    .CopyTo(pixels.Slice(i));
            }
        }
        for (; i < pixels.Length; i++)
        {
            uint value = pixels[i];
            pixels[i] = (value & 0xff00ff00) | ((value & 0xff) << 16) | ((value >> 16) & 0xff);
        }
    }
}
