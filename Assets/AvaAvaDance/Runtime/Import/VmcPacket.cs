using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace AvaAvaDance.Import
{
    internal enum VmcChannel { Root, Bone, Expression, ApplyExpressions }

    internal struct VmcMessage
    {
        internal VmcChannel Channel;
        internal string Name;
        internal Vector3 Position;
        internal Quaternion Rotation;
        internal float Weight;
    }

    internal static class VmcPacket
    {
        internal static bool Read(byte[] bytes, int length, List<VmcMessage> messages)
        {
            messages.Clear();
            return Element(bytes, 0, length, 0, messages);
        }

        static bool Element(byte[] bytes, int at, int end, int depth, List<VmcMessage> messages)
        {
            if (depth > 16 || (end - at) % 4 != 0 || !ReadString(bytes, ref at, end, out string address))
                return false;
            if (address == "#bundle")
            {
                if (end - at < 8) return false;
                at += 8;
                while (at < end)
                {
                    if (end - at < 4) return false;
                    int size = Int32(bytes, at);
                    at += 4;
                    if (size <= 0 || size > end - at || !Element(bytes, at, at + size, depth + 1, messages))
                        return false;
                    at += size;
                }
                return true;
            }

            var message = new VmcMessage();
            switch (address)
            {
                case "/VMC/Ext/Root/Pos": message.Channel = VmcChannel.Root; break;
                case "/VMC/Ext/Bone/Pos": message.Channel = VmcChannel.Bone; break;
                case "/VMC/Ext/Blend/Val": message.Channel = VmcChannel.Expression; break;
                case "/VMC/Ext/Blend/Apply": message.Channel = VmcChannel.ApplyExpressions; break;
                default: return address.StartsWith("/", StringComparison.Ordinal);
            }
            if (!ReadString(bytes, ref at, end, out string types)) return false;
            if (message.Channel == VmcChannel.ApplyExpressions)
            {
                if (types != "," || at != end) return false;
            }
            else
            {
                if (!ReadString(bytes, ref at, end, out message.Name)) return false;
                if (message.Channel == VmcChannel.Expression)
                {
                    if (types != ",sf" || end - at != 4) return false;
                    message.Weight = Float(bytes, at);
                    if (!float.IsFinite(message.Weight)) return false;
                }
                else
                {
                    bool extended = message.Channel == VmcChannel.Root && types == ",sfffffffffffff";
                    if ((!extended && types != ",sfffffff") || end - at != (extended ? 52 : 28)) return false;
                    message.Position = new Vector3(Float(bytes, at), Float(bytes, at + 4), Float(bytes, at + 8));
                    var q = new Quaternion(Float(bytes, at + 12), Float(bytes, at + 16), Float(bytes, at + 20), Float(bytes, at + 24));
                    float norm = Quaternion.Dot(q, q);
                    if (!float.IsFinite(message.Position.sqrMagnitude) || !float.IsFinite(norm) || norm < 1e-10f) return false;
                    message.Rotation = q.normalized;
                }
            }
            messages.Add(message);
            return true;
        }

        static int Int32(byte[] bytes, int at) =>
            bytes[at] << 24 | bytes[at + 1] << 16 | bytes[at + 2] << 8 | bytes[at + 3];

        static float Float(byte[] bytes, int at) => BitConverter.Int32BitsToSingle(Int32(bytes, at));

        static bool ReadString(byte[] bytes, ref int at, int end, out string value)
        {
            value = null;
            int zero = Array.IndexOf(bytes, (byte)0, at, end - at);
            if (zero < 0) return false;
            int next = (zero + 4) & ~3;
            if (next > end) return false;
            for (int i = zero + 1; i < next; i++)
                if (bytes[i] != 0) return false;
            value = Encoding.UTF8.GetString(bytes, at, zero - at);
            at = next;
            return true;
        }
    }
}
