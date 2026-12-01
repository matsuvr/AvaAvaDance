using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace AvaAvaDance
{
    public sealed partial class DanceApp
    {
        // Compare the optimized code with the preceding algorithms, in the same
        // Player and with Unity's real floating point/vector implementations.
        void CheckMotionPerformance()
        {
            int checks = 0;
            void Check(bool valid, string message)
            {
                if (!valid) throw new InvalidOperationException("Motion performance: " + message);
                checks++;
            }
            float ReferenceEase(EaseCurve curve, float t)
            {
                if (!curve.custom || t <= 0 || t >= 1 || (curve.a.x == curve.a.y && curve.b.x == curve.b.y)) return t;
                float low = 0, high = 1;
                for (int i = 0; i < 16; i++) {
                    float mid = (low + high) * .5f;
                    if (curve.Point(mid).x < t) low = mid; else high = mid;
                }
                return curve.Point((low + high) * .5f).y;
            }

            var random = new System.Random(39219);
            float Next() => (float)random.NextDouble();
            var curves = new EaseCurve[1024];
            for (int i = 0; i < curves.Length; i++) {
                var curve = curves[i] = new EaseCurve { custom = true, a = new Vector2(Next(), Next()), b = new Vector2(Next(), Next()) };
                for (int j = -1; j <= 33; j++) {
                    float t = j / 32f;
                    Check(BitConverter.SingleToInt32Bits(curve.Evaluate(t)) == BitConverter.SingleToInt32Bits(ReferenceEase(curve, t)), "Bezier bit equality");
                }
            }
            foreach (var curve in new[] { default(EaseCurve), new EaseCurve { custom = true, a = Vector2.one, b = Vector2.zero },
                new EaseCurve { custom = true, a = Vector2.zero, b = Vector2.up },
                new EaseCurve { custom = true, a = Vector2.right, b = Vector2.one } }) {
                for (int j = 0; j <= 256; j++) {
                    float t = j / 256f;
                    Check(curve.Evaluate(t) == ReferenceEase(curve, t), "linear and endpoint curve equality");
                }
            }

            double Measure(Action work, int repetitions)
            {
                work();
                var watch = Stopwatch.StartNew();
                for (int i = 0; i < repetitions; i++) work();
                return watch.Elapsed.TotalMilliseconds;
            }
            float oldSum = 0, newSum = 0;
            double oldEase = Measure(() => { foreach (var curve in curves) oldSum += ReferenceEase(curve, .4321f); }, 128);
            double newEase = Measure(() => { foreach (var curve in curves) newSum += curve.Evaluate(.4321f); }, 128);
            Check(oldSum == newSum, "benchmark uses identical Bezier output");

            var previous = (frame, ribbonProfile, customDefault, autoCurve.value);
            try {
                ribbonProfile = false; customDefault = false; autoCurve.SetValueWithoutNotify(true);
                for (int sample = 0; sample < 32; sample++) {
                    var bone = new MotionTrack<BonePose>("Curve smoke", BonePose.Rest, BonePose.Blend, _ => { });
                    var camera = new MotionTrack<CameraPose>("Curve smoke", CameraPose.Initial, CameraPose.Blend, _ => { });
                    for (int i = 0; i < 40; i++) {
                        int f = random.Next(0, 100);
                        var position = new Vector3(random.Next(-2, 3), random.Next(-2, 3), random.Next(-2, 3));
                        var set = CurveSet.With(null, 0, curves[random.Next(curves.Length)]);
                        bone.Write(f, new BonePose { Position = position, Rotation = Quaternion.identity, Curves = set });
                        var pose = CameraPose.Initial; pose.Center = position; pose.Curves = set; camera.Write(f, pose);
                    }
                    foreach (var track in new MotionTrack[] { bone, camera }) {
                        for (frame = 0; frame <= 101; frame++) {
                            var expected = ReferenceRegistrationEdits(track).ToArray();
                            var actual = RegistrationEdits(track).ToArray();
                            Check(actual.Length == expected.Length, "registration edit count");
                            for (int i = 0; i < actual.Length; i++) {
                                Check(actual[i].Frame == expected[i].Frame && actual[i].Track == expected[i].Track &&
                                    Equals(actual[i].PreviousDraft, expected[i].PreviousDraft), "registration edit identity and draft");
                                var a = LayerKey.From(actual[i].After); var b = LayerKey.From(expected[i].After);
                                Check(a.position.Equals(b.position) && a.rotation.Equals(b.rotation), "registration pose equality");
                                for (int channel = 0; channel < 6; channel++)
                                    Check(CurveSet.Get(a.curves, channel).Equals(CurveSet.Get(b.curves, channel)), "registration curve equality");
                            }
                        }
                    }
                }

                var dense = new MotionTrack<BonePose>("Dense curve smoke", BonePose.Rest, BonePose.Blend, _ => { });
                for (int i = 1; i <= 25000; i++) dense.Write(i * 2, BonePose.Rest);
                frame = 25001;
                int oldCount = 0, newCount = 0;
                double oldRegistration = Measure(() => oldCount += ReferenceRegistrationEdits(dense).Count(), 32);
                double newRegistration = Measure(() => newCount += RegistrationEdits(dense).Count(), 32);
                Check(oldCount == newCount, "benchmark uses identical registration edit count");
                Debug.Log($"AVA_MOTION_PERFORMANCE PASS {checks} checks; Bezier 131072 samples old={oldEase:F3}ms new={newEase:F3}ms; " +
                    $"auto curves 25001 keys/32 registrations old={oldRegistration:F3}ms new={newRegistration:F3}ms");
            }
            finally {
                frame = previous.frame; ribbonProfile = previous.ribbonProfile; customDefault = previous.customDefault;
                autoCurve.SetValueWithoutNotify(previous.value);
            }
        }

        IEnumerable<KeyChange> ReferenceRegistrationEdits(MotionTrack track)
        {
            var value = track.RegistrationValue(frame);
            var frames = track.Frames.Append(frame).Distinct().OrderBy(f => f).ToList();
            int at = frames.IndexOf(frame);
            object Pose(int f) => f == frame ? value : track.KeyAt(f);
            Vector3 Position(int f) => Pose(f) is BonePose b ? b.Position : ((CameraPose)Pose(f)).Center;
            for (int i = Math.Max(0, at - 1); i <= Math.Min(frames.Count - 1, at + 2); i++) {
                int f = frames[i]; object pose = Pose(f);
                if (f > 0 && i > 0) {
                    int prev = frames[i - 1];
                    CurveSet curves = pose is BonePose existing ? existing.Curves : ((CameraPose)pose).Curves;
                    for (int channel = 0; channel < 3; channel++) {
                        float delta = Position(f)[channel] - Position(prev)[channel];
                        bool start = i < 2 || (Position(prev)[channel] - Position(frames[i - 2])[channel]) * delta <= 0;
                        bool stop = i + 1 >= frames.Count || (Position(frames[i + 1])[channel] - Position(f)[channel]) * delta <= 0;
                        if (Mathf.Abs(delta) > 1e-6f && (start || stop)) curves = CurveSet.With(curves, channel, new EaseCurve {
                            custom = true, a = new Vector2(1f / 3, start ? 0 : 1f / 3), b = new Vector2(2f / 3, stop ? 1 : 2f / 3)
                        });
                    }
                    if (pose is BonePose bone) { bone.Curves = curves; pose = bone; }
                    else { var camera = (CameraPose)pose; camera.Curves = curves; pose = camera; }
                }
                yield return new KeyChange { Track = track, Frame = f, After = pose, PreviousDraft = f == frame ? value : null };
            }
        }
    }
}
