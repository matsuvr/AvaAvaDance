using System;
using System.Buffers.Binary;
using System.IO;
using System.Runtime.InteropServices;
using Ava.Extensions;

namespace Ava.SurfaceEffects
{
    static class EffectImages
    {
        internal const int MaxBytes = 64 * 1024 * 1024;
        static readonly byte[] PngHeader = { 137, 80, 78, 71, 13, 10, 26, 10, 0, 0, 0, 13, 73, 72, 68, 82 };

        [StructLayout(LayoutKind.Sequential)]
        struct ImageInfo { public uint width, height, depth, mips, format, resourceType, fileFormat; }
        [DllImport("d3dx9_43.dll")]
        static extern int D3DXGetImageInfoFromFileInMemory(byte[] data, int size, out ImageInfo info);

        internal static void Validate(ImageAsset[] images)
        {
            foreach (var image in images ?? Array.Empty<ImageAsset>()) Validate(image);
        }

        internal static void Validate(ImageAsset image)
        {
            var bytes = image?.bytes;
            if (string.IsNullOrEmpty(image?.resource) || bytes == null || bytes.Length == 0 || bytes.Length > MaxBytes ||
                !ReadSize(bytes, out uint width, out uint height, out uint depth) || width == 0 || height == 0 ||
                width > 8192 || height > 8192 || depth > 2048 || (long)width * height * Math.Max(1u, depth) > 32L * 1024 * 1024)
                throw new InvalidDataException("エフェクトの参照画像の形式またはサイズが不正です。");
        }

        static bool ReadSize(byte[] bytes, out uint width, out uint height, out uint depth)
        {
            ReadOnlySpan<byte> data = bytes;
            depth = 1;
            if (data.Length >= 33 && data.StartsWith(PngHeader))
            {
                width = BinaryPrimitives.ReadUInt32BigEndian(data.Slice(16));
                height = BinaryPrimitives.ReadUInt32BigEndian(data.Slice(20));
                return true;
            }
            if (data.Length >= 2 && data[0] == 0xff && data[1] == 0xd8)
                return ReadJpegSize(data.Slice(2), out width, out height);
            width = height = 0;
            DdsHeader.Validate(bytes);
            try
            {
                if (D3DXGetImageInfoFromFileInMemory(bytes, bytes.Length, out var info) < 0) return false;
                width = info.width; height = info.height; depth = info.depth;
                return true;
            }
            catch (DllNotFoundException) { return false; }
        }

        static bool ReadJpegSize(ReadOnlySpan<byte> data, out uint width, out uint height)
        {
            width = height = 0;
            while (data.Length > 1 && data[0] == 0xff)
            {
                data = data.Slice(1);
                int marker = data[0];
                if (marker == 0xff) continue;
                data = data.Slice(1);
                if (marker == 0x01 || (marker >= 0xd0 && marker <= 0xd7)) continue;
                if (marker == 0 || marker == 0xd8 || marker == 0xd9 || marker == 0xda || data.Length < 2) return false;
                int length = BinaryPrimitives.ReadUInt16BigEndian(data);
                if (length < 2 || length > data.Length) return false;
                if (marker >= 0xc0 && marker <= 0xcf && marker != 0xc4 && marker != 0xc8 && marker != 0xcc)
                {
                    if (length < 8 || data[7] == 0 || length != 8 + 3 * data[7]) return false;
                    height = BinaryPrimitives.ReadUInt16BigEndian(data.Slice(3));
                    width = BinaryPrimitives.ReadUInt16BigEndian(data.Slice(5));
                    return true;
                }
                data = data.Slice(length);
            }
            return false;
        }
    }
}
