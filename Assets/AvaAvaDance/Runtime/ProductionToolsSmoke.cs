using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using UnityEngine;
using AvaAvaDance.Bindings;

namespace AvaAvaDance
{
    public sealed partial class DanceApp
    {
        void CheckCutEditing(string directory)
        {
            void Check(bool ok, string message)
            {
                if (!ok) throw new InvalidOperationException("Camera editor: " + message);
            }
            SetShotRig(true);
            SetFrame(48);
            SelectCut(0);
            Check(frame == 48 && CanSplitCut, "select inside a cut preserves the playhead");
            ClickSmokeButton(splitCut);
            Check(selectedCut == 48 && !CanSplitCut && shotTrack.Sample(48) == 0, "split retains identical adjacent cameras");
            ClickSmokeButton(assignCut[1]);
            SetCutCamera(96, 2);
            Check(shotTrack.Sample(47) == 0 && shotTrack.Sample(48) == .5f && shotTrack.Sample(95) == .5f &&
                shotTrack.Sample(96) == 1 && CutAt(MaxFrame).camera == 2, "half-open cuts and inclusive last frame");
            SetFrame(72);
            SelectCut(55);
            SplitCut();
            Check(shotTrack.Sample(72) == .5f && selectedCut == 72 && frame == 72, "B split at 72");
            ClickSmokeButton(assignCut[0]);
            Check(shotTrack.Sample(71) == .5f && shotTrack.Sample(72) == 0 && shotTrack.Sample(96) == 1, "change only the latter half");
            ApplyHistory(false); ApplyHistory(false);
            Check(shotTrack.KeyAt(72) == null && shotTrack.Sample(72) == .5f, "undo split and camera change");
            ApplyHistory(true); ApplyHistory(true);
            Check(shotTrack.Sample(72) == 0, "redo split and camera change");
            SelectCut(72); DeleteCut();
            Check(shotTrack.Sample(72) == .5f && selectedCut == 48, "delete extends earlier cut");
            var clipped = ShotLaneState(55, 18, 8)["segments"][0];
            Check((int)clipped[0] == 55 && (int)clipped[4] == 48 && (bool)clipped[5], "clipping retains true start and selection");

            SetFirstFrame(44);
            int prior = undo.Count;
            Vector2 Point(int at) => shotLane.LocalToWorld(new Vector2(NameWidth + (at - firstFrame) * FrameWidth, 9));
            void Down() => shotLane.SendEvent(new PointerDownEvent { position = Point(48) });
            void Move(int at) => shotLane.SendEvent(new PointerMoveEvent { position = Point(at) });
            Down(); Move(128);
            Check(proposedCut == 95 && shotTrack.KeyAt(48) != null, "minimum width on right and temporary position");
            Move(-3);
            Check(proposedCut == 1, "minimum width on left");
            shotLane.SendEvent(new KeyDownEvent { keyCode = KeyCode.Escape });
            shotLane.SendEvent(new KeyUpEvent { keyCode = KeyCode.Escape });
            Check(movingCut < 0 && undo.Count == prior, "Escape discards trim");
            Down(); Move(58); shotLane.ReleasePointer(PointerId.mousePointerId);
            Check(movingCut < 0 && undo.Count == prior, "capture loss discards trim");
            Down(); Move(60);
            shotLane.SendEvent(new PointerUpEvent { position = Point(60) });
            Check(undo.Count == prior + 1 && shotTrack.KeyAt(48) == null && shotTrack.Sample(59) == 0 &&
                shotTrack.Sample(60) == .5f && shotTrack.Sample(96) == 1, "one edit moves only the shared boundary");
            ApplyHistory(false);
            Check(shotTrack.Sample(48) == .5f && shotTrack.KeyAt(60) == null, "undo trim");
            SetFrame(48); SelectCut(48);
            var focus = InspectorFinish(0);
            finishFields[0].value = 2;
            Check(focus.Camera == 1 && focus.Frames.Count == 0 && Lens(0).focus == 3, "B static focus is isolated");
            var ctx = new DesktopContext { element = finishFields[0] };
            AddSceneContext(ctx);
            Check(ctx.Valid() && ctx.actions[0] != null && ctx.actions[1] == null, "focus key context menu");
            ctx.actions[0]();
            SetFrame(96);
            Check(EditingCamera == cameraB && ViewCamera == cameraC && !ctx.Valid(), "preview and stale menu are independent of B");
            finishFields[0].value = 6;
            Check(focus.Draft == 6 && focus.Sample(96) == 2, "unregistered focus remains local");
            ClickSmokeButton(finishMarks[0]);
            SetFrame(72);
            Check(focus.Number == 4 && CurrentCameraLook.focus == 4 && InspectorFinish(0) == focus, "B focus interpolation");
            finishFields[0].value = 8;
            Check(selectedTrack == focus && focus.Draft == 8, "focus draft targets its own channel");
            var drafts = CaptureProject().finishDrafts;
            ApplyHistory(false);
            Check(finishFields[0].value == 4 && CurrentCameraLook.focus == 4, "undo focus draft");
            RestoreFinishDrafts(drafts);
            RegisterSelection();
            Check(focus.Sample(72) == 8 && !focus.Draft.HasValue, "register recovered focus draft");
            ApplyHistory(false);
            Check(focus.Number == 8 && focus.Sample(72) == 4, "undo registration restores pending focus");
            finishFields[0].value = 9;
            SetFrame(0);
            Check(!focus.Draft.HasValue && EditingCamera == cameraB && CurrentCameraLook.focus == 3, "seek discards draft and uses A lens");
            SetFrame(72);
            finishFields[1].value = 3;
            depthEnabled.value = false;
            Check(CurrentCameraLook.blur == 0 && InspectorFinish(1).Number == 3 && !Lens(0).disabled, "per-camera depth bypass");
            ApplyHistory(false);
            Check(CurrentCameraLook.blur == 3, "undo depth switch");
            SetFrame(48); ShowCameraLook();
            var glow = InspectorFinish(2);
            KeyFinish(glow);
            SetFrame(144); finishFields[2].value = 2; KeyFinish(glow);
            SetFrame(96);
            Check(CurrentCameraLook.glow == 1 && CurrentCameraLook.focus == 3 && CurrentCameraLook.exposure == 0 &&
                CurrentCameraLook.saturation == 1, "global glow crosses B to C");
            finishFields[2].value = 1.5f;
            SelectTrack(cameraTrack);
            Check(glow.Draft == 1.5f && glow.Sample(96) == 1, "track selection preserves finish draft");
            string path = Path.Combine(directory, "cuts.avaproject");
            WriteProjectFile(path, CaptureProject());
            using var file = File.OpenRead(path);
            var read = ReadArchive(file, new List<byte[]>(), CancellationToken.None);
            Check(read.finishVersion == 1 && read.display.lenses[1].blur == 3 &&
                read.sceneMotion.tracks.Single(t => t.name == ShotTrackName).frames.SequenceEqual(new[] { 0, 48, 96 }), "serialized camera tracks");
            RestoreFinishChannels(read.finishChannels);
            RestoreFinishDrafts(read.finishDrafts);
            Check(glow.Draft == 1.5f && glow.Number == 1.5f, "archive restores pending finish edits");
            Check(focus.Sample(72) == 4 && glow.Sample(96) == 1 && finishTracks[0].Frames.Count == 0, "camera channels round trip");
            CommitFinishKeys(new[] { new KeyChange { Track = glow, Frame = 48 }, new KeyChange { Track = glow, Frame = 144 } });
            Check(CurrentCameraLook.glow == 0, "last glow deletion restores static value");
            viewOptions.lenses = null;
            RestoreFinishChannels(null);
            viewOptions.look = null;
            SetShotRig(false);
            SelectTrack(cameraTrack);
        }

