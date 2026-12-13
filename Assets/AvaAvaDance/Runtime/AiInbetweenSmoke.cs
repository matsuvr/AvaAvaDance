using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AvaAvaDance.Bindings;
using AvaAvaDance.Inbetween;
using Microsoft.ML.OnnxRuntime;
using Newtonsoft.Json.Linq;
using Unity.Mathematics;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace AvaAvaDance
{
    public sealed partial class DanceApp
    {
        static void InbetweenCheck(bool valid, string test)
        {
            if (!valid) throw new InvalidOperationException(test);
        }

        async Task<string> CheckInbetween(string cache, string vrm, string package, string directory)
        {
            CheckInbetweenMath();
            inbetweenInference = new MotionBricksInference(cache);
            await CheckInbetweenBackend(false, true);
            if (OrtEnv.Instance().GetEpDevices().Any(device => device.EpName == "DmlExecutionProvider"))
            {
                await CheckInbetweenBackend(false, false);
                await CheckInbetweenBackend(true, false);
            }

            await ImportModelFileAsync(vrm);
            InbetweenCheck(actor.vrm != null, "VRM fixture did not load.");
            await CheckInbetweenTimeline(directory, false);
            NewProject();

            var assets = Import.UnityPackageReader.Read(package);
            var model = assets.Single(a => a.Path.EndsWith(".fbx", StringComparison.Ordinal));
            var prefab = Import.PackageAvatar.Choices(assets, new[] { model }).Single(a => a.Prefab != null).Prefab;
            ImportModel(model, assets, prefab);
            InbetweenCheck(actor.vrm == null && actor.humanBones.ContainsKey(HumanBodyBones.RightHand),
                "The FBX avatar prefab lacks Humanoid bindings.");
            await CheckInbetweenTimeline(directory, true);
            return "PASS AI inbetweening, VRM/avatar prefab, protected keys, Undo/Redo and saved project";
        }

        async Task CheckInbetweenBackend(bool half, bool cpu)
        {
            var start = new SomaPose();
            var end = new SomaPose();
            start.SetIdle(new float2(0, 0), 0);
            end.SetIdle(new float2(0, .3f), .3f);
            var interval = new MotionBricksRange.Interval
            {
                First = 0, Last = 23, Context = new[] { start, start, start, start }, Targets = new[] { end }
            };
            var range = new MotionBricksRange(new[] { interval });
            string actual = null;
            long started = 0;
            var clock = Stopwatch.StartNew();
            await Task.Run(() => inbetweenInference.Generate(range, half, cpu, (stage, progress) =>
            {
                if (stage == "CPU" || stage == "DirectML")
                {
                    actual = stage;
                    if (progress == 0) started = clock.ElapsedMilliseconds;
                }
            }, CancellationToken.None));
            InbetweenCheck(actual == (cpu ? "CPU" : "DirectML"), "Unexpected execution provider: " + actual);
            InbetweenCheck(interval.Poses.Length == 24 && math.distance(interval.Poses[0].RootPosition, start.RootPosition) < 1e-6f &&
                math.distance(interval.Poses[23].RootPosition, end.RootPosition) < 1e-6f &&
                math.all(math.isfinite(interval.Contacts[11])), "Resampled endpoints or contacts are invalid.");
            Debug.Log($"AVA_INBETWEEN_MODEL {actual} {(half ? "FP16" : "FP32")} init_ms={started} " +
                $"inference_ms={clock.ElapsedMilliseconds - started}");
        }

        async Task CheckInbetweenTimeline(string directory, bool prefab)
        {
            ChangeMode(true);
            var owner = actor;
            var hip = owner.bones.Single(b => b.Joint == owner.humanBones[HumanBodyBones.Hips]).Track;
            if (!prefab)
            {
                WorkspacePreferences.SetInt(InbetweenGpuPreference, 0);
                await CheckInsertedPoseGap(owner, hip);
            }
            WorkspacePreferences.SetInt(InbetweenGpuPreference, prefab ? 0 : 1);
            var arm = owner.bones.Single(b => b.Joint == owner.humanBones[HumanBodyBones.LeftUpperArm]).Track;
            var knee = owner.bones.Single(b => b.Joint == owner.humanBones[HumanBodyBones.LeftLowerLeg]).Track;
            int[] authored = { 12, 35, 39, 42, 112, 138, 158 };
            var moves = new[] { .0f, .13f, .20f, .22f, .35f, .44f, .58f };
            for (int i = 0; i < authored.Length; i++)
            {
                var pose = BonePose.Rest;
                pose.Position = owner.hipsParentInverse.MultiplyVector(
                    owner.humanForward * new Vector3(moves[i], i == 4 ? -.27f : 0, moves[i]) * owner.hipsHeight);
                pose.Rotation = Quaternion.AngleAxis(i * 11, Vector3.up);
                hip.Write(authored[i], pose);
                pose = BonePose.Rest;
                pose.Rotation = Quaternion.AngleAxis(i * 13, Vector3.forward);
                arm.Write(authored[i], pose);
                pose.Rotation = Quaternion.AngleAxis(i == 4 ? 40 : 5, Vector3.right);
                knee.Write(authored[i], pose);
            }
            SetFrame(12);
            var anchors = InbetweenAnchors(owner, 12, 138);
            InbetweenCheck(anchors.SequenceEqual(authored.Take(authored.Length - 1)), "Authored anchors were not detected.");
            float[] protectedTimes = { .5f, 11.7f, 12, 35, 39, 40, 41, 42, 112, 138, 138.4f, 146.5f, 158 };
            var before = protectedTimes.Select(hip.Sample).ToArray();
            var previousArm = arm.Sample(25);
            int previous = undo.Count;
            StartCoroutine(RunInbetween(owner, anchors, prefab, true, true, prefab));
            inbetweenCancel?.Cancel();
            while (inbetweenCancel != null) await Task.Yield();
            InbetweenCheck(undo.Count == previous && hip.Layers.Count == 0, "Cancelled generation modified the project.");

            var clock = Stopwatch.StartNew();
            StartCoroutine(RunInbetween(owner, anchors, prefab, true, true, prefab,
                (stage, ms) => Debug.Log($"AVA_INBETWEEN_STAGE {(prefab ? "prefab" : "VRM")} {stage}_ms={ms:F2}")));
            while (inbetweenCancel != null) await Task.Yield();
            InbetweenCheck(undo.Count == previous + 1 && hip.Layers.Count == 0 && arm.Layers.Count == 0,
                "Generated keys did not arrive in a single edit: " + status.text);
            for (int i = 0; i < protectedTimes.Length; i++)
                InbetweenCheck(SameInbetweenPose(hip.Sample(protectedTimes[i]), before[i]), "Protected pose changed at " + protectedTimes[i]);
            InbetweenCheck(hip.Frames.Any(at => at > 12 && at < 35) && authored.All(hip.Frames.Contains),
                "The inbetween was not inserted into editable base keys.");
            var generated = arm.Sample(25);
            InbetweenCheck(!SameInbetweenPose(generated, previousArm), "Generated motion matches the original curve.");
            int keyCount = owner.modelTracks.Sum(t => t.Frames.Count(f => f > 12 && f < 138 && !authored.Contains(f)));
            if (prefab) InbetweenCheck(keyCount < 127 * (owner.humanBones.Count + owner.ikChains.Count),
                "Key reduction did not remove any samples.");
            Debug.Log($"AVA_INBETWEEN_TIMELINE {(prefab ? "prefab" : "VRM")} elapsed_ms={clock.ElapsedMilliseconds} keys={keyCount}");
            ApplyHistory(false);
            InbetweenCheck(hip.Frames.SequenceEqual(authored.Prepend(0)) && SameInbetweenPose(arm.Sample(25), previousArm), "Undo left generated motion.");
            ApplyHistory(true);
            InbetweenCheck(hip.Layers.Count == 0 && SameInbetweenPose(arm.Sample(25), generated), "Redo changed generated motion.");
            string path = Path.Combine(directory, "inbetween-" + (prefab ? "prefab" : "vrm") + ".avaproject");
            string track = arm.Id;
            await SaveProjectAsync(path, new UniGLTF.RuntimeOnlyAwaitCaller());
            await OpenProjectAsync(path);
            var restored = actor.modelTracks.OfType<MotionTrack<BonePose>>().Single(t => t.Id == track);
            InbetweenCheck(SameInbetweenPose(restored.Sample(25), generated), "Saved generated keys changed on reopen.");
        }

        static bool SameInbetweenPose(BonePose a, BonePose b) =>
            (a.Position - b.Position).sqrMagnitude < 1e-10f && Mathf.Abs(Quaternion.Dot(a.Rotation, b.Rotation)) > .999999f;

        async Task CheckInsertedPoseGap(Actor owner, MotionTrack<BonePose> hip)
        {
            var left = BonePose.Rest;
            left.Rotation = Quaternion.Euler(0, -35, 0);
            var right = BonePose.Rest;
            right.Position = owner.hipsParentInverse.MultiplyVector(owner.humanForward * Vector3.forward * owner.hipsHeight * .35f);
            right.Rotation = Quaternion.Euler(0, 45, 0);
            CommitMaterialInsertion(8, 1, new[] { new KeyChange { Track = hip, Frame = 8, After = left } });
            CommitMaterialInsertion(18, 1, new[] { new KeyChange { Track = hip, Frame = 18, After = right } });
            int[] bounds = { 8, 18 };
            InbetweenCheck(hip.MaterialGuards.Contains(9) && hip.MaterialGuards.Contains(17) &&
                InbetweenAnchors(owner, 8, 18, true).SequenceEqual(bounds), "Ripple guards became gap anchors.");
            ApplyTimeScale(PlanTimeScale(hip.Frames.Select(at => ((MotionTrack)hip, at)), 0, 2));
            InbetweenCheck(MotionGap(owner, 19) == (16, 36) && hip.MaterialGuards.Contains(18) &&
                hip.MaterialGuards.Contains(34), "Retiming did not move materials with their guards.");
            ApplyHistory(false);
            CommitKeys(new[] { new KeyChange { Track = hip, Frame = 8 } });
            InbetweenCheck(MotionGap(owner, 8) == (0, 18), "Deleted material still occupied the gap.");
            ApplyHistory(false);
            InbetweenCheck(MotionGap(owner, 13) == (8, 18), "Undo did not recover the material gap.");
            var filled = PlaceMotion(MotionPlacement.FitGap, 13, 2, new() {
                new KeyChange { Track = hip, Frame = 13, After = right },
                new KeyChange { Track = hip, Frame = 14, After = left }
            });
            InbetweenCheck(filled == (9, 17) && !MotionGap(owner, 13).HasValue && SameInbetweenPose(hip.Sample(8), left) &&
                SameInbetweenPose(hip.Sample(9), right) && SameInbetweenPose(hip.Sample(17), left) &&
                SameInbetweenPose(hip.Sample(18), right), "Fitting a motion changed its bounding keys.");
            ApplyHistory(false);
            InbetweenCheck(MotionGap(owner, 13) == (8, 18) && hip.MaterialGuards.Contains(9) &&
                hip.MaterialGuards.Contains(17), "Undo of gap placement did not restore the original interval.");
            CommitKeys(new[] { new KeyChange { Track = hip, Frame = 17, After = left } });
            InbetweenCheck(InbetweenAnchors(owner, 8, 18, true).SequenceEqual(new[] { 8, 17, 18 }),
                "A modified guard was not treated as an authored pose.");
            ApplyHistory(false);
            int history = undo.Count;
            SetFrame(8);
            OpenConnectionInbetween(8);
            modal.Q<IntegerField>("inbetween-first").value = 8;
            modal.Q<IntegerField>("inbetween-last").value = 18;
            modal.Q<Toggle>("inbetween-thin").value = true;
            ClickSmokeButton(modal.Q<Button>("inbetween-run"));
            while (inbetweenCancel != null) await Task.Yield();
            InbetweenCheck(undo.Count == history + 1 && !hip.MaterialGuards.Contains(9) && !hip.MaterialGuards.Contains(17) &&
                SameInbetweenPose(hip.Sample(8), left) && SameInbetweenPose(hip.Sample(18), right),
                "Gap generation did not connect both material endpoints: " + status.text);
            ApplyHistory(false);
            InbetweenCheck(hip.MaterialGuards.Contains(9) && hip.MaterialGuards.Contains(17), "Undo did not restore the guard poses.");
            ApplyHistory(false);
            ApplyHistory(false);
        }

        static void CheckInbetweenMath()
        {
            var model = JObject.Parse(Resources.Load<TextAsset>("MotionBricksSoma").text);
            InbetweenCheck(model["joint_names"].Values<string>().SequenceEqual(SomaSkeleton.JointNames) &&
                (float)model["sample_rate"] == MotionBricks.SampleRate &&
                (int)model["target_capacity"] == MotionBricksRange.ContextFrames, "SOMA metadata differs from the Unity sample.");
            var seed = new System.Random(7324);
            for (int i = 0; i < 150; i++)
            {
                var q = Quaternion.Euler(seed.Next(-180, 181), seed.Next(-180, 181), seed.Next(-180, 181));
                var p = new Vector3(seed.Next(-10, 11), seed.Next(-10, 11), seed.Next(-10, 11));
                var reflect = MotionBricksRetarget.Reflect(MotionBricksRetarget.Reflect(q));
                InbetweenCheck((q * p - reflect * p).sqrMagnitude < 1e-8f, "Reflection must be involutive.");
                InbetweenCheck((MotionBricksRetarget.Reflect(q * p) -
                    MotionBricksRetarget.Reflect(q) * MotionBricksRetarget.Reflect(p)).sqrMagnitude < 1e-8f,
                    "Reflected rotation and position use different bases.");
                var x = MotionBricksRetarget.Soma(q * Vector3.right);
                var y = MotionBricksRetarget.Soma(q * Vector3.up);
                var decoded = MotionBricksRetarget.Unity(MotionBricks.RotationFrom6D(x, y));
                InbetweenCheck(Mathf.Abs(Quaternion.Dot(q, decoded)) > .999999f, "6D rotation changed a normalized orientation.");
            }
            InbetweenCheck(MotionBricksRange.Pieces(57) == 1 && MotionBricksRange.Pieces(58) == 2 &&
                MotionBricksRange.SampleTime(0, 23, true, true) == 0 && MotionBricksRange.SampleTime(23, 23, true, true) == 1 &&
                MotionBricksRange.SampleTime(1, 23, true, true) < 1f / 23, "Invalid segmentation or stop easing.");
        }
    }
}
