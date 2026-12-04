using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Threading;

namespace AvaAvaDance.Import
{
    internal sealed class VmcReceiver : IDisposable
    {
        internal readonly struct Key
        {
            internal readonly int Frame;
            internal readonly VmcMessage Value;
            internal Key(int frame, VmcMessage value) { Frame = frame; Value = value; }
        }

        readonly Dictionary<string, int> bones, expressions;
        readonly int root, fps, maxFrame, maxKeys;
        readonly Dictionary<int, VmcMessage> pending = new();
        readonly Socket socket;
        readonly Thread worker;
        internal readonly List<Key>[] Tracks;
        long firstTick;
        volatile bool stopping;
        int count;

        internal int KeyCount => Volatile.Read(ref count);
        internal int ElapsedFrames => FrameAt(Stopwatch.GetTimestamp());
        internal int LastFrame { get; private set; }
        internal bool Limited { get; private set; }
        internal string Error { get; private set; }
        internal bool Finished => !worker.IsAlive;

        internal VmcReceiver(int port, int trackCount, int root, Dictionary<string, int> bones,
            Dictionary<string, int> expressions, int fps, int maxFrame, int maxKeys)
        {
            this.root = root; this.bones = bones; this.expressions = expressions;
            this.fps = fps; this.maxFrame = maxFrame; this.maxKeys = maxKeys;
            Tracks = new List<Key>[trackCount];
            socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
            try
            {
                socket.ExclusiveAddressUse = true;
                socket.ReceiveBufferSize = 1024 * 1024;
                socket.Bind(new IPEndPoint(IPAddress.Loopback, port));
                worker = new Thread(Receive) { Name = "VMC capture", IsBackground = true };
                worker.Start();
            }
            catch { socket.Dispose(); throw; }
        }

        int FrameAt(long tick)
        {
            long origin = Volatile.Read(ref firstTick);
            return origin == 0 ? 0 : (int)Math.Min(maxFrame + 1L, Math.Max(0, tick - origin) * fps / Stopwatch.Frequency);
        }

        void Receive()
        {
            var bytes = new byte[65536];
            var messages = new List<VmcMessage>();
            try
            {
                while (!stopping)
                {
                    if (!socket.Poll(50000, SelectMode.SelectRead)) continue;
                    int length = socket.Receive(bytes);
                    long tick = Stopwatch.GetTimestamp();
                    if (stopping) break;
                    if (!VmcPacket.Read(bytes, length, messages)) continue;
                    int frame = FrameAt(tick);
                    if (frame > maxFrame) { Limited = true; LastFrame = maxFrame; break; }
                    foreach (var message in messages)
                    {
                        switch (message.Channel)
                        {
                            case VmcChannel.Root:
                                if (root >= 0) Record(root, message, frame, tick);
                                break;
                            case VmcChannel.Bone:
                                if (bones.TryGetValue(message.Name, out int bone)) Record(bone, message, frame, tick);
                                break;
                            case VmcChannel.Expression:
                                if (expressions.TryGetValue(message.Name, out int expression)) pending[expression] = message;
                                break;
                            case VmcChannel.ApplyExpressions:
                                foreach (var pair in pending) Record(pair.Key, pair.Value, frame, tick);
                                pending.Clear();
                                break;
                        }
                    }
                    if (count > maxKeys)
                    {
                        foreach (var keys in Tracks)
                            if (keys != null && keys.Count > 0 && keys[^1].Frame == frame)
                            { keys.RemoveAt(keys.Count - 1); count--; }
                        Limited = true; LastFrame = Math.Max(0, frame - 1); break;
                    }
                }
            }
            catch (SocketException ex) { Error = ex.Message; }
            finally { socket.Dispose(); }
        }

        void Record(int channel, VmcMessage value, int frame, long tick)
        {
            if (firstTick == 0) Volatile.Write(ref firstTick, tick);
            LastFrame = frame;
            var keys = Tracks[channel] ??= new List<Key>();
            value.Name = null;
            var key = new Key(frame, value);
            if (keys.Count > 0 && keys[^1].Frame == frame) keys[^1] = key;
            else
            {
                if (keys.Count >= 3 && SamePose(keys[^3].Value, keys[^2].Value) && SamePose(keys[^2].Value, keys[^1].Value))
                { keys.RemoveAt(keys.Count - 2); count--; }
                keys.Add(key); count++;
            }
        }

        static bool SamePose(VmcMessage left, VmcMessage right) => left.Weight == right.Weight &&
            left.Position.Equals(right.Position) && left.Rotation.Equals(right.Rotation);

        public void Dispose()
        {
            if (stopping) return;
            long end = Stopwatch.GetTimestamp();
            stopping = true;
            worker.Join();
            if (!Limited) LastFrame = Math.Max(LastFrame, Math.Min(maxFrame, FrameAt(end)));
        }
    }
}
