using System;
using System.Buffers.Binary;
using System.IO;

namespace Ava.Effekseer
{
    static class EffectFile
    {
        const uint Effect = 0x45464b53, Container = 0x454b4645, RuntimeChunk = 0x5f4e4942;
        const int MaxEffectBytes = 64 * 1024 * 1024;
        const int Version16Alpha1 = 1600, Version16Alpha8 = 1607, Version18 = 1810;

        static InvalidDataException Invalid() => new InvalidDataException("Effekseer のヘッダーまたは依存ファイル一覧が不正です。");

        internal static void Validate(byte[] source)
        {
            if (source == null || source.Length < 8 || source.Length > MaxEffectBytes) throw Invalid();
            ReadOnlySpan<byte> data = source;
            uint marker = TakeUInt(ref data);
            if (marker == Container)
            {
                TakeUInt(ref data);
                data = FindRuntime(data);
                marker = TakeUInt(ref data);
            }
            if (marker != Effect) throw Invalid();
            uint version = TakeUInt(ref data);
            if (version > Version18) throw Invalid();

            ReadPaths(ref data);
            if (version >= 9) { ReadPaths(ref data); ReadPaths(ref data); }
            if (version >= 1) ReadPaths(ref data);
            if (version >= 6) ReadPaths(ref data);
            if (version >= 15) ReadPaths(ref data);
            if (version >= Version16Alpha8) ReadPaths(ref data);
            else if (version >= Version16Alpha1)
            {
                Skip(ref data, Count(ref data) * 4);
                uint equations = Count(ref data);
                for (int i = 0; i < equations; i++) Skip(ref data, TakeUInt(ref data));
                ReadPaths(ref data);
            }
        }

        static ReadOnlySpan<byte> FindRuntime(ReadOnlySpan<byte> data)
        {
            while (!data.IsEmpty)
            {
                uint kind = TakeUInt(ref data), length = TakeUInt(ref data);
                if (length > data.Length) throw Invalid();
                if (kind == RuntimeChunk) return data.Slice(0, (int)length);
                Skip(ref data, length);
            }
            throw Invalid();
        }

        static uint TakeUInt(ref ReadOnlySpan<byte> data)
        {
            if (data.Length < 4) throw Invalid();
            uint value = BinaryPrimitives.ReadUInt32LittleEndian(data);
            data = data.Slice(4);
            return value;
        }

        static uint Count(ref ReadOnlySpan<byte> data)
        {
            uint count = TakeUInt(ref data);
            if (count > 1024) throw Invalid();
            return count;
        }

        static void Skip(ref ReadOnlySpan<byte> data, uint count)
        {
            if (count > data.Length) throw Invalid();
            data = data.Slice((int)count);
        }

        static void ReadPaths(ref ReadOnlySpan<byte> data)
        {
            uint count = Count(ref data);
            for (int i = 0; i < count; i++)
            {
                int length = (int)Count(ref data) * 2;
                if (length == 0 || length > data.Length || data[length - 2] != 0 || data[length - 1] != 0)
                    throw Invalid();
                Skip(ref data, (uint)length);
            }
        }
    }
}
