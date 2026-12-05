using System;
using System.Buffers.Binary;
using System.IO;

namespace Ava.Extensions
{
    public static class DdsHeader
    {
        public static void Validate(byte[] data)
        {
            if (data == null || data.Length < 4 || Read(data, 0) != 0x20534444) return;
            if (data.Length <= 128 || Read(data, 4) != 124 || Read(data, 76) != 32) throw Invalid();
            uint flags = Read(data, 8), height = Read(data, 12), width = Read(data, 16), caps = Read(data, 112);
            uint depth = ((flags & 0x800000) != 0 || (caps & 0x200000) != 0) ? Read(data, 24) : 1;
            uint mipmaps = (flags & 0x20000) != 0 ? Read(data, 28) : 1;
            uint layers = (caps & 0x200) != 0 ? 6u : 1u;
            if ((Read(data, 80) & 4) != 0 && Read(data, 84) == 0x30315844)
            {
                if (data.Length <= 148) throw Invalid();
                uint arraySize = Read(data, 140);
                if (arraySize == 0 || arraySize > 2048) throw Invalid();
                layers = (Read(data, 136) & 4) != 0 ? arraySize * 6 : arraySize;
            }
            if (width == 0 || width > 8192 || height == 0 || height > 8192 || depth == 0 || depth > 2048 ||
                mipmaps == 0 || mipmaps > 14 || (long)width * height * depth * layers > 32L * 1024 * 1024)
                throw Invalid();
        }

        static uint Read(byte[] data, int offset) => BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(offset));
        static InvalidDataException Invalid() => new InvalidDataException("DDS のヘッダーまたは画像寸法が不正です。");
    }
}
