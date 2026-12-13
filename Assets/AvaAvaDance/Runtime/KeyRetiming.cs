using System;
using System.Collections.Generic;
using System.Linq;

namespace AvaAvaDance
{
    internal readonly struct RippleRange
    {
        internal readonly int Start, Duration, Limit;
        internal int Resume => Start + Duration;

        internal RippleRange(int start, int duration, int limit)
        {
            if (start < 0 || duration < 1 || (long)start + duration - 1 > limit)
                throw new ArgumentOutOfRangeException(nameof(duration), "挿入区間がフレームの上限を超えます。");
            Start = start;
            Duration = duration;
            Limit = limit;
        }

        internal int Shift(int frame)
        {
            if (frame < Start) return frame;
            if ((long)frame + Duration > Limit)
                throw new ArgumentOutOfRangeException(nameof(frame), "挿入すると後続のデータがフレームの上限を超えます。");
            return frame + Duration;
        }
    }

    internal static class KeyRetiming
    {
        internal readonly struct Change<T>
        {
            internal readonly int Frame;
            internal readonly bool HasBefore, HasAfter;
            internal readonly T Before, After;
            internal Change(int frame, bool hasBefore, T before, bool hasAfter, T after)
            { Frame = frame; HasBefore = hasBefore; Before = before; HasAfter = hasAfter; After = after; }
        }

        internal sealed class Plan<T>
        {
            internal readonly Change<T>[] Changes;
            internal readonly int[] Destinations;
            readonly int[] sources;
            readonly int origin;
            readonly double factor;
            readonly bool preserveFrameZero;
            internal readonly int InputCount, MergedCount, OverwrittenCount;
            internal Plan(Change<T>[] changes, int[] destinations, int[] sources, int overwrittenCount,
                int origin, double factor, bool preserveFrameZero)
            {
                Changes = changes; Destinations = destinations; InputCount = sources.Length;
                MergedCount = sources.Length - destinations.Length; OverwrittenCount = overwrittenCount;
                this.sources = sources; this.origin = origin; this.factor = factor; this.preserveFrameZero = preserveFrameZero;
            }
            internal int? DestinationOf(int frame) => Array.BinarySearch(sources, frame) < 0 ? (int?)null :
                (int)Map(frame, origin, factor, preserveFrameZero);
        }

        static double Map(int frame, int origin, double factor, bool preserveFrameZero) =>
            preserveFrameZero && frame == 0 ? 0 : Math.Round(origin + (frame - (double)origin) * factor, MidpointRounding.AwayFromZero);

        internal delegate bool ReadKey<T>(int frame, out T value);

        internal static Plan<T> Scale<T>(IReadOnlyDictionary<int, T> keys, IEnumerable<int> selected,
            int origin, double factor, int maxFrame, bool preserveFrameZero) =>
            Scale<T>(keys.TryGetValue, selected, origin, factor, maxFrame, preserveFrameZero);

        internal static Plan<T> Scale<T>(ReadKey<T> readKey, IEnumerable<int> selected,
            int origin, double factor, int maxFrame, bool preserveFrameZero)
        {
            if (double.IsNaN(factor) || double.IsInfinity(factor) || factor <= 0)
                throw new ArgumentOutOfRangeException(nameof(factor), "時間倍率には0より大きい有限の数を指定してください。");
            if (origin < 0 || origin > maxFrame)
                throw new ArgumentOutOfRangeException(nameof(origin), "基準フレームが範囲外です。");

            var frames = selected.Distinct().OrderBy(f => f).ToArray();
            var originals = new T[frames.Length];
            for (int i = 0; i < frames.Length; i++)
                if (frames[i] < 0 || frames[i] > maxFrame || !readKey(frames[i], out originals[i]))
                    throw new ArgumentException("伸縮するキーが見つからないか、フレームが範囲外です。", nameof(selected));

            if (factor == 1 || frames.Length == 0)
                return new Plan<T>(Array.Empty<Change<T>>(), frames, frames, 0, origin, factor, preserveFrameZero);

            var destinations = new List<int>(frames.Length);
            var values = new List<T>(frames.Length);
            for (int i = 0; i < frames.Length; i++)
            {
                int at = frames[i];
                double destination = Map(at, origin, factor, preserveFrameZero);
                if (double.IsNaN(destination) || double.IsInfinity(destination) || destination < 0 || destination > maxFrame)
                    throw new ArgumentOutOfRangeException(nameof(factor), "伸縮後のキーが0～" + maxFrame + "フレームを超えます。");

                int target = (int)destination;
                if (destinations.Count > 0 && destinations[destinations.Count - 1] == target)
                    values[values.Count - 1] = originals[i];
                else
                {
                    destinations.Add(target);
                    values.Add(originals[i]);
                }
            }

            var changes = new List<Change<T>>();
            var comparer = EqualityComparer<T>.Default;
            int source = 0, dest = 0, overwritten = 0;
            while (source < frames.Length || dest < destinations.Count)
            {
                int at = source == frames.Length ? destinations[dest] :
                    dest == destinations.Count ? frames[source] : Math.Min(frames[source], destinations[dest]);
                T oldValue;
                bool before;
                if (source < frames.Length && frames[source] == at)
                {
                    oldValue = originals[source++];
                    before = true;
                }
                else
                {
                    before = readKey(at, out oldValue);
                    if (before) overwritten++;
                }
                bool after = dest < destinations.Count && destinations[dest] == at;
                T newValue = after ? values[dest++] : default;
                if (before != after || before && !comparer.Equals(oldValue, newValue))
                    changes.Add(new Change<T>(at, before, oldValue, after, newValue));
            }

            return new Plan<T>(changes.ToArray(), destinations.ToArray(), frames, overwritten, origin, factor, preserveFrameZero);
        }
    }
}
