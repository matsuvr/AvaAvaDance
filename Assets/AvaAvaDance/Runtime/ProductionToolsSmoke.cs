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
        void CheckProductionTools(string directory)
        {
            void Check(bool ok, string name) { if (!ok) throw new InvalidOperationException("Production tools: " + name); }
            var original = (modelMode, selectedTrack, frame, viewOptions.trace, viewOptions.look);
            var history = undo.ToArray(); var future = redo.ToArray();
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
                Check(Execute(Command.ShotCamera),"shot menu");
                modal.Q<DropdownField>().index = 1; Click("現在フレームに切替キーを登録");
                var same = cameraTrack.Current; same.ViewAngle = 76; cameraB.Write(0, same);
                EvaluateAnimation(3.99f, false); Check(OutputCamera == cameraTrack, "camera before cut");
                EvaluateAnimation(4, false); Check(OutputCamera == cameraB && OutputCamera.Current.ViewAngle == 76, "camera on cut");
                SelectTrack(cameraC);
                Check(viewportTitle.text.Contains("編集中 C") && viewportTitle.text.Contains("出力カメラ B"), "camera edit and output identity");
                ShowOutputCamera();
                Check(EditingCamera == cameraB && !WorkCameraVisible && !viewportTitle.text.Contains("編集中"), "switch to current cut");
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
                var before = Corner("production-neutral.png");
                Check(Execute(Command.CameraLook), "camera finish menu");
                var sliders = modal.Query<Slider>().ToList();
                sliders[3].value = -2; Click("適用");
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
                Check(read.display.look.configured && read.display.look.exposure==-2 && read.display.trace.start==-30,"view archive round trip");
                Check(read.sceneMotion.tracks.Any(t=>t.name==ShotTrackName && t.frames.Contains(4)),"cut archive round trip");
                Debug.Log("AVA_PRODUCTION_TOOLS PASS cuts, trace timing, WAV mix, mouth keys, rendered exposure and project archive");
            } finally {
                if (modal!=null) CloseDialog();
                ClearMix(); SetShotRig(false); viewOptions.trace=original.trace; viewOptions.look=original.look;
                ChangeMode(original.modelMode); SetFrame(original.frame); SelectTrack(original.selectedTrack);
                undo.Clear(); foreach (var group in history.Reverse()) undo.Push(group);
                redo.Clear(); foreach (var group in future.Reverse()) redo.Push(group);
                RefreshKeyButtons(); ApplyView();
            }
        }
    }
}
