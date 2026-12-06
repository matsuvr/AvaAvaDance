using System;
using System.Collections.Generic;
using System.Linq;

namespace AvaAvaDance
{
    public sealed partial class DanceApp
    {
        sealed class RippleTrack
        {
            internal readonly MotionTrack Track;
            internal readonly string Owner;
            internal readonly List<KeyChange> Keys = new();
            internal readonly List<(MotionTrack track, int frame, object value)> Guards = new();
            internal readonly List<(string layer, int index, ClipPlacement before, ClipPlacement after)> Clips = new();

            internal RippleTrack(MotionTrack track, string owner) { Track = track; Owner = owner; }

            internal void Apply(MotionTrack track, bool forward)
            {
                for (int i = 0; i < Keys.Count; i++)
                {
                    var change = Keys[i];
                    if ((forward ? change.After : change.Before) != null) continue;
                    change.Track = track;
                    ApplyKeyChange(change, null);
                }
                for (int i = Keys.Count - 1; i >= 0; i--)
                {
                    var change = Keys[i];
                    object value = forward ? change.After : change.Before;
                    if (value == null) continue;
                    change.Track = track;
                    ApplyKeyChange(change, value);
                }
                foreach (var clip in Clips)
                {
                    track.Layers.Find(l => l.id == clip.layer).clips[clip.index] = forward ? clip.after : clip.before;
                    track.Revision++;
                }
            }
        }

        static object RippleCurvePart(object value, object arrival, float fraction, bool right)
        {
            if (arrival is BonePose b && value is BonePose bone)
            {
                bone.Curves = SplitMotionCurves(b.Curves, fraction, right);
                return bone;
            }
            if (arrival is CameraPose c && value is CameraPose camera)
            {
                camera.Curves = SplitMotionCurves(c.Curves, fraction, right);
                return camera;
            }
            if (arrival is MorphKey morph)
            {
                var set = SplitMotionCurves(new CurveSet { channels = new[] { morph.Curve } }, fraction, right);
                return new MorphKey { Weight = value is MorphKey key ? key.Weight : (float)value, Curve = set.channels[0] };
            }
            return value;
        }

        static void PlanRippleKeys(RippleTrack plan, MotionLayer layer, RippleRange range, KeyChange[] material)
        {
            var track = plan.Track;
            var frames = layer == null ? new KeyFrames(track.Frames) : new KeyFrames(layer.keys);
            if (material.Length == 0 && (frames.Count == 0 || frames[frames.Count - 1] < range.Start ||
                layer == null && frames.Count == 1)) return;
            object Read(int f) => layer == null ? track.SnapshotKey(f) : layer.At(f)?.Into(BonePose.Rest, true);
            object Sample(int f) => layer == null ? track.BaseValue(f) : layer.Sample(f).Into(BonePose.Rest, true);
            bool Enabled(int i) => layer != null || track.SamplesKey(frames[i]);
            object SampledKey(int f)
            {
                object value = Read(f);
                return value is CameraPose c && c.Inactive && c.HasBoundary ? c.boundary[0].Pose : value;
            }
            var next = new Dictionary<int, object>();
            var guardFrames = new HashSet<int>();
            int first = frames.LowerBound(range.Start);
            for (int i = first; i < frames.Count; i++) if (layer != null || frames[i] != 0) next[frames[i]] = null;
            for (int i = first; i < frames.Count; i++) next[range.Shift(frames[i])] = Read(frames[i]);

            void PutBoundary(int dest, object value)
            {
                if (value is CameraPose camera &&
                    (next.TryGetValue(dest, out var planned) ? planned : Read(dest)) is CameraPose dormant && dormant.Inactive)
                {
                    dormant.boundary = new[] { new CameraBoundary(camera) };
                    next[dest] = dormant;
                }
                else next[dest] = value;
            }

            void Boundary(int from, int to, bool trimFollowing)
            {
                if (from < 0 || to > MaxFrame) return;
                if (layer == null && plan.Owner != null && (Read(from) == null || from >= range.Start && to < range.Resume))
                    guardFrames.Add(to);
                int i = frames.LowerBound(from);
                if (i < frames.Count && frames[i] == from && Enabled(i))
                {
                    PutBoundary(to, SampledKey(from));
                    return;
                }
                int previous = i - 1;
                while (previous >= 0 && !Enabled(previous)) previous--;
                while (i < frames.Count && !Enabled(i)) i++;
                var value = Sample(from);
                if (previous >= 0 && i < frames.Count)
                {
                    float fraction = (from - frames[previous]) / (float)(frames[i] - frames[previous]);
                    var arrival = SampledKey(frames[i]);
                    value = RippleCurvePart(value, arrival, fraction, false);
                    if (trimFollowing) PutBoundary(range.Shift(frames[i]), RippleCurvePart(arrival, arrival, fraction, true));
                }
                PutBoundary(to, value);
            }

            int left = material.Length == 0 ? range.Start : range.Start - 1;
            Boundary(left, left, false);
            Boundary(range.Start, range.Resume, true);
            var contribution = material.Length > 0 && track.Layers.Count > 0 ? track.LayerContribution(range.Start) : LayerKey.Identity;
            foreach (var key in material)
            {
                next[key.Frame] = track.Layers.Count > 0 && key.After is BonePose pose
                    ? MotionTrack.BaseRegistrationValue(contribution, pose) : key.After;
                guardFrames.Remove(key.Frame);
            }
            foreach (int dest in guardFrames) plan.Guards.Add((track, dest, next[dest]));
            foreach (var item in next.OrderByDescending(k => k.Key))
            {
                var before = Read(item.Key);
                if (!Equals(before, item.Value)) plan.Keys.Add(new KeyChange {
                    Track = track, Frame = item.Key, Layer = layer?.id, SourceId = layer?.id, Before = before, After = item.Value
                });
            }
        }

