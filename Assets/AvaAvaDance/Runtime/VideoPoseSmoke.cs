using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AvaAvaDance.Bindings;
using AvaAvaDance.Import;
using UnityEngine;

namespace AvaAvaDance
{
    public sealed partial class DanceApp
    {
        async Task<string> CheckVideoPose(string model, string directory, string output)
        {
            static void Check(bool success, string message)
            {
                if (!success) throw new InvalidDataException(message);
            }

            foreach (var (file, expected) in new[] { ("24.mp4", 10), ("60.mp4", 10), ("ntsc.mp4", 31), ("vfr.mp4", 10) })
            {
                await Task.Run(() => {
                    var lengths = new List<int>();
                    int total = 0;
                    PoseVideoReader.Read(Path.Combine(directory, file), 100, CancellationToken.None,
                        (pixels, width, height, first, count, timeSeconds) => {
                            Check(total == first && count > 0 && pixels.Length == width * height * 4, file + " decoded sample");
                            double tick = first / (double)TimelineFps;
                            Check(timeSeconds <= tick + 0.000001 && tick - timeSeconds < 1.0 / TimelineFps + 0.000001,
                                file + " sampled the wrong image at " + tick);
                            total += count;
                            lengths.Add(count);
                        });
                    Check(total == expected, $"{file} produced {total} frames, expected {expected}");
                    if (file == "vfr.mp4") Check(lengths.SequenceEqual(new[] { 2, 4, 3, 1 }),
                        "VFR sample intervals: " + string.Join(",", lengths));
                });
            }
            await ImportModelFileAsync(model);
            SetFrame(7);
            var hip = actor.bones.Single(b => b.Joint == actor.humanBones[HumanBodyBones.Hips]).Track;
            var leg = actor.bones.Single(b => b.Joint == actor.humanBones[HumanBodyBones.LeftUpperLeg]).Track;
            var before = leg.Sample(7);
            int history = undo.Count;
            string video = Path.Combine(directory, "vfr.mp4");
            var cancelled = EstimateVideoPose(video);
            CloseDialog();
            await cancelled;
            Check(undo.Count == history && hip.LastFrame == 0 && !importing && MenuRoot.Q("workspace").enabledSelf,
                "Cancelling changed the project or left it busy");
            await EstimateVideoPose(Path.Combine(directory, "blank.mp4"));
            Check(undo.Count == history && hip.LastFrame == 0 && status.text.Contains("人物を検出できません"),
                "Empty video: " + status.text);
            var stale = EstimateVideoPose(video);
            SetFrame(8);
            await stale;
            Check(undo.Count == history && hip.LastFrame == 0, "A changed target accepted generated motion");
            SetFrame(7);
            Check(Execute(Command.VideoPose), "Video pose command unavailable on Humanoid model");
            var choose = PackageFileDialog.AutomationChooser;
            try
            {
                PackageFileDialog.AutomationChooser = (_, extensions, saving) =>
                    !saving && extensions.Split(';').Contains("mp4") ? video : throw new InvalidOperationException("Video picker filter");
                ClickSmokeButton(modal.Q<Button>("video-pose-open"));
            }
            finally { PackageFileDialog.AutomationChooser = choose; }
            while (importing) await Task.Yield();
            Check(undo.Count == history + 1 && hip.LastFrame == 17 &&
                hip.Frames.Where(f => f >= 7).SequenceEqual(Enumerable.Range(7, 11)) && SameInbetweenPose(leg.Sample(17), before), "Imported range: " + status.text);
            var generated = leg.Sample(7);
            var moved = hip.Sample(16);
            Check(Quaternion.Angle(before.Rotation, generated.Rotation) > 2, "Detected pose did not reach the leg");
            Check(Vector3.Distance(hip.Sample(7).Position, moved.Position) > 0.005f, "Image motion did not reach the hips");
            Check(SameInbetweenPose(hip.Sample(7), hip.Sample(8)) && SameInbetweenPose(leg.Sample(7), leg.Sample(8)),
                "VFR display interval changed pose");
            ApplyHistory(false);
            Check(hip.LastFrame == 0 && SameInbetweenPose(leg.Sample(7), before), "Undo retained generated keys");
            ApplyHistory(true);
            Check(hip.LastFrame == 17 && SameInbetweenPose(hip.Sample(16), moved), "Redo changed generated keys");
            string project = Path.Combine(output, "pose.avaproject");
            string hipId = hip.Id;
            await SaveProjectAsync(project, new UniGLTF.RuntimeOnlyAwaitCaller());
            await OpenProjectAsync(project);
            var restored = actor.modelTracks.OfType<MotionTrack<BonePose>>().Single(t => t.Id == hipId);
            Check(restored.LastFrame == 17 && SameInbetweenPose(restored.Sample(16), moved), "Saved pose changed on reopen");
            return "PASS video pose, presentation timestamps, cancellation, stale target, history and saved keys";
        }
    }
}
