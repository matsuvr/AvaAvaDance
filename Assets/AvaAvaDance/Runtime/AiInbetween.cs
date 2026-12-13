using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AvaAvaDance.Bindings;
using AvaAvaDance.Inbetween;
using UnityEngine;
using Stopwatch = System.Diagnostics.Stopwatch;

namespace AvaAvaDance
{
    public sealed partial class DanceApp
    {
        MotionBricksInference inbetweenInference;
        CancellationTokenSource inbetweenCancel;

        bool CanInbetween() => modelMode && actor?.avatar != null && actor.hipsHeight > 1e-5f &&
            actor.humanBones.ContainsKey(HumanBodyBones.Hips) && inbetweenCancel == null;

        void StopInbetween()
        {
            inbetweenCancel?.Cancel();
            inbetweenInference?.Dispose();
        }

        void ShowInbetween(int at)
        {
            if (!CanInbetween()) return;
            var owner = actor;
            var bodyTracks = BodyTracks(owner).ToHashSet();
            var selection = selectedKeys.Where(key => bodyTracks.Contains(key.track))
                .ToLookup(key => key.track, key => key.frame);
            var selected = selection.SelectMany(group => group.Key.Target?.clips.Count > 0
                ? DocumentKeys(group.Key, group.Key.Target, 0, group.Key.LastFrame)
                    .Where(f => group.Key.LocalTime(f, out int local) && group.Contains(local))
                : group).ToArray();
            int start = selected.Length > 1 ? selected.Min() : at;
            int end = selected.Length > 1 ? selected.Max() : at;
            if (start == end)
            {
                var frames = InbetweenAnchors(owner, 0, MaxFrame);
                start = frames.Where(f => f <= at).DefaultIfEmpty(0).Max();
                end = frames.Where(f => f > at).DefaultIfEmpty(at).Min();
                if (start == end) start = frames.Where(f => f < end).DefaultIfEmpty(0).Max();
            }

            ShowInbetween(start, end);
        }

        void ShowInbetween(int start, int end)
        {
            if (!CanInbetween()) return;
            var owner = actor;
            var document = documentGeneration;
            ShowDialog(AnimationLabel("AI中割り", "AI inbetweening"), out var body);
            var first = new IntegerField(AnimationLabel("開始フレーム", "First frame")) { name = "inbetween-first", value = start, isDelayed = true };
            var last = new IntegerField(AnimationLabel("終了フレーム", "Last frame")) { name = "inbetween-last", value = end, isDelayed = true };
            body.Add(first);
            body.Add(last);
            var stop = Option("inbetween-stop", "キーフレームごとに停止", "Stop at each keyframe", false);
            var feet = Option("inbetween-feet", "足滑り補正", "Reduce foot sliding", true);
            var wrist = Option("inbetween-wrists", "手首に通常補間を使用", "Use regular wrist interpolation", true);
            var thin = Option("inbetween-thin", "キーフレームの間引き", "Reduce generated keyframes", false);
            body.Add(new Label(AnimationLabel("初回は推論に使うモデル（約380〜758 MB）をダウンロードします。",
                "First use downloads the model for your device (about 380–758 MB).")));
            var error = new Label();
            body.Add(error);
            var buttons = Box(body, "actions", "row");
            Action(buttons, AnimationLabel("生成", "Generate"), true, () =>
            {
                if (document != documentGeneration || actor != owner || !CanInbetween()) return;
                if (first.value < 0 || last.value > MaxFrame || last.value <= first.value)
                {
                    error.text = AnimationLabel("有効な開始・終了フレームを入力してください。", "Enter a valid first and last frame.");
                    return;
                }
                bool useBoundaries = MotionGap(owner, first.value + 1) == (first.value, last.value);
                var anchors = InbetweenAnchors(owner, first.value, last.value, useBoundaries);
                if (!anchors.Zip(anchors.Skip(1), (a, b) => b - a).Any(gap => gap >= MotionBricksRange.ShortInterval))
                {
                    error.text = AnimationLabel("範囲内に、4フレーム以上離れたポーズキーが必要です。",
                        "The range needs pose keys at least four frames apart.");
                    return;
                }
                StartCoroutine(RunInbetween(owner, anchors, stop.value, feet.value, wrist.value, thin.value, gap: useBoundaries));
            }).name = "inbetween-run";
            Action(buttons, AnimationLabel("キャンセル", "Cancel"), true, CloseDialog);

            Toggle Option(string name, string ja, string en, bool value)
            {
                var field = new Toggle(AnimationLabel(ja, en)) { name = name, value = value };
                body.Add(field);
                return field;
            }
        }

