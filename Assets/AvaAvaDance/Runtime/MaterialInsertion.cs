using System;
using System.Collections.Generic;
using System.Linq;
using AvaAvaDance.Bindings;
using UnityEngine;

namespace AvaAvaDance
{
    public sealed partial class DanceApp
    {
        enum MotionPlacement { Insert, Overwrite, Layer, FitGap }

        static MotionPlacement PlacementOf(DropdownField field) => (MotionPlacement)field.index;

        DropdownField MotionPlacementField(WorkspaceNode body, string name, bool hasGap, bool defaultGap = false)
        {
            var choices = new List<string> {
                AnimationLabel("挿入して後続をずらす", "Insert and shift later motion"),
                AnimationLabel("現在位置に上書き", "Overwrite at current frame"),
                AnimationLabel("新規レイヤーに追加", "Add to a new layer")
            };
            if (hasGap) choices.Add(AnimationLabel("前後のキーの間を埋める", "Fill between the two keys"));
            var field = new DropdownField(AnimationLabel("配置", "Placement"), choices,
                defaultGap && hasGap ? (int)MotionPlacement.FitGap : 0) { name = name };
            var hint = new Label();
            hint.style.whiteSpace = WhiteSpace.Normal;
            void Sync() => hint.text = PlacementOf(field) switch {
                MotionPlacement.Insert => AnimationLabel("全アバター・シーン・歌詞・撮影効果の後続キー、ブックマーク、以降に始まる音声を移動します。",
                    "Shifts later keys for all avatars, the scene, lyrics and effects, bookmarks and audio starting at or after insertion."),
                MotionPlacement.Layer => AnimationLabel("動きをボーンの追加レイヤーに配置します。表情とIK設定はベースに登録します。",
                    "Adds bone motion on a new layer. Expression and IK keys go on the base tracks."),
                MotionPlacement.FitGap => AnimationLabel("身体の空き区間に合わせます。前後のキー、表情、手指、視線と他のアバターの時刻を保ちます。",
                    "Fits the body motion gap. Keeps both endpoints, expressions, fingers, gaze and other avatars unchanged."),
                _ => AnimationLabel("素材のあるトラックの区間内のベースキーを置き換えます。後続の時刻は変わりません。",
                    "Replaces base keys in the affected tracks and range. Later keys stay in place.")
            };
            field.RegisterValueChangedCallback(_ => Sync());
            Sync();
            body.Add(field);
            body.Add(hint);
            return field;
        }

