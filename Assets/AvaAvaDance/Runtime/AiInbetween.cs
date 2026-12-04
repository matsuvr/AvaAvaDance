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
            var document = documentGeneration;
            var selection = selectedKeys.Where(key => owner.modelTracks.Contains(key.track))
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

            ShowDialog(AnimationLabel("AI中割り", "AI inbetweening"), out var body);
            var first = new IntegerField(AnimationLabel("開始フレーム", "First frame")) { name = "inbetween-first", value = start, isDelayed = true };
            var last = new IntegerField(AnimationLabel("終了フレーム", "Last frame")) { name = "inbetween-last", value = end, isDelayed = true };
            body.Add(first);
            body.Add(last);
            var stop = Option("inbetween-stop", "キーフレームごとに停止", "Stop at each keyframe", false);
            var feet = Option("inbetween-feet", "足滑り補正", "Reduce foot sliding", true);
            var wrist = Option("inbetween-wrists", "手首に通常補間を使用", "Use regular wrist interpolation", true);
            var thin = Option("inbetween-thin", "キーフレームの間引き", "Reduce generated keyframes", false);
            var precision = Option("inbetween-fp16", "対応GPUで混合FP16を使用", "Use mixed FP16 on supported GPUs", false);
            body.Add(new Label(AnimationLabel("初回はNVIDIAのモデルを取得します。FP32は約758 MBです。",
                "First use downloads the NVIDIA model. FP32 is about 758 MB.")));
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
                var anchors = InbetweenAnchors(owner, first.value, last.value);
                if (!anchors.Zip(anchors.Skip(1), (a, b) => b - a).Any(gap => gap >= MotionBricksRange.ShortInterval))
                {
                    error.text = AnimationLabel("範囲内に、4フレーム以上離れたポーズキーが必要です。",
                        "The range needs pose keys at least four frames apart.");
                    return;
                }
                StartCoroutine(RunInbetween(owner, anchors, stop.value, feet.value, wrist.value, thin.value, precision.value));
            });
            Action(buttons, AnimationLabel("キャンセル", "Cancel"), true, CloseDialog);

            Toggle Option(string name, string ja, string en, bool value)
            {
                var field = new Toggle(AnimationLabel(ja, en)) { name = name, value = value };
                body.Add(field);
                return field;
            }
        }

        static int[] InbetweenAnchors(Actor owner, int first, int last)
        {
            var body = MotionBricksRetarget.Roles.Where(role => role.HasValue)
                .Where(role => owner.humanBones.ContainsKey(role.Value)).Select(role => owner.humanBones[role.Value]).ToHashSet();
            var tracks = owner.bones.Where(b => body.Contains(b.Joint) || owner.logicalControls.Contains(b.Track) ||
                owner.ikChains.Any(chain => chain.Handle == b && body.Contains(chain.Tip))).Select(b => (MotionTrack)b.Track);
            return tracks.Append(owner.modelSwitch).Where(t => t != null).SelectMany(t =>
                DocumentKeys(t, null, first, last).Concat(t.Layers.Where(l => !l.muted).SelectMany(l =>
                    l.clips.Count == 0 ? DocumentKeys(t, l, first, last) :
                    l.clips.SelectMany(clip => ClipKeys(l, clip, first, last))))).Distinct().OrderBy(f => f).ToArray();
        }

        sealed class InbetweenProgress
        {
            internal string Stage;
            internal float Fraction;
            internal InbetweenProgress(string stage, float fraction) { Stage = stage; Fraction = fraction; }
        }

        IEnumerator RunInbetween(Actor owner, int[] anchors, bool stop, bool feet, bool wrist, bool thin, bool half,
            bool cpuOnly = false, Action<string, double> measure = null)
        {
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
                    int pieces = MotionBricksRange.Pieces(distance);
                    for (int part = 0; part < pieces && Current(); part++)
                    {
                        try
                        {
                            int a = first + (int)((long)distance * part / pieces);
                            int b = first + (int)((long)distance * (part + 1) / pieces);
                            bool easeIn = stop && a == first;
                            bool easeOut = stop && b == last;
                            int directionLimit = b < last || i + 1 == anchors.Length ? last : anchors[i + 1];
                            intervals.Add(new MotionBricksRange.Interval
                            {
                                First = a, Last = b, EaseIn = easeIn, EaseOut = easeOut,
                                Context = Enumerable.Range(-3, 4).Select(d => Capture(easeIn ? a : Math.Max(0, a + d))).ToArray(),
                                Targets = Enumerable.Range(0, 4).Select(d => Capture(easeOut ? b : Math.Min(directionLimit, b + d))).ToArray()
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
                    var task = Task.Run(() => backend.Generate(range, half, cpuOnly, (stage, fraction) =>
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
                                samples.Add(protectedFrames.Contains(at) ? rig.Identity(at) :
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
                        foreach (int index in thin ? rig.Thin(samples) : Enumerable.Range(0, samples.Count))
                            for (int bone = 0; bone < curves.Length; bone++)
                                curves[bone][samples[index][bone].frame] = samples[index][bone];
                    }
                    if (failure == null && Current())
                    {
                        try
                        {
                            measure?.Invoke("retarget", retargetTicks * 1000.0 / Stopwatch.Frequency);
                            foreach (int at in anchors)
                                for (int i = 0; i < curves.Length; i++)
                                {
                                    var zero = LayerKey.Identity;
                                    zero.frame = at;
                                    curves[i][at] = zero;
                                }
                            long started = Stopwatch.GetTimestamp();
                            int count = CommitMotionLayers(owner, rig.Tracks, curves, anchors[0], anchors[anchors.Length - 1], title);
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

        int CommitMotionLayers(Actor owner, MotionTrack[] tracks, SortedDictionary<int, LayerKey>[] keys,
            int first, int last, string name, List<KeyChange> switches = null)
        {
            var edits = new List<(MotionTrack track, MotionLayer layer, string oldLayer, string oldClip)>();
            int count = 0;
            for (int i = 0; i < tracks.Length; i++)
            {
                if (keys[i].Values.All(k => k.position == Vector3.zero && k.rotation == Quaternion.identity)) continue;
                var track = tracks[i];
                if (track.Layers.Count >= 256) throw new InvalidOperationException(AnimationLabel(
                    "追加できるレイヤー数を超えています。", "The track has reached its layer limit."));
                var layer = new MotionLayer { name = name, keys = keys[i].Values.ToList() };
                layer.clips.Add(new ClipPlacement { start = first, length = last - first, sourceStart = first, sourceEnd = last });
                layer.Validate();
                edits.Add((track, layer, track.ActiveLayer, track.ActiveClip));
                count += layer.keys.Count;
            }
            if (edits.Count == 0 && !(switches?.Count > 0)) return count;
            void Replay(MotionTrack _, bool forward)
            {
                StopPlayback();
                if (switches?.Count > 0)
                {
                    foreach (var change in switches) change.Track.Write(change.Frame, forward ? change.After : change.Before);
                    owner.modelSwitch.Seek(frame);
                }
                foreach (var edit in edits)
                {
                    var track = edit.track;
                    object draft = track.HasDraft(frame) ? track.CurrentValue : null;
                    track.Revision++;
                    if (forward) track.Layers.Add(edit.layer);
                    else track.Layers.Remove(edit.layer);
                    track.ActiveLayer = forward ? edit.layer.id : edit.oldLayer;
                    track.ActiveClip = forward ? edit.layer.clips[0].id : edit.oldClip;
                    if (draft == null) track.Seek(frame);
                }
                ClearSimulation(owner);
                ForEachActor(calculationOrder, RefreshRigPreview);
                if (actor == owner && edits.Count > 0 && edits.All(edit => edit.track != selectedTrack)) SelectTrack(edits[0].track);
                SyncControls();
                ChangeLayerContext();
                SyncRibbonSeek();
            }
            Replay(null, true);
            var history = edits.Select(edit => new KeyChange { Track = edit.track })
                .Concat(switches?.Take(1) ?? Enumerable.Empty<KeyChange>()).ToArray();
            history[0].Replay = Replay;
            undo.Push(history);
            redo.Clear();
            RefreshKeyButtons();
            return count + (switches?.Count ?? 0);
        }
    }
}