        static IEnumerable<MotionTrack> BodyTracks(Actor owner)
        {
            if (owner.humanBones == null || owner.humanBones.Count == 0)
                return owner.modelTracks.Where(t => t is MotionTrack<BonePose>);
            var body = MotionBricksRetarget.Roles.Where(role => role.HasValue)
                .Where(role => owner.humanBones.ContainsKey(role.Value)).Select(role => owner.humanBones[role.Value]).ToHashSet();
            return owner.bones.Where(b => body.Contains(b.Joint) || owner.logicalControls.Contains(b.Track) ||
                owner.ikChains.Any(chain => chain.Handle == b && body.Contains(chain.Tip))).Select(b => (MotionTrack)b.Track);
        }

        int[] InbetweenAnchors(Actor owner, int first, int last, bool gap = false)
        {
            var keys = BodyTracks(owner).Append(owner.modelSwitch).Where(t => t != null).SelectMany(t =>
                DocumentKeys(t, null, first, last).Where(at => !gap || !t.MaterialGuards.Contains(at))
                .Concat(t.Layers.Where(l => !l.muted).SelectMany(l =>
                    l.clips.Count == 0 ? DocumentKeys(t, l, first, last) :
                    l.clips.SelectMany(clip => ClipKeys(l, clip, first, last)))));
            return (gap ? keys.Append(first).Append(last) : keys).Distinct().OrderBy(at => at).ToArray();
        }

        sealed class InbetweenProgress
        {
            internal string Stage;
            internal float Fraction;
            internal InbetweenProgress(string stage, float fraction) { Stage = stage; Fraction = fraction; }
        }

