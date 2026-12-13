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

        Action<bool> PlanMaterialSpans(int at, int duration, IEnumerable<MotionTrack> materialTracks, bool shift = true)
        {
            var targets = materialTracks.ToHashSet();
            var changes = new List<(string owner, MaterialSpan[] before, MaterialSpan[] after)>();
            foreach (var owner in drawOrder)
            {
                var spans = new List<MaterialSpan>();
                foreach (var s in owner.materialSpans)
                {
                    if (!shift) { spans.Add(s); continue; }
                    if (s.first < at) spans.Add(new MaterialSpan(s.first, Math.Min(s.last, at - 1)));
                    if (s.last < at) continue;
                    if (s.last > MaxFrame - duration) throw new InvalidOperationException("素材の移動先が最終フレームを超えます。");
                    spans.Add(new MaterialSpan(Math.Max(s.first, at) + duration, s.last + duration));
                }
                if (BodyTracks(owner).Any(targets.Contains)) spans.Add(new MaterialSpan(at, at + duration - 1));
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

        Action<bool> PlanMaterialEdit(List<KeyChange> changes, Func<MotionTrack, int, int?> move)
        {
            if (move == null && !changes.Any(c => !c.IsDraft && c.Layer == null && c.After == null && !c.WasMaterialGuard))
                return null;
            var baseEdits = changes.Where(c => c.Layer == null && !c.IsDraft).ToLookup(c => c.Track);
            var spans = new List<(string owner, MaterialSpan[] before, MaterialSpan[] after)>();
            var guards = new List<(string owner, string track, int[] before, int[] after)>();
            foreach (var owner in drawOrder.Where(a => a.modelTracks.Any(baseEdits.Contains)))
            {
                if (move != null)
                {
                    foreach (var track in owner.modelTracks.Where(t => t.MaterialGuards.Count > 0 && baseEdits.Contains(t)))
                    {
                        var after = new HashSet<int>(track.MaterialGuards);
                        after.ExceptWith(baseEdits[track].Select(c => c.Frame));
                        foreach (int at in track.MaterialGuards)
                            if (move(track, at).HasValue) after.Remove(at);
                        foreach (int at in track.Frames)
                        {
                            if (move(track, at) is not int dest || dest <= 0) continue;
                            if (track.MaterialGuards.Contains(at)) after.Add(dest);
                            else after.Remove(dest);
                        }
                        guards.Add((owner.id, track.Id, track.MaterialGuards.ToArray(), after.ToArray()));
                    }
                }
                if (owner.materialSpans.Length == 0) continue;
                var body = BodyTracks(owner).ToArray();
                if (!body.Any(baseEdits.Contains)) continue;
                var removed = body.SelectMany(t => baseEdits[t]).Where(c => c.After == null)
                    .Select(c => (c.Track, c.Frame)).ToHashSet();
                var next = new List<MaterialSpan>();
                foreach (var span in owner.materialSpans)
                {
                    var frames = new SortedDictionary<int, (bool stays, int? moved)>();
                    foreach (var track in body)
                    foreach (int at in new KeyFrames(track.Frames).Between(span.first, span.last))
                    {
                        if (track.MaterialGuards.Contains(at)) continue;
                        frames.TryGetValue(at, out var state);
                        if (baseEdits.Contains(track) && move?.Invoke(track, at) is int dest)
                        {
                            if (dest >= 0) state.moved = dest;
                        }
                        else if (!removed.Contains((track, at))) state.stays = true;
                        frames[at] = state;
                    }
                    AddRuns(frames.Select(pair => pair.Value.stays ? (int?)pair.Key : null));
                    AddRuns(frames.Values.Select(state => state.moved));
                }
                void AddRuns(IEnumerable<int?> sequence)
                {
                    int? start = null;
                    int end = 0;
                    foreach (var at in sequence)
                    {
                        if (at.HasValue) { start ??= at; end = at.Value; }
                        else if (start.HasValue) { next.Add(new MaterialSpan(start.Value, end)); start = null; }
                    }
                    if (start.HasValue) next.Add(new MaterialSpan(start.Value, end));
                }
                var result = MergeSpans(next);
                if (!result.SequenceEqual(owner.materialSpans)) spans.Add((owner.id, owner.materialSpans, result));
            }
            if (spans.Count == 0 && guards.Count == 0) return null;
            return forward => {
                foreach (var change in spans)
                    drawOrder.First(o => o.id == change.owner).materialSpans = forward ? change.after : change.before;
                foreach (var change in guards)
                {
                    var track = drawOrder.First(o => o.id == change.owner).modelTracks.First(t => t.Id == change.track);
                    track.MaterialGuards.Clear();
                    track.MaterialGuards.UnionWith(forward ? change.after : change.before);
                    track.Revision++;
                }
            };
        }

        Action<bool> PlanMaterialGuards(int at, int duration, IEnumerable<(MotionTrack track, int frame, object value)> newGuards)
        {
            var added = newGuards.Where(g => g.frame > 0).ToLookup(g => g.track, g => g.frame);
            var changes = new List<(string owner, string track, int[] before, int[] after)>();
            foreach (var owner in drawOrder)
            foreach (var track in owner.modelTracks)
            {
                if (!added.Contains(track) && !track.MaterialGuards.Any(f => f >= at)) continue;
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
            foreach (var t in BodyTracks(owner))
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
