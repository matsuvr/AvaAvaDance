using System;
using System.Buffers.Binary;

namespace AvaAvaDance.Import
{
    internal readonly struct PackageTexturePixels
    {
        readonly byte[] data;
        readonly int offset, channels;
        readonly bool psd, packed;
        internal readonly int Width, Height;

        PackageTexturePixels(byte[] data, int offset, int channels, int width, int height, bool psd, bool packed)
        {
            this.data = data;
            this.offset = offset;
            this.channels = channels;
            this.psd = psd;
            this.packed = packed;
            Width = width;
            Height = height;
        }

        internal static bool TryRead(UnityPackageReader.PackageAsset asset, out PackageTexturePixels source)
        {
            source = default;
            byte[] data = asset.Data;
            if (data == null || data.Length < 18 || data.LongLength > UnityPackageReader.MaxFileBytes) return false;
            if (asset.HasFile(".tga"))
            {
                if (data[1] != 0 || data[2] is not (2 or 10) || data[16] is not (24 or 32) || (data[17] & 0xc0) != 0) return false;
                int width = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(12));
                int height = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(14));
                int start = 18 + data[0], channels = data[16] / 8;
                bool rle = data[2] == 10;
                if (!ValidSize(width, height) || data.Length - start < (rle ? 1 + channels : width * height * channels)) return false;
                source = new PackageTexturePixels(data, start, channels, width, height, false, rle);
                return true;
            }
            if (!asset.HasFile(".psd") || data.Length < 40 ||
                BinaryPrimitives.ReadUInt32BigEndian(data) != 0x38425053 || UInt16(data, 4) != 1 ||
                UInt16(data, 22) != 8 || UInt16(data, 24) != 3) return false;
            int planes = UInt16(data, 12);
            int h = BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(14));
            int w = BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(18));
            if (planes is not (3 or 4) || !ValidSize(w, h)) return false;
            int pos = 26;
            for (int section = 0; section < 3; section++)
            {
                if (data.Length - pos < 4) return false;
                int length = BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(pos));
                pos += 4;
                if (length < 0 || length > data.Length - pos) return false;
                pos += length;
            }
            if (data.Length - pos < 2) return false;
            int compression = UInt16(data, pos);
            pos += 2;
            if (compression > 1 || data.Length - pos < planes * h * (compression == 1 ? 2 : w)) return false;
            source = new PackageTexturePixels(data, pos, planes, w, h, true, compression == 1);
            return true;
        }

        static int UInt16(byte[] bytes, int offset) => BinaryPrimitives.ReadUInt16BigEndian(bytes.AsSpan(offset));
        static bool ValidSize(int width, int height) => width > 0 && width <= 4096 && height > 0 && height <= 4096;

        internal bool Decode(byte[] rgba)
        {
            if (data == null || rgba.Length < Width * Height * 4) return false;
            if (psd) return DecodeComposite(rgba);
            int pos = offset, remaining = 0;
            bool repeat = false;
            for (int y = 0; y < Height; y++)
            {
                int row = ((data[17] & 32) == 0 ? y : Height - 1 - y) * Width;
                for (int x = 0; x < Width; x++)
                {
                    if (packed && remaining == 0)
                    {
                        if (pos == data.Length) return false;
                        int header = data[pos++];
                        remaining = (header & 127) + 1;
                        repeat = (header & 128) != 0;
                        if (remaining > Width * (Height - y) - x || data.Length - pos < (repeat ? 1 : remaining) * channels)
                            return false;
                    }
                    int dest = (row + ((data[17] & 16) == 0 ? x : Width - 1 - x)) * 4;
                    rgba[dest] = data[pos + 2];
                    rgba[dest + 1] = data[pos + 1];
                    rgba[dest + 2] = data[pos];
                    rgba[dest + 3] = channels == 4 ? data[pos + 3] : (byte)255;
                    if (packed) remaining--;
                    if (!repeat || remaining == 0) pos += channels;
                }
            }
            return true;
        }

        bool DecodeComposite(byte[] rgba)
        {
            int pos = packed ? offset + channels * Height * 2 : offset;
            var line = new byte[Width];
            for (int channel = 0; channel < channels; channel++)
            {
                for (int y = 0; y < Height; y++)
                {
                    if (packed)
                    {
                        int count = UInt16(data, offset + (channel * Height + y) * 2);
                        if (count > data.Length - pos || !UnpackRow(data.AsSpan(pos, count), line)) return false;
                        pos += count;
                    }
                    else
                    {
                        Buffer.BlockCopy(data, pos, line, 0, Width);
                        pos += Width;
                    }
                    int dest = (Height - y - 1) * Width * 4 + channel;
                    for (int x = 0; x < Width; x++, dest += 4) rgba[dest] = line[x];
                }
            }
            if (channels == 3)
                for (int i = 3; i < Width * Height * 4; i += 4) rgba[i] = 255;
            return true;
        }

        static bool UnpackRow(ReadOnlySpan<byte> input, Span<byte> row)
        {
            while (!input.IsEmpty)
            {
                int header = input[0];
                input = input.Slice(1);
                if (header == 128) continue;
                int count = header < 128 ? header + 1 : 257 - header;
                if (count > row.Length || input.IsEmpty) return false;
                if (header < 128)
                {
                    if (count > input.Length) return false;
                    input.Slice(0, count).CopyTo(row);
                    input = input.Slice(count);
                }
                else
                {
                    row.Slice(0, count).Fill(input[0]);
                    input = input.Slice(1);
                }
                row = row.Slice(count);
            }
            return row.IsEmpty;
        }
    }
}