        void CheckProductionTools(string directory)
        {
            void Check(bool ok, string name) { if (!ok) throw new InvalidOperationException("Production tools: " + name); }
            var original = (modelMode, selectedTrack, frame, viewOptions.trace, viewOptions.look);
            var history = undo.ToArray(); var future = redo.ToArray();
            var originalFinish = CaptureFinishChannels();
            var originalLenses = viewOptions.lenses;
            byte[] Wave(short value) {
                using var stream = new MemoryStream(); using var writer = new BinaryWriter(stream);
                const int samples = 3200;
                void Tag(string tag) => writer.Write(Encoding.ASCII.GetBytes(tag));
                Tag("RIFF"); writer.Write(36+samples*2); Tag("WAVE"); Tag("fmt "); writer.Write(16);
                writer.Write((short)1); writer.Write((short)1); writer.Write(48000); writer.Write(96000);
                writer.Write((short)2); writer.Write((short)16); Tag("data"); writer.Write(samples*2);
                for (int i=0; i<samples; i++) writer.Write(value);
                return stream.ToArray();
            }
            try {
                void Click(string label) => ClickSmokeButton(modal.Query<Button>().ToList().Single(b => b.text == label));
                ChangeMode(false); SetFrame(4);
                Check(shotTrack == null && OutputCamera == cameraTrack && SampleShot(0).Equals(cameraTrack.Sample(0)),
                    "without a shot rig the original camera supplies the output");
                SetShotRig(true);
                Check(shotTrack.Frames.SequenceEqual(new[] { 0 }) && OutputCamera == cameraTrack && shotTrack.Sample(48) == 0,
                    "an empty rig has only the protected A origin");
                shotTrack.Write(48, .5f);
                Check(shotTrack.Sample(47.99f) == 0 && shotTrack.Sample(48) == .5f, "first switch is discrete");
                SetShotRig(false);
                CheckCutEditing(directory);
                SetFrame(4);
                Check(Execute(Command.ShotCamera),"shot menu");
                modal.Q<DropdownField>().index = 1; Click("現在フレームに切替キーを登録");
                var same = cameraTrack.Current; same.ViewAngle = 76; cameraB.Write(0, same);
                EvaluateAnimation(3.99f, false); Check(OutputCamera == cameraTrack, "camera before cut");
                EvaluateAnimation(4, false); Check(OutputCamera == cameraB && OutputCamera.Current.ViewAngle == 76, "camera on cut");
                SelectCameraAttributes(2, false);
                Check(viewportTitle.text.Contains("編集中 C") && viewportTitle.text.Contains("出力カメラ B"), "camera edit and output identity");
                ShowOutputCamera();
                Check(ViewCamera == cameraB && EditingCamera == cameraC && !WorkCameraVisible &&
                    !viewportTitle.text.Contains("編集中"), "preview keeps the original attribute target");
                ChangeMode(true);
                var poseTarget = selectedTrack;
                ShowOutputCamera();
                Check(modelMode && selectedTrack == poseTarget && EditingCamera == cameraB && !WorkCameraVisible,
                    "viewing the output camera keeps the pose editing target");
                ChangeMode(false);
                NavigateViewport(cameraTrack.Current);
                Check(viewportTitle.text.Contains("作業視点") && !ShowShotGate, "free view has no camera gate");
                ShowOutputCamera();
                Check(MovieOutputView.FrameFraction(2, 1) == (.5f, 1f) &&
                    MovieOutputView.FrameFraction(1, 2) == (1f, .5f), "portrait and landscape gate fit");
                Check(Execute(Command.TraceVideo), "trace menu");
                modal.Q<DropdownField>().index = 2; modal.Q<IntegerField>().value = -30; Click("適用");
                Check(Math.Abs(ReferenceSeconds(15, 9)-1.5)<.00001 && viewOptions.trace.mode == 2,"trace layout and offset");

                var a = new MixClip { id=Guid.NewGuid().ToString("N"), name="a.wav", wave=Wave(16384), start=1, gain=.5f };
                var b = new MixClip { id=Guid.NewGuid().ToString("N"), name="b.wav", wave=Wave(8192), start=2 };
                ChangeMixClip(a,0,true); ChangeMixClip(b,1,true);
                ApplyHistory(false); Check(mixTracks.Count==1,"undo added audio");
                ApplyHistory(true); Check(mixTracks.Count==2,"redo added audio");
                float volume = soundtrack.volume;
                soundtrack.volume = 0;
                MovieMix mix;
                try { mix = new MovieMix(this,0,30); } finally { soundtrack.volume = volume; }
                Check(mix.Samples(0,30,out int count)[0]==0 && count==1600,"mixer silence before clips");
                Check(Math.Abs(mix.Samples(1,30,out _)[0]-8192)<=1,"first audio offset and gain");
                Check(Math.Abs(mix.Samples(2,30,out _)[0]-16384)<=1,"overlapping audio summed");
                Check(Math.Abs(mix.Samples(3,30,out _)[0]-8192)<=1,"first audio ended");
                var mouth = new MotionTrack<float>("test mouth",0,Mathf.Lerp,_=>{});
                GenerateWaveLip(mixTracks[0].source.clip,mouth,1);
                Check(mouth.KeyAt(frame) is float weight && weight>.47f && weight<.51f && Equals(mouth.KeyAt(frame+2),0f),"voice envelope and closing key");

                Color32 Corner(string name) {
                    string path=Path.Combine(directory,name); WriteOutputImage(path,160,120);
                    var texture=new Texture2D(2,2);
                    try {
                        Check(texture.LoadImage(File.ReadAllBytes(path)),"decode rendered image");
                        return texture.GetPixels32()[0];
                    } finally { Destroy(texture); }
                }
                viewOptions.look = null;
                RestoreFinishChannels(null);
                var before = Corner("production-neutral.png");
                Check(Execute(Command.CameraLook), "camera finish menu");
                Check(modal == null && inspectorTab == InspectorTab.Post && previewOutput, "Post from preview");
                finishFields[3].value = -2;
                Check(finishTracks[3].Frames.Count == 0, "static exposure does not add a key");
                ClickSmokeButton(finishMarks[3]);
                var after = Corner("production-exposure.png");
                Check(before.r>30 && after.r+12<before.r,"exposure changes rendered pixels");
                compareLook.value = true;
                Check(CompareLookInView && DisplayedCameraLook == null, "same-frame baseline preview");
                var comparedOutput = Corner("production-compare.png");
                Check(comparedOutput.Equals(after) && CompareLookInView && frame == 4, "output uses the saved look while comparing");
                var thumbnail = RenderMoviePreview(movie);
                Check(!string.IsNullOrEmpty(thumbnail) && CompareLookInView && previewCamera.targetTexture == previewTexture,
                    "clean output thumbnail restores editing camera and comparison");
                compareLook.value = false;
                var state = CaptureProject();
                string project = Path.Combine(directory,"production.avaproject");
                WriteProjectFile(project,state);
                using var input = File.OpenRead(project);
                var read = ReadArchive(input,new List<byte[]>(),CancellationToken.None);
                Check(read.mix.Length==2 && read.mix[1].start==2 && read.mix[0].wave.SequenceEqual(a.wave),"audio archive round trip");
                var finish = read.finishChannels.Single(c => c.property == nameof(CameraLook.exposure));
                Check(finish.frames.SequenceEqual(new[] { 4 }) && finish.values.SequenceEqual(new[] { -2f }) &&
                    read.display.trace.start == -30, "timed exposure and static trace archive round trip");
                Check(read.sceneMotion.tracks.Any(t=>t.name==ShotTrackName && t.frames.Contains(4)),"cut archive round trip");
                CheckBeatSnap(directory);
                Debug.Log("AVA_PRODUCTION_TOOLS PASS cuts, trace timing, WAV mix, mouth keys, rendered exposure and project archive");
            } finally {
                if (modal!=null) CloseDialog();
                ClearMix(); SetShotRig(false); viewOptions.trace=original.trace; viewOptions.look=original.look;
                viewOptions.lenses = originalLenses;
                RestoreFinishChannels(originalFinish);
                ChangeMode(original.modelMode); SetFrame(original.frame); SelectTrack(original.selectedTrack);
                undo.Clear(); foreach (var group in history.Reverse()) undo.Push(group);
                redo.Clear(); foreach (var group in future.Reverse()) redo.Push(group);
                RefreshKeyButtons(); ApplyView();
            }
        }

