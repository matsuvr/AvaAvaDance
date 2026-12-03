using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;

namespace AvaAvaDance.Inbetween
{
    internal static class MotionBricksDirectMl
    {
        const string Axis = "ava_inbetween_batch_axis";
        static readonly HashSet<string> RotationProducts = new HashSet<string>
            { "/MatMul", "/MatMul_1", "/MatMul_2", "/MatMul_3" };

        readonly struct Field
        {
            internal readonly int Number;
            internal readonly long Start, Data, End;
            internal Field(int number, long start, long data, long end)
            { Number = number; Start = start; Data = data; End = end; }
        }

        /// <summary>Rewrites four rank-five MatMul nodes in the pinned SOMA graph for DirectML's rank-four limit.</summary>
        internal static void Rewrite(Stream source, Stream output, CancellationToken token)
        {
            Field graph = default;
            foreach (var field in Fields(source, 0, source.Length))
                if (field.Number == 7) { graph = field; break; }
            if (graph.End == 0) throw new InvalidDataException("MotionBricks ONNX graph is missing.");
            var changes = new List<(long start, long end, byte[] bytes)>();
            foreach (var field in Fields(source, graph.Data, graph.End))
            {
                if (field.Number != 1) continue;
                string name = null, op = null, target = null;
                var inputs = new List<string>(2);
                foreach (var part in Fields(source, field.Data, field.End))
                {
                    switch (part.Number)
                    {
                        case 1: inputs.Add(ReadString(source, part)); break;
                        case 2: target = ReadString(source, part); break;
                        case 3: name = ReadString(source, part); break;
                        case 4: op = ReadString(source, part); break;
                    }
                }
                if (op != "MatMul" || !RotationProducts.Contains(name)) continue;
                if (inputs.Count != 2 || target == null) throw new InvalidDataException("MotionBricks MatMul interface changed.");
                using var bytes = new MemoryStream();
                string tag = "ava_inbetween" + name;
                Node(bytes, "Squeeze", tag + "_a", inputs[0], Axis);
                Node(bytes, "Squeeze", tag + "_b", inputs[1], Axis);
                Node(bytes, "MatMul", tag + "_product", tag + "_a", tag + "_b");
                Node(bytes, "Unsqueeze", target, tag + "_product", Axis);
                changes.Add((field.Start, field.End, bytes.ToArray()));
            }
            if (changes.Count != RotationProducts.Count) throw new InvalidDataException("MotionBricks MatMul targets changed.");
            using var axis = new MemoryStream();
            Integer(axis, 1, 1);
            Integer(axis, 2, 7);
            Integer(axis, 7, 0);
            String(axis, 8, Axis);
            using var initializer = new MemoryStream();
            Bytes(initializer, 5, axis.ToArray());
            changes.Add((graph.End, graph.End, initializer.ToArray()));

            long length = graph.End - graph.Data;
            foreach (var change in changes) length += change.bytes.Length - (change.end - change.start);
            var buffer = new byte[1024 * 1024];
            source.Position = 0;
            Copy(graph.Start);
            Varint(output, (7 << 3) | 2);
            Varint(output, length);
            source.Position = graph.Data;
            foreach (var change in changes)
            {
                Copy(change.start);
                output.Write(change.bytes, 0, change.bytes.Length);
                source.Position = change.end;
            }
            Copy(source.Length);

            void Copy(long end)
            {
                while (source.Position < end)
                {
                    token.ThrowIfCancellationRequested();
                    int count = source.Read(buffer, 0, (int)Math.Min(buffer.Length, end - source.Position));
                    if (count == 0) throw new EndOfStreamException();
                    output.Write(buffer, 0, count);
                }
            }
        }

        static IEnumerable<Field> Fields(Stream source, long start, long end)
        {
            while (start < end)
            {
                source.Position = start;
                long key = Varint(source), data = source.Position, next;
                switch (key & 7)
                {
                    case 0: Varint(source); next = source.Position; break;
                    case 1: next = data + 8; break;
                    case 2:
                        long length = Varint(source);
                        data = source.Position;
                        next = data + length;
                        break;
                    case 5: next = data + 4; break;
                    default: throw new InvalidDataException("Invalid ONNX protobuf field.");
                }
                if (next < data || next > end) throw new InvalidDataException("Invalid ONNX protobuf length.");
                yield return new Field((int)(key >> 3), start, data, next);
                start = next;
            }
        }

        static long Varint(Stream stream)
        {
            long result = 0;
            for (int shift = 0; shift < 64; shift += 7)
            {
                int value = stream.ReadByte();
                if (value < 0) throw new EndOfStreamException();
                result |= (long)(value & 127) << shift;
                if (value < 128) return result;
            }
            throw new InvalidDataException("Invalid ONNX protobuf varint.");
        }

        static void Varint(Stream stream, long value)
        {
            while (value >= 128)
            {
                stream.WriteByte((byte)((value & 127) | 128));
                value >>= 7;
            }
            stream.WriteByte((byte)value);
        }

        static string ReadString(Stream source, Field field)
        {
            var bytes = new byte[checked((int)(field.End - field.Data))];
            source.Position = field.Data;
            for (int offset = 0; offset < bytes.Length;)
            {
                int count = source.Read(bytes, offset, bytes.Length - offset);
                if (count == 0) throw new EndOfStreamException();
                offset += count;
            }
            return Encoding.UTF8.GetString(bytes);
        }

        static void Node(Stream graph, string op, string output, params string[] inputs)
        {
            using var node = new MemoryStream();
            foreach (string input in inputs) String(node, 1, input);
            String(node, 2, output);
            String(node, 3, output + "_" + op);
            String(node, 4, op);
            Bytes(graph, 1, node.ToArray());
        }

        static void Integer(Stream output, int field, int value)
        {
            Varint(output, field << 3);
            Varint(output, value);
        }

        static void String(Stream output, int field, string value) => Bytes(output, field, Encoding.UTF8.GetBytes(value));

        static void Bytes(Stream output, int field, byte[] bytes)
        {
            Varint(output, (field << 3) | 2);
            Varint(output, bytes.Length);
            output.Write(bytes, 0, bytes.Length);
        }
    }
}
