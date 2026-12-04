using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace AvaAvaDance.Import
{
    internal static class PoseVideoReader
    {
        const int FirstVideo = -4;
        const long Clock = TimeSpan.TicksPerSecond;
        const long TimestampRoundingTicks = 2;
        static readonly Guid EnableProcessing = new Guid("fb394f3d-ccf1-42ee-bbb3-f9b845d5681d");
        static readonly Guid MajorType = new Guid("48eba18e-f8c9-4687-bf11-0a74c9f96a8f");
        static readonly Guid Subtype = new Guid("f7e34c9a-42e8-4714-b74b-cb29d72c35e5");
        static readonly Guid Video = new Guid("73646976-0000-0010-8000-00aa00389b71");
        static readonly Guid Rgb32 = new Guid("00000016-0000-0010-8000-00aa00389b71");
        static readonly Guid FrameSize = new Guid("1652c33d-d6b2-4012-b834-72030849a37d");
        static readonly Guid FrameRate = new Guid("c459a2e8-3d2c-4e44-b132-fee5156c7bb0");
        static readonly Guid DefaultStride = new Guid("644b4e48-1e02-4516-b0eb-c01ca9d49ac6");
        static readonly Guid Rotation = new Guid("c380465d-2271-428c-9b83-ecea3b4a85c1");
        static readonly Guid Buffer2D = new Guid("7dc9d5f9-9ed9-44ec-9bbf-0600bb589fbb");

        [DllImport("ole32")] static extern int CoInitializeEx(IntPtr reserved, uint apartment);
        [DllImport("ole32")] static extern void CoUninitialize();
        [DllImport("mfplat")] static extern int MFStartup(uint version, uint flags);
        [DllImport("mfplat")] static extern int MFShutdown();
        [DllImport("mfplat")] static extern int MFCreateAttributes(out IntPtr attributes, uint initialSize);
        [DllImport("mfplat")] static extern int MFCreateMediaType(out IntPtr type);
        [DllImport("mfreadwrite", CharSet = CharSet.Unicode, ExactSpelling = true)]
        static extern int MFCreateSourceReaderFromURL(string path, IntPtr attributes, out IntPtr reader);

        delegate int SetInteger(IntPtr attributes, in Guid key, int value);
        delegate int SetGuid(IntPtr attributes, in Guid key, in Guid value);
        delegate int GetInteger(IntPtr attributes, in Guid key, out int value);
        delegate int GetPacked(IntPtr attributes, in Guid key, out ulong value);
        delegate int GetGuid(IntPtr attributes, in Guid key, out Guid value);
        delegate int SelectStream(IntPtr reader, int stream, int selected);
        delegate int SetFormat(IntPtr reader, int stream, IntPtr reserved, IntPtr type);
        delegate int GetFormat(IntPtr reader, int stream, out IntPtr type);
        delegate int ReadSample(IntPtr reader, int stream, int options, out int index, out int flags, out long time, out IntPtr sample);
        delegate int GetDuration(IntPtr sample, out long duration);
        delegate int GetBuffer(IntPtr sample, out IntPtr buffer);
        delegate int LockRows(IntPtr buffer, out IntPtr top, out int stride);
        delegate int LockBytes(IntPtr buffer, out IntPtr start, out int capacity, out int length);
        delegate int Unlock(IntPtr buffer);

        static T Method<T>(IntPtr obj, int slot) where T : Delegate =>
            Marshal.GetDelegateForFunctionPointer<T>(Marshal.ReadIntPtr(Marshal.ReadIntPtr(obj), slot * IntPtr.Size));

        static void Release(ref IntPtr ptr)
        {
            if (ptr != IntPtr.Zero) Marshal.Release(ptr);
            ptr = IntPtr.Zero;
        }

        /// <summary>Supplies a top-down BGRX image, dimensions, its range of 30 fps output frames, and its source presentation time in seconds.</summary>
        internal static void Read(string path, int maximumFrames, CancellationToken token, Action<byte[], int, int, int, int, double> consume)
        {
            token.ThrowIfCancellationRequested();
            Marshal.ThrowExceptionForHR(CoInitializeEx(IntPtr.Zero, 0));
            try {
                Marshal.ThrowExceptionForHR(MFStartup(0x20070, 0));
                try { Decode(path, maximumFrames, token, consume); }
                finally { MFShutdown(); }
            } finally { CoUninitialize(); }
        }

        static void Decode(string path, int maximumFrames, CancellationToken token, Action<byte[], int, int, int, int, double> consume)
        {
            IntPtr attributes = IntPtr.Zero, reader = IntPtr.Zero, type = IntPtr.Zero;
            IntPtr previous = IntPtr.Zero, current = IntPtr.Zero;
            int nextFrame = 0;
            long origin = 0, previousTime = 0, previousInterval = 0;
            byte[] pixels = null, rotated = null;
            try {
                Marshal.ThrowExceptionForHR(MFCreateAttributes(out attributes, 1));
                Marshal.ThrowExceptionForHR(Method<SetInteger>(attributes, 21)(attributes, EnableProcessing, 1));
                Marshal.ThrowExceptionForHR(MFCreateSourceReaderFromURL(Path.GetFullPath(path), attributes, out reader));
                var select = Method<SelectStream>(reader, 4);
                Marshal.ThrowExceptionForHR(select(reader, -2, 0));
                Marshal.ThrowExceptionForHR(select(reader, FirstVideo, 1));
                Marshal.ThrowExceptionForHR(MFCreateMediaType(out type));
                var set = Method<SetGuid>(type, 24);
                Marshal.ThrowExceptionForHR(set(type, MajorType, Video));
                Marshal.ThrowExceptionForHR(set(type, Subtype, Rgb32));
                Marshal.ThrowExceptionForHR(Method<SetFormat>(reader, 7)(reader, FirstVideo, IntPtr.Zero, type));
                var format = GetVideoFormat(reader);
                var previousFormat = format;
                var read = Method<ReadSample>(reader, 9);

                void EmitUntil(long endTime)
                {
                    long elapsed = checked(endTime - origin);
                    long end = elapsed == 0 ? 0 : Math.Max(1, checked(((elapsed - TimestampRoundingTicks) * 30 + Clock - 1) / Clock));
                    if (end > maximumFrames) throw new InvalidDataException("動画が編集可能なフレーム数を超えています。");
                    int count = (int)end - nextFrame;
                    if (count <= 0) return;
                    CopyPixels(previous, previousFormat.width, previousFormat.height, previousFormat.stride, ref pixels);
                    token.ThrowIfCancellationRequested();
                    int width = previousFormat.width, height = previousFormat.height;
                    double seconds = checked(previousTime - origin) / (double)Clock;
                    if (previousFormat.rotation == 0) consume(pixels, width, height, nextFrame, count, seconds);
                    else {
                        Rotate(pixels, ref rotated, width, height, previousFormat.rotation);
                        bool swap = previousFormat.rotation != 180;
                        consume(rotated, swap ? height : width, swap ? width : height, nextFrame, count, seconds);
                    }
                    token.ThrowIfCancellationRequested();
                    nextFrame += count;
                }

                while (true) {
                    token.ThrowIfCancellationRequested();
                    Marshal.ThrowExceptionForHR(read(reader, FirstVideo, 0, out _, out int flags, out long time, out current));
                    if ((flags & 1) != 0) throw new InvalidDataException("動画フレームをデコードできません。");
                    if ((flags & 0x20) != 0) format = GetVideoFormat(reader);
                    if (current != IntPtr.Zero) {
                        if (previous == IntPtr.Zero) origin = time;
                        else {
                            if (time < previousTime) throw new InvalidDataException("動画の表示時刻が逆転しています。");
                            EmitUntil(time);
                            if (time > previousTime) previousInterval = checked(time - previousTime);
                            Release(ref previous);
                        }
                        previous = current;
                        current = IntPtr.Zero;
                        previousTime = time;
                        previousFormat = format;
                    }
                    if ((flags & 2) != 0) break;
                }
                if (previous == IntPtr.Zero) throw new InvalidDataException("動画に画像がありません。");
                token.ThrowIfCancellationRequested();
                if (Method<GetDuration>(previous, 37)(previous, out long duration) < 0 || duration <= 0)
                    duration = previousInterval > 0 ? previousInterval : previousFormat.frameDuration;
                if (duration <= 0) throw new InvalidDataException("動画の最終フレームの長さを取得できません。");
                EmitUntil(checked(previousTime + duration));
            } catch (COMException ex) {
                throw new InvalidDataException($"動画の読込に失敗しました（編集フレーム {nextFrame}、0x{ex.ErrorCode:X8}）。", ex);
            } finally {
                Release(ref current);
                Release(ref previous);
                Release(ref type);
                Release(ref reader);
                Release(ref attributes);
            }
        }

        static (int width, int height, int stride, int rotation, long frameDuration) GetVideoFormat(IntPtr reader)
        {
            IntPtr type = IntPtr.Zero;
            try {
                Marshal.ThrowExceptionForHR(Method<GetFormat>(reader, 6)(reader, FirstVideo, out type));
                Marshal.ThrowExceptionForHR(Method<GetGuid>(type, 10)(type, Subtype, out Guid subtype));
                if (subtype != Rgb32) throw new InvalidDataException("動画を RGB32 に変換できません。");
                var get = Method<GetPacked>(type, 8);
                Marshal.ThrowExceptionForHR(get(type, FrameSize, out ulong size));
                int width = (int)(size >> 32), height = (int)(uint)size;
                if (width <= 0 || height <= 0 || (long)width * height > 67108864)
                    throw new InvalidDataException("動画の画像サイズが範囲外です。");
                var getInteger = Method<GetInteger>(type, 7);
                if (getInteger(type, DefaultStride, out int stride) < 0) stride = -width * 4;
                if (getInteger(type, Rotation, out int rotation) < 0) rotation = 0;
                if (rotation != 0 && rotation != 90 && rotation != 180 && rotation != 270)
                    throw new InvalidDataException("動画の回転角度が不正です。");
                long frameDuration = 0;
                if (get(type, FrameRate, out ulong rate) >= 0 && rate >> 32 != 0)
                    frameDuration = (long)Math.Round(Clock * (double)(uint)rate / (rate >> 32));
                return (width, height, stride, rotation, frameDuration);
            } finally { Release(ref type); }
        }

        static void Rotate(byte[] pixels, ref byte[] rotated, int width, int height, int rotation)
        {
            if (rotated == null || rotated.Length != pixels.Length) rotated = new byte[pixels.Length];
            var source = MemoryMarshal.Cast<byte, uint>(pixels.AsSpan());
            var output = MemoryMarshal.Cast<byte, uint>(rotated.AsSpan());
            if (rotation == 180) {
                for (int i = 0; i < source.Length; i++) output[source.Length - 1 - i] = source[i];
                return;
            }
            int step = rotation == 90 ? height : -height;
            for (int y = 0; y < height; y++) {
                int dest = rotation == 90 ? height - 1 - y : (width - 1) * height + y;
                for (int x = 0; x < width; x++, dest += step) output[dest] = source[y * width + x];
            }
        }

        static void CopyPixels(IntPtr sample, int width, int height, int defaultStride, ref byte[] pixels)
        {
            int rowSize = checked(width * 4);
            IntPtr buffer = IntPtr.Zero, rows = IntPtr.Zero;
            try {
                Marshal.ThrowExceptionForHR(Method<GetBuffer>(sample, 41)(sample, out buffer));
                var id = Buffer2D;
                bool is2D = Marshal.QueryInterface(buffer, ref id, out rows) >= 0;
                IntPtr top;
                int stride;
                if (is2D) Marshal.ThrowExceptionForHR(Method<LockRows>(rows, 3)(rows, out top, out stride));
                else {
                    Marshal.ThrowExceptionForHR(Method<LockBytes>(buffer, 3)(buffer, out top, out _, out int length));
                    stride = defaultStride;
                    try {
                        long span = Math.Abs((long)stride) * (height - 1);
                        if (span + rowSize > length) throw new InvalidDataException("動画の画像バッファーが短すぎます。");
                        if (stride < 0) top = IntPtr.Add(top, checked((int)span));
                    } catch {
                        Method<Unlock>(buffer, 4)(buffer);
                        throw;
                    }
                }
                IntPtr locked = is2D ? rows : buffer;
                try {
                    if (Math.Abs((long)stride) < rowSize) throw new InvalidDataException("動画の行サイズが不正です。");
                    if (pixels == null || pixels.Length != rowSize * height) pixels = new byte[checked(rowSize * height)];
                    if (stride == rowSize) Marshal.Copy(top, pixels, 0, pixels.Length);
                    else for (int row = 0; row < height; row++)
                        Marshal.Copy(IntPtr.Add(top, checked(row * stride)), pixels, row * rowSize, rowSize);
                } finally { Marshal.ThrowExceptionForHR(Method<Unlock>(locked, 4)(locked)); }
            } finally {
                Release(ref rows);
                Release(ref buffer);
            }
        }
    }
}