        IEnumerator RunInbetween(Actor owner, int[] anchors, bool stop, bool feet, bool wrist, bool thin,
            Action<string, double> measure = null, bool gap = false)
        {
            bool cpuOnly = !GpuEnabled(InbetweenGpuPreference);
            string title = AnimationLabel("AI中割り", "AI inbetweening");
            var dialog = ShowDialog(title, out var body);
            using var cancellation = new CancellationTokenSource();
            inbetweenCancel = cancellation;
            dialog.userData = (Action)cancellation.Cancel;
            var progress = new Label(AnimationLabel("ポーズを取得中…", "Sampling poses…")) { name = "inbetween-progress" };
            body.Add(progress);
            Action(body, AnimationLabel("キャンセル", "Cancel"), true, cancellation.Cancel);
            var revisions = owner.modelTracks.Select(t => (track: t, revision: t.Revision)).ToArray();
            var placement = owner.rigToScene;
            long document = documentGeneration;
            bool Current() => !cancellation.IsCancellationRequested && modal == dialog && actor == owner &&
                owner.avatar != null && documentGeneration == document && placement == owner.rigToScene &&
                owner.modelTracks.Count == revisions.Length &&
                revisions.All(entry => entry.track.Revision == entry.revision);
            var clock = Stopwatch.StartNew();
            var intervals = new List<MotionBricksRange.Interval>();
            var checkpoints = new Dictionary<int, SomaPose>();
            var spans = gap ? OccupiedFrames(owner) : Array.Empty<MaterialSpan>();
            InbetweenRig rig = null;
            string failure = null;
            try
            {
                try { rig = new InbetweenRig(this, owner, anchors[0], anchors[anchors.Length - 1], wrist); }
                catch (Exception ex) { failure = ex.Message; }

                for (int i = 1; failure == null && i < anchors.Length && Current(); i++)
                {
                    int first = anchors[i - 1], last = anchors[i], distance = last - first;
                    if (distance < MotionBricksRange.ShortInterval) continue;
                    int lead = gap ? spans.Where(s => s.first <= first && first <= s.last).Select(s => s.first).DefaultIfEmpty(first).First() : 0;
                    int tail = gap ? spans.Where(s => s.first <= last && last <= s.last).Select(s => s.last).DefaultIfEmpty(last).First() :
                        i + 1 < anchors.Length ? anchors[i + 1] : MaxFrame;
                    SomaPose ContextPose(int at)
                    {
                        if (!gap || at <= first || at >= last) return Capture(at);
                        var pose = new SomaPose();
                        pose.Lerp(Capture(first), Capture(last), (float)(at - first) / distance);
                        return pose;
                    }
                    int pieces = MotionBricksRange.Pieces(distance);
                    for (int part = 0; part < pieces && Current(); part++)
                    {
                        try
                        {
                            int a = first + (int)((long)distance * part / pieces);
                            int b = first + (int)((long)distance * (part + 1) / pieces);
                            bool easeIn = stop && a == first;
                            bool easeOut = stop && b == last;
                            int directionLimit = b < last ? last : tail;
                            intervals.Add(new MotionBricksRange.Interval
                            {
                                First = a, Last = b, EaseIn = easeIn, EaseOut = easeOut,
                                Context = Enumerable.Range(-3, 4).Select(d => ContextPose(easeIn ? a : Math.Max(lead, a + d))).ToArray(),
                                Targets = Enumerable.Range(0, 4).Select(d => ContextPose(easeOut ? b : Math.Min(directionLimit, b + d))).ToArray()
                            });
                        }
                        catch (Exception ex) { failure = ex.Message; break; }
                        if (clock.ElapsedMilliseconds >= 8) { yield return null; clock.Restart(); }
                    }
                }

                if (failure == null && Current())
                {
                    inbetweenInference ??= new MotionBricksInference(WorkspacePreferences.MotionBricksDirectory);
                    var backend = inbetweenInference;
                    var range = new MotionBricksRange(intervals.ToArray());
                    var pending = new InbetweenProgress("load", 0);
                    var task = Task.Run(() => backend.Generate(range, null, cpuOnly, (stage, fraction) =>
                        Volatile.Write(ref pending, new InbetweenProgress(stage, fraction)), cancellation.Token));
                    while (!task.IsCompleted)
                    {
                        if (!Current()) cancellation.Cancel();
                        var now = Volatile.Read(ref pending);
                        progress.text = cancellation.IsCancellationRequested ? AnimationLabel("中止中…", "Cancelling…") :
                            now.Stage == "load" ? AnimationLabel("モデルを読み込み中…", "Loading model…") :
                            now.Stage == "download" ? AnimationLabel($"モデルを取得中 {now.Fraction:P0}", $"Downloading model {now.Fraction:P0}") :
                            AnimationLabel($"生成中 {now.Fraction:P0}（{now.Stage}）", $"Generating {now.Fraction:P0} ({now.Stage})");
                        yield return null;
                    }
                    if (task.IsFaulted && !cancellation.IsCancellationRequested) failure = task.Exception.GetBaseException().Message;
                }

                if (failure == null && Current())
                {
                    var protectedFrames = anchors.ToHashSet();
                    var curves = rig.CreateCurves();
                    var samples = new List<LayerKey[]>();
                    var guards = gap && thin ? rig.Tracks.SelectMany(t => t.MaterialGuards
                        .Where(at => at > anchors[0] && at < anchors[^1])).ToHashSet() : null;
                    int previousEnd = -1;
                    long retargetTicks = 0;
                    foreach (var interval in intervals)
                    {
                        if (previousEnd != interval.First || protectedFrames.Contains(interval.First)) rig.ResetContacts();
                        previousEnd = interval.Last;
                        samples.Clear();
                        for (int f = 0; f < interval.Poses.Length && Current(); f++)
                        {
                            int at = interval.First + f;
                            try
                            {
                                long started = Stopwatch.GetTimestamp();
                                samples.Add(protectedFrames.Contains(at) ? rig.SampleKeys(at) :
                                    rig.ToKeys(at, interval.Poses[f], interval.Contacts[f], feet, Mathf.Clamp01(Mathf.Min(
                                        protectedFrames.Contains(interval.First) ? f : 3,
                                        protectedFrames.Contains(interval.Last) ? interval.Poses.Length - 1 - f : 3) / 3f)));
                                retargetTicks += Stopwatch.GetTimestamp() - started;
                            }
                            catch (Exception ex) { failure = ex.Message; break; }
                            if (clock.ElapsedMilliseconds >= 8)
                            {
                                progress.text = AnimationLabel($"編集中のモーションへ変換中 {at} F", $"Converting to editable motion at frame {at}");
                                yield return null;
                                clock.Restart();
                            }
                        }
                        if (failure != null || !Current()) break;
                        var keep = thin ? rig.Thin(samples) : Enumerable.Range(0, samples.Count);
                        if (guards != null)
                            keep = keep.Union(Enumerable.Range(0, samples.Count).Where(f => guards.Contains(interval.First + f)));
                        foreach (int index in keep)
                            for (int bone = 0; bone < curves.Length; bone++)
                                curves[bone][samples[index][bone].frame] = samples[index][bone];
                    }
                    if (failure == null && Current())
                    {
                        try
                        {
                            measure?.Invoke("retarget", retargetTicks * 1000.0 / Stopwatch.Frequency);
                            long started = Stopwatch.GetTimestamp();
                            int count = CommitGeneratedGap(rig.Tracks, curves, protectedFrames);
                            measure?.Invoke("commit", (Stopwatch.GetTimestamp() - started) * 1000.0 / Stopwatch.Frequency);
                            CloseDialog();
                            status.text = AnimationLabel($"AI中割り　{count} キー", $"AI inbetweening: {count} keys");
                        }
                        catch (Exception ex) { failure = ex.Message; }
                    }
                }
            }
            finally
            {
                inbetweenCancel = null;
                if (modal == dialog) CloseDialog();
                if (failure != null) status.text = AnimationLabel("AI中割り: ", "AI inbetweening: ") + failure;
                else if (cancellation.IsCancellationRequested)
                    status.text = AnimationLabel("AI中割りを中止しました。", "AI inbetweening cancelled.");
            }

            SomaPose Capture(int at)
            {
                if (!checkpoints.TryGetValue(at, out var pose)) checkpoints.Add(at, pose = rig.Capture(at));
                return pose;
            }
        }

