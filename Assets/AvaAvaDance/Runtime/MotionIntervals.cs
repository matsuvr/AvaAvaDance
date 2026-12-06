using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;

namespace AvaAvaDance
{
    public sealed partial class DanceApp
    {
        [Serializable] struct MaterialSpan
        {
            public int first, last;
            internal MaterialSpan(int first, int last) { this.first = first; this.last = last; }
        }

        static MaterialSpan[] ReadMaterialSpans(MaterialSpan[] spans)
        {
            if (spans == null) return Array.Empty<MaterialSpan>();
            if (spans.Length > MaxFrame + 1 || spans.Any(s => s.first < 0 || s.last < s.first || s.last > MaxFrame))
                throw new InvalidDataException("素材のフレーム範囲が不正です。");
            return MergeSpans(spans);
        }

        static MaterialSpan[] MergeSpans(IEnumerable<MaterialSpan> spans)
        {
            var merged = new List<MaterialSpan>();
            foreach (var span in spans.OrderBy(s => s.first))
            {
                if (merged.Count == 0 || span.first > merged[^1].last + 1) merged.Add(span);
                else if (span.last > merged[^1].last) merged[^1] = new MaterialSpan(merged[^1].first, span.last);
            }
            return merged.ToArray();
        }

        Action<bool> PlanMaterialSpans(int at, int duration, IEnumerable<MotionTrack> materialTracks)
        {
            var targets = materialTracks.ToHashSet();
            var changes = new List<(string owner, MaterialSpan[] before, MaterialSpan[] after)>();
            foreach (var owner in drawOrder)
            {
                var spans = new List<MaterialSpan>();
                foreach (var s in owner.materialSpans)
                {
                    if (s.first < at) spans.Add(new MaterialSpan(s.first, Math.Min(s.last, at - 1)));
                    if (s.last < at) continue;
                    if (s.last > MaxFrame - duration) throw new InvalidOperationException("素材の移動先が最終フレームを超えます。");
                    spans.Add(new MaterialSpan(Math.Max(s.first, at) + duration, s.last + duration));
                }
                if (owner.modelTracks.Any(targets.Contains)) spans.Add(new MaterialSpan(at, at + duration - 1));
                var after = MergeSpans(spans);
                if (!after.SequenceEqual(owner.materialSpans)) changes.Add((owner.id, owner.materialSpans, after));
            }
            return forward => {
                foreach (var change in changes)
                {
                    var owner = drawOrder.Find(a => a.id == change.owner);
                    if (owner != null) owner.materialSpans = forward ? change.after : change.before;
                }
            };
        }

        sealed class ActorIntervals
        {
            internal (MotionTrack, long)[] revisions;
            internal MaterialSpan[] materials, intervals;
        }

        Action<bool> PlanMaterialGuards(int at, int duration, IEnumerable<(MotionTrack track, int frame, object value)> newGuards)
        {
            var added = newGuards.Where(g => g.frame > 0).ToLookup(g => g.track, g => g.frame);
            var changes = new List<(string owner, string track, int[] before, int[] after)>();
            foreach (var owner in drawOrder)
            foreach (var track in owner.modelTracks)
            {
                if (!added.Contains(track) && track.MaterialGuards.Count == 0) continue;
                var before = track.MaterialGuards.ToArray();
                var after = before.Select(f => f < at ? f : f + duration).Concat(added[track]).Distinct().ToArray();
                changes.Add((owner.id, track.Id, before, after));
            }
            return forward => {
                foreach (var group in changes.GroupBy(c => c.owner))
                {
                    var tracks = drawOrder.First(o => o.id == group.Key).modelTracks.ToDictionary(t => t.Id);
                    foreach (var change in group)
                    {
                        var track = tracks[change.track];
                        track.MaterialGuards.Clear();
                        track.MaterialGuards.UnionWith(forward ? change.after : change.before);
                        track.Revision++;
                    }
                }
            };
        }

        readonly ConditionalWeakTable<Actor, ActorIntervals> motionIntervals = new();

        MaterialSpan[] OccupiedFrames(Actor owner)
        {
            var cached = motionIntervals.GetOrCreateValue(owner);
            var tracks = owner.modelTracks;
            if (cached.materials == owner.materialSpans && cached.revisions?.Length == tracks.Count &&
                !tracks.Where((t, i) => cached.revisions[i] != (t, t.Revision)).Any()) return cached.intervals;
            var spans = new List<MaterialSpan>(owner.materialSpans);
            foreach (var t in tracks)
            {
                var frames = t.Frames;
                for (int i = 0; i < frames.Count; ++i)
                {
                    int first = frames[i];
                    if (t.MaterialGuards.Contains(first)) continue;
                    while (i + 1 < frames.Count && frames[i + 1] == frames[i] + 1 && !t.MaterialGuards.Contains(frames[i + 1])) i++;
                    spans.Add(new MaterialSpan(first, frames[i]));
                }
                foreach (var layer in t.Layers.Where(l => !l.muted))
                {
                    if (layer.clips.Count == 0 && layer.keys.Count > 0)
                        spans.Add(new MaterialSpan(layer.keys[0].frame, layer.keys[^1].frame));
                    foreach (var clip in layer.clips.Where(c => !c.muted && string.IsNullOrEmpty(c.parent)))
                        spans.Add(new MaterialSpan(clip.FirstFrame, clip.infinite ? MaxFrame : clip.EndFrame));
                }
            }
            cached.materials = owner.materialSpans;
            cached.revisions = tracks.Select(t => (t, t.Revision)).ToArray();
            return cached.intervals = MergeSpans(spans);
        }

        (int first, int last)? MotionGap(Actor owner, int at)
        {
            var spans = OccupiedFrames(owner);
            for (int i = 1; i < spans.Length; i++)
                if (at > spans[i - 1].last && at < spans[i].first) return (spans[i - 1].last, spans[i].first);
            return null;
        }
    }
}
