using System;
using System.IO;
using System.Linq;
using AvaAvaDance.Bindings;
using UnityEngine;

namespace AvaAvaDance
{
    public sealed partial class DanceApp
    {
        void CheckTimelineRetiming(string directory)
        {
            void Check(bool ok, string message)
            { if (!ok) throw new InvalidOperationException("Timeline retiming: " + message); }

            var oldSceneTracks = sceneTracks.ToArray();
            var originals = EditableTracks().Select(e => e.track).Distinct()
                .Select(t => (track: t, draft: t.CurrentValue, revision: t.Revision)).ToArray();
            var oldUndo = undo.ToArray(); var oldRedo = redo.ToArray();
            var oldClipboard = keyClipboard.ToArray();
            var oldKeys = selectedKeys.ToArray(); var oldRows = selectedRows.ToArray(); var oldBones = boneSelection.ToArray();
            var old = (modelMode, selectedTrack, sceneSelection, activeProp, frame, firstFrame, firstRow,
                rangeSelected, physicsMode, forceOnPlayback, scrubSound);
            var playback = (playing, playbackRange, playStart, playEnd, startedAt, audioCycle);
            double elapsed = Time.unscaledTimeAsDouble - startedAt;
            string oldStatus = status.text;
            var bone = new MotionTrack<BonePose>("Retiming bone " + Guid.NewGuid().ToString("N"), BonePose.Rest, BonePose.Blend, _ => { });
            var morph = new MotionTrack<float>("Retiming morph " + Guid.NewGuid().ToString("N"), 0, Mathf.Lerp, _ => { });
            var curve = new EaseCurve { custom = true, a = new Vector2(.2f, .1f), b = new Vector2(.7f, .9f) };
            BonePose Pose(int at) => new BonePose { Position = new Vector3(at * .1f, 0, 0), Rotation = Quaternion.Euler(0, at, 0),
                PhysicsOff = at == 2, Curves = CurveSet.With(null, 0, curve) };
            try
            {
                StopPlayback(); physicsMode = PhysicsMode.None; forceOnPlayback = false; scrubSound = false;
                sceneTracks.Add(bone); sceneTracks.Add(morph);
                foreach (int at in new[] { 1, 2, 4, 90 }) { bone.Write(at, Pose(at)); morph.Write(at, at / 100f); }
                morph.Write(2, new MorphKey { Weight = .8f, Curve = curve });
                var beforeBone = bone.Frames.ToDictionary(f => f, bone.SnapshotKey);
                var beforeMorph = morph.Frames.ToDictionary(f => f, morph.SnapshotKey);
                ChangeMode(false); SelectTrack(bone); SetFrame(0);
                SelectTrack(morph);
                SelectKeys(2, 2, false);
                AdjustKeys(Command.AdjustMorphs);
                modal.Query<FloatField>().ToList().Single().value = .5f;
                ClickSmokeButton(modal.Query<Button>().ToList().Single(b => b.text == "OK"));
                Check(Equals(morph.KeyAt(2), .4f) && morph.CurveAt(2).Equals(curve), "scale a curved expression without losing its interpolation");
                ApplyHistory(false);
                SelectTrack(bone);
                var selected = new MotionTrack[] { bone, morph }.SelectMany(t => new[] { 1, 2, 4 }.Select(f => (track: t, frame: f))).ToArray();
                var batch = PlanTimeScale(selected, 0, .5);
                Check(batch.MergedCount == 2 && batch.OverwrittenCount == 0, "dense compression reports merged keys");
                int history = undo.Count;
                ApplyTimeScale(batch);
                Check(undo.Count == history + 1 && bone.Frames.SequenceEqual(new[] { 0, 1, 2, 90 }), "single history transaction and compressed frames");
                Check(Equals(bone.KeyAt(1), beforeBone[2]), "bone curves, physics flag move together");
                Check(Equals(morph.KeyAt(1), .8f) && morph.CurveAt(1).Equals(curve), "morph curve moves with weight");
                Check(Equals(bone.KeyAt(90), beforeBone[90]) && Equals(morph.SnapshotKey(90), beforeMorph[90]), "unselected keys unchanged");
                ApplyHistory(false);
                Check(beforeBone.All(k => Equals(bone.SnapshotKey(k.Key), k.Value)) && bone.Frames.Count == beforeBone.Count &&
                    beforeMorph.All(k => Equals(morph.SnapshotKey(k.Key), k.Value)) && morph.Frames.Count == beforeMorph.Count, "one undo restores compressed keys and metadata");
                ApplyHistory(true);
                Check(bone.KeyAt(4) == null && Equals(morph.KeyAt(1), .8f), "redo restores retimed data");
                history = undo.Count;
                ApplyTimeScale(PlanTimeScale(new[] { (track: (MotionTrack)bone, frame: 1) }, 0, 1));
                Check(undo.Count == history, "factor one leaves history unchanged");

                object zero = bone.SnapshotKey(0);
                var ontoZero = PlanTimeScale(new[] { (track: (MotionTrack)bone, frame: 1) }, 0, .1);
                Check(ontoZero.OverwrittenCount == 1, "unselected zero overwrite is visible");
                ApplyTimeScale(ontoZero);
                Check(bone.KeyAt(0) != null, "zero remains a valid initial key");
                ApplyHistory(false);
                Check(Equals(bone.SnapshotKey(0), zero), "zero overwrite undo restores both keys");

                var baseKeys = bone.Frames.ToDictionary(f => f, bone.SnapshotKey);
                var layer = new MotionLayer { name = "Retiming layer" };
                var shared = new LayerSource { name = "Shared retiming source" };
                foreach (int at in new[] { 0, 2, 4 }) shared.Write(at, Pose(at));
                layer.sources.Add(shared);
                var first = new ClipPlacement { start = 10, source = shared.id, sourceEnd = 4, cycles = 1 };
                var second = new ClipPlacement { start = 20, source = shared.id, sourceEnd = 4, cycles = 1 };
                layer.clips.Add(first); layer.clips.Add(second); layer.Validate();
                bone.Layers.Add(layer); bone.ActiveLayer = layer.id; bone.ActiveClip = first.id;
                SetFrame(2); SelectKeys(2, 2, false);
                Check(selectedKeys.Count == 0, "source frame outside its placement must not be selected");
                SetFrame(12); SelectKeys(12, 12, false);
                Check(selectedKeys.SetEquals(new[] { ((MotionTrack)bone, 2) }), "column selection maps document time to clip time");
                AdjustKeys(Command.AdjustBones);
                modal.Query<FloatField>().ToList().First().value = 2;
                ClickSmokeButton(modal.Query<Button>().ToList().Single(b => b.text == "OK"));
                Check(shared.At(2).Value.position == 2 * Pose(2).Position && Equals(bone.SnapshotKey(2), baseKeys[2]),
                    "clip adjustment only affects the selected source");
                ApplyHistory(false);
                morph.Write(12, .7f);
                SelectKeys(12, 12, false);
                SelectDocumentKeys(morph, 12, 12);
                CopyKey();
                SetFrame(13);
                PasteKeys();
                Check(shared.At(3).Value.position == Pose(2).Position && Equals(morph.KeyAt(13), .7f) && morph.KeyAt(23) == null,
                    "pasting a column keeps clip and base keys aligned in document time");
                ApplyHistory(false);
                morph.Write(12, null);
                SelectTrack(bone);
                layer.Write(0, Pose(1));
                second.parent = first.id;
                EditClip();
                ClickSmokeButton(modal.Q<Button>("clip-delete"));
                Check(bone.Target.clips.Count == 0 && bone.Target.muted && bone.Target.keys.Count == 1 &&
                    bone.Sample(0).Position == ((BonePose)baseKeys[0]).Position, "deleting last placement keeps source motion inactive");
                ApplyHistory(false);
                second.parent = null;
                layer.keys.Clear();
                SetFrame(10); history = undo.Count;
                ApplyTimeScale(PlanTimeScale(bone.EditFrames.Select(f => (track: (MotionTrack)bone, frame: f)), 0, .5));
                Check(undo.Count == history + 1 && shared.keys.Select(k => k.frame).SequenceEqual(new[] { 0, 1, 2 }), "clip source is the edited layer");
                Check(baseKeys.All(k => Equals(bone.SnapshotKey(k.Key), k.Value)) && bone.Frames.Count == baseKeys.Count, "retiming a layer leaves base keys unchanged");
                Check(layer.Contribution(11).position == Pose(2).Position && layer.Contribution(21).position == Pose(2).Position &&
                    first.start == 10 && second.start == 20 && first.sourceEnd == 4, "both clips use retimed source without moving their placements");
                ApplyHistory(false);
                Check(shared.keys.Select(k => k.frame).SequenceEqual(new[] { 0, 2, 4 }) && bone.ActiveLayer == layer.id && bone.ActiveClip == first.id, "layer undo restores keys and editing context");
                ApplyHistory(true);
                Check(shared.keys.Select(k => k.frame).SequenceEqual(new[] { 0, 1, 2 }), "layer redo");

                Directory.CreateDirectory(directory);
                string path = Path.Combine(directory, "timeline-retiming.avamotion");
                sceneTracks.Clear(); sceneTracks.Add(bone); sceneTracks.Add(morph);
                SaveMotion(path);
                bone.Write(1, BonePose.Rest); shared.keys.Clear(); morph.Write(1, .01f);
                LoadMotion(path);
                Check(bone.KeyAt(1) is BonePose restored && restored.Position == Pose(2).Position && restored.PhysicsOff &&
                    CurveSet.Get(restored.Curves, 0).Equals(curve), "avamotion restores retimed bone data");
                Check(Equals(morph.KeyAt(1), .8f) && morph.CurveAt(1).Equals(curve), "avamotion restores retimed morph curve");
                Check(bone.ActiveLayer == layer.id && bone.ActiveClip == first.id && bone.EditFrames.SequenceEqual(new[] { 0, 1, 2 }) &&
                    bone.Target.clips.Count == 2 && bone.Target.clips.All(c => c.source == shared.id), "avamotion restores shared clip sources and active target");
                CheckMaterialRipple(bone, morph);
                Debug.Log("AVA_TIMELINE_RETIMING PASS compression, overwrites, metadata, one-step undo/redo, shared layer source and avamotion round trip");
            }
            finally
            {
                StopPlayback();
                sceneTracks.Clear(); sceneTracks.AddRange(oldSceneTracks);
                sceneSelection = old.sceneSelection; activeProp = old.activeProp;
                ChangeMode(old.modelMode); SelectTrack(old.selectedTrack); SetFrame(old.frame);
                foreach (var entry in originals) { entry.track.Restore(entry.draft); entry.track.Revision = entry.revision; }
                physicsMode = old.physicsMode; forceOnPlayback = old.forceOnPlayback; scrubSound = old.scrubSound;
                sceneSelection = old.sceneSelection; activeProp = old.activeProp;
                selectedKeys.Clear(); selectedKeys.UnionWith(oldKeys); rangeSelected = old.rangeSelected;
                selectedRows.Clear(); selectedRows.UnionWith(oldRows); boneSelection.Clear(); boneSelection.AddRange(oldBones);
                undo.Clear(); foreach (var change in oldUndo.Reverse()) undo.Push(change);
                redo.Clear(); foreach (var change in oldRedo.Reverse()) redo.Push(change);
                keyClipboard.Clear(); keyClipboard.AddRange(oldClipboard);
                firstRow = old.firstRow; SetFirstFrame(old.firstFrame);
                ForEachActor(calculationOrder, RefreshRigPreview); RestoreSolvedPose(); ApplyView(); SyncControls(); RefreshKeyButtons();
                playbackRange = playback.playbackRange; playStart = playback.playStart; playEnd = playback.playEnd; audioCycle = playback.audioCycle;
                startedAt = playback.playing ? Time.unscaledTimeAsDouble - elapsed : playback.startedAt;
                if (playback.playing) { playing = true; playButton.text = "停止"; PlayAudioAt(frame); }
                status.text = oldStatus;
            }
        }