        (int first, int last) PlaceMotion(MotionPlacement placement, int start, int duration, List<KeyChange> keys)
        {
            if (placement == MotionPlacement.Insert)
            {
                CommitMaterialInsertion(start, duration, keys);
                return (start, start + duration - 1);
            }

            var groups = keys.ToLookup(k => k.Track);
            var owners = drawOrder.Where(a => a.modelTracks.Any(groups.Contains)).ToArray();
            if (owners.Length == 0 || groups.Count != owners.Sum(a => a.modelTracks.Count(groups.Contains)))
                throw new InvalidOperationException("配置先のアバターが変更されました。");
            int first = start, last = start + duration - 1;
            HashSet<MotionTrack> body = null;
            if (placement == MotionPlacement.FitGap)
            {
                var gap = MotionGap(owners[0], start);
                if (!gap.HasValue || owners.Any(a => MotionGap(a, start) != gap))
                    throw new ArgumentException("全対象に共通する空き区間のフレームを指定してください。");
                first = gap.Value.first + 1;
                last = gap.Value.last - 1;
                body = owners.SelectMany(BodyTracks).ToHashSet();
                if (!body.Any(groups.Contains))
                    throw new ArgumentException(AnimationLabel("身体のキーがありません。表情などの配置には上書きを選んでください。",
                        "No body keys. Use overwrite to place expressions or other tracks."));
                foreach (var owner in owners)
                    if (owner.modelSwitch != null && !owner.modelSwitch.Frames.Any(f => f >= first && f <= last &&
                        !owner.modelSwitch.MaterialGuards.Contains(f))) body.Add(owner.modelSwitch);
            }
            if (start < 0 || duration < 1 || last > MaxFrame) throw new ArgumentException("素材が編集範囲を超えます。");
            var edits = new List<KeyChange>();
            var tracks = new List<MotionTrack>();
            var curves = new List<IReadOnlyCollection<LayerKey>>();
            foreach (var group in groups)
            {
                var track = group.Key;
                if (body != null && !body.Contains(track)) continue;
                var placed = new SortedDictionary<int, object>();
                foreach (var key in group.OrderBy(k => k.Frame))
                {
                    int at = placement != MotionPlacement.FitGap ? key.Frame : duration == 1 ? first :
                        first + (int)Math.Round((key.Frame - start) * (double)(last - first) / (duration - 1));
                    object value = key.After is MorphKey morph ? (object)morph.Weight : key.After;
                    if (key.Frame < start || key.Frame - start >= duration || key.Layer != null ||
                        value?.GetType() != track.CurrentValue.GetType() || !ValidPose(value) ||
                        key.After is MorphKey curve && !curve.Curve.Valid)
                        throw new ArgumentException("配置するキーの値または時刻が不正です。");
                    placed[at] = key.After;
                }
                if (duration == 1 && first < last) placed[last] = placed[first];
                if (placement == MotionPlacement.Layer && track is MotionTrack<BonePose> bone)
                {
                    var deltas = new List<LayerKey>();
                    foreach (var pair in placed)
                    {
                        var original = bone.Sample(pair.Key);
                        var delta = LayerKey.From(pair.Value);
                        delta.frame = pair.Key;
                        delta.position -= original.Position;
                        delta.rotation = Quaternion.Inverse(original.Rotation) * delta.rotation;
                        deltas.Add(delta);
                    }
                    tracks.Add(track);
                    curves.Add(deltas);
                    continue;
                }
                var frames = new KeyFrames(track.Frames);
                void KeepOutside(int at)
                {
                    if (at < 0 || at > MaxFrame || track.KeyAt(at) != null) return;
                    var sample = track.BaseValue(at);
                    int i = frames.LowerBound(at);
                    if (i > 0 && i < frames.Count)
                    {
                        int next = frames[i];
                        float fraction = (at - frames[i - 1]) / (float)(next - frames[i - 1]);
                        var arrival = track.SnapshotKey(next);
                        if (at < first) sample = RippleCurvePart(sample, arrival, fraction, false);
                        else placed[next] = RippleCurvePart(arrival, arrival, fraction, true);
                    }
                    placed[at] = sample;
                }
                KeepOutside(first - 1);
                KeepOutside(last + 1);
                foreach (int at in frames.Between(first, last))
                    if (at != 0 && !placed.ContainsKey(at)) placed.Add(at, null);
                foreach (var pair in placed)
                {
                    object value = pair.Value;
                    if (pair.Key >= first && pair.Key <= last && value is BonePose pose && track.Layers.Count != 0)
                        value = track.BaseRegistrationValue(pair.Key, pose);
                    edits.Add(new KeyChange { Track = track, Frame = pair.Key, DocumentFrame = first,
                        Before = track.SnapshotKey(pair.Key), After = value, WasMaterialGuard = track.MaterialGuards.Contains(pair.Key),
                        IsMaterialGuard = (pair.Key < first || pair.Key > last) &&
                            (track.KeyAt(pair.Key) == null || track.MaterialGuards.Contains(pair.Key)) });
                }
            }
            if (placement == MotionPlacement.Layer)
            {
                if (tracks.Count == 0) throw new InvalidOperationException(AnimationLabel(
                    "ボーンのキーがありません。表情とIK設定だけを配置するには上書きを選んでください。",
                    "No bone keys. Choose overwrite to place only expressions and IK settings."));
                CommitMotionLayers(owners[0], tracks.ToArray(), curves.ToArray(), first, last,
                    AnimationLabel("モーション素材", "Motion material"), edits, keepIdentity: true);
            }
            else if (CommitKeys(edits, placement: new MaterialSpan(first, last)).Count == 0)
                throw new InvalidOperationException(AnimationLabel("配置先のキーに変更はありません。", "The destination keys are unchanged."));
            return (first, last);
        }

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