        void CommitMaterialInsertion(int at, int duration, IEnumerable<KeyChange> materialKeys)
        {
            var range = new RippleRange(at, duration, MaxFrame);
            var allTracks = drawOrder.SelectMany(a => a.modelTracks.Select(t => (track: t, owner: a.id)))
                .Concat(sceneTracks.Select(t => (track: t, owner: (string)null))).ToDictionary(t => t.track, t => t.owner);
            var byTrack = materialKeys.ToLookup(k => k.Track);
            if (byTrack.Count == 0) throw new ArgumentException("挿入できるキーがありません。");
            foreach (var group in byTrack)
            {
                if (group.Key == null || !allTracks.ContainsKey(group.Key)) throw new ArgumentException("挿入先が変更されました。");
                var kind = group.Key.CurrentValue.GetType();
                foreach (var key in group)
                {
                    object value = key.After is MorphKey morph ? (object)morph.Weight : key.After;
                    if (key.Frame < at || key.Frame >= range.Resume || key.Layer != null || value?.GetType() != kind ||
                        !ValidPose(value) || key.After is MorphKey curve && !curve.Curve.Valid)
                        throw new ArgumentException("挿入するキーの値または時刻が不正です。");
                }
            }
            var plans = new List<RippleTrack>();
            foreach (var item in allTracks)
            {
                var plan = new RippleTrack(item.Key, item.Value);
                PlanRippleKeys(plan, null, range, byTrack[item.Key].ToArray());
                foreach (var layer in item.Key.Layers)
                {
                    if (layer.clips.Count == 0) PlanRippleKeys(plan, layer, range, Array.Empty<KeyChange>());
                    for (int i = 0; i < layer.clips.Count; i++)
                    {
                        var clip = layer.clips[i];
                        if (!string.IsNullOrEmpty(clip.parent)) continue;
                        var shifted = clip.InsertTime(at, duration);
                        if (shifted != clip) plan.Clips.Add((layer.id, i, clip, shifted));
                    }
                }
                if (plan.Keys.Count != 0 || plan.Clips.Count != 0 || plan.Guards.Count != 0 || byTrack.Contains(item.Key)) plans.Add(plan);
            }
            var marks = bookmarks.Where(f => f >= at).Select(f => (before: f, after: range.Shift(f),
                memo: bookmarkMemos.TryGetValue(f, out var memo) ? memo : null)).ToArray();
            var audio = mixTracks.Where(t => t.clip.start >= at).Select(t => {
                double last = t.clip.start + Math.Ceiling(t.source.clip.samples * 30d / t.source.clip.frequency) - 1;
                range.Shift((int)Math.Min(MaxFrame, last));
                return (t.clip.id, before: t.clip.start, after: range.Shift(t.clip.start));
            }).ToArray();
            int oldStart = audioStartFrame, newStart = oldStart;
            if (soundtrack.clip != null && oldStart >= at)
            {
                range.Shift(Math.Min(MaxFrame, oldStart + Math.Max(0, peaks.Length - 1)));
                newStart = range.Shift(oldStart);
            }
            var spans = PlanMaterialSpans(at, duration, byTrack.Select(g => g.Key));
            var guards = PlanMaterialGuards(at, duration, plans.SelectMany(p => p.Guards));
            void Replay(MotionTrack _, bool forward)
            {
                var owners = drawOrder.ToDictionary(a => a.id);
                var current = plans.Select(p => (p.Owner == null ? sceneTracks : owners[p.Owner].modelTracks)
                    .First(t => t.Id == p.Track.Id)).ToArray();
                var sounds = audio.Select(s => mixTracks.Find(t => t.clip.id == s.id).clip).ToArray();
                void Write(bool after)
                {
                    for (int i = 0; i < plans.Count; i++) plans[i].Apply(current[i], after);
                    foreach (var mark in marks)
                    {
                        int src = after ? mark.before : mark.after;
                        bookmarks.Remove(src); bookmarkMemos.Remove(src);
                    }
                    foreach (var mark in marks)
                    {
                        int dest = after ? mark.after : mark.before;
                        bookmarks.Add(dest);
                        if (mark.memo != null) bookmarkMemos[dest] = mark.memo;
                    }
                    if (oldStart != newStart) audioStartFrame = after ? newStart : oldStart;
                    for (int i = 0; i < audio.Length; i++)
                        if (sounds[i] != null) sounds[i].start = after ? audio[i].after : audio[i].before;
                    spans(after);
                    guards(after);
                }
                StopPlayback();
                try
                {
                    Write(forward);
                    ForEachActor(calculationOrder, InvalidateDynamics);
                    selectedKeys.Clear(); rangeSelected = false;
                    Seek(at);
                    RefreshTimelineLabels();
                }
                catch { Write(!forward); throw; }
            }
            var history = plans.Select(p => new KeyChange { Track = p.Track, Frame = at }).ToArray();
            history[0].Replay = Replay;
            Replay(null, true);
            undo.Push(history); redo.Clear(); RefreshKeyButtons();
        }
    }
}