        void CheckMaterialRipple(MotionTrack<BonePose> observer, MotionTrack<float> morph)
        {
            void Check(bool success, string name)
            { if (!success) throw new InvalidOperationException("Material ripple: " + name); }
            const int cut = 11, length = 5;
            var target = actor.bones[0].Track;
            var before = target.Frames.ToDictionary(f => f, target.SnapshotKey);
            var edits = Enumerable.Range(cut, length).Select(f => new KeyChange {
                Track = target, Frame = f, After = new BonePose { Position = new Vector3(f, 0, 0), Rotation = Quaternion.identity }
            }).ToArray();
            var oldMarks = bookmarks.ToArray();
            var oldMemos = bookmarkMemos.ToArray();
            var passive = Enumerable.Range(0, 96).Select(i => observer.Sample(i)).ToArray();
            var face = Enumerable.Range(0, 96).Select(i => morph.Sample(i)).ToArray();
            int history = undo.Count;
            var targetLayer = new MotionLayer { name = "Ripple destination layer" };
            targetLayer.Write(cut, new BonePose { Position = Vector3.right, Rotation = Quaternion.Euler(0, 48, 0) });
            target.Layers.Add(targetLayer);
            var oldAudio = soundtrack.clip;
            int oldStart = audioStartFrame;
            var sample = AudioClip.Create("Ripple test", 48000, 1, 48000, false);
            var source = gameObject.AddComponent<AudioSource>();
            var mix = new MixClip { id = Guid.NewGuid().ToString("N"), name = "Cue", start = cut };
            var camera = new MotionTrack<CameraPose>("Ripple camera", CameraPose.Initial, CameraPose.Blend, _ => { });
            var dormant = CameraPose.Initial; dormant.Inactive = true; dormant.Distance = 50;
            var arrival = CameraPose.Initial; arrival.Distance = 72;
            camera.Write(cut, dormant); camera.Write(35, arrival);
            var distances = Enumerable.Range(0, 48).Select(i => camera.Sample(i).Distance).ToArray();
            var exposure = finishTracks[FinishIndex(3, 0)];
            var originalExposure = exposure.Capture();
            try
            {
                sceneTracks.Add(camera);
                exposure.Write(cut, new FinishValue(.5f));
                exposure.Write(cut + length, new FinishValue(1.5f));
                soundtrack.clip = sample; audioStartFrame = 0;
                source.playOnAwake = false; source.clip = sample; mixTracks.Add((mix, source));
                bookmarks.Clear(); bookmarkMemos.Clear();
                bookmarks.Add(MaxFrame);
                try { CommitMaterialInsertion(cut, length, edits); throw new InvalidOperationException("overflow accepted"); }
                catch (ArgumentOutOfRangeException) { }
                Check(undo.Count == history && target.Frames.Count == before.Count && before.All(k => Equals(k.Value, target.SnapshotKey(k.Key))) &&
                    observer.Target.clips[1].start == 20, "overflow is atomic across owners");
                bookmarks.Clear(); bookmarks.Add(cut); bookmarks.Add(cut + length); bookmarkMemos.Add(cut, "目印");
                CommitMaterialInsertion(cut, length, edits);
                void CheckInserted()
                {
                    Check(undo.Count == history + 1 && edits.All(e => target.KeyAt(e.Frame) != null &&
                        Vector3.Distance(target.Sample(e.Frame).Position, ((BonePose)e.After).Position) < .0001f &&
                        Quaternion.Angle(target.Sample(e.Frame).Rotation, ((BonePose)e.After).Rotation) < .05f),
                        "composed material poses with an existing layer in one undo group");
                    Check(bookmarks.SetEquals(new[] { cut + length, cut + length * 2 }) && bookmarkMemos[cut + length] == "目印",
                        "bookmarks and memos shift together");
                    Check(audioStartFrame == 0 && mix.start == cut + length, "crossing soundtrack stays in place and a later cue moves");
                    Check(exposure.KeyAt(cut) == null && ((FinishValue)exposure.KeyAt(cut + length)).Number == .5f &&
                        ((FinishValue)exposure.KeyAt(cut + 2 * length)).Number == 1.5f, "finish keys shift together, including overlapping destinations");
                    Check(camera.KeyAt(cut + length) is CameraPose inactive && inactive.Inactive && inactive.Distance == dormant.Distance,
                        "disabled camera key retains its value at its new frame");
                    Check(observer.Target.clips[1].start == 20 + length && observer.EditFrames.SequenceEqual(new[] { 0, 1, 2 }),
                        "shared clip sources retain local time");
                    for (int i = 0; i < passive.Length; i++)
                    {
                        int original = i < cut ? i : Math.Max(cut, i - length);
                        Check(Vector3.Distance(observer.Sample(i).Position, passive[original].Position) < .0005f &&
                            Quaternion.Angle(observer.Sample(i).Rotation, passive[original].Rotation) < .06f &&
                            Mathf.Abs(morph.Sample(i) - face[original]) < .0001f, "passive curve and clip at " + i);
                        if (i < distances.Length) Check(Math.Abs(camera.Sample(i).Distance - distances[original]) < .0001f,
                            "disabled camera key and visible hold at " + i);
                    }
                }
                CheckInserted();
                var copy = JsonUtility.FromJson<MotionLayer>(JsonUtility.ToJson(observer.Target));
                copy.Validate();
                Check(copy.clips[0].Map(cut + 2, out float held, out _) && held == 1, "clip holds survive serialization");
                ApplyHistory(false);
                Check(before.Count == target.Frames.Count && before.All(k => Equals(k.Value, target.SnapshotKey(k.Key))) &&
                    observer.Target.clips[1].start == 20 && bookmarks.Contains(cut) && bookmarkMemos[cut] == "目印" &&
                    mix.start == cut && audioStartFrame == 0, "undo restores owners and metadata");
                ApplyHistory(true); CheckInserted();
                ApplyHistory(false);
                Check(((FinishValue)exposure.KeyAt(cut)).Number == .5f && ((FinishValue)exposure.KeyAt(cut + length)).Number == 1.5f,
                    "undo restores finish timing");
                exposure.Write(0, new FinishValue(.1f));
                exposure.Write(cut, new FinishValue(.5f, Controls(64, 0, 64, 127)));
                var levels = Enumerable.Range(0, cut + length + 1).Select(f => exposure.Sample(f)).ToArray();
                foreach (int split in new[] { cut - 3, cut })
                {
                    CommitMaterialInsertion(split, length, edits.Select(e => new KeyChange {
                        Track = target, Frame = e.Frame + split - cut, After = e.After
                    }));
                    for (int i = 0; i < levels.Length; ++i)
                        Check(Mathf.Abs(exposure.Sample(i < split ? i : i + length) - levels[i]) < .001f,
                            "finish interpolation changed across insertion at " + split + ", original " + i);
                    ApplyHistory(false);
                    Check(exposure.Frames.Count == 3 && ((FinishValue)exposure.KeyAt(cut)).Curve.custom, "undo split finish curve");
                }
                SetFrame(cut);
                var draft = target.Sample(cut);
                draft.Position += Vector3.up * .045f;
                target.Preview(draft);
                CommitMaterialInsertion(cut, length, edits);
                Check(!target.HasDraft(cut), "insert shows the inserted pose");
                ApplyHistory(false);
                Check(target.Current.Position == draft.Position, "insert undo restores the unregistered pose");
                PlaceMotion(MotionPlacement.Overwrite, cut, length, edits.ToList());
                Check(target.KeyAt(cut) != null && exposure.KeyAt(cut) != null && mix.start == cut, "overwrite is local to the target");
                ApplyHistory(false);
                Check(target.Current.Position == draft.Position, "overwrite undo restores the unregistered pose");
                PlaceMotion(MotionPlacement.Layer, cut, 1, edits.Take(1).ToList());
                Check(!target.HasDraft(cut), "the new layer is visible immediately");
                before.TryGetValue(cut, out object basePose);
                Check(target.Layers.Count > 1 && target.Target != targetLayer && Equals(target.KeyAt(cut), basePose) &&
                    Vector3.Distance(target.Sample(cut).Position, ((BonePose)edits[0].After).Position) < .0001f, "single pose layer preserves base");
                var single = target.Target.clips.Single();
                Check(single.FirstFrame == cut && single.EndFrame == cut && single.Map(cut, out float local, out _) &&
                    local == cut && !single.Map(cut + 1, out _, out _), "pose occupies a single frame");
                PlaceMotion(MotionPlacement.Layer, cut, 1, edits.Take(1).ToList());
                Check(target.Layers.Count == 3 && undo.Count == history + 2, "an explicit identical pose layer gets its own undo");
                ApplyHistory(false);
                ApplyHistory(false);
                Check(!target.Layers.Any(layer => layer.name == AnimationLabel("モーション素材", "Motion material")), "undo pose layer");
                Check(target.Current.Position == draft.Position, "layer undo restores the unregistered pose");
            }
            finally
            {
                if (undo.Count > history) ApplyHistory(false);
                target.Layers.Remove(targetLayer);
                exposure.Load(originalExposure);
                sceneTracks.Remove(camera);
                mixTracks.Remove((mix, source)); soundtrack.clip = oldAudio; audioStartFrame = oldStart;
                Destroy(source); Destroy(sample);
                bookmarks.Clear(); bookmarks.UnionWith(oldMarks);
                bookmarkMemos.Clear(); foreach (var pair in oldMemos) bookmarkMemos.Add(pair.Key, pair.Value);
            }
        }
    }
}