        static void HoldComposition(MotionTrack track, RippleRange range, Dictionary<int, object> moved)
        {
            if (moved.Count == 0) return;
            var frames = new KeyFrames(track.Frames);
            int next = frames.LowerBound(range.Start);
            var finish = track as FinishTrack;
            if (next == 0 && (finish == null || !finish.FromBaseline)) return;
            if (finish != null && IsFinishAA(finish.Channel)) return;
            int previous = next == 0 ? 0 : frames[next - 1];
            int arrival = frames[next];
            int split = arrival == range.Start ? range.Start - 1 : range.Start;
            if (split < previous) return;
            object left = track.SampleValue(split);
            object hold = left;
            if (finish != null)
            {
                var end = (FinishValue)track.SnapshotKey(arrival);
                if (finish.Sample(previous) == end.Number) return;
                if (split > previous && end.Curve.custom)
                {
                    float t = (split - previous) / (float)(arrival - previous);
                    var curves = new CurveSet { channels = new[] { end.Curve } };
                    left = new FinishValue(((FinishValue)left).Number, SplitMotionCurves(curves, t, false).channels[0]);
                    moved[range.Shift(arrival)] = new FinishValue(end.Number, SplitMotionCurves(curves, t, true).channels[0]);
                }
            }
            else if (Equals(track.KeyAt(previous), track.KeyAt(arrival))) return;
            if (track.KeyAt(split) == null || split >= range.Start) moved[split] = left;
            moved[split + range.Duration] = hold;
        }

        KeyChange RippleHistory(RippleTrack plan, int at)
        {
            var change = new KeyChange { Track = plan.Track, Frame = at };
            if (plan.Track is not MotionTrack<AccessoryPose> prop ||
                !prop.Frames.Any(f => ResolvePropParent((AccessoryPose)prop.KeyAt(f)) != null)) return change;
            var shifted = new MotionTrack<AccessoryPose>(prop.Name, AccessoryPose.Initial, AccessoryPose.Blend, _ => { })
            {
                ActiveLayer = prop.ActiveLayer, ActiveClip = prop.ActiveClip
            };
            foreach (int f in prop.Frames) shifted.Write(f, prop.KeyAt(f));
            foreach (var layer in prop.Layers)
                shifted.Layers.Add(JsonUtility.FromJson<MotionLayer>(JsonUtility.ToJson(layer)));
            plan.Apply(shifted, true);
            change.Before = OverwriteState.Capture(prop);
            change.After = OverwriteState.Capture(shifted);
            plan.Keys.Clear();
            plan.Clips.Clear();
            return change;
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
            var composition = new List<KeyChange>();
            foreach (var track in compositionTracks)
            {
                var moved = track.Frames.Where(f => f >= at).ToDictionary(range.Shift, track.SnapshotKey);
                HoldComposition(track, range, moved);
                foreach (int source in track.Frames)
                    if (source >= at && !moved.ContainsKey(source))
                        composition.Add(new KeyChange { Track = track, Frame = source, Before = track.SnapshotKey(source) });
                foreach (var entry in moved)
                    composition.Add(new KeyChange { Track = track, Frame = entry.Key,
                        Before = track.SnapshotKey(entry.Key), After = entry.Value });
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
            var targets = byTrack.Select(group => group.Key).ToArray();
            var originalDrafts = targets.Where(track => frame == at && track.HasDraft(at))
                .ToDictionary(track => track, track => track.CurrentValue);
            var history = plans.Select(plan => RippleHistory(plan, at))
                .Concat(composition.Select(c => c.Track).Distinct().Select(t => new KeyChange { Track = t, Frame = at })).ToArray();
            void Replay(MotionTrack _, bool forward)
            {
                var owners = drawOrder.ToDictionary(a => a.id);
                var current = plans.Select(p => (p.Owner == null ? sceneTracks : owners[p.Owner].modelTracks)
                    .First(t => t.Id == p.Track.Id)).ToArray();
                var sounds = audio.Select(s => mixTracks.Find(t => t.clip.id == s.id).clip).ToArray();
                var held = HoldOtherDrafts(at, targets);
                void Write(bool after)
                {
                    ApplyTimelineKeyChanges(composition, after);
                    for (int i = 0; i < plans.Count; i++)
                    {
                        if ((after ? history[i].After : history[i].Before) is OverwriteState state) state.Restore(current[i]);
                        else plans[i].Apply(current[i], after);
                    }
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
                    if (held?.Count > 0 || !forward && originalDrafts.Count > 0)
                    {
                        RestoreHeldDrafts(held);
                        if (!forward) RestoreHeldDrafts(originalDrafts);
                        ForEachActor(calculationOrder, RefreshRigPreview);
                        SyncControls();
                        RedrawOverlay();
                    }
                    RefreshTimelineLabels();
                }
                catch { Write(!forward); throw; }
            }
            history[0].Replay = Replay;
            Replay(null, true);
            undo.Push(history); redo.Clear(); RefreshKeyButtons();
        }
    }
}