        void CheckBeatSnap(string directory)
        {
            void Check(bool ok, string name) { if (!ok) throw new InvalidOperationException("Beat snap: " + name); }
            var oldSnap = (beatSnapEnabled, beatBpm, beatOffsetSeconds, beatSubdivision);
            int sampleRate = 44100;
            int totalSamples = sampleRate * 8;
            var pcm = new float[totalSamples];
            for (double t = 0; t < 8.0; t += 0.5)
            {
                int start = (int)Math.Round(t * sampleRate);
                int len = (int)(sampleRate * 0.06);
                for (int i = 0; i < len && start + i < totalSamples; i++)
                {
                    double local = i / (double)sampleRate;
                    pcm[start + i] = (float)(Math.Sin(2.0 * Math.PI * 100.0 * local) * Math.Exp(-local * 50.0) * 0.85);
                }
            }
            var beatClip = AudioClip.Create("beat120.wav", totalSamples, 1, sampleRate, false);
            try
            {
                Check(beatClip.SetData(pcm, 0), "populate synthetic beat clip");
                var estimate = EstimateClipTempo(beatClip);
                Check(estimate.Detected && Math.Abs(estimate.Bpm - 120f) <= 0.5f, "estimate 120 BPM from AudioClip");
                ChangeWave(beatClip, ReadWaveform(beatClip), estimate);
                beatClip = null;
                Check(Math.Abs(beatBpm - 120f) <= 0.5f && !beatSnapEnabled, "wave load stores estimated BPM in frame mode");

                SetFrame(0);
                Check(Execute(Command.ToggleBeatSnap) && CurrentBeatGrid.IsActive, "toggle BPM snap on");
                beatBpm = 120f; beatOffsetSeconds = 0; beatSubdivision = 1; RefreshBeatGrid();
                StepTimeline(1);
                Check(frame == 15, "BPM step advances by one beat");
                StepTimeline(-1);
                Check(frame == 0, "BPM step rewinds by one beat");
                var beatSheet = DopeSheetState(0, 0, 60, 1, 10, null);
                Check(beatSheet["beats"] != null && beatSheet["beatTicks"] != null, "dope sheet emits beat markers in BPM mode");

                Check(Execute(Command.BeatSettings) && modal?.Q<FloatField>("beat-dialog-bpm") != null, "open BPM settings dialog");
                modal.Q<FloatField>("beat-dialog-bpm").value = 128f;
                modal.Q<DropdownField>("beat-dialog-subdivision").index = 1;
                ClickSmokeButton(modal.Query<Button>().ToList().Single(b => b.text == "適用"));
                Check(Math.Abs(beatBpm - 128f) < 0.01f && beatSubdivision == 2 && beatSnapEnabled, "apply BPM settings dialog");

                string path = Path.Combine(directory, "beat-snap.avaproject");
                WriteProjectFile(path, CaptureProject());
                using (var input = File.OpenRead(path))
                {
                    var read = ReadArchive(input, new List<byte[]>(), CancellationToken.None);
                    Check(read.beatSnap && Math.Abs(read.beatBpm - 128f) < 0.01f && read.beatSubdivision == 2, "beat snap archive round trip");
                }

                Check(Execute(Command.ToggleBeatSnap) && !CurrentBeatGrid.IsActive, "toggle back to frame mode");
                SetFrame(0);
                StepTimeline(1);
                Check(frame == 1, "frame mode steps by one frame");
                var frameSheet = DopeSheetState(0, 0, 60, 1, 10, null);
                Check(frameSheet["beats"] == null && frameSheet["beatTicks"] == null, "frame mode omits beat markers");

                ApplyHistory(false);
            }
            finally
            {
                if (modal != null) CloseDialog();
                if (beatClip != null) Destroy(beatClip);
                RestoreBeatSettings(oldSnap.beatSnapEnabled, oldSnap.beatBpm, oldSnap.beatOffsetSeconds, oldSnap.beatSubdivision);
                RefreshBeatGrid();
            }
        }
    }
}