        int CommitGeneratedGap(MotionTrack[] tracks, SortedDictionary<int, LayerKey>[] curves, HashSet<int> anchors)
        {
            var changes = new List<KeyChange>();
            for (int i = 0; i < tracks.Length; i++)
            {
                var track = (MotionTrack<BonePose>)tracks[i];
                var samples = curves[i];
                if (samples.Count == 0) continue;
                foreach (var pair in samples)
                {
                    int at = pair.Key;
                    BonePose pose;
                    if (anchors.Contains(at))
                    {
                        if (track.KeyAt(at) != null) continue;
                        pose = MotionBoundary(track, at, false, out _);
                    }
                    else
                    {
                        var composed = (BonePose)pair.Value.Into(track.Sample(at), true);
                        pose = track.BaseRegistrationValue(at, composed);
                    }
                    changes.Add(new KeyChange { Track = track, Frame = at, After = pose });
                }
                var continuation = MotionBoundary(track, samples.Last().Key, true, out int next);
                if (next >= 0)
                {
                    var after = (BonePose)track.KeyAt(next);
                    after.Curves = continuation.Curves;
                    changes.Add(new KeyChange { Track = track, Frame = next, After = after });
                }
            }
            return CommitKeys(changes).Count;
        }

        int CommitMotionLayers(Actor owner, MotionTrack[] tracks, IReadOnlyCollection<LayerKey>[] keys,
            int first, int last, string name, List<KeyChange> switches = null, bool keepIdentity = false)
        {
            var edits = new List<(MotionTrack track, MotionLayer layer, string oldLayer, string oldClip)>();
            int count = 0;
            for (int i = 0; i < tracks.Length; i++)
            {
                if (keys[i].Count == 0 || !keepIdentity && keys[i].All(k => k.position.Equals(Vector3.zero) && k.rotation.Equals(Quaternion.identity))) continue;
                var track = tracks[i];
                if (track.Layers.Count >= 256) throw new InvalidOperationException(AnimationLabel(
                    "追加できるレイヤー数を超えています。", "The track has reached its layer limit."));
                string label = name;
                for (int suffix = 2; track.Layers.Any(l => l.name == label); suffix++) label = name + " " + suffix;
                var layer = new MotionLayer { name = label, keys = keys[i].ToList() };
                layer.clips.Add(new ClipPlacement { start = first, length = last - first, sourceStart = first, sourceEnd = last });
                layer.Validate();
                edits.Add((track, layer, track.ActiveLayer, track.ActiveClip));
                count += layer.keys.Count;
            }
            if (edits.Count == 0 && !(switches?.Count > 0)) return count;
            var history = edits.Select(edit => edit.track)
                .Concat(switches?.Select(change => change.Track) ?? Enumerable.Empty<MotionTrack>())
                .Distinct().Select(track => new KeyChange { Track = track, Frame = frame,
                    PreviousDraft = frame >= first && frame <= last && track.HasDraft(frame) ? track.CurrentValue : null }).ToArray();
            void Replay(MotionTrack _, bool forward)
            {
                StopPlayback();
                if (switches?.Count > 0)
                    ApplyTimelineKeyChanges(switches, forward);
                foreach (var edit in edits)
                {
                    var track = edit.track;
                    track.Revision++;
                    if (forward) track.Layers.Add(edit.layer);
                    else track.Layers.Remove(edit.layer);
                    track.ActiveLayer = forward ? edit.layer.id : edit.oldLayer;
                    track.ActiveClip = forward ? edit.layer.clips[0].id : edit.oldClip;
                }
                foreach (var change in history)
                {
                    if (frame >= first && frame <= last || !change.Track.HasDraft(frame)) change.Track.Seek(frame);
                    if (!forward && change.Frame == frame && change.PreviousDraft != null)
                        change.Track.Restore(change.PreviousDraft);
                }
                InvalidateChangedActors(history);
                ForEachActor(calculationOrder, RefreshRigPreview);
                if (actor == owner && edits.Count > 0 && edits.All(edit => edit.track != selectedTrack)) SelectTrack(edits[0].track);
                SyncControls();
                ChangeLayerContext();
                SyncRibbonSeek();
            }
            Replay(null, true);
            history[0].Replay = Replay;
            undo.Push(history);
            redo.Clear();
            RefreshKeyButtons();
            return count + (switches?.Count ?? 0);
        }
    }
}
