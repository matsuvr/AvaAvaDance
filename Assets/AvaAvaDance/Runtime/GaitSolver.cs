using System;
using System.Collections.Generic;
using System.Linq;

namespace AvaAvaDance.Gait
{
    /// <summary>29-joint skeleton layout matching na-bey/gait-motion-lab projected animation rig.</summary>
    internal static class GaitJoints
    {
        internal const int Count = 29;
        internal const int Hips = 0;
        internal const int L5 = 1;
        internal const int L4 = 2;
        internal const int L3 = 3;
        internal const int L2 = 4;
        internal const int L1 = 5;
        internal const int LowerChest = 6;
        internal const int MidChest = 7;
        internal const int Chest = 8;
        internal const int Neck = 9;
        internal const int Head = 10;
        internal const int ClavicleL = 11;
        internal const int ScapulaL = 12;
        internal const int UpperArmL = 13;
        internal const int ForearmL = 14;
        internal const int HandL = 15;
        internal const int ClavicleR = 16;
        internal const int ScapulaR = 17;
        internal const int UpperArmR = 18;
        internal const int ForearmR = 19;
        internal const int HandR = 20;
        internal const int ThighL = 21;
        internal const int ShinL = 22;
        internal const int FootL = 23;
        internal const int ToeL = 24;
        internal const int ThighR = 25;
        internal const int ShinR = 26;
        internal const int FootR = 27;
        internal const int ToeR = 28;

        internal static readonly string[] Names =
        {
            "hips",
            "L5", "L4", "L3", "L2", "L1", "lower_chest", "mid_chest", "chest",
            "neck", "head",
            "clavicle.L", "scapula.L", "upper_arm.L", "forearm.L", "hand.L",
            "clavicle.R", "scapula.R", "upper_arm.R", "forearm.R", "hand.R",
            "thigh.L", "shin.L", "foot.L", "toe.L",
            "thigh.R", "shin.R", "foot.R", "toe.R"
        };

        internal static readonly string[] SpineNames =
        {
            "L5", "L4", "L3", "L2", "L1", "lower_chest", "mid_chest", "chest"
        };

        internal static readonly double[] SpineShares =
        {
            0.09, 0.16, 0.235, 0.31, 0.39, 0.55, 0.775, 1.0
        };
    }

    /// <summary>One projected 60 Hz frame of a solved walking cycle.</summary>
    internal sealed class GaitProjectedFrame
    {
        internal GaitVec3 RootCm;
        internal GaitMat3[] WorldRotations;
        internal (float X, float Y, float Z, float W)[] UnityRotations;
        internal GaitVec3 LeftAnkleCm;
        internal GaitVec3 RightAnkleCm;
        internal GaitVec3 LeftHeelCm;
        internal GaitVec3 RightHeelCm;
        internal GaitVec3 LeftBallCm;
        internal GaitVec3 RightBallCm;
        internal GaitVec3 LeftTipCm;
        internal GaitVec3 RightTipCm;
        internal bool LeftGrounded;
        internal bool RightGrounded;
        internal double LeftKneeDeg;
        internal double RightKneeDeg;
    }

    /// <summary>Sampled pose at an arbitrary time in Unity left-handed metres (+X right, +Y up, +Z forward).</summary>
    internal struct GaitSamplePose
    {
        internal (float X, float Y, float Z) RootMeters;
        internal (float X, float Y, float Z, float W)[] WorldRotations;
        internal (float X, float Y, float Z) LeftAnkleMeters;
        internal (float X, float Y, float Z) RightAnkleMeters;
        internal bool LeftGrounded;
        internal bool RightGrounded;
    }

    /// <summary>Solved periodic walking cycle with mechanical diagnostics and continuous time sampling.</summary>
    internal sealed class GaitCycle
    {
        internal GaitParams Params;
        internal GaitProjectedFrame[] Frames;
        internal double PeriodSeconds;
        internal double SpeedCmPerSec;
        internal double MaxFitMm;
        internal double MaxSlipMm;
        internal double ClosureErrorCm;
        internal double MaxAnchorDriftCm;

        /// <summary>Samples the solved cycle continuously at the specified elapsed time in seconds.</summary>
        internal void SampleAt(double seconds, bool inPlace, ref GaitSamplePose destination)
        {
            int n = Frames.Length;
            if (destination.WorldRotations == null || destination.WorldRotations.Length != GaitJoints.Count)
                destination.WorldRotations = new (float, float, float, float)[GaitJoints.Count];
            double sample = seconds * GaitMath.SolverFps;
            int a = GaitMath.WrapIndex((int)Math.Floor(sample), n);
            int b = (a + 1) % n;
            double frac = sample - Math.Floor(sample);
            var fa = Frames[a];
            var fb = Frames[b];
            double travelCm = inPlace ? 0.0 : SpeedCmPerSec * seconds;
            var root = GaitVec3.Lerp(fa.RootCm, fb.RootCm, frac);
            var leftAnkle = GaitVec3.Lerp(fa.LeftAnkleCm, fb.LeftAnkleCm, frac);
            var rightAnkle = GaitVec3.Lerp(fa.RightAnkleCm, fb.RightAnkleCm, frac);
            destination.RootMeters = ((float)(-root.X * 0.01), (float)(root.Y * 0.01), (float)((root.Z + travelCm) * 0.01));
            destination.LeftAnkleMeters = ((float)(-leftAnkle.X * 0.01), (float)(leftAnkle.Y * 0.01), (float)((leftAnkle.Z + travelCm) * 0.01));
            destination.RightAnkleMeters = ((float)(-rightAnkle.X * 0.01), (float)(rightAnkle.Y * 0.01), (float)((rightAnkle.Z + travelCm) * 0.01));
            destination.LeftGrounded = frac < 0.5 ? fa.LeftGrounded : fb.LeftGrounded;
            destination.RightGrounded = frac < 0.5 ? fa.RightGrounded : fb.RightGrounded;
            for (int j = 0; j < GaitJoints.Count; j++)
                destination.WorldRotations[j] = Slerp(fa.UnityRotations[j], fb.UnityRotations[j], (float)frac);
        }

        static (float X, float Y, float Z, float W) Slerp(
            (float X, float Y, float Z, float W) a,
            (float X, float Y, float Z, float W) b,
            float t)
        {
            double dot = a.X * b.X + a.Y * b.Y + a.Z * b.Z + a.W * b.W;
            double bx = b.X, by = b.Y, bz = b.Z, bw = b.W;
            if (dot < 0.0)
            {
                dot = -dot;
                bx = -bx; by = -by; bz = -bz; bw = -bw;
            }
            double rx, ry, rz, rw;
            if (dot > 0.9995)
            {
                rx = a.X + (bx - a.X) * t;
                ry = a.Y + (by - a.Y) * t;
                rz = a.Z + (bz - a.Z) * t;
                rw = a.W + (bw - a.W) * t;
            }
            else
            {
                double theta0 = Math.Acos(GaitMath.Clamp(dot, -1.0, 1.0));
                double sin0 = Math.Sin(theta0);
                double s0 = Math.Sin((1.0 - t) * theta0) / sin0;
                double s1 = Math.Sin(t * theta0) / sin0;
                rx = s0 * a.X + s1 * bx;
                ry = s0 * a.Y + s1 * by;
                rz = s0 * a.Z + s1 * bz;
                rw = s0 * a.W + s1 * bw;
            }
            double len = Math.Sqrt(rx * rx + ry * ry + rz * rz + rw * rw);
            if (len > 1e-12)
            {
                rx /= len; ry /= len; rz /= len; rw /= len;
            }
            return ((float)rx, (float)ry, (float)rz, (float)rw);
        }
    }

    /// <summary>
    /// Full-body biomechanics-inspired procedural walking solver.
    /// Adapted from na-bey/gait-motion and na-bey/gait-motion-lab (MIT License).
    /// </summary>
    internal static class GaitSolver
    {
        static readonly (int Sign, string Suffix)[] Sides = { (1, ".L"), (-1, ".R") };

        static readonly string[] SpinalLevels =
        {
            "L5", "L4", "L3", "L2", "L1",
            "T12", "T11", "T10", "T9", "T8", "T7", "T6", "T5", "T4", "T3", "T2", "T1",
            "C7", "C6", "C5", "C4", "C3", "C2", "C1"
        };

        static readonly double[] SpinalHeights = BuildSpinalHeights();

        static readonly double[] SpinalBack =
        {
            -5.0, -3.4, -2.7, -3.1, -4.3, -5.11, -5.68, -6.22, -6.7, -7.13, -7.42, -7.53,
            -7.52, -7.31, -7.05, -6.67, -6.03, -5.5, -4.78, -3.96, -3.14, -2.34, -1.68, -1.25
        };

        static readonly double[] CervicalYawWeights = { 0.09, 0.17, 0.26, 0.36, 0.45, 0.54, 0.96 };
        static readonly double[] SpineSegmentLengths = { 10.0, 4.0, 4.0, 4.0, 4.0, 5.0, 8.0, 8.0 };
        static readonly double[] GuideHeights = { 10.0, 14.0, 18.0, 22.0, 26.0, 31.0, 39.0, 47.0, 54.0 };
        static readonly double[] SteadyWeights29 = { 0.0, 0.53, 0.82, 0.96, 1.0, 0.97, 0.84, 0.47, 0.14, 0.05, 0.0 };

        static readonly string[] FootPrefixes =
        {
            "foot.", "heel.", "sole.", "toe.", "mid.", "calc.", "fore.", "nav.",
            "met", "MTP", "PIP", "DIP", "IP", "tip"
        };

        static readonly (double T, double V)[] FootAdvanceArc =
        {
            (0.0, 0.0), (0.12, 0.043), (0.28, 0.228), (0.49, 0.535),
            (0.69, 0.805), (0.85, 0.951), (1.0, 1.0)
        };

        static readonly (double T, double V)[] SwingFloorArc =
        {
            (0.0, 0.0), (0.2, 1.28), (0.48, 1.0), (0.63, 1.03), (0.82, 0.56), (1.0, 0.0)
        };

        static readonly double[] ThirdDiffKernel = { -1.0, 6.0, -15.0, 20.0, -15.0, 6.0, -1.0 };

        static double[] BuildSpinalHeights()
        {
            var h = new double[24];
            h[0] = 10; h[1] = 14; h[2] = 18; h[3] = 22; h[4] = 26;
            for (int i = 0; i < 12; i++) h[5 + i] = 28.35 + i * 2.03;
            for (int i = 0; i < 7; i++) h[17 + i] = 51.94 + i * 1.25;
            return h;
        }

        sealed class TreeNode
        {
            internal string Name;
            internal string Parent;
            internal GaitVec3 Offset;
            internal GaitVec3? Tip;
        }

        sealed class LegState
        {
            internal int Sign;
            internal string Suffix;
            internal double Phase;
            internal double Length;
            internal double End;
            internal double Free;
            internal double Pitch;
            internal double Yaw;
            internal double Toe;
            internal GaitVec3 Ankle;
            internal GaitVec3 Hip;
            internal double InitialContactKnee;
            internal double GoalHeight;
        }

        sealed class PoseFrame
        {
            internal Dictionary<string, GaitMat3> R;
            internal Dictionary<string, GaitVec3> P;
            internal Dictionary<string, (double Z, double Y, double X)> L;

            internal PoseFrame Clone() => new PoseFrame
            {
                R = new Dictionary<string, GaitMat3>(R),
                P = new Dictionary<string, GaitVec3>(P),
                L = new Dictionary<string, (double, double, double)>(L)
            };
        }

        sealed class DynamicsRow
        {
            internal double BodyX, BodyY, BodyZ;
            internal double RefX, RefY, RefZ;
            internal double FitMm;
            internal double GravityN;
            internal double LeftFy, RightFy;
        }

        /// <summary>Solves one periodic walking cycle and projects it to the 29-joint animation skeleton.</summary>
        internal static GaitCycle Solve(GaitParams input)
        {
            if (input == null) throw new ArgumentNullException(nameof(input));
            var w = input.Clone();
            if (w.DoubleSupport < 0.0) w.DoubleSupport = 0.102;
            w.ToeOut -= Math.Min(Math.Max(w.ToeOut, 0.0), 5.0) * SlowWide(w);
            w.Landing *= 1.0 - 0.37 * GaitMath.Ease((0.66 - w.Step / w.Leg) / 0.098);

            var tree = BuildTree(w);
            var envelopes = ComputeEnvelopes(w);
            int n = w.CycleFrames;
            var initial = new PoseFrame[n];
            for (int i = 0; i < n; i++) initial[i] = BuildInitialFrame(w, tree, (double)i / n);

            var refined = Refine(w, tree, envelopes, initial);
            var predicted = ComputeDynamics(w, envelopes, refined);
            var leftLoad = GaitMath.Smooth(predicted.Select(d => d.LeftFy / (-d.GravityN)).ToArray(), 0.81);
            var rightLoad = GaitMath.Smooth(predicted.Select(d => d.RightFy / (-d.GravityN)).ToArray(), 0.81);
            var loads = new (double Left, double Right)[n];
            for (int i = 0; i < n; i++) loads[i] = (leftLoad[i], rightLoad[i]);

            var detailed = new PoseFrame[n];
            for (int i = 0; i < n; i++) detailed[i] = Expand(w, tree, (double)i / n, refined[i], loads[i]);

            var (balanced, repeatBalance) = Balance(w, envelopes, detailed, loads);
            var (finished, applyFinish) = Finish(w, tree, envelopes, balanced, loads);
            var (guarded, applyGuard) = ProtectClearance(w, finished);

            var closure = Expand(w, tree, 1.0, refined[0], loads[0]);
            closure = repeatBalance(closure);
            closure = applyFinish(0, closure, 1.0);
            closure = applyGuard(0, closure);

            double closureErr = 0.0;
            foreach (var pair in closure.P)
                if (guarded[0].P.TryGetValue(pair.Key, out var firstPt))
                    closureErr = Math.Max(closureErr, GaitVec3.Distance(pair.Value, firstPt));

            var finalDynamics = ComputeDynamics(w, envelopes, guarded);
            double maxFitMm = finalDynamics.Max(d => d.FitMm);
            var projected = ProjectTo29Joints(w, tree, guarded, out double maxAnchorDriftCm);
            double maxSlipMm = MeasureMaxSlipMm(w, projected);

            return new GaitCycle
            {
                Params = w,
                Frames = projected,
                PeriodSeconds = n / (double)GaitMath.SolverFps,
                SpeedCmPerSec = 2.0 * w.Step * GaitMath.SolverFps / n,
                MaxFitMm = maxFitMm,
                MaxSlipMm = maxSlipMm,
                ClosureErrorCm = closureErr,
                MaxAnchorDriftCm = maxAnchorDriftCm
            };
        }

        static List<TreeNode> BuildTree(GaitParams w)
        {
            var d = w.Dimensions();
            double f = w.Height / 168.0;
            double body = (w.Height - w.Leg - d.AnkleHeight) / 79.0;
            var list = new List<TreeNode>(GaitJoints.Count)
            {
                new TreeNode { Name = "hips", Parent = null, Offset = GaitVec3.Zero }
            };
            string prev = "hips";
            for (int i = 0; i < GaitJoints.SpineNames.Length; i++)
            {
                string name = GaitJoints.SpineNames[i];
                list.Add(new TreeNode { Name = name, Parent = prev, Offset = new GaitVec3(0, SpineSegmentLengths[i] * body, 0) });
                prev = name;
            }
            list.Add(new TreeNode { Name = "neck", Parent = "chest", Offset = new GaitVec3(0, 7.0 * body, 0) });
            list.Add(new TreeNode { Name = "head", Parent = "neck", Offset = new GaitVec3(0, 6.0 * body, 0), Tip = new GaitVec3(0, 19.0 * body, 0) });
            foreach (var (s, k) in Sides)
            {
                list.Add(new TreeNode { Name = "clavicle" + k, Parent = "chest", Offset = new GaitVec3(1.7 * s * f, 1.4 * body, 6.0 * f) });
                list.Add(new TreeNode { Name = "scapula" + k, Parent = "clavicle" + k, Offset = new GaitVec3((w.Shoulders * 0.5 - 3.0 * f) * s, 2.4 * body, -6.7 * f) });
                list.Add(new TreeNode { Name = "upper_arm" + k, Parent = "scapula" + k, Offset = new GaitVec3(1.3 * f * s, -2.3 * body, 0.7 * f) });
                list.Add(new TreeNode { Name = "forearm" + k, Parent = "upper_arm" + k, Offset = new GaitVec3(0, -30.0 * f, 0) });
                list.Add(new TreeNode { Name = "hand" + k, Parent = "forearm" + k, Offset = new GaitVec3(0, -25.0 * f, 0), Tip = new GaitVec3(0, -14.0 * f, 0) });
            }
            foreach (var (s, k) in Sides)
            {
                list.Add(new TreeNode { Name = "thigh" + k, Parent = "hips", Offset = new GaitVec3(s * w.Hip * 0.5, 0, 0) });
                list.Add(new TreeNode { Name = "shin" + k, Parent = "thigh" + k, Offset = new GaitVec3(0, -d.Thigh, 0) });
                list.Add(new TreeNode { Name = "foot" + k, Parent = "shin" + k, Offset = new GaitVec3(0, -d.Shin, 0) });
                list.Add(new TreeNode { Name = "toe" + k, Parent = "foot" + k, Offset = new GaitVec3(0, -d.AnkleHeight, d.Ball), Tip = new GaitVec3(0, 0, d.Tip) });
            }
            return list;
        }

        static (double Phase, double Length, double End) Timing(GaitParams w, double t, int s)
        {
            double right = 0.5 + w.TimeBias;
            double length = s > 0 ? right : 1.0 - right;
            double phase = GaitMath.Mod1(t - (s > 0 ? 0.0 : right));
            return (phase, length, length + w.DoubleSupport);
        }

        static (double Small, double Short) Recovery(GaitParams w) =>
            (1.0 - GaitMath.Ease((w.Leg - 66.0) / 12.0), GaitMath.Ease((58.0 - w.Flex) / 10.0));

        static double Quick(GaitParams w) =>
            GaitMath.Ease((w.Step / w.Leg - 0.77) / 0.27) *
            GaitMath.Ease((1.2 * w.Step / w.CycleFrames / Math.Sqrt(w.Height / 175.0) - 1.08) / 0.45);

        static double SlowWide(GaitParams w)
        {
            double scale = Math.Sqrt(w.Height / 175.0);
            return GaitMath.Ease((1.0 - 1.2 * w.Step / w.CycleFrames / scale) / 0.26) *
                GaitMath.Ease((w.Width / w.Leg - 0.154) / 0.096) *
                GaitMath.Ease((w.CycleFrames / scale - 76.0) / 20.0);
        }

        static double SlowLoad(GaitParams w) =>
            GaitMath.Ease((1.15 - 1.2 * w.Step / w.CycleFrames / Math.Sqrt(w.Height / 175.0)) / 0.31) *
            (0.52 + 0.48 * GaitMath.Ease((w.Width / w.Leg - 0.155) / 0.056));

        static (double Shift, double Depth, double Toe) Sole(GaitParams w, double pitch, double free)
        {
            var d = w.Dimensions();
            double p = pitch * GaitMath.Deg2Rad;
            double pivot = p >= 0.0 ? d.Ball : -d.Heel;
            double shift = pivot * (1.0 - Math.Cos(p)) + d.AnkleHeight * Math.Sin(p);
            double toe = pitch < 0.0
                ? pitch
                : GaitMath.Mix(27.0 * GaitMath.Ease((pitch - 20.0) / 50.0), pitch, GaitMath.Ease(free / 0.43));
            if (pitch > 0.0) shift += d.Tip * (1.0 - Math.Cos(toe * GaitMath.Deg2Rad));
            double depth = d.AnkleHeight * Math.Cos(p) + pivot * Math.Sin(p) + d.Tip * Math.Max(0.0, Math.Sin(toe * GaitMath.Deg2Rad));
            return (shift, depth, toe);
        }

        static LegState Foot(GaitParams w, double t, int s, string suffix)
        {
            var (u, length, end) = Timing(w, t, s);
            double f = Math.Max(0.0, (u - end) / (1.0 - end));
            double reach = GaitMath.Ease((w.Step / w.Leg - 0.67) / 0.21);
            double slow = GaitMath.Ease((1.04 - 1.2 * w.Step / w.CycleFrames / Math.Sqrt(w.Height / 175.0)) / 0.32);
            double flat = 0.092 - 0.020 * slow;
            double roll = (0.50 + 0.113 * slow) * length;
            double pitch;
            if (u < flat)
            {
                pitch = -(w.Landing + 4.25 * reach) * Math.Pow(1.0 - u / flat, 1.83);
            }
            else if (u < roll)
            {
                pitch = 0.0;
            }
            else
            {
                double start = roll;
                double m = length - start;
                double duration = 1.0 - start;
                double At(double idx) => (m + w.DoubleSupport + idx * (1.0 - end)) / duration;
                var rows = new (double, double)[]
                {
                    (0.0, 0.0),
                    (0.30 * m / duration, 0.014 * w.Push),
                    (0.63 * m / duration, 0.033 * w.Push),
                    (0.83 * m / duration, 0.098 * w.Push),
                    (m / duration, (0.278 - 0.08 * slow + 0.060 * reach) * w.Push),
                    ((m + 0.57 * w.DoubleSupport) / duration, (0.78 - 0.15 * slow + 0.017 * reach) * w.Push),
                    (At(0.0), 1.22 * w.Push),
                    (At(0.112), w.Push * 1.315),
                    (At(0.265), w.Push * 1.04),
                    (At(0.41), 0.56 * w.Push),
                    (At(0.55), 0.21 * w.Push),
                    (At(0.71), -0.53 * w.Landing),
                    (At(0.92), -1.17 * (w.Landing + 4.25 * reach)),
                    (1.0, -(w.Landing + 4.25 * reach))
                };
                pitch = GaitMath.Arc(rows, (u - start) / duration);
            }

            var (small, shortFlex) = Recovery(w);
            pitch += (1.5 * small + 6.0 * shortFlex) * GaitMath.Ease((u - 0.47) / 0.12) * GaitMath.Ease((1.0 - u) / 0.24);
            if (f > 0.0)
            {
                pitch += (4.0 * small + 6.0 * shortFlex) * GaitMath.Ease(f / 0.092) * GaitMath.Ease((0.64 - f) / 0.40);
                pitch -= 6.75 * small * GaitMath.Ease(f / 0.13) * GaitMath.Ease((0.48 - f) / 0.22);
            }
            if (small > 0.0 && u > roll)
            {
                double crest = GaitMath.Ease((u - 0.38) / 0.264) * GaitMath.Ease((0.885 - u) / 0.246);
                pitch = GaitMath.Mix(pitch, crest * (w.Push + 10.0), 0.32 * small * GaitMath.Ease((1.0 - u) / 0.17));
            }
            if (w.Age > 0 && w.Age <= 13)
                pitch *= 1.0 - (0.14 + 0.28 * Quick(w)) * GaitMath.Ease((u - 0.30) / 0.105) * GaitMath.Ease((0.565 - u) / 0.083);

            var (shift, depth, toe) = Sole(w, pitch, f);
            double yaw = s * w.ToeOut + w.FootBias;
            double az = yaw * GaitMath.Deg2Rad;
            double bias = w.LengthBias - 2.0 * w.Step * w.TimeBias;
            double z = (0.435 + 0.016 * reach + GaitMath.Clamp(0.126 * (w.Step / w.Leg - 0.63) + 0.00115 * (w.Lean - 4.0), -0.012, 0.034)) * w.Step -
                0.5 * s * bias - 2.0 * w.Step * u;
            z += 2.0 * w.Step * GaitMath.Arc(FootAdvanceArc, f);
            if (w.Age > 0 && w.Age <= 13)
                z += w.Step * (0.034 + 0.038 * Quick(w)) * GaitMath.Ease(f / 0.17) * GaitMath.Ease((0.41 - f) / 0.21);
            z += 0.015 * w.Step * Quick(w) * GaitMath.Ease(f / 0.25) * GaitMath.Ease((0.80 - f) / 0.42);
            z += w.Step * (0.05 * small + 0.044 * shortFlex) * GaitMath.Ease(f / 0.24) * GaitMath.Ease((0.62 - f) / 0.32);
            double sinPf = Math.Sin(Math.PI * f);
            double x = s * (w.Width * 0.5 + w.Sweep * sinPf * sinPf);
            return new LegState
            {
                Sign = s,
                Suffix = suffix,
                Phase = u,
                Length = length,
                End = end,
                Free = f,
                Pitch = pitch,
                Yaw = yaw,
                Toe = toe,
                Ankle = new GaitVec3(x + shift * Math.Sin(az), depth, z + shift * Math.Cos(az))
            };
        }

        static double HeightAt(GaitParams w, GaitVec3 hip, GaitVec3 ankle, double angleDeg)
        {
            var d = w.Dimensions();
            var diff = ankle - hip;
            double delta = d.Thigh * d.Thigh + d.Shin * d.Shin +
                2.0 * d.Thigh * d.Shin * Math.Cos(angleDeg * GaitMath.Deg2Rad) -
                diff.X * diff.X - diff.Z * diff.Z;
            if (delta <= 1e-8) return diff.Y;
            return diff.Y + Math.Sqrt(delta);
        }

        static double KneeAngleFromDistance(GaitSize d, double distance)
        {
            double c = GaitMath.Clamp((distance * distance - d.Thigh * d.Thigh - d.Shin * d.Shin) / (2.0 * d.Thigh * d.Shin), -1.0, 1.0);
            return Math.Acos(c) * GaitMath.Rad2Deg;
        }

        static double DistanceFromKneeAngle(GaitSize d, double angleDeg) =>
            Math.Sqrt(Math.Max(1e-8, d.Thigh * d.Thigh + d.Shin * d.Shin + 2.0 * d.Thigh * d.Shin * Math.Cos(angleDeg * GaitMath.Deg2Rad)));

        static (GaitVec3 Base, GaitMat3 Hips, double Yaw, double Roll, double Tilt) PelvicFrame(GaitParams w, double t)
        {
            double a = t * GaitMath.Tau;
            double yaw = -w.Yaw * 0.99 * Math.Cos(a + 0.17) - 2.9 * Quick(w) * Math.Cos(a + 0.21);
            double roll = (2.46 * Math.Sin(a + 0.43) + 0.55 * Math.Sin(3.0 * a - 0.64) + 0.04 * Math.Sin(5.0 * a - 0.61)) * w.Roll / 3.0;
            double tilt = w.Tilt + (1.29 * Math.Cos(2.0 * a + 0.15) + 0.35 * Math.Cos(4.0 * a + 0.04));
            var basePos = new GaitVec3(
                w.Offset + w.Sway * 0.68 * (Math.Sin(a - 0.20) + 0.019 * Math.Sin(3.0 * a - 0.4)),
                0.0,
                -0.43 * Math.Cos(2.0 * a - 0.56));
            return (basePos, GaitMat3.Rotation(tilt, yaw, roll), yaw, roll, tilt);
        }

        static double StrikeHeight(GaitParams w, int s, double kneeDeg)
        {
            double at = s > 0 ? 0.0 : 0.5 + w.TimeBias;
            var leg = Foot(w, at, s, s > 0 ? ".L" : ".R");
            var (basePos, r, _, _, _) = PelvicFrame(w, at);
            leg.Hip = basePos + r.Multiply(new GaitVec3(s * w.Hip * 0.5, 0, 0));
            return HeightAt(w, leg.Hip, leg.Ankle, kneeDeg);
        }

        static (GaitVec3 Root, GaitMat3 Hips, LegState[] Legs, double Yaw, double Roll, double Tilt) Plan(GaitParams w, double t)
        {
            t = GaitMath.Mod1(t);
            var (basePos, hips, yaw, roll, tilt) = PelvicFrame(w, t);
            var legs = new LegState[2];
            for (int i = 0; i < 2; i++)
            {
                var (s, suffix) = Sides[i];
                var l = Foot(w, t, s, suffix);
                l.Hip = basePos + hips.Multiply(new GaitVec3(s * w.Hip * 0.5, 0, 0));
                l.InitialContactKnee = Math.Min(10.0, w.Bend + 1.0);
                double q = Math.Min(1.0, l.Phase / l.Length);
                double k = GaitMath.Arc(new (double, double)[]
                {
                    (0.0, l.InitialContactKnee), (0.23, w.Load), (0.32, 0.96 * w.Load),
                    (0.56, w.Bend + 2.0), (0.705, w.Bend), (0.85, w.Bend + 2.0), (1.0, w.Bend + 8.0)
                }, q);
                l.GoalHeight = HeightAt(w, l.Hip, l.Ankle, k);
                legs[i] = l;
            }

            var lead = legs[0].Phase <= legs[1].Phase ? legs[0] : legs[1];
            double y = lead.GoalHeight;
            if (lead.Phase > 0.815 * lead.Length)
            {
                double c = lead.Length - lead.Phase;
                double contact = StrikeHeight(w, -lead.Sign, lead.InitialContactKnee);
                y = GaitMath.Mix(y, contact + 7.0 * c, GaitMath.Ease(1.0 - c / (0.185 * lead.Length)));
            }
            if (lead.Phase < 0.042)
            {
                double contact = StrikeHeight(w, lead.Sign, lead.InitialContactKnee);
                y = GaitMath.Mix(Math.Min(y, contact - 7.0 * lead.Phase), y, GaitMath.Ease(lead.Phase / 0.042));
            }
            for (int i = 0; i < 2; i++)
            {
                var l = legs[i];
                if (l.Phase > l.Length * 0.82 && l.Free < 0.17)
                {
                    double ramp = GaitMath.Ease((l.Phase / l.Length - 0.82) / 0.13) * (1.0 - GaitMath.Ease(l.Free / 0.17));
                    double cap = HeightAt(w, l.Hip, l.Ankle, 4.0 + 9.0 * GaitMath.Ease((l.Phase / l.Length - 0.87) / 0.21) + 13.0 * GaitMath.Ease((l.Phase - l.Length) / w.DoubleSupport));
                    y = GaitMath.Mix(y, -GaitMath.Softmax(-y, -cap, 0.4), ramp);
                }
            }
            for (int i = 0; i < 2; i++)
                if (legs[i].Free <= 0.0)
                    y = Math.Min(y, HeightAt(w, legs[i].Hip, legs[i].Ankle, 4.0));

            var (small, shortFlex) = Recovery(w);
            double qk = Quick(w);
            for (int i = 0; i < 2; i++)
            {
                var l = legs[i];
                if (l.Free > 0.0)
                {
                    double f = l.Free;
                    double k = w.Flex + small * 6.65 + shortFlex * 6.55 - 3.2 * qk;
                    double phase = f + (0.021 + 0.027 * qk) * Math.Max(small, qk) * GaitMath.Ease(f / 0.18) * GaitMath.Ease((1.0 - f) / 0.55);
                    double earlier = Math.Max(shortFlex, small);
                    double reserve = GaitMath.Arc(new (double, double)[]
                    {
                        (0.0, 31.0), (0.095, k * (0.81 + 0.088 * earlier)), (0.26 - 0.044 * earlier, k),
                        (0.40, k * (0.90 - 0.063 * earlier)), (0.62, k * 0.55), (0.86, 10.0), (0.96, 5.0), (1.0, l.InitialContactKnee)
                    }, phase);
                    double want = y - HeightAt(w, l.Hip, l.Ankle, reserve);
                    double floor = (1.55 + (w.Lift - 1.55) * GaitMath.Ease((f - 0.24) / 0.22) * GaitMath.Ease((0.77 - f) / 0.23)) *
                        GaitMath.Arc(SwingFloorArc, f);
                    double lift = GaitMath.Softmax(floor, want, 0.45 * GaitMath.Ease(f * 10.0) * GaitMath.Ease((1.0 - f) * 10.0) + 0.00001);
                    l.Ankle = l.Ankle + new GaitVec3(0, lift, 0);
                }
                l.Hip = l.Hip + new GaitVec3(0, y, 0);
            }
            return (basePos + new GaitVec3(0, y, 0), hips, legs, yaw, roll, tilt);
        }

        static (GaitMat3 Thigh, GaitMat3 Shin) InverseLeg(GaitParams w, GaitVec3 hip, GaitVec3 ankle, int s, double phase, double yaw)
        {
            var d = w.Dimensions();
            double turn = yaw * 0.62 - s * 1.7 * Math.Sin(phase * GaitMath.Tau - 0.46);
            var local = GaitMat3.Rotation(0, -turn, 0).Multiply(ankle - hip);
            double h = GaitMath.Hypot(local.X, local.Y);
            double dist = GaitMath.Hypot(h, local.Z);
            if (dist > w.Leg) dist = w.Leg;
            if (dist < Math.Abs(d.Thigh - d.Shin) + 1e-6) dist = Math.Abs(d.Thigh - d.Shin) + 1e-6;
            var axis = GaitMat3.Multiply(GaitMat3.Rotation(0, turn, 0), GaitMat3.Rotation(0, 0, Math.Atan2(local.X, -local.Y) * GaitMath.Rad2Deg));

            double Ang(double j, double k) => Math.Acos(GaitMath.Clamp((j * j + dist * dist - k * k) / (2.0 * j * dist), -1.0, 1.0)) * GaitMath.Rad2Deg;
            double line = -Math.Atan2(local.Z, h) * GaitMath.Rad2Deg;
            return (
                GaitMat3.Multiply(axis, GaitMat3.Rotation(line - Ang(d.Thigh, d.Shin))),
                GaitMat3.Multiply(axis, GaitMat3.Rotation(line + Ang(d.Shin, d.Thigh))));
        }

        static double SteadyTarget(GaitParams w, double t)
        {
            double a = GaitMath.Tau * t;
            return (-0.173 * w.Sway - 0.019 * w.Side) * Math.Sin(a - 0.17) + 0.064 * w.Sway * Math.Cos(a - 0.27);
        }

        static double SolveSteadyRoll(GaitMat3[] rotations, GaitVec3[] offsets, double[] weights, double targetX, double limitDeg = 7.0)
        {
            double limit = limitDeg * GaitMath.Deg2Rad;
            var ux = new double[rotations.Length];
            var uy = new double[rotations.Length];
            for (int i = 0; i < rotations.Length; i++)
            {
                var v = rotations[i].Multiply(offsets[i]);
                ux[i] = v.X;
                uy[i] = v.Y;
            }
            double a = 0.0;
            for (int iter = 0; iter < 3; iter++)
            {
                double dx = 0.0, dy = 0.0;
                for (int i = 0; i < rotations.Length; i++)
                {
                    double f = weights[i];
                    double c = Math.Cos(a * f), s = Math.Sin(a * f);
                    dx += ux[i] * c - uy[i] * s;
                    dy += f * (ux[i] * s + uy[i] * c);
                }
                if (dy < 1e-4) break;
                a = GaitMath.Clamp(a + (dx - targetX) / dy, -limit, limit);
            }
            return a * GaitMath.Rad2Deg;
        }

        static Dictionary<string, GaitMat3> UpperBody(GaitParams w, List<TreeNode> tree, double t, GaitMat3 hips, double yaw, double roll, double tilt)
        {
            double a = t * GaitMath.Tau;
            double chest = w.Twist * Math.Cos(a - GaitMath.Tau * w.Lag);
            double lean = w.Lean + 0.65 * Math.Cos(2.0 * a - 0.92);
            double side = -w.Side * Math.Sin(a - 0.22);
            var world = new Dictionary<string, GaitMat3>(32) { ["hips"] = hips };
            for (int i = 0; i < GaitJoints.SpineNames.Length; i++)
            {
                double b = GaitJoints.SpineShares[i];
                double arc0 = Math.Sin(Math.PI * b);
                world[GaitJoints.SpineNames[i]] = GaitMat3.Rotation(
                    GaitMath.Mix(tilt, lean, b) - w.Curve * arc0,
                    GaitMath.Mix(yaw, chest, b) + 0.85 * arc0 * Math.Sin(a - 0.3),
                    GaitMath.Mix(roll, side, b) + 0.6 * arc0 * Math.Sin(a - 0.5));
            }
            world["neck"] = GaitMat3.Rotation(0.6 * lean + 0.55 * w.Gaze + 0.84 * w.Curve, 0.6 * chest, 0.4 * side);
            world["head"] = GaitMat3.Rotation(w.Gaze + 0.68 * Math.Sin(2.0 * a - 0.56), 0.21 * chest, 0.3 * side);

            foreach (var (s, k) in Sides)
            {
                double b = GaitMath.Tau * Timing(w, t, s).Phase;
                double amp = w.Arm + s * w.ArmBias;
                double arm = 4.0 + 0.08 * w.Elbow + amp * Math.Cos(b - 0.22) + 0.066 * amp * Math.Sin(2.0 * b - 0.65);
                double elbow = w.Elbow - Math.Min(0.43 * w.Elbow, 0.59 * amp) * Math.Cos(b - 0.55) - 1.1 * Math.Sin(2.0 * b - 0.6);
                double sweep = Math.Cos(b - 0.11);
                double elevate = 0.85 + 0.07 * amp * Math.Sin(b + 0.48);
                world["clavicle" + k] = GaitMat3.Rotation(lean, chest + 0.145 * w.Arm * Math.Cos(a - 0.16), side + s * elevate);
                world["scapula" + k] = GaitMat3.Rotation(lean + 2.0 * Math.Sin(b), chest + 0.265 * w.Arm * Math.Cos(a - 0.30), side + s * (elevate - 0.13 * amp * sweep));
                world["upper_arm" + k] = GaitMat3.Rotation(arm, chest * 0.63, s * (w.Spread - 1.4 * Math.Cos(2.0 * b)));
                var fore = GaitMat3.Rotation(arm - elbow, chest * 0.52 - s * 3.0, s * (w.Spread * 0.5 + 1.6 * Math.Cos(b)));
                double gain = Math.Min(1.25, amp / 22.0);
                fore = GaitMat3.Multiply(fore, GaitMat3.Rotation(0, s * gain * (5.0 + 5.2 * Math.Sin(b - 0.22)), 0));
                world["forearm" + k] = fore;
                world["hand" + k] = GaitMat3.Multiply(fore, GaitMat3.Rotation(
                    3.0 + gain * 4.1 * Math.Sin(b - 0.48),
                    s * (3.0 + 2.0 * Math.Cos(b - 0.57)),
                    s * (2.0 + gain * 2.5 * Math.Sin(b - 0.34))));
            }

            var chainNames = new[] { "hips", "L5", "L4", "L3", "L2", "L1", "lower_chest", "mid_chest", "chest", "neck", "head" };
            var byName = tree.ToDictionary(n => n.Name);
            var mats = chainNames.Select(n => world[n]).ToArray();
            var offsets = new GaitVec3[chainNames.Length];
            for (int i = 0; i < chainNames.Length - 1; i++) offsets[i] = byName[chainNames[i + 1]].Offset;
            offsets[chainNames.Length - 1] = new GaitVec3(0, byName["head"].Tip.Value.Y * 0.5, 0);
            double steadyRoll = SolveSteadyRoll(mats, offsets, SteadyWeights29, SteadyTarget(w, t));
            for (int i = 0; i < chainNames.Length; i++)
                if (SteadyWeights29[i] != 0.0)
                    world[chainNames[i]] = GaitMat3.Multiply(GaitMat3.Rotation(0, 0, steadyRoll * SteadyWeights29[i]), mats[i]);
            return world;
        }

        static Dictionary<string, (double Z, double Y, double X)> RelativeAngles(List<TreeNode> tree, Dictionary<string, GaitMat3> world)
        {
            var local = new Dictionary<string, (double, double, double)>(tree.Count);
            foreach (var node in tree)
                local[node.Name] = node.Parent == null
                    ? world[node.Name].ToEulerZyx()
                    : GaitMat3.Relative(world[node.Parent], world[node.Name]).ToEulerZyx();
            return local;
        }

        static (Dictionary<string, GaitMat3> R, Dictionary<string, GaitVec3> P) Forward(
            GaitParams w, List<TreeNode> tree, GaitVec3 root, Dictionary<string, (double Z, double Y, double X)> local)
        {
            var r = new Dictionary<string, GaitMat3>(tree.Count);
            var p = new Dictionary<string, GaitVec3>(tree.Count + 8);
            foreach (var node in tree)
            {
                var parentR = node.Parent != null ? r[node.Parent] : GaitMat3.Identity;
                var parentP = node.Parent != null ? p[node.Parent] : root;
                var ang = local[node.Name];
                var mat = GaitMat3.Multiply(parentR, GaitMat3.Rotation(ang.X, ang.Y, ang.Z));
                var pos = parentP + parentR.Multiply(node.Offset);
                r[node.Name] = mat;
                p[node.Name] = pos;
                if (node.Tip.HasValue) p[node.Name + "_end"] = pos + mat.Multiply(node.Tip.Value);
            }
            var d = w.Dimensions();
            double f = w.Height / 168.0;
            foreach (var (s, k) in Sides)
            {
                p["heel" + k] = p["foot" + k] + r["foot" + k].Multiply(new GaitVec3(0, -d.AnkleHeight, -d.Heel));
                p["asis" + k] = root + r["hips"].Multiply(new GaitVec3(s * w.Asis * 0.5, 8.0 * f, 7.0 * f));
            }
            return (r, p);
        }

        static PoseFrame BuildInitialFrame(GaitParams w, List<TreeNode> tree, double t)
        {
            var (root, hips, legs, yaw, roll, tilt) = Plan(w, t);
            var world = UpperBody(w, tree, t, hips, yaw, roll, tilt);
            for (int i = 0; i < 2; i++)
            {
                var l = legs[i];
                var (thigh, shin) = InverseLeg(w, l.Hip, l.Ankle, l.Sign, l.Phase, l.Yaw);
                world["thigh" + l.Suffix] = thigh;
                world["shin" + l.Suffix] = shin;
                world["foot" + l.Suffix] = GaitMat3.Rotation(l.Pitch, l.Yaw);
                world["toe" + l.Suffix] = GaitMat3.Rotation(l.Toe, l.Yaw);
            }
            var local = RelativeAngles(tree, world);
            var (r, p) = Forward(w, tree, root, local);
            return new PoseFrame { R = r, P = p, L = local };
        }

        static List<(double Weight, GaitVec3 PosMeters)> Masses(Dictionary<string, GaitVec3> p)
        {
            var list = new List<(double, GaitVec3)>(20);
            void Part(double m, string a, string b, double ratio) =>
                list.Add((m, GaitVec3.Lerp(p[a], p[b], ratio) * 0.01));

            Part(0.081, "neck", "head_end", 0.51);
            if (p.ContainsKey("sacrum"))
            {
                Part(0.144, "hips", "L5", 0.53);
                Part(0.143, "L5", "lower_chest", 0.49);
                Part(0.210, "lower_chest", "neck", 0.42);
            }
            else
            {
                Part(0.497, "hips", "neck", 0.49);
            }
            foreach (var (_, k) in Sides)
            {
                Part(0.028, "upper_arm" + k, "forearm" + k, 0.436);
                Part(0.016, "forearm" + k, "hand" + k, 0.43);
                Part(0.100, "thigh" + k, "shin" + k, 0.433);
                Part(0.0465, "shin" + k, "foot" + k, 0.433);
                Part(0.006, "hand" + k, "hand" + k + "_end", 0.5);
                if (p.ContainsKey("sacrum"))
                {
                    Part(0.006, "calc" + k, "mid" + k, 0.29);
                    Part(0.006, "mid" + k, "toe" + k, 0.53);
                    Part(0.0025, "MTP2" + k, "tip2" + k, 0.47);
                }
                else
                {
                    Part(0.0145, "foot" + k, "toe" + k + "_end", 0.42);
                }
            }
            return list;
        }

        static double[][] ComputeEnvelopes(GaitParams w)
        {
            double speed = 1.2 * w.Step / w.CycleFrames;
            double depth = GaitMath.Clamp(0.21 * Math.Pow(speed / 1.25, 1.35), 0.06, 0.30);
            var rows = new double[w.CycleFrames][];
            for (int i = 0; i < w.CycleFrames; i++)
            {
                var pair = new double[2];
                for (int j = 0; j < 2; j++)
                {
                    var (u, _, end) = Timing(w, (double)i / w.CycleFrames, Sides[j].Sign);
                    if (u <= 1e-9 || u >= end - 1e-9)
                    {
                        pair[j] = 0.0;
                        continue;
                    }
                    double q = u / end;
                    double transfer = GaitMath.Ease(u / w.DoubleSupport) * GaitMath.Ease((end - u) / w.DoubleSupport);
                    pair[j] = transfer * (1.0 - depth * Math.Cos(4.0 * Math.PI * (q - 0.48)));
                }
                rows[i] = pair;
            }
            return rows;
        }

        static (double Frac, (double X, double Z)? Cop) Pressure(GaitParams w, double t, Dictionary<string, GaitVec3> p, int s, string k)
        {
            var (u, step, end) = Timing(w, t, s);
            double frac = GaitMath.Ease(u / w.DoubleSupport) * GaitMath.Ease((end - u) / w.DoubleSupport);
            if (frac < 1e-10) return (0.0, null);
            var a = p["heel" + k];
            var b = p["toe" + k];
            var c = p["toe" + k + "_end"];
            double factor = w.Height / 168.0;
            double az = (s * w.ToeOut + w.FootBias) * GaitMath.Deg2Rad;
            double velocity = 1.2 * w.Step / w.CycleFrames / Math.Sqrt(w.Height / 175.0);
            double span = GaitMath.Clamp((w.Width / w.Leg - 0.142) / 0.114, 0.0, 1.0);
            double cap = 0.575 + 0.425 * GaitMath.Ease((1.01 - velocity) / 0.29) + 0.082 * GaitMath.Ease((velocity - 1.02) / 0.24);
            double wide = Math.Min(span, cap) * (1.0 - 0.765 * GaitMath.Ease((velocity - 1.22) / 0.4));
            double slow = GaitMath.Ease((1.04 - velocity) / 0.32);
            double sl = SlowLoad(w);
            double sw = SlowWide(w);

            double heel = 0.52 - 2.38 * wide;
            double ball = 2.16 - 5.5 * wide;
            heel += (-0.94 - 0.32 * wide - heel) * slow;
            ball += (-0.79 - 0.38 * wide - ball) * slow;
            heel = Math.Min(1.82, heel + (1.02 + 0.71 * (1.0 - sw)) * sl);
            ball = Math.Max(-3.36, ball - 1.02 * sl);
            heel = GaitMath.Mix(heel, -0.96 - 0.125 * wide, slow);
            ball = GaitMath.Mix(ball, -0.785 - 0.55 * wide, slow);
            heel -= 0.30 * sw;
            ball -= 0.39 * sw;
            double correction = 0.65 + 0.23 * slow + 0.79 * GaitMath.Ease((velocity - 1.02) / 0.31);
            heel = Math.Max(-1.86, heel - 0.68 * correction);
            ball = Math.Max(-3.36, ball - 1.18 * correction);
            double extra = 1.0 - GaitMath.Ease((w.Width / w.Leg - 0.142) / 0.061);
            heel = Math.Max(-1.86, heel - 0.22 * extra);
            ball = Math.Max(-3.36, ball - 0.53 * extra);

            double flat = 0.092 - 0.020 * slow;
            double start = 0.675 * step + 0.272 * step * slow;
            double off = step * 0.79 + 0.26 * step * slow;
            double tip = -3.48;

            if (u < 0.999 * step && Math.Abs(c.Y) < 1e-6 && Math.Abs(b.Y) < 1e-6)
            {
                double blend = (1.0 - span) * (1.0 - GaitMath.Ease((u / step - 0.81) / 0.16));
                tip += 1.74 * blend;
                c = c + new GaitVec3(-0.26 * factor * blend * Math.Sin(az), 0.0, -0.26 * factor * blend * Math.Cos(az));
            }

            GaitVec3 Pad(GaitVec3 anchor, double offset)
            {
                double x = s * factor * offset;
                return anchor + new GaitVec3(x * Math.Cos(az), 0.0, -x * Math.Sin(az));
            }

            a = Pad(a, heel);
            b = Pad(b, ball);
            c = Pad(c, tip);
            GaitVec3 pt;
            if (b.Y > 1e-5 && c.Y < 1e-5) pt = c;
            else if (b.Y > 1e-5) pt = a;
            else if (c.Y > 1e-5) pt = b;
            else if (a.Y < 1e-5 && u < start)
            {
                double r = (u - flat) / ((0.50 + 0.113 * slow) * step - flat);
                pt = GaitVec3.Lerp(a, b, Math.Pow(GaitMath.Ease(r), 1.782 - 1.04 * slow));
            }
            else
            {
                pt = GaitVec3.Lerp(b, c, GaitMath.Ease((u - start) / (off - start)));
            }
            return (frac, (pt.X * 0.01, pt.Z * 0.01));
        }

        static double[] VerticalReference(GaitParams w, double[][] envelopes, double[] measuredY)
        {
            int n = w.CycleFrames;
            var target = new double[n];
            for (int i = 0; i < n; i++) target[i] = envelopes[i][0] + envelopes[i][1];

            double scale = Math.Sqrt(w.Height / 175.0);
            double v = 1.2 * w.Step / n / scale;
            double gain = GaitMath.Clamp(0.40 + 0.80 * (v - 0.70), 0.32, 1.16);
            gain *= 1.0 - (0.026 - 0.014 * GaitMath.Ease((v - 0.71) / 0.53)) * GaitMath.Ease((1.54 - v) / 0.30);
            gain *= 1.0 + 0.17 * GaitMath.Ease((1.01 - v) / 0.295) * GaitMath.Ease((98.0 - n / scale) / 14.0);
            gain *= 1.0 + 0.19 * SlowLoad(w) * GaitMath.Ease((89.0 - n / scale) / 13.0);
            gain *= 1.103 - 0.025 * GaitMath.Ease((1.23 - v) / 0.24) + 0.024 * GaitMath.Ease((1.54 - v) / 0.34) * GaitMath.Ease((v - 0.99) / 0.22);

            double phase = (0.033 + (0.018 + 0.012 * GaitMath.Ease((98.0 - n / scale) / 14.0)) * GaitMath.Ease((1.11 - v) / 0.39)) * n;
            int idx = (int)Math.Floor(phase);
            double frac = phase - idx;
            var shifted = new double[n];
            for (int k = 0; k < n; k++)
                shifted[k] = (1.0 - frac) * target[GaitMath.WrapIndex(k + idx, n)] + frac * target[GaitMath.WrapIndex(k + idx + 1, n)];
            double avg = shifted.Average();
            for (int k = 0; k < n; k++) target[k] = avg + gain * (shifted[k] - avg);

            double s = GaitMath.Clamp((v - 0.75) / 0.72, 0.0, 1.0);
            double early = 0.035 + 0.142 * s;
            double late = 0.005 + 0.021 * s;
            double period = 7200.0 / n * scale;
            double blend = 0.025 + 0.90 * GaitMath.Ease((period - 90.0) / 17.0);
            blend = Math.Max(blend, 0.67 * GaitMath.Ease((0.173 - w.Width / w.Leg) / 0.018) * GaitMath.Ease((1.02 - v) / 0.24));
            double drive = GaitMath.Ease((v - 1.065) / 0.56) * (0.50 + 0.50 * GaitMath.Ease((w.Leg - 68.0) / 14.0));
            double amplitude = 1.0 + drive * (0.055 + 0.295 * GaitMath.Ease((period - 109.0) / 25.0));
            double advance = drive * (0.002 + 0.009 * GaitMath.Ease((period - 109.0) / 25.0));

            double Lobe(double t, double mid, double width)
            {
                double diff = GaitMath.Mod1((t - mid + 0.25) * 2.0) * 0.5 - 0.25;
                return Math.Exp(-(diff / width) * (diff / width));
            }
            var shape = new double[n];
            for (int i = 0; i < n; i++)
            {
                double t = GaitMath.Mod1((double)i / n + advance) % 0.5;
                shape[i] = amplitude * (early * Lobe(t, 0.121, 0.085) + late * Lobe(t, 0.412, 0.071) - (0.154 + 0.26 * s) * Lobe(t, 0.272, 0.096));
            }
            double mean = shape.Average();
            for (int i = 0; i < n; i++) target[i] = avg + (1.0 - blend) * (target[i] - avg) + blend * avg * (shape[i] - mean);

            if (w.Age > 0 && w.Age <= 13)
            {
                double ks = GaitMath.Ease((1.2 * w.Step / n - 1.27) / 0.39);
                double kp = (0.001 + 0.002 * ks) * n;
                int ki = (int)Math.Floor(kp);
                double kf = kp - ki;
                double kavg = target.Average();
                var next = new double[n];
                for (int k = 0; k < n; k++)
                    next[k] = kavg + (1.12 + 0.63 * ks) * ((1.0 - kf) * target[GaitMath.WrapIndex(k + ki, n)] + kf * target[GaitMath.WrapIndex(k + ki + 1, n)] - kavg);
                target = next;
            }

            double[] Accumulate(double[] arr)
            {
                double a0 = arr.Average();
                var y = new double[arr.Length];
                for (int i = 0; i < arr.Length - 1; i++) y[i + 1] = y[i] + (arr[i] - a0) / GaitMath.SolverFps;
                return y;
            }

            double meanTarget = target.Average();
            var accel = new double[n];
            for (int i = 0; i < n; i++) accel[i] = GaitMath.Gravity * target[i] / meanTarget;
            var speed = Accumulate(accel);
            var rotatedSpeed = new double[n];
            for (int i = 0; i < n; i++) rotatedSpeed[i] = speed[(i + 1) % n];
            var h = Accumulate(rotatedSpeed);
            double offset = (measuredY.Sum() - h.Sum()) / n;
            for (int i = 0; i < n; i++) h[i] += offset;
            return h;
        }

        static DynamicsRow[] ComputeDynamics(GaitParams w, double[][] envelopes, PoseFrame[] frames)
        {
            int n = w.CycleFrames;
            var samples = new List<(double Weight, GaitVec3 Pos)>[n];
            for (int i = 0; i < n; i++) samples[i] = Masses(frames[i].P);
            int mCount = samples[0].Count;
            var weights = new double[mCount];
            for (int j = 0; j < mCount; j++) weights[j] = samples[0][j].Weight;

            var segX = new double[mCount][];
            var segY = new double[mCount][];
            var segZ = new double[mCount][];
            double sigma = 0.048 * n;
            for (int j = 0; j < mCount; j++)
            {
                var rx = new double[n];
                var ry = new double[n];
                var rz = new double[n];
                for (int i = 0; i < n; i++)
                {
                    var pt = samples[i][j].Pos;
                    rx[i] = pt.X; ry[i] = pt.Y; rz[i] = pt.Z;
                }
                segX[j] = GaitMath.Smooth(rx, sigma);
                segY[j] = GaitMath.Smooth(ry, sigma);
                segZ[j] = GaitMath.Smooth(rz, sigma);
            }

            var cx = new double[n];
            var cy = new double[n];
            var cz = new double[n];
            for (int i = 0; i < n; i++)
            {
                double x = 0, y = 0, z = 0;
                for (int j = 0; j < mCount; j++)
                {
                    x += weights[j] * segX[j][i];
                    y += weights[j] * segY[j][i];
                    z += weights[j] * segZ[j][i];
                }
                cx[i] = x; cy[i] = y; cz[i] = z;
            }

            var hx = new double[n];
            var hz = new double[n];
            for (int j = 0; j < mCount; j++)
            {
                var ay = GaitMath.SecondDifference(segY[j]);
                var ax = GaitMath.SecondDifference(segX[j]);
                var az = GaitMath.SecondDifference(segZ[j]);
                double mw = weights[j];
                for (int i = 0; i < n; i++)
                {
                    hx[i] += mw * ((segX[j][i] - cx[i]) * ay[i] - (segY[j][i] - cy[i]) * ax[i]);
                    hz[i] += mw * ((segZ[j][i] - cz[i]) * ay[i] - (segY[j][i] - cy[i]) * az[i]);
                }
            }

            var shareL = new double[n];
            var shareR = new double[n];
            var copX = new double[n];
            var copZ = new double[n];
            double gainSw = SlowWide(w);
            double sl = SlowLoad(w);
            for (int i = 0; i < n; i++)
            {
                var pL = Pressure(w, (double)i / n, frames[i].P, 1, ".L");
                var pR = Pressure(w, (double)i / n, frames[i].P, -1, ".R");
                double a0 = envelopes[i][0];
                double b0 = envelopes[i][1];
                double sum = a0 + b0;
                if (sum > 0.0)
                {
                    if (a0 > 0.0 && b0 > 0.0)
                    {
                        double u = a0 / sum;
                        double k = Math.Pow(u, 0.48) / (Math.Pow(u, 0.48) + Math.Pow(1.0 - u, 0.48));
                        u = GaitMath.Mix(u, k, 0.76 * gainSw);
                        bool arrival = Timing(w, (double)i / n, 1).Phase < w.DoubleSupport;
                        double odds = Math.Exp((arrival ? 1.0 : -1.0) * 1.23 * sl * (1.0 - 0.28 * gainSw));
                        double v = u * odds / (1.0 - u + u * odds);
                        a0 = v;
                        b0 = 1.0 - v;
                    }
                    else
                    {
                        a0 /= sum;
                        b0 /= sum;
                    }
                }
                shareL[i] = a0;
                shareR[i] = b0;
                double lx = pL.Cop?.X ?? 0.0, lz = pL.Cop?.Z ?? 0.0;
                double rx = pR.Cop?.X ?? 0.0, rz = pR.Cop?.Z ?? 0.0;
                copX[i] = a0 * lx + b0 * rx;
                copZ[i] = a0 * lz + b0 * rz;
            }

            var refY = VerticalReference(w, envelopes, cy);
            var d2y = GaitMath.SecondDifference(refY);
            var fy = new double[n];
            var diagA = new double[n];
            var rhsX = new double[n];
            var rhsZ = new double[n];
            for (int i = 0; i < n; i++)
            {
                fy[i] = Math.Max(0.1, GaitMath.Gravity + d2y[i]);
                double yi = Math.Max(0.2, refY[i]);
                diagA[i] = fy[i] / yi;
                rhsX[i] = diagA[i] * copX[i] - hx[i] / yi;
                rhsZ[i] = diagA[i] * copZ[i] - hz[i] / yi;
            }
            var refX = GaitMath.SolvePeriodicCG(diagA, rhsX);
            var refZ = GaitMath.SolvePeriodicCG(diagA, rhsZ);

            var rows = new DynamicsRow[n];
            for (int i = 0; i < n; i++)
            {
                double bx = 0, by = 0, bz = 0;
                for (int j = 0; j < mCount; j++)
                {
                    var pt = samples[i][j].Pos;
                    bx += weights[j] * pt.X;
                    by += weights[j] * pt.Y;
                    bz += weights[j] * pt.Z;
                }
                double totalFy = w.Mass * fy[i];
                rows[i] = new DynamicsRow
                {
                    BodyX = bx, BodyY = by, BodyZ = bz,
                    RefX = refX[i], RefY = refY[i], RefZ = refZ[i],
                    FitMm = 1000.0 * GaitMath.Hypot(refX[i] - cx[i], refY[i] - cy[i], refZ[i] - cz[i]),
                    GravityN = -w.Mass * GaitMath.Gravity,
                    LeftFy = shareL[i] * totalFy,
                    RightFy = shareR[i] * totalFy
                };
            }
            return rows;
        }

        static PoseFrame[] Refine(GaitParams w, List<TreeNode> tree, double[][] envelopes, PoseFrame[] seq)
        {
            int n = w.CycleFrames;
            for (int it = 0; it < 2; it++)
            {
                var dyn = ComputeDynamics(w, envelopes, seq);
                var corrX = GaitMath.Smooth(dyn.Select(d => (d.RefX - d.BodyX) * 100.0).ToArray(), 1.05);
                var corrY = GaitMath.Smooth(dyn.Select(d => (d.RefY - d.BodyY) * 100.0).ToArray(), 1.05);
                var corrZ = GaitMath.Smooth(dyn.Select(d => (d.RefZ - d.BodyZ) * 100.0).ToArray(), 1.05);
                var next = new PoseFrame[n];
                for (int i = 0; i < n; i++)
                {
                    var row = seq[i];
                    var dr = new GaitVec3(0.82 * corrX[i], 0.0, 0.83 * corrZ[i]);
                    double rise = 0.77 * corrY[i];
                    double floor = double.NegativeInfinity;
                    double high = double.PositiveInfinity;
                    var legs = new (int Sign, string Suffix, double Phase, double Yaw, GaitVec3 Hip, GaitVec3 Ankle)[2];
                    for (int j = 0; j < 2; j++)
                    {
                        var (s, k) = Sides[j];
                        double u = Timing(w, (double)i / n, s).Phase;
                        double yaw = s * w.ToeOut + w.FootBias;
                        var hip = row.P["thigh" + k] + dr;
                        var ankle = row.P["foot" + k];
                        double angle = row.L["shin" + k].X;
                        double cap = HeightAt(w, hip, ankle, Math.Max(5.0, Math.Min(45.0, angle - 5.0)));
                        double low = angle < 30.0 ? HeightAt(w, hip, ankle, angle + 5.0) : -50.0;
                        rise = Math.Min(rise, cap);
                        floor = Math.Max(floor, low);
                        high = Math.Min(high, cap);
                        legs[j] = (s, k, u, yaw, hip, ankle);
                    }
                    rise = Math.Min(high, Math.Max(rise, floor));
                    var world = new Dictionary<string, GaitMat3>(row.R);
                    for (int j = 0; j < 2; j++)
                    {
                        var l = legs[j];
                        var (thigh, shin) = InverseLeg(w, l.Hip + new GaitVec3(0, rise, 0), l.Ankle, l.Sign, l.Phase, l.Yaw);
                        world["thigh" + l.Suffix] = thigh;
                        world["shin" + l.Suffix] = shin;
                    }
                    var local = RelativeAngles(tree, world);
                    var (r, p) = Forward(w, tree, row.P["hips"] + new GaitVec3(dr.X, rise, dr.Z), local);
                    next[i] = new PoseFrame { R = r, P = p, L = local };
                }
                seq = next;
            }
            return Fair(w, tree, seq);
        }

        static PoseFrame[] Fair(GaitParams w, List<TreeNode> tree, PoseFrame[] seq)
        {
            int n = w.CycleFrames;
            var d = w.Dimensions();
            var sm = new Dictionary<string, double[]>
            {
                [".L"] = GaitMath.Smooth(seq.Select(r => r.L["shin.L"].X).ToArray(), 1.51),
                [".R"] = GaitMath.Smooth(seq.Select(r => r.L["shin.R"].X).ToArray(), 1.51)
            };
            var output = new PoseFrame[n];
            for (int i = 0; i < n; i++)
            {
                var row = seq[i];
                double totalW = 0.0, sumW = 0.0;
                var info = new (int Sign, string Suffix, double Phase, double Yaw, GaitVec3 Hip, GaitVec3 Ankle, double Gap, double Goal)[2];
                for (int j = 0; j < 2; j++)
                {
                    var (s, k) = Sides[j];
                    var (u, _, end) = Timing(w, (double)i / n, s);
                    var hip = row.P["thigh" + k];
                    var ankle = row.P["foot" + k];
                    double gap = Math.Max(0.0, Math.Min(u - end, 1.0 - u));
                    double knee = row.L["shin" + k].X;
                    double ratio = 35.0 / Math.Max(6.0, knee);
                    double active = (1.0 - GaitMath.Ease(gap / 0.096)) * Math.Min(36.0, ratio * ratio);
                    double goal = sm[k][i];
                    double delta = active > 0.0 && goal < 65.0 ? HeightAt(w, hip, ankle, goal) : 0.0;
                    totalW += active;
                    sumW += active * delta;
                    info[j] = (s, k, u, s * w.ToeOut + w.FootBias, hip, ankle, gap, goal);
                }
                double rise = GaitMath.Clamp(sumW / Math.Max(1.0, totalW), -1.25, 1.25);
                for (int j = 0; j < 2; j++)
                    rise = Math.Min(rise, HeightAt(w, info[j].Hip, info[j].Ankle, 4.5));
                var world = new Dictionary<string, GaitMat3>(row.R);
                for (int j = 0; j < 2; j++)
                {
                    var l = info[j];
                    var hip = l.Hip + new GaitVec3(0, rise, 0);
                    var ankle = l.Ankle;
                    if (l.Gap > 0.0)
                    {
                        double clear = Math.Min(row.P["heel" + l.Suffix].Y, Math.Min(row.P["toe" + l.Suffix].Y, row.P["toe" + l.Suffix + "_end"].Y));
                        var a = ankle - hip;
                        double scale = DistanceFromKneeAngle(d, l.Goal) / Math.Max(1e-6, a.Length);
                        double delta = (scale - 1.0) * GaitMath.Ease(l.Gap / 0.083);
                        if (a.Y * delta < -clear * 0.44 && Math.Abs(a.Y) > 1e-6)
                            delta = -clear * 0.44 / a.Y;
                        ankle = ankle + a * delta;
                    }
                    var (thigh, shin) = InverseLeg(w, hip, ankle, l.Sign, l.Phase, l.Yaw);
                    world["thigh" + l.Suffix] = thigh;
                    world["shin" + l.Suffix] = shin;
                }
                var local = RelativeAngles(tree, world);
                var (r, p) = Forward(w, tree, row.P["hips"] + new GaitVec3(0, rise, 0), local);
                output[i] = new PoseFrame { R = r, P = p, L = local };
            }
            return output;
        }

        static GaitVec3 OffsetPoint(GaitVec3 p, GaitMat3 r, GaitVec3 d) => p + r.Multiply(d);

        static void ExpandPelvis(GaitParams w, double t, Dictionary<string, GaitMat3> r, Dictionary<string, GaitVec3> p, (double Left, double Right) forces)
        {
            double a = t * GaitMath.Tau;
            double f = w.Height / 168.0;
            var pelvis = r["hips"];
            var root = p["hips"];
            double overall = forces.Left + forces.Right;
            double differential = forces.Left - forces.Right;
            var sac = GaitMat3.Multiply(pelvis, GaitMat3.Rotation(
                0.098 * Math.Sin(2.0 * a - 0.83) + 0.029 * (overall - 1.0),
                0.023 * Math.Sin(a) + 0.014 * differential,
                0.037 * Math.Cos(a - 0.26) + 0.011 * differential));
            r["sacrum"] = sac;
            p["sacrum"] = OffsetPoint(root, pelvis, new GaitVec3(0, (8.0 - 0.012 * Math.Cos(2.0 * a - 0.29)) * f, -5.7 * f));
            foreach (var (s, k) in Sides)
            {
                double u = Timing(w, t, s).Phase * GaitMath.Tau;
                double load = s > 0 ? forces.Left : forces.Right;
                double other = s > 0 ? forces.Right : forces.Left;
                double ipsi = load - other;
                var si = OffsetPoint(p["sacrum"], sac, new GaitVec3(s * w.Asis * 0.148, (-2.0 + 0.0047 * ipsi) * f, (-0.2 + 0.0038 * load) * f));
                var ilium = GaitMat3.Multiply(sac, GaitMat3.Rotation(
                    0.072 * Math.Sin(u + 0.67) - 0.048 * Math.Sin(2.0 * a - 0.83) + 0.037 * ipsi,
                    s * (0.035 * Math.Cos(u) + 0.011 * load),
                    s * (0.044 * Math.Sin(u - 0.38) + 0.012 * ipsi)));
                r["ilium" + k] = ilium;
                p["ilium" + k] = si;
                p["thigh" + k] = OffsetPoint(si, ilium, new GaitVec3(s * (w.Hip * 0.5 - w.Asis * 0.148), -6.0 * f, 5.9 * f));
                p["asis" + k] = OffsetPoint(si, ilium, new GaitVec3(s * w.Asis * 0.352, 2.0 * f, 12.9 * f));
                p["pub" + k] = OffsetPoint(si, ilium, new GaitVec3(-s * w.Asis * 0.148, -8.7 * f, 13.8 * f));
            }
        }

        static void ExpandAxis(GaitParams w, double t, Dictionary<string, GaitMat3> r, Dictionary<string, GaitVec3> p)
        {
            double f = w.Height / 168.0;
            double b = (w.Height - 1.102 * w.Leg) / 79.0;
            double a = t * GaitMath.Tau;
            const double gain = 0.9;
            var pos = p["sacrum"];
            var rot = r["sacrum"];
            double lastY = 8.0 * f, lastZ = -5.7 * f;
            double lean = w.Lean + 0.65 * Math.Cos(2.0 * a - 0.92);
            double turn = w.Twist * Math.Cos(a - GaitMath.Tau * w.Lag);
            double lateral = -w.Side * Math.Sin(a - 0.22);
            var (z0, y0, x0) = rot.ToEulerZyx();

            var spine = new GaitMat3[24];
            var vectors = new GaitVec3[25];
            var weights = new double[25];
            weights[0] = 0.0;
            for (int i = 0; i < 24; i++)
            {
                double h = SpinalHeights[i];
                double z = SpinalBack[i];
                double x, y, zz;
                if (i < 17)
                {
                    double m = (i + 1) / 17.0;
                    double mixY = i < 5 ? 0.19 * (i + 1) / 5.0 : 0.19 + 0.81 * (i - 4) / 12.0;
                    x = GaitMath.Mix(x0, lean, m) - w.Curve * Math.Sin(Math.PI * m) + gain * Math.Sin(m * Math.PI) * 1.18 * Math.Sin(2.0 * a - 0.83 - 2.4 * m);
                    y = GaitMath.Mix(y0, turn, mixY) + gain * 1.02 * Math.Sin(m * Math.PI) * Math.Sin(a - 2.0 * m);
                    zz = GaitMath.Mix(z0, lateral, m) + gain * 1.05 * Math.Sin(m * Math.PI) * Math.Sin(a - 0.21 - 1.87 * m);
                }
                else
                {
                    double j = (i - 16) / 7.0;
                    x = GaitMath.Mix(lean, w.Gaze, j) + (0.91 * w.Curve + 1.1) * Math.Sin(j * Math.PI) + 0.68 * j * Math.Sin(2.0 * a - 0.5 * j);
                    y = GaitMath.Mix(turn, 0.21 * turn, CervicalYawWeights[i - 17]) + 0.53 * Math.Sin(j * Math.PI) * Math.Cos(a - j);
                    zz = GaitMath.Mix(lateral, 0.32 * lateral, j) + 0.75 * Math.Sin(j * Math.PI) * Math.Sin(a - 0.44 * j);
                }
                vectors[i] = new GaitVec3(0, h * b - lastY, z * f - lastZ);
                spine[i] = GaitMat3.Rotation(x, y, zz);
                weights[i + 1] = i < 17 ? Math.Sin(Math.PI * Math.Min(1.0, (i + 1) / 18.0)) : 0.0;
                lastY = h * b;
                lastZ = z * f;
            }
            vectors[24] = new GaitVec3(0, 60.0 * b - lastY, -lastZ);

            var chainMats = new GaitMat3[25];
            chainMats[0] = rot;
            Array.Copy(spine, 0, chainMats, 1, 24);
            double startX = (p["sacrum"] - p["hips"]).X;
            double targetX = SteadyTarget(w, t) - startX - r["head"].Multiply(new GaitVec3(0, 9.5 * b, 0)).X;
            double roll = SolveSteadyRoll(chainMats, vectors, weights, targetX);

            var guide = new (double Height, GaitVec3 Pos, GaitMat3 Rot)[24];
            for (int i = 0; i < 24; i++)
            {
                string name = "v" + SpinalLevels[i];
                pos = OffsetPoint(pos, rot, vectors[i]);
                rot = GaitMat3.Multiply(GaitMat3.Rotation(0, 0, weights[i + 1] * roll), spine[i]);
                r[name] = rot;
                p[name] = pos;
                guide[i] = (SpinalHeights[i], OffsetPoint(pos, rot, new GaitVec3(0, 0, -SpinalBack[i] * f)), rot);
            }
            p["head"] = OffsetPoint(pos, rot, new GaitVec3(0, 60.0 * b - lastY, -lastZ));
            var guideTargets = new[] { "L5", "L4", "L3", "L2", "L1", "lower_chest", "mid_chest", "chest", "neck" };
            for (int idx = 0; idx < guideTargets.Length; idx++)
            {
                double h = GuideHeights[idx];
                int j = 0;
                while (j < guide.Length - 1 && guide[j].Height < h) j++;
                p[guideTargets[idx]] = Math.Abs(h - guide[j].Height) < 1e-12 || j == 0
                    ? guide[j].Pos
                    : GaitVec3.Lerp(guide[j - 1].Pos, guide[j].Pos, (h - guide[j - 1].Height) / (guide[j].Height - guide[j - 1].Height));
                r[guideTargets[idx]] = guide[j].Rot;
            }
            p["head_end"] = OffsetPoint(p["head"], r["head"], new GaitVec3(0, 19.0 * b, 0));
        }

        static void ExpandShoulder(GaitParams w, List<TreeNode> tree, double t, Dictionary<string, GaitMat3> r, Dictionary<string, GaitVec3> p, int s, string k)
        {
            double f = w.Height / 168.0;
            double b = (w.Height - 1.102 * w.Leg) / 79.0;
            double u = Timing(w, t, s).Phase * GaitMath.Tau;
            double swing = (w.Arm + s * w.ArmBias) / 20.0;
            var clav = GaitMat3.Rotation(
                1.33 * swing * Math.Sin(u - 0.16),
                s * 3.3 * swing * Math.Cos(u - 0.2),
                s * (0.63 + 1.48 * swing * Math.Sin(u + 0.57)));
            var sc = new GaitVec3(1.7 * s * f, 1.4 * b, 6.0 * f);
            var rod = new GaitVec3((w.Shoulders * 0.5 - 3.0 * f) * s, 2.4 * b, -6.7 * f);
            var ac = OffsetPoint(sc, clav, rod);
            var refPt = new GaitVec3(-s * 6.7 * w.Shoulders / 34.0, -7.25 * b, -6.96 * f);
            var rest = sc + rod + refPt;
            double rx = 0.568 * w.Shoulders;
            double ry = 18.0 * b;
            double centerY = -6.0 * b;
            double denom = 1.0 - (rest.X / rx) * (rest.X / rx) - ((rest.Y - centerY) / ry) * ((rest.Y - centerY) / ry);
            double up = -2.66 * swing * Math.Cos(u - 0.15) + 0.46 * Math.Sin(2.0 * u - 0.53);
            double tilt = 1.13 * swing * Math.Sin(u - 0.25) + 0.63 * Math.Cos(2.0 * u);

            GaitMat3 Blade(double angle) => GaitMat3.Rotation(tilt, s * angle, s * up);

            double yaw = 0.0;
            if (denom > 1e-4 && Math.Abs(rest.Z) > 1e-4)
            {
                double rz = -rest.Z / Math.Sqrt(denom);
                double Error(double angle)
                {
                    var pt = OffsetPoint(ac, Blade(angle), refPt);
                    return (pt.X / rx) * (pt.X / rx) + ((pt.Y - centerY) / ry) * ((pt.Y - centerY) / ry) + (pt.Z / rz) * (pt.Z / rz) - 1.0;
                }
                double lo = -36.0, hi = 36.0;
                if (Error(lo) > 0.0 && Error(hi) < 0.0)
                {
                    for (int iter = 0; iter < 24; iter++)
                    {
                        double mid = 0.5 * (lo + hi);
                        if (Error(mid) > 0.0) lo = mid;
                        else hi = mid;
                    }
                    yaw = 0.5 * (lo + hi);
                }
            }

            var chestR = r["chest"];
            var chestP = p["chest"];
            p["clavicle" + k] = OffsetPoint(chestP, chestR, sc);
            r["clavicle" + k] = GaitMat3.Multiply(chestR, clav);
            p["scapula" + k] = OffsetPoint(chestP, chestR, ac);
            r["scapula" + k] = GaitMat3.Multiply(chestR, Blade(yaw));
            var byName = tree.ToDictionary(n => n.Name);
            foreach (string part in new[] { "upper_arm", "forearm", "hand" })
            {
                var node = byName[part + k];
                p[part + k] = OffsetPoint(p[node.Parent], r[node.Parent], node.Offset);
            }
            p["hand" + k + "_end"] = OffsetPoint(p["hand" + k], r["hand" + k], new GaitVec3(0, -14.0 * f, 0));
        }

        static void ExpandFootChain(GaitParams w, double t, Dictionary<string, GaitMat3> r, Dictionary<string, GaitVec3> p, int s, string k, (double Left, double Right) forces)
        {
            var d = w.Dimensions();
            double f = w.Height / 168.0;
            var (u, _, end) = Timing(w, t, s);
            double phaseRatio = u / end;
            double free = Math.Max(0.0, (u - end) / (1.0 - end));
            double timingLoad = Math.Sin(Math.PI * Math.Min(1.0, phaseRatio));
            timingLoad *= timingLoad;
            double sideForce = s > 0 ? forces.Left : forces.Right;
            double load = 0.57 * timingLoad + 0.43 * Math.Min(1.65, sideForce);
            double recover = Math.Sin(Math.PI * free);
            recover *= recover;
            double late = Math.Sin(Math.PI * GaitMath.Clamp((phaseRatio - 0.48) / 0.52, 0.0, 1.0));
            late *= late;
            double ev = -1.36 * Math.Cos(GaitMath.Tau * u) + load * 3.73 - 4.81 * late + 0.64 * Math.Sin(GaitMath.Tau * u);

            string foot = "foot" + k;
            var heel = p["heel" + k];
            var ball = p["toe" + k];
            var soleR = r[foot];
            r["sole" + k] = soleR;
            p["sole" + k] = p[foot];

            var calc = GaitMat3.Multiply(soleR, GaitMat3.Rotation(1.34 * load - 2.18 * late + 0.91 * recover, s * (-0.32 * ev + 0.36 * recover), s * ev));
            var st = OffsetPoint(heel, calc, new GaitVec3(0, d.AnkleHeight - 2.24 * f, d.Heel - 0.92 * f));
            p["calc" + k] = st;
            r["calc" + k] = calc;
            double x = GaitMat3.Relative(soleR, r["shin" + k]).ToEulerZyx().X;
            var tal = GaitMat3.Multiply(soleR, GaitMat3.Rotation(GaitMath.Clamp(0.235 * x, -4.0, 6.9), s * 0.14 * ev, s * 0.31 * ev));
            r[foot] = tal;
            p[foot] = OffsetPoint(st, tal, new GaitVec3(0, 2.24 * f, 0.92 * f));

            var chopart = OffsetPoint(st, calc, new GaitVec3(0, 3.59 * f - (d.AnkleHeight - 2.24 * f), 4.61 * f));
            var mid = GaitMat3.Multiply(calc, GaitMat3.Rotation(2.24 * load - 2.09 * late, s * 0.41 * ev, -s * 0.57 * ev));
            r["mid" + k] = mid;
            p["mid" + k] = chopart;
            var tmt = OffsetPoint(chopart, mid, new GaitVec3(0, -0.91 * f, 3.61 * f));
            var line = soleR.Transpose().Multiply(ball - tmt);
            double pitch = Math.Atan2(-line.Y, line.Z) * GaitMath.Rad2Deg - Math.Atan2(2.68, 6.12) * GaitMath.Rad2Deg;
            double yaw = Math.Atan2(line.X, line.Z) * GaitMath.Rad2Deg;
            p["fore" + k] = tmt;
            r["fore" + k] = GaitMat3.Multiply(soleR, GaitMat3.Rotation(pitch, yaw, -s * 0.31 * ev));
            p["nav" + k] = OffsetPoint(chopart, mid, new GaitVec3(-1.48 * s * f, 0.34 * f, 1.01 * f));

            var lengths = new[] { 6.8, 6.54, 5.94, 5.17, 4.24 };
            var bArr = new[] { -0.02, 0.23, 0.19, -0.01, -0.27 };
            var cArr = new[] { 0.33, -0.47, -0.3, -0.45, -0.59 };
            var dropScale = new[] { 0.15, 1.0, 0.96, 0.78, 0.15 };
            var arcArr = new[] { 0.0, 0.31, 0.34, 0.21, 0.0 };
            var z0Arr = new[] { -0.08, 0.05, -0.12, -0.42, -0.79 };
            var split1 = new[] { 0.573, 0.427 };
            var splitOther = new[] { 0.46, 0.30, 0.24 };

            for (int i = 1; i <= 5; i++)
            {
                int j = i - 1;
                double dx = (i - 3) * 1.74;
                double xPos = dx * s * f;
                double digitLen = lengths[j] * f;
                double v = (1.37 - 0.089 * i) * f;
                double aVal = dx * 0.77;
                double drop = (0.16 * load - 0.12 * late) * dropScale[j];
                var ray = OffsetPoint(ball, r["toe" + k], new GaitVec3(xPos * (1.0 + 0.036 * load - 0.018 * late), v + f * (arcArr[j] - drop), z0Arr[j] * f));
                var guide = OffsetPoint(tmt, r["fore" + k], new GaitVec3(aVal * s * f, (bArr[j] + 0.032 * (i - 3) * load) * f, cArr[j] * f));
                double metLen = f * GaitMath.Hypot(dx - aVal, v / f + arcArr[j] - 2.68 - bArr[j], 5.9 + z0Arr[j] - cArr[j]);
                var direct = ray - guide;
                double dLen = Math.Max(1e-8, direct.Length);
                var basePt = ray - direct * (metLen / dLen);
                string metName = "met" + i + k;
                p[metName] = basePt;
                var localDir = soleR.Transpose().Multiply(direct);
                r[metName] = GaitMat3.Multiply(soleR, GaitMat3.Rotation(
                    Math.Atan2(-localDir.Y, GaitMath.Hypot(localDir.X, localDir.Z)) * GaitMath.Rad2Deg,
                    Math.Atan2(localDir.X, localDir.Z) * GaitMath.Rad2Deg));

                var q = r["toe" + k];
                var digitNames = i == 1 ? new[] { "MTP1", "IP1" } : new[] { "MTP" + i, "PIP" + i, "DIP" + i };
                var ratios = i == 1 ? split1 : splitOther;
                for (int dIdx = 0; dIdx < digitNames.Length; dIdx++)
                {
                    double ext = -(0.73 * i + 0.54) * late - (1.29 + 0.87 * i) * load;
                    double curl = (1.2 * i + 3.8) * recover * (0.77 + 0.21 * w.Step / w.Leg);
                    double angle = dIdx == 0 ? ext - 0.53 * curl : 0.71 * curl - 0.18 * i * late;
                    q = GaitMat3.Multiply(q, GaitMat3.Rotation(angle));
                    r[digitNames[dIdx] + k] = q;
                    p[digitNames[dIdx] + k] = ray;
                    ray = OffsetPoint(ray, q, new GaitVec3(0, 0, digitLen * ratios[dIdx]));
                }
                p["tip" + i + k] = ray;
            }
        }

        static void KneeChain(GaitParams w, Dictionary<string, GaitMat3> r, Dictionary<string, GaitVec3> p, int s, string k, double load)
        {
            double f = w.Height / 168.0;
            var femur = r["thigh" + k];
            double flex = GaitMat3.Relative(femur, r["shin" + k]).ToEulerZyx().X;
            double spin = s * (3.25 - 6.65 * (1.0 - Math.Exp(-flex / 32.0)) - 0.46 * load);
            r["shin" + k] = GaitMat3.Multiply(r["shin" + k], GaitMat3.Rotation(0, spin, 0));
            var v = GaitMat3.Relative(femur, r["shin" + k]).Multiply(new GaitVec3(0, -4.65, 3.3));
            double off = s * (0.06 + 0.24 * Math.Exp(-flex / 24.0) - 0.06 * Math.Sin(flex * GaitMath.Deg2Rad));
            const double radius = 4.48;
            double dist = GaitMath.Hypot(v.Y, v.Z);
            double cosArg = GaitMath.Clamp((radius * radius + dist * dist + (off - v.X) * (off - v.X) - 4.2 * 4.2) / Math.Max(1e-8, 2.0 * radius * dist), -1.0, 1.0);
            double theta = Math.Atan2(v.Y, v.Z) + Math.Acos(cosArg);
            var apex = new GaitVec3(off, radius * Math.Sin(theta), radius * Math.Cos(theta));
            string pat = "patella" + k;
            r[pat] = GaitMat3.Multiply(femur, GaitMat3.Rotation(0.64 * flex + 3.0, 0.49 * spin, s * 1.7 * Math.Sin(flex * GaitMath.Deg2Rad)));
            p[pat] = OffsetPoint(OffsetPoint(p["shin" + k], femur, apex * f), r[pat], new GaitVec3(0, 1.86 * f, 0));
        }

        static PoseFrame Expand(GaitParams w, List<TreeNode> tree, double t, PoseFrame coarse, (double Left, double Right) forces)
        {
            var r = new Dictionary<string, GaitMat3>(coarse.R);
            var p = new Dictionary<string, GaitVec3>(coarse.P);
            ExpandPelvis(w, t, r, p, forces);
            foreach (var (s, k) in Sides) ExpandFootChain(w, t, r, p, s, k, forces);

            double rise = 0.0;
            foreach (var (s, k) in Sides)
                rise = Math.Min(rise, HeightAt(w, p["thigh" + k], p["foot" + k], 4.2));
            foreach (string name in new[] { "hips", "sacrum", "ilium.L", "pub.L", "asis.L", "thigh.L", "ilium.R", "pub.R", "asis.R", "thigh.R" })
                p[name] = p[name] + new GaitVec3(0, rise, 0);

            ExpandAxis(w, t, r, p);
            var d = w.Dimensions();
            foreach (var (s, k) in Sides)
            {
                double u = Timing(w, t, s).Phase;
                var hip = p["thigh" + k];
                var ankle = p["foot" + k];
                var (thigh, shin) = InverseLeg(w, hip, ankle, s, u, s * w.ToeOut + w.FootBias);
                r["thigh" + k] = thigh;
                r["shin" + k] = shin;
                p["shin" + k] = OffsetPoint(hip, thigh, new GaitVec3(0, -d.Thigh, 0));
                KneeChain(w, r, p, s, k, s > 0 ? forces.Left : forces.Right);
                ExpandShoulder(w, tree, t, r, p, s, k);
            }
            var local = RelativeAngles(tree, r);
            foreach (var (_, k) in Sides)
                local["thigh" + k] = GaitMat3.Relative(r["ilium" + k], r["thigh" + k]).ToEulerZyx();
            return new PoseFrame { R = r, P = p, L = local };
        }

        static bool IsFootPoint(string name)
        {
            for (int i = 0; i < FootPrefixes.Length; i++)
                if (name.StartsWith(FootPrefixes[i], StringComparison.Ordinal))
                    return true;
            return false;
        }

        static (PoseFrame[] Frames, Func<PoseFrame, PoseFrame> RepeatAtClosure) Balance(
            GaitParams w, double[][] envelopes, PoseFrame[] seq, (double Left, double Right)[] loads)
        {
            int n = w.CycleFrames;
            var d = w.Dimensions();
            const double floor = 4.2;
            var gains = new[] { 0.83, 0.82, 0.74, 0.6 };
            var passes = new List<(GaitVec3 Move, GaitVec3 Left, GaitVec3 Right)[]>(4);

            for (int iteration = 0; iteration < 4; iteration++)
            {
                var sim = ComputeDynamics(w, envelopes, seq);
                double gain = gains[iteration];
                var errX = GaitMath.Smooth(sim.Select(row => 100.0 * (row.RefX - row.BodyX)).ToArray(), 0.79);
                var errY = GaitMath.Smooth(sim.Select(row => 100.0 * (row.RefY - row.BodyY)).ToArray(), 0.79);
                var errZ = GaitMath.Smooth(sim.Select(row => 100.0 * (row.RefZ - row.BodyZ)).ToArray(), 0.79);

                var dx = new double[n];
                var dy = new double[n];
                var dz = new double[n];
                var cap = new double[n];
                var swingL = new GaitVec3[n];
                var swingR = new GaitVec3[n];

                for (int i = 0; i < n; i++)
                {
                    dx[i] = GaitMath.Clamp(gain * errX[i], -1.65, 1.65);
                    dy[i] = GaitMath.Clamp(gain * errY[i], -1.65, 1.65);
                    dz[i] = GaitMath.Clamp(gain * errZ[i], -1.65, 1.65);
                    double c = 10.0;
                    for (int j = 0; j < 2; j++)
                    {
                        var (s, k) = Sides[j];
                        var (u, _, end) = Timing(w, (double)i / n, s);
                        double free = Math.Max(0.0, Math.Min(u - end, 1.0 - u));
                        double frac = 0.62 * GaitMath.Ease(free / 0.116);
                        double clearance = Math.Min(seq[i].P["heel" + k].Y, Math.Min(seq[i].P["toe" + k].Y, seq[i].P["toe" + k + "_end"].Y));
                        var move = new GaitVec3(dx[i] * frac, Math.Max(-0.18 * Math.Max(0.0, clearance), dy[i] * frac), dz[i] * frac);
                        if (j == 0) swingL[i] = move; else swingR[i] = move;
                        c = Math.Min(c, HeightAt(w, seq[i].P["thigh" + k] + new GaitVec3(dx[i], 0, dz[i]), seq[i].P["foot" + k] + move, floor));
                    }
                    cap[i] = c;
                }

                double reserve = 1.32;
                if (iteration == 3)
                {
                    for (int i = 0; i < n; i++)
                    {
                        for (int j = 0; j < 2; j++)
                        {
                            var (s, k) = Sides[j];
                            var (u, _, end) = Timing(w, (double)i / n, s);
                            if (Math.Max(0.0, Math.Min(u - end, 1.0 - u)) > 0.0) continue;
                            double limit = (u < 0.03 || u > 0.97) ? Math.Max(4.8, w.Bend + 1.0) : floor;
                            var sw = j == 0 ? swingL[i] : swingR[i];
                            reserve = Math.Min(reserve, HeightAt(w, seq[i].P["thigh" + k] + new GaitVec3(dx[i], 0, dz[i]), seq[i].P["foot" + k] + sw, limit) - dy[i]);
                        }
                    }
                }

                double maxOver = double.NegativeInfinity;
                for (int i = 0; i < n; i++) maxOver = Math.Max(maxOver, dy[i] - cap[i]);
                double offsetY = GaitMath.Clamp(maxOver * 0.80, 0.0, 0.94);
                if (iteration == 3 && reserve > 0.0)
                {
                    offsetY = -0.95 * reserve;
                    for (int i = 0; i < n; i++)
                    {
                        double c = double.PositiveInfinity;
                        for (int j = 0; j < 2; j++)
                        {
                            var (s, k) = Sides[j];
                            var (u, _, end) = Timing(w, (double)i / n, s);
                            double gap = Math.Max(0.0, Math.Min(u - end, 1.0 - u));
                            var addY = new GaitVec3(0, -offsetY * GaitMath.Ease(gap / 0.067), 0);
                            if (j == 0) swingL[i] = swingL[i] + addY; else swingR[i] = swingR[i] + addY;
                            var sw = j == 0 ? swingL[i] : swingR[i];
                            c = Math.Min(c, HeightAt(w, seq[i].P["thigh" + k] + new GaitVec3(dx[i], 0, dz[i]), seq[i].P["foot" + k] + sw, floor));
                        }
                        cap[i] = c;
                    }
                }

                var desired = new double[n];
                for (int i = 0; i < n; i++) desired[i] = Math.Min(cap[i], dy[i] - offsetY);
                for (int sIter = 0; sIter < 2; sIter++)
                {
                    var soft = GaitMath.Smooth(desired, 0.84);
                    for (int i = 0; i < n; i++) desired[i] = Math.Min(desired[i], soft[i]);
                }

                var pass = new (GaitVec3 Move, GaitVec3 Left, GaitVec3 Right)[n];
                for (int i = 0; i < n; i++)
                    pass[i] = (new GaitVec3(dx[i], desired[i], dz[i]), swingL[i], swingR[i]);
                passes.Add(pass);

                var next = new PoseFrame[n];
                for (int i = 0; i < n; i++)
                    next[i] = ApplyBalanceShift(w, d, seq[i], pass[i], (double)i / n, loads[i]);
                seq = next;
            }

            PoseFrame Repeat(PoseFrame row)
            {
                foreach (var pass in passes)
                    row = ApplyBalanceShift(w, d, row, pass[0], 1.0, loads[0]);
                return row;
            }

            return (seq, Repeat);
        }

        static PoseFrame ApplyBalanceShift(
            GaitParams w, GaitSize d, PoseFrame row, (GaitVec3 Move, GaitVec3 Left, GaitVec3 Right) op, double t, (double Left, double Right) load)
        {
            var next = row.Clone();
            foreach (string name in row.P.Keys.ToArray())
            {
                var delta = IsFootPoint(name) ? (name.Contains(".R") ? op.Right : op.Left) : op.Move;
                next.P[name] = row.P[name] + delta;
            }
            foreach (var (s, k) in Sides)
            {
                double u = Timing(w, t, s).Phase;
                var hip = next.P["thigh" + k];
                var ankle = next.P["foot" + k];
                var (thigh, shin) = InverseLeg(w, hip, ankle, s, u, s * w.ToeOut + w.FootBias);
                next.R["thigh" + k] = thigh;
                next.R["shin" + k] = shin;
                next.P["shin" + k] = OffsetPoint(hip, thigh, new GaitVec3(0, -d.Thigh, 0));
                KneeChain(w, next.R, next.P, s, k, s > 0 ? load.Left : load.Right);
            }
            return next;
        }

        static (PoseFrame[] Frames, Func<int, PoseFrame, double, PoseFrame> Apply) Finish(
            GaitParams w, List<TreeNode> tree, double[][] envelopes, PoseFrame[] seq, (double Left, double Right)[] loads)
        {
            int n = w.CycleFrames;
            var d = w.Dimensions();
            var estimate = ComputeDynamics(w, envelopes, seq);
            var target = GaitMath.Smooth(estimate.Select(e => 100.0 * (e.RefY - e.BodyY)).ToArray(), 0.42);
            for (int i = 0; i < n; i++) target[i] = GaitMath.Clamp(1.12 * target[i], -1.25, 1.25);

            var earlyRows = new (double, double)[]
            {
                (0.0, Math.Max(5.0, w.Bend + 1.0)), (0.2, w.Load + 4.0), (0.34, w.Load + 2.0),
                (0.57, w.Bend + 5.0), (0.8, w.Bend + 7.0), (1.0, 42.0)
            };
            for (int i = 0; i < n; i++)
            {
                foreach (var (s, k) in Sides)
                {
                    var (u, step, end) = Timing(w, (double)i / n, s);
                    if (u >= step && u < 0.93) continue;
                    double q = u < step ? u / end : (u - 1.0) / end;
                    double goal = GaitMath.Arc(earlyRows, Math.Max(0.0, q));
                    double want = HeightAt(w, seq[i].P["thigh" + k], seq[i].P["foot" + k], goal);
                    target[i] += Math.Min(0.18, Math.Max(0.0, 0.23 * (want - target[i]))) *
                        GaitMath.Ease((q + 0.112) / 0.15) * GaitMath.Ease((0.49 - q) / 0.21);
                }
            }

            double brisk = Quick(w);
            var briskRows = new (double, double)[]
            {
                (0.0, w.Bend + 2.0), (0.11, w.Load + 2.0), (0.224, w.Load + 3.0 + 11.0 * brisk),
                (0.36, w.Load + 1.0 + 6.0 * brisk), (0.53, w.Bend + 6.0), (0.70, w.Bend + 1.0),
                (0.85, w.Bend + 1.0), (1.0, 20.0)
            };
            for (int i = 0; i < n; i++)
            {
                foreach (var (s, k) in Sides)
                {
                    var (u, step, _) = Timing(w, (double)i / n, s);
                    if (u >= step) continue;
                    double goal = GaitMath.Arc(briskRows, u / step);
                    double up = HeightAt(w, seq[i].P["thigh" + k], seq[i].P["foot" + k], goal);
                    double weight = 0.50 + 0.15 * brisk;
                    target[i] += weight * GaitMath.Ease(u / 0.091) * GaitMath.Ease((step - u) / 0.119) * GaitMath.Clamp(up - target[i], -0.25, 1.9);
                }
            }

            var horizX = GaitMath.Smooth(estimate.Select(e => 100.0 * (e.RefX - e.BodyX)).ToArray(), 1.04);
            var horizZ = GaitMath.Smooth(estimate.Select(e => 100.0 * (e.RefZ - e.BodyZ)).ToArray(), 1.04);
            var shifts = new GaitVec3[n];
            for (int i = 0; i < n; i++)
            {
                double sx = GaitMath.Clamp(0.94 * horizX[i], -0.45, 0.45);
                double sz = GaitMath.Clamp(0.94 * horizZ[i], -0.45, 0.45);
                for (int tries = 0; tries < 15; tries++)
                {
                    if (HeightAt(w, seq[i].P["thigh.L"] + new GaitVec3(sx, 0, sz), seq[i].P["foot.L"], 3.9) >= 0.0 &&
                        HeightAt(w, seq[i].P["thigh.R"] + new GaitVec3(sx, 0, sz), seq[i].P["foot.R"], 3.9) >= 0.0)
                        break;
                    sx *= 0.6;
                    sz *= 0.6;
                }
                shifts[i] = new GaitVec3(sx, 0.0, sz);
            }

            var root = new double[n];
            var lift = new[] { new double[n], new double[n] };
            var lim = new[] { new double[n], new double[n] };
            var gaps = new[] { new double[n], new double[n] };
            var legY = new[] { new double[n], new double[n] };
            var angles = new[] { new double[n], new double[n] };
            for (int j = 0; j < 2; j++)
            {
                string k = Sides[j].Suffix;
                for (int i = 0; i < n; i++)
                {
                    var hip = seq[i].P["thigh" + k] + shifts[i];
                    var ankle = seq[i].P["foot" + k];
                    lim[j][i] = Math.Max(0.0, HeightAt(w, hip, ankle, 4.2));
                    double clearance = Math.Min(seq[i].P["heel" + k].Y, Math.Min(seq[i].P["toe" + k].Y, seq[i].P["toe" + k + "_end"].Y));
                    gaps[j][i] = clearance > 1e-7 ? clearance : 0.0;
                    legY[j][i] = hip.Y - ankle.Y;
                    angles[j][i] = KneeAngleFromDistance(d, GaitVec3.Distance(hip, ankle));
                }
            }

            double Residual(double[] arr, int i) =>
                20.0 * arr[i] - 15.0 * (arr[(i + n - 1) % n] + arr[(i + 1) % n]) +
                6.0 * (arr[(i + n - 2) % n] + arr[(i + 2) % n]) -
                arr[(i + n - 3) % n] - arr[(i + 3) % n];

            double Bend(double[] arr, int i) =>
                6.0 * arr[i] - 4.0 * (arr[(i + n - 1) % n] + arr[(i + 1) % n]) +
                arr[(i + n - 2) % n] + arr[(i + 2) % n];

            var initialTarget = (double[])target.Clone();
            double rootStay = 6.1 - 1.3 * Recovery(w).Small;

            void Move(int i, int legMask, double[] vec, double lo, double hi, double stay, double curvature, double direction)
            {
                double cur = vec[i];
                double grad = stay * (cur - (direction > 0.0 ? target[i] : 0.0)) + curvature * Bend(vec, i);
                double den = stay + 6.0 * curvature;
                for (int j = 0; j < 2; j++)
                {
                    if ((legMask & (1 << j)) == 0) continue;
                    double h = legY[j][i] + root[i] - lift[j][i];
                    double a = angles[j][i];
                    double sinA = Math.Sin(a * GaitMath.Deg2Rad);
                    if (Math.Abs(sinA) < 1e-6) continue;
                    double jac = -direction * (h / (d.Thigh * d.Shin * sinA)) * GaitMath.Rad2Deg;
                    grad += Residual(angles[j], i) * jac;
                    den += 20.0 * jac * jac;
                }
                double step = GaitMath.Clamp(cur - 1.28 * grad / den, lo, hi) - cur;
                vec[i] += step;
                for (int j = 0; j < 2; j++)
                {
                    if ((legMask & (1 << j)) == 0) continue;
                    double h = legY[j][i] + root[i] - lift[j][i] - direction * step;
                    double a = angles[j][i];
                    double cosNew = Math.Cos(a * GaitMath.Deg2Rad) + (2.0 * h * direction * step + step * step) / (2.0 * d.Thigh * d.Shin);
                    angles[j][i] = Math.Acos(GaitMath.Clamp(cosNew, -1.0, 1.0)) * GaitMath.Rad2Deg;
                }
            }

            for (int it = 0; it < 440; it++)
            {
                if (it % 8 == 0)
                    for (int i = 0; i < n; i++)
                        target[i] = initialTarget[i] - 0.070 * (lift[0][i] + lift[1][i]);

                bool forwardOrder = (it & 1) == 1;
                for (int stepIdx = 0; stepIdx < n; stepIdx++)
                {
                    int i = forwardOrder ? stepIdx : n - 1 - stepIdx;
                    Move(i, 3, root, -1.58, Math.Min(1.58, Math.Min(lim[0][i] + lift[0][i], lim[1][i] + lift[1][i])), rootStay, 2.8, 1.0);
                    for (int j = 0; j < 2; j++)
                    {
                        if (gaps[j][i] > 0.0)
                        {
                            double lo = Math.Max(-0.76 * gaps[j][i], Math.Max(-2.85, root[i] - lim[j][i]));
                            double hi = Math.Min(3.15, 0.26 + gaps[j][i]);
                            Move(i, 1 << j, lift[j], lo, hi, 0.013, 0.11, -1.0);
                        }
                    }
                }
            }

            var adjustedFoot = new Dictionary<string, double[]>();
            var recoveryFootDelta = new Dictionary<string, GaitVec3[]>();

            PoseFrame ApplyBase(int i, PoseFrame row, double t)
            {
                var next = row.Clone();
                foreach (string name in row.P.Keys.ToArray())
                {
                    if (IsFootPoint(name))
                    {
                        int sideIndex = name.Contains(".R") ? 1 : 0;
                        string suffix = sideIndex == 0 ? ".L" : ".R";
                        var extra = recoveryFootDelta.TryGetValue(suffix, out var deltas) ? deltas[i] : GaitVec3.Zero;
                        next.P[name] = row.P[name] + new GaitVec3(0, lift[sideIndex][i], 0) + extra;
                    }
                    else
                    {
                        next.P[name] = row.P[name] + shifts[i] + new GaitVec3(0, root[i], 0);
                    }
                }
                foreach (var (s, k) in Sides)
                {
                    double u = Timing(w, t, s).Phase;
                    var hip = next.P["thigh" + k];
                    var ankle = next.P["foot" + k];
                    var (thigh, shin) = InverseLeg(w, hip, ankle, s, u, s * w.ToeOut + w.FootBias);
                    next.R["thigh" + k] = thigh;
                    next.R["shin" + k] = shin;
                    next.P["shin" + k] = OffsetPoint(hip, thigh, new GaitVec3(0, -d.Thigh, 0));
                    KneeChain(w, next.R, next.P, s, k, s > 0 ? loads[i].Left : loads[i].Right);
                    if (adjustedFoot.TryGetValue(k, out var adj))
                        next.R["foot" + k] = GaitMat3.Multiply(next.R["foot" + k], GaitMat3.Rotation(adj[i]));
                }
                next.L = RelativeAngles(tree, next.R);
                foreach (var (_, k) in Sides)
                    next.L["thigh" + k] = GaitMat3.Relative(next.R["ilium" + k], next.R["thigh" + k]).ToEulerZyx();
                return next;
            }

            var outFrames = new PoseFrame[n];
            for (int i = 0; i < n; i++) outFrames[i] = ApplyBase(i, seq[i], (double)i / n);

            double smallRec = Recovery(w).Small;
            double quickstep = Quick(w);
            double energy = Math.Max(smallRec * 0.47, quickstep * (0.26 + 0.74 * GaitMath.Ease((82.0 - w.Leg) / 13.0)));
            if (energy > 0.0)
            {
                for (int j = 0; j < 2; j++)
                {
                    var (s, k) = Sides[j];
                    var current = outFrames.Select(f => f.L["shin" + k].X).ToArray();
                    var recTarget = new double[n];
                    var loLim = new double[n];
                    var hiLim = new double[n];
                    for (int i = 0; i < n; i++)
                    {
                        var (u, _, end) = Timing(w, (double)i / n, s);
                        double v = (u - end) / (1.0 - end);
                        double wgt = energy * GaitMath.Ease(v / 0.22) * GaitMath.Ease((1.0 - v) / 0.59);
                        double pos = i + wgt * n * 0.043;
                        int p0 = GaitMath.WrapIndex((int)Math.Floor(pos), n);
                        double goal = GaitMath.Mix(current[p0], current[(p0 + 1) % n], pos - Math.Floor(pos));
                        goal += wgt * (1.2 + 1.8 * GaitMath.Ease((w.Leg - 63.0) / 6.0)) * GaitMath.Ease((v - 0.08) / 0.16) * GaitMath.Ease((0.52 - v) / 0.19);
                        recTarget[i] = goal;
                        double clear = Math.Min(outFrames[i].P["heel" + k].Y, Math.Min(outFrames[i].P["toe" + k].Y, outFrames[i].P["toe" + k + "_end"].Y));
                        var ray = outFrames[i].P["foot" + k] - outFrames[i].P["thigh" + k];
                        double longDist = ray.Length * (1.0 - 0.56 * clear / Math.Min(-1e-6, ray.Y));
                        double lower = KneeAngleFromDistance(d, longDist);
                        double freedom = energy * GaitMath.Ease(v / 0.16) * GaitMath.Ease((1.0 - v) / 0.36);
                        if (v > 0.0)
                        {
                            loLim[i] = Math.Max(lower, current[i] - 14.0 * freedom);
                            hiLim[i] = current[i] + 14.0 * freedom;
                        }
                        else
                        {
                            loLim[i] = hiLim[i] = current[i];
                        }
                    }
                    var curved = (double[])current.Clone();
                    for (int it = 0; it < 110; it++)
                    {
                        for (int i = 0; i < n; i++)
                        {
                            if (hiLim[i] <= loLim[i]) continue;
                            double g = Residual(curved, i) + 0.58 * (curved[i] - recTarget[i]);
                            curved[i] = GaitMath.Clamp(curved[i] - 1.28 * g / 20.58, loLim[i], hiLim[i]);
                        }
                    }
                    var deltas = new GaitVec3[n];
                    for (int i = 0; i < n; i++)
                    {
                        if (hiLim[i] <= loLim[i] || gaps[j][i] < 1e-7) continue;
                        var ray = outFrames[i].P["foot" + k] - outFrames[i].P["thigh" + k];
                        double offsetScale = DistanceFromKneeAngle(d, curved[i]) / Math.Max(1e-6, ray.Length) - 1.0;
                        double clear = Math.Min(outFrames[i].P["heel" + k].Y, Math.Min(outFrames[i].P["toe" + k].Y, outFrames[i].P["toe" + k + "_end"].Y));
                        double factor = Math.Min(offsetScale, -0.55 * clear / Math.Min(-1e-6, ray.Y));
                        deltas[i] = ray * factor;
                    }
                    recoveryFootDelta[k] = deltas;
                }
                for (int i = 0; i < n; i++) outFrames[i] = ApplyBase(i, seq[i], (double)i / n);
            }

            foreach (var (_, k) in Sides)
            {
                var current = outFrames.Select(f => f.L["foot" + k].X).ToArray();
                var slow = GaitMath.Smooth(current, 1.22);
                var filtered = GaitMath.Smooth(slow, 1.22);
                var adj = new double[n];
                for (int i = 0; i < n; i++) adj[i] = 1.8 * Math.Tanh((2.0 * slow[i] - filtered[i] - current[i]) / 1.8);
                adjustedFoot[k] = adj;
                for (int i = 0; i < n; i++)
                {
                    outFrames[i].R["foot" + k] = GaitMat3.Multiply(outFrames[i].R["foot" + k], GaitMat3.Rotation(adj[i]));
                    outFrames[i].L["foot" + k] = GaitMat3.Relative(outFrames[i].R["shin" + k], outFrames[i].R["foot" + k]).ToEulerZyx();
                }
            }

            var (polished, applyPolish) = Polish(w, tree, envelopes, outFrames, loads);
            return (polished, (i, row, t) => applyPolish(i, ApplyBase(i, row, t), t));
        }

        static double[] YouthKneeSlope(GaitParams w)
        {
            if (!(w.Age > 0 && w.Age <= 13)) return null;
            int n = w.CycleFrames;
            double speed = GaitMath.Ease((1.2 * w.Step / n - 0.85) / 0.75);
            double start = 0.5 + w.DoubleSupport;
            var curve = new double[n];
            for (int i = 0; i < n; i++)
            {
                double t = (double)i / n;
                double Pulse(double center, double span)
                {
                    double diff = GaitMath.Mod1(t - center + 0.5) - 0.5;
                    return Math.Exp(-(diff / span) * (diff / span));
                }
                double load = (w.Load - 5.0 + 6.0 * speed) * Pulse(0.13, 0.108);
                double swing = (w.Flex - w.Bend + 3.0 * speed) * Pulse(start + 0.11, 0.144);
                curve[i] = w.Bend + 1.8 + load + swing;
            }
            return curve;
        }

        static double SampleCyclicArray(double[] line, double u)
        {
            double j = u * line.Length;
            int a = GaitMath.WrapIndex((int)Math.Floor(j), line.Length);
            return GaitMath.Mix(line[a], line[(a + 1) % line.Length], j - Math.Floor(j));
        }

        static (GaitVec3 Move, GaitVec3 Left, GaitVec3 Right)[] TuneChanges(GaitParams w, PoseFrame[] seq)
        {
            int n = w.CycleFrames;
            var d = w.Dimensions();
            var line = YouthKneeSlope(w);
            double x0 = seq.Average(r => r.P["hips"].X);
            var x = seq.Select(r => r.P["hips"].X - x0).ToArray();
            double gain = 0.074 * (1.0 - GaitMath.Ease((w.Width / w.Leg - 0.151) / 0.064));
            var xx = GaitMath.Smooth(x, 0.73);
            var xs = new double[n];
            for (int i = 0; i < n; i++) xs[i] = (xx[i] - x[i]) * 0.47 - gain * xx[i];

            var cap = new double[n];
            var yy = new double[n];
            var gapArr = new double[n, 2];
            var uArr = new double[n, 2];
            var endArr = new double[n, 2];
            var ankleArr = new GaitVec3[n, 2];
            var hipArr = new GaitVec3[n, 2];
            var targetArr = new double[n, 2];

            for (int i = 0; i < n; i++)
            {
                double minAbove = double.PositiveInfinity;
                double wSum = 0.0, vSum = 0.0;
                for (int j = 0; j < 2; j++)
                {
                    var (s, k) = Sides[j];
                    var (u, _, end) = Timing(w, (double)i / n, s);
                    var ankle = seq[i].P["foot" + k];
                    var hip = seq[i].P["thigh" + k] + new GaitVec3(xs[i], 0, 0);
                    double gap = Math.Max(0.0, Math.Min(u - end, 1.0 - u));
                    double floor = line != null ? 4.35 + 3.1 * (1.0 - GaitMath.Ease(Math.Min(u, 1.0 - u) / 0.10)) : 4.2;
                    minAbove = Math.Min(minAbove, HeightAt(w, hip, ankle, floor));
                    if (line != null)
                    {
                        double tgt = SampleCyclicArray(line, u);
                        targetArr[i, j] = tgt;
                        double weight = (1.0 - GaitMath.Ease(gap / 0.06)) * (1.0 - 0.98 * GaitMath.Ease((u - 0.39) / 0.135) * GaitMath.Ease((0.86 - u) / 0.15));
                        if (u > 0.76) weight *= 0.65;
                        wSum += weight;
                        vSum += weight * GaitMath.Clamp(HeightAt(w, hip, ankle, Math.Max(floor, tgt)), -1.4, 1.8);
                    }
                    gapArr[i, j] = gap;
                    uArr[i, j] = u;
                    endArr[i, j] = end;
                    ankleArr[i, j] = ankle;
                    hipArr[i, j] = hip;
                }
                cap[i] = minAbove;
                yy[i] = (0.74 - 0.31 * (line != null ? Quick(w) : 0.0)) * vSum / Math.Max(0.56, wSum);
            }

            var sy = GaitMath.Smooth(yy, 1.30);
            var y = new double[n];
            for (int i = 0; i < n; i++) y[i] = Math.Min(sy[i], cap[i]);
            if (line != null)
            {
                for (int iter = 0; iter < 10; iter++)
                {
                    var stiff = new[] { new double[n], new double[n] };
                    var gapH = new[] { new double[n], new double[n] };
                    for (int j = 0; j < 2; j++)
                    {
                        var q = new double[n];
                        for (int i = 0; i < n; i++)
                            q[i] = KneeAngleFromDistance(d, GaitVec3.Distance(ankleArr[i, j], hipArr[i, j] + new GaitVec3(0, y[i], 0)));
                        var soft = GaitMath.Smooth(q, 0.76);
                        for (int i = 0; i < n; i++)
                        {
                            gapH[j][i] = gapArr[i, j] < 0.05 ? HeightAt(w, hipArr[i, j], ankleArr[i, j], soft[i]) : 0.0;
                            double qMax = Math.Max(q[i], 5.0);
                            stiff[j][i] = (1.0 - GaitMath.Ease(gapArr[i, j] / 0.05)) / (qMax * qMax);
                        }
                    }
                    for (int i = 0; i < n; i++)
                    {
                        double d0 = stiff[0][i], d1 = stiff[1][i];
                        if (d0 + d1 > 1e-7)
                        {
                            double wanted = (d0 * gapH[0][i] + d1 * gapH[1][i]) / (d0 + d1);
                            y[i] = Math.Min(cap[i], 0.64 * wanted + 0.24 * y[i] + 0.12 * sy[i]);
                        }
                    }
                }
            }
            for (int sIter = 0; sIter < 2; sIter++)
            {
                var smY = GaitMath.Smooth(y, 0.60);
                for (int i = 0; i < n; i++) y[i] = Math.Min(smY[i], cap[i]);
            }

            var feetOff = new[] { new double[n], new double[n] };
            for (int i = 0; i < n; i++)
            {
                for (int j = 0; j < 2; j++)
                {
                    if (gapArr[i, j] > 0.0 && line != null)
                    {
                        var vec = ankleArr[i, j] - (hipArr[i, j] + new GaitVec3(0, y[i], 0));
                        double dist = vec.Length;
                        double now = KneeAngleFromDistance(d, dist);
                        double f = (uArr[i, j] - endArr[i, j]) / (1.0 - endArr[i, j]);
                        double inf = GaitMath.Ease(f / 0.158) * GaitMath.Ease((1.0 - f) / 0.217);
                        double aim = now + inf * 0.77 * GaitMath.Clamp(targetArr[i, j] - now, -12.0, 12.0);
                        feetOff[j][i] = DistanceFromKneeAngle(d, Math.Max(5.0, aim)) - dist;
                    }
                }
            }
            for (int j = 0; j < 2; j++) feetOff[j] = GaitMath.Smooth(feetOff[j], line != null ? 1.14 : 0.79);

            if (line != null)
            {
                for (int j = 0; j < 2; j++)
                {
                    string k = Sides[j].Suffix;
                    var origin = new double[n];
                    var lo = new double[n];
                    var hi = new double[n];
                    var lengths = new double[n];
                    for (int i = 0; i < n; i++)
                    {
                        var ray = ankleArr[i, j] - (hipArr[i, j] + new GaitVec3(0, y[i], 0));
                        double dist = ray.Length;
                        double free = Math.Min(seq[i].P["heel" + k].Y, Math.Min(seq[i].P["toe" + k].Y, seq[i].P["toe" + k + "_end"].Y));
                        double gGain = GaitMath.Ease(gapArr[i, j] / 0.052);
                        double limVal = Math.Min(0.67 * Math.Max(0.0, free) * dist / Math.Max(0.1, -ray.Y), w.Leg - dist - 0.045);
                        double now = KneeAngleFromDistance(d, dist + Math.Min(limVal, feetOff[j][i]) * gGain);
                        origin[i] = now;
                        lengths[i] = dist;
                        if (gapArr[i, j] > 0.0)
                        {
                            lo[i] = Math.Max(now - 5.0 * gGain, KneeAngleFromDistance(d, dist + Math.Max(0.0, limVal) * gGain));
                            hi[i] = now + 5.0 * gGain;
                        }
                        else
                        {
                            lo[i] = hi[i] = now;
                        }
                    }
                    var v = (double[])origin.Clone();
                    for (int iter = 0; iter < 50; iter++)
                    {
                        for (int i = 0; i < n; i++)
                        {
                            if (lo[i] == hi[i]) continue;
                            double g = 0.0;
                            for (int b = -3; b <= 3; b++) g += ThirdDiffKernel[b + 3] * v[GaitMath.WrapIndex(i + b, n)];
                            v[i] = GaitMath.Clamp(v[i] - (g + 0.25 * (v[i] - origin[i])) / 17.0, lo[i], hi[i]);
                        }
                    }
                    for (int i = 0; i < n; i++)
                    {
                        double f = GaitMath.Ease(gapArr[i, j] / 0.052);
                        if (f > 0.0) feetOff[j][i] = (DistanceFromKneeAngle(d, v[i]) - lengths[i]) / f;
                    }
                }
            }

            var output = new (GaitVec3 Move, GaitVec3 Left, GaitVec3 Right)[n];
            for (int i = 0; i < n; i++)
            {
                var deltas = new GaitVec3[2];
                for (int j = 0; j < 2; j++)
                {
                    if (gapArr[i, j] > 0.0)
                    {
                        string k = Sides[j].Suffix;
                        double free = Math.Min(seq[i].P["heel" + k].Y, Math.Min(seq[i].P["toe" + k].Y, seq[i].P["toe" + k + "_end"].Y));
                        var ray = ankleArr[i, j] - (hipArr[i, j] + new GaitVec3(0, y[i], 0));
                        double dist = Math.Max(1e-6, ray.Length);
                        double q = Math.Min(0.69 * free / Math.Max(0.1, -ray.Y), Math.Min((w.Leg - dist - 0.045) / dist, feetOff[j][i] / dist)) *
                            GaitMath.Ease(gapArr[i, j] / 0.052);
                        deltas[j] = ray * q;
                    }
                }
                output[i] = (new GaitVec3(xs[i], y[i], 0.0), deltas[0], deltas[1]);
            }
            return output;
        }

        static (GaitVec3 Move, GaitVec3 Left, GaitVec3 Right)[] CoupledSolve(GaitParams w, double[][] envelopes, PoseFrame[] seq, double[] targets)
        {
            int n = w.CycleFrames;
            var d = w.Dimensions();
            bool kid = w.Age > 0 && w.Age <= 13;
            bool prior = targets != null;
            var dyn = ComputeDynamics(w, envelopes, seq);
            var sx = GaitMath.Smooth(dyn.Select(r => 100.0 * (r.RefX - r.BodyX)).ToArray(), 1.26);
            var sy = GaitMath.Smooth(dyn.Select(r => 100.0 * (r.RefY - r.BodyY)).ToArray(), 1.26);
            var sz = GaitMath.Smooth(dyn.Select(r => 100.0 * (r.RefZ - r.BodyZ)).ToArray(), 1.26);

            var wantX = new double[n];
            var wantY = new double[n];
            var wantZ = new double[n];
            var bounds = new double[n];
            var legStart = new GaitVec3[n, 2];
            var legFoot = new GaitVec3[n, 2];
            var legMove = new GaitVec3[n, 2];
            var legGap = new double[n, 2];
            var legClear = new double[n, 2];
            var legOld = new double[n, 2];
            var legTarget = new double[n, 2];
            var legT = new double[n, 2];
            var legFloor = new double[n, 2];
            var legU = new double[n, 2];
            var legEnd = new double[n, 2];

            for (int i = 0; i < n; i++)
            {
                double dx = GaitMath.Clamp(sx[i] * 0.28, -0.25, 0.25);
                double dy = GaitMath.Clamp(sy[i] * (prior ? 0.65 : 0.73), -1.10, 1.10);
                double dz = GaitMath.Clamp(sz[i] * 0.70, -0.85, 0.85);
                if (prior) dy *= 0.94;
                if (kid)
                {
                    double phaseHalf = ((double)i / n) % 0.5;
                    dy -= (0.17 + 0.39 * Quick(w)) * (1.0 - GaitMath.Ease(Math.Min(phaseHalf, 0.5 - phaseHalf) / 0.09));
                }
                double cap = 90.0;
                double w1 = 0.0, prefSum = 0.0;
                for (int j = 0; j < 2; j++)
                {
                    var (s, k) = Sides[j];
                    var (u, _, end) = Timing(w, (double)i / n, s);
                    double gap = Math.Max(0.0, Math.Min(u - end, 1.0 - u));
                    double t = GaitMath.Ease(gap / 0.065);
                    var start = seq[i].P["thigh" + k] + new GaitVec3(dx, 0, dz);
                    var move = new GaitVec3(dx * t, 0, dz * t);
                    var foot = seq[i].P["foot" + k] + move;
                    double clearance = Math.Min(seq[i].P["heel" + k].Y, Math.Min(seq[i].P["toe" + k].Y, seq[i].P["toe" + k + "_end"].Y));
                    double knee = seq[i].L["shin" + k].X;
                    double floor = Math.Min(knee, Math.Max(4.55, knee - (prior ? 1.95 : 1.38)));
                    double legCap = GaitMath.Mix(HeightAt(w, start, foot, floor), HeightAt(w, start, foot, 4.55), t);
                    cap = Math.Min(cap, legCap + 1.12 * t);
                    double tgt = knee;
                    if (prior)
                    {
                        tgt = SampleCyclicArray(targets, u);
                        double strength = (1.0 - t) * (0.48 + 0.72 * GaitMath.Ease((20.0 - knee) / 14.0)) * (u < 0.386 ? 1.0 : 0.34);
                        w1 += strength;
                        prefSum += strength * GaitMath.Clamp(HeightAt(w, start, foot, Math.Max(floor, tgt)), -0.62, 0.62);
                    }
                    legStart[i, j] = start; legFoot[i, j] = foot; legMove[i, j] = move;
                    legGap[i, j] = gap; legClear[i, j] = clearance; legOld[i, j] = knee;
                    legTarget[i, j] = tgt; legT[i, j] = t; legFloor[i, j] = floor;
                    legU[i, j] = u; legEnd[i, j] = end;
                }
                if (w1 > 0.0) dy = (dy + prefSum) / (1.0 + w1);
                wantX[i] = dx; wantY[i] = dy; wantZ[i] = dz;
                bounds[i] = cap;
            }

            double maxOver = double.NegativeInfinity;
            for (int i = 0; i < n; i++) maxOver = Math.Max(maxOver, wantY[i] - bounds[i]);
            double drop = GaitMath.Clamp(maxOver, 0.0, 0.48) * 0.4;
            var y = new double[n];
            for (int i = 0; i < n; i++) y[i] = Math.Min(bounds[i], wantY[i] - 0.64 * drop);
            for (int it = 0; it < 4; it++)
            {
                var sm = GaitMath.Smooth(y, 0.67);
                for (int i = 0; i < n; i++) y[i] = Math.Min(bounds[i], sm[i]);
            }

            var footOut = new GaitVec3[2][];
            for (int j = 0; j < 2; j++)
            {
                var aims = new double[n];
                var lo = new double[n];
                var hi = new double[n];
                var rays = new GaitVec3[n];
                var dists = new double[n];
                for (int i = 0; i < n; i++)
                {
                    var vec = legFoot[i, j] - (legStart[i, j] + new GaitVec3(0, y[i], 0));
                    double dist = Math.Max(1e-6, vec.Length);
                    double now = KneeAngleFromDistance(d, dist);
                    double aim = now;
                    if (legGap[i, j] > 0.0)
                    {
                        double near = GaitMath.Clamp((legU[i, j] - legEnd[i, j]) / (1.0 - legEnd[i, j]), 0.0, 1.0);
                        aim = GaitMath.Mix(now, legOld[i, j], legT[i, j] * 0.92);
                        double fl = Math.Min(legFloor[i, j], 4.55);
                        if (prior)
                        {
                            double f = GaitMath.Ease(near / 0.14) * GaitMath.Ease((1.0 - near) / 0.18);
                            aim += GaitMath.Clamp(legTarget[i, j] - aim, -9.0, 9.0) * f * 0.61;
                        }
                        double hiDist = Math.Min(DistanceFromKneeAngle(d, fl), dist + 0.68 * Math.Max(0.0, legClear[i, j]) * dist / Math.Max(0.1, -vec.Y));
                        double loDist = Math.Min(dist - 1.85 * legT[i, j], DistanceFromKneeAngle(d, fl));
                        lo[i] = KneeAngleFromDistance(d, hiDist);
                        hi[i] = KneeAngleFromDistance(d, Math.Max(Math.Abs(d.Thigh - d.Shin) + 1e-4, loDist));
                    }
                    else
                    {
                        lo[i] = hi[i] = now;
                    }
                    aims[i] = GaitMath.Clamp(aim, lo[i], hi[i]);
                    rays[i] = vec;
                    dists[i] = dist;
                }
                var q = (double[])aims.Clone();
                for (int iter = 0; iter < 38; iter++)
                {
                    for (int i = 0; i < n; i++)
                    {
                        if (hi[i] <= lo[i]) continue;
                        double g = 0.0;
                        for (int b = -3; b <= 3; b++) g += ThirdDiffKernel[b + 3] * q[GaitMath.WrapIndex(i + b, n)];
                        q[i] = GaitMath.Clamp(q[i] - (g + 0.53 * (q[i] - aims[i])) / 18.0, lo[i], hi[i]);
                    }
                }
                footOut[j] = new GaitVec3[n];
                for (int i = 0; i < n; i++)
                    footOut[j][i] = legGap[i, j] > 0.0
                        ? legMove[i, j] + rays[i] * (DistanceFromKneeAngle(d, q[i]) / dists[i] - 1.0)
                        : GaitVec3.Zero;
            }

            var result = new (GaitVec3, GaitVec3, GaitVec3)[n];
            for (int i = 0; i < n; i++)
                result[i] = (new GaitVec3(wantX[i], y[i], wantZ[i]), footOut[0][i], footOut[1][i]);
            return result;
        }

        static (GaitVec3 Move, GaitVec3 Left, GaitVec3 Right)[] PolishLegs(GaitParams w, PoseFrame[] seq)
        {
            int n = w.CycleFrames;
            var vals = new[] { new double[n], new double[n] };
            var loLim = new[] { new double[n], new double[n] };
            var hiLim = new[] { new double[n], new double[n] };
            var slope = new[] { new double[n], new double[n] };
            var stiff = new[] { new double[n], new double[n] };
            for (int j = 0; j < 2; j++)
            {
                var (s, k) = Sides[j];
                for (int i = 0; i < n; i++)
                {
                    var (u, _, end) = Timing(w, (double)i / n, s);
                    double gap = Math.Max(0.0, Math.Min(u - end, 1.0 - u));
                    double t = GaitMath.Ease(gap / 0.06);
                    double a = seq[i].L["shin" + k].X;
                    vals[j][i] = a;
                    var hip = seq[i].P["thigh" + k];
                    var ankle = seq[i].P["foot" + k];
                    double loAngle = Math.Max(Math.Min(4.5, a), a - 5.2);
                    loLim[j][i] = HeightAt(w, hip, ankle, a + 4.6);
                    hiLim[j][i] = HeightAt(w, hip, ankle, loAngle);
                    slope[j][i] = Math.Max(0.018, HeightAt(w, hip, ankle, a - 0.5) - HeightAt(w, hip, ankle, a + 0.5));
                    stiff[j][i] = 1.0 - t;
                }
            }

            var rise = new double[n];
            for (int iter = 0; iter < 15; iter++)
            {
                var dH = new[] { new double[n], new double[n] };
                for (int j = 0; j < 2; j++)
                {
                    var q = new double[n];
                    for (int i = 0; i < n; i++) q[i] = vals[j][i] - rise[i] * stiff[j][i] / slope[j][i];
                    var v = GaitMath.Smooth(q, 1.07);
                    var vv = GaitMath.Smooth(v, 1.07);
                    for (int i = 0; i < n; i++) dH[j][i] = slope[j][i] * (2.0 * v[i] - vv[i] - q[i]);
                }
                for (int i = 0; i < n; i++)
                {
                    double a = (stiff[0][i] / slope[0][i]) * (stiff[0][i] / slope[0][i]);
                    double b = (stiff[1][i] / slope[1][i]) * (stiff[1][i] / slope[1][i]);
                    double lo = Math.Max(loLim[0][i] - 0.55 * (1.0 - stiff[0][i]), loLim[1][i] - 0.55 * (1.0 - stiff[1][i]));
                    double hi = Math.Min(hiLim[0][i] + 0.55 * (1.0 - stiff[0][i]), hiLim[1][i] + 0.55 * (1.0 - stiff[1][i]));
                    double h = rise[i] - 0.68 * (a * dH[0][i] + b * dH[1][i]) / (a + b + 0.1);
                    rise[i] = GaitMath.Clamp(h * 0.96, lo, hi);
                }
            }

            var result = new (GaitVec3, GaitVec3, GaitVec3)[n];
            for (int i = 0; i < n; i++)
            {
                var foot = new GaitVec3[2];
                for (int j = 0; j < 2; j++)
                {
                    string k = Sides[j].Suffix;
                    double clearance = Math.Min(seq[i].P["heel" + k].Y, Math.Min(seq[i].P["toe" + k].Y, seq[i].P["toe" + k + "_end"].Y));
                    double dy = Math.Max(-0.48 * Math.Max(0.0, clearance), Math.Max(rise[i] * (1.0 - stiff[j][i]), rise[i] - hiLim[j][i]));
                    foot[j] = new GaitVec3(0, dy, 0);
                }
                result[i] = (new GaitVec3(0, rise[i], 0), foot[0], foot[1]);
            }
            return result;
        }

        static (GaitVec3 Move, GaitVec3 Left, GaitVec3 Right)[] RefineJoint(GaitParams w, double[][] envelopes, PoseFrame[] seq)
        {
            int n = w.CycleFrames;
            var sim = ComputeDynamics(w, envelopes, seq);
            var uy = GaitMath.Smooth(sim.Select(r => 100.0 * (r.RefY - r.BodyY)).ToArray(), 0.8);
            var uz = GaitMath.Smooth(sim.Select(r => 100.0 * (r.RefZ - r.BodyZ)).ToArray(), 0.8);

            var rise = new double[n];
            var dzArr = new double[n];
            var angleArr = new double[n, 2];
            var slopeArr = new double[n, 2];
            var loArr = new double[n, 2];
            var hiArr = new double[n, 2];
            var atArr = new double[n, 2];
            var tArr = new double[n, 2];
            var freeArr = new double[n, 2];
            var gapArr = new double[n, 2];

            for (int i = 0; i < n; i++)
            {
                double dz = GaitMath.Clamp(uz[i] * 0.67, -0.48, 0.48);
                dzArr[i] = dz;
                rise[i] = GaitMath.Clamp(uy[i] * 0.52, -0.72, 0.72);
                for (int j = 0; j < 2; j++)
                {
                    var (s, k) = Sides[j];
                    var (u, _, end) = Timing(w, (double)i / n, s);
                    double gap = Math.Max(0.0, Math.Min(u - end, 1.0 - u));
                    double t = GaitMath.Ease(gap / 0.055);
                    var hip = seq[i].P["thigh" + k] + new GaitVec3(0, 0, dz);
                    var foot = seq[i].P["foot" + k] + new GaitVec3(0, 0, dz * t);
                    double free = Math.Min(seq[i].P["heel" + k].Y, Math.Min(seq[i].P["toe" + k].Y, seq[i].P["toe" + k + "_end"].Y));
                    double angle = seq[i].L["shin" + k].X;
                    double minAngle = Math.Min(4.4, angle);
                    angleArr[i, j] = angle;
                    loArr[i, j] = HeightAt(w, hip, foot, angle + 3.5);
                    hiArr[i, j] = HeightAt(w, hip, foot, Math.Max(minAngle, angle - 3.9));
                    slopeArr[i, j] = Math.Max(0.018, HeightAt(w, hip, foot, angle - 0.5) - HeightAt(w, hip, foot, angle + 0.5));
                    atArr[i, j] = HeightAt(w, hip, foot, angle);
                    tArr[i, j] = t;
                    freeArr[i, j] = free;
                    gapArr[i, j] = gap;
                }
            }

            var mins = new double[n];
            var maxs = new double[n];
            var ang = new[] { new double[n], new double[n] };
            for (int i = 0; i < n; i++)
            {
                mins[i] = Math.Max(loArr[i, 0] - 2.5 * tArr[i, 0], loArr[i, 1] - 2.5 * tArr[i, 1]);
                maxs[i] = Math.Min(hiArr[i, 0] + 2.5 * tArr[i, 0], hiArr[i, 1] + 2.5 * tArr[i, 1]);
                rise[i] = GaitMath.Clamp(rise[i], mins[i], maxs[i]);
                for (int j = 0; j < 2; j++) ang[j][i] = angleArr[i, j] + (atArr[i, j] - rise[i]) / slopeArr[i, j];
            }
            var baseRise = (double[])rise.Clone();

            double Grad(int j, int i)
            {
                double sum = 0.0;
                for (int x = -3; x <= 3; x++) sum += ThirdDiffKernel[x + 3] * ang[j][GaitMath.WrapIndex(i + x, n)];
                return sum;
            }

            for (int z = 0; z < 55; z++)
            {
                for (int i = 0; i < n; i++)
                {
                    const double weight = 14.0;
                    double g = weight * (rise[i] - baseRise[i]);
                    double cur = weight;
                    for (int j = 0; j < 2; j++)
                    {
                        if (gapArr[i, j] > 0.0) continue;
                        double h = slopeArr[i, j];
                        g -= (Grad(j, i) + 0.28 * (ang[j][i] - angleArr[i, j])) / h;
                        cur += 18.6 / (h * h);
                    }
                    double v = GaitMath.Clamp(rise[i] - g / cur, mins[i], maxs[i]);
                    rise[i] = v;
                    for (int j = 0; j < 2; j++)
                    {
                        double h = slopeArr[i, j];
                        if (gapArr[i, j] <= 0.0)
                        {
                            ang[j][i] = angleArr[i, j] + (atArr[i, j] - v) / h;
                            continue;
                        }
                        double goal = ang[j][i] - (Grad(j, i) + 0.26 * (ang[j][i] - angleArr[i, j])) / 18.4;
                        double m = Math.Max(loArr[i, j], v - 2.5 * tArr[i, j]);
                        double M = Math.Min(hiArr[i, j], v + Math.Min(0.60 * Math.Max(0.0, freeArr[i, j]), 2.5 * tArr[i, j]));
                        ang[j][i] = angleArr[i, j] + (atArr[i, j] - GaitMath.Clamp(atArr[i, j] + (angleArr[i, j] - goal) * h, m, M)) / h;
                    }
                }
            }

            var result = new (GaitVec3, GaitVec3, GaitVec3)[n];
            for (int i = 0; i < n; i++)
            {
                var foot = new GaitVec3[2];
                for (int j = 0; j < 2; j++)
                {
                    double dv = 0.0;
                    if (gapArr[i, j] > 0.0)
                    {
                        double clamped = GaitMath.Clamp(atArr[i, j] + (angleArr[i, j] - ang[j][i]) * slopeArr[i, j], loArr[i, j], hiArr[i, j]);
                        dv = Math.Max(-0.6 * Math.Max(freeArr[i, j], 0.0), Math.Max(rise[i] - hiArr[i, j], rise[i] - clamped));
                    }
                    foot[j] = new GaitVec3(0.0, dv, dzArr[i] * tArr[i, j]);
                }
                result[i] = (new GaitVec3(0.0, rise[i], dzArr[i]), foot[0], foot[1]);
            }
            return result;
        }

        static (PoseFrame[] Frames, Func<int, PoseFrame, double, PoseFrame> Apply) Polish(
            GaitParams w, List<TreeNode> tree, double[][] envelopes, PoseFrame[] seq, (double Left, double Right)[] loads)
        {
            int n = w.CycleFrames;
            var d = w.Dimensions();
            var ops = TuneChanges(w, seq);

            PoseFrame ApplyOp(int i, PoseFrame row, double t)
            {
                var next = row.Clone();
                var op = ops[i];
                foreach (string name in row.P.Keys.ToArray())
                {
                    var delta = IsFootPoint(name) ? (name.Contains(".R") ? op.Right : op.Left) : op.Move;
                    next.P[name] = row.P[name] + delta;
                }
                foreach (var (s, k) in Sides)
                {
                    double u = Timing(w, t, s).Phase;
                    var hip = next.P["thigh" + k];
                    var ankle = next.P["foot" + k];
                    var (thigh, shin) = InverseLeg(w, hip, ankle, s, u, s * w.ToeOut + w.FootBias);
                    next.R["thigh" + k] = thigh;
                    next.R["shin" + k] = shin;
                    next.P["shin" + k] = OffsetPoint(hip, thigh, new GaitVec3(0, -d.Thigh, 0));
                    KneeChain(w, next.R, next.P, s, k, s > 0 ? loads[i].Left : loads[i].Right);
                }
                next.L = RelativeAngles(tree, next.R);
                foreach (var (_, k) in Sides)
                    next.L["thigh" + k] = GaitMat3.Relative(next.R["ilium" + k], next.R["thigh" + k]).ToEulerZyx();
                return next;
            }

            var outFrames = new PoseFrame[n];
            for (int i = 0; i < n; i++) outFrames[i] = ApplyOp(i, seq[i], (double)i / n);
            var kneeGoal = YouthKneeSlope(w);
            for (int pass = 0; pass < 5; pass++)
            {
                var shifts = pass < 2 ? CoupledSolve(w, envelopes, outFrames, kneeGoal)
                    : pass == 2 ? PolishLegs(w, outFrames)
                    : RefineJoint(w, envelopes, outFrames);
                for (int i = 0; i < n; i++)
                    ops[i] = (ops[i].Move + shifts[i].Move, ops[i].Left + shifts[i].Left, ops[i].Right + shifts[i].Right);
                for (int i = 0; i < n; i++) outFrames[i] = ApplyOp(i, seq[i], (double)i / n);
            }
            return (outFrames, ApplyOp);
        }

        static (PoseFrame[] Frames, Func<int, PoseFrame, PoseFrame> Apply) ProtectClearance(GaitParams w, PoseFrame[] rows)
        {
            int n = w.CycleFrames;
            var ops = new Dictionary<string, double[]>();
            foreach (var (s, k) in Sides)
            {
                var angles = new double[n];
                var capacity = new double[n];
                var reverse = new double[n];
                var blend = new double[n];
                bool any = false;
                for (int i = 0; i < n; i++)
                {
                    var (u, _, end) = Timing(w, (double)i / n, s);
                    double f = (u - end) / (1.0 - end);
                    double active = GaitMath.Ease((f - 0.095) / 0.20) * GaitMath.Ease((0.92 - f) / 0.135);
                    var toe = rows[i].P["toe" + k + "_end"];
                    var ball = rows[i].P["toe" + k];
                    var heel = rows[i].P["heel" + k];
                    var pivot = rows[i].P["foot" + k];
                    var axisT = rows[i].R["sole" + k].Transpose();
                    double Slope(GaitVec3 pt) => axisT.Multiply(pt - pivot).Z;

                    double a = Math.Max(0.0, 0.93 - toe.Y) / Math.Max(10.0, Slope(toe));
                    double b = Math.Max(0.0, 0.72 - heel.Y) / Math.Max(3.8, -Slope(heel));
                    angles[i] = active * (a - b) * GaitMath.Rad2Deg;
                    if (Math.Abs(angles[i]) > 1e-12) any = true;
                    reverse[i] = Math.Min(4.0, Math.Min(
                        (0.70 * Math.Max(0.0, toe.Y) / Math.Max(12.0, Slope(toe))) * GaitMath.Rad2Deg,
                        (0.70 * Math.Max(0.0, ball.Y) / Math.Max(9.0, Slope(ball))) * GaitMath.Rad2Deg));
                    capacity[i] = Math.Min(4.8, (0.75 * Math.Max(0.0, heel.Y) / Math.Max(4.0, -Slope(heel))) * GaitMath.Rad2Deg);
                    blend[i] = active;
                }
                if (!any) continue;
                var smoothed = GaitMath.Smooth(angles, 0.77);
                var turns = new double[n];
                for (int i = 0; i < n; i++)
                    turns[i] = GaitMath.Clamp(blend[i] * (0.5 * angles[i] + 0.5 * smoothed[i]), -reverse[i], capacity[i]);
                ops[k] = turns;
            }

            PoseFrame Adjust(int i, PoseFrame row)
            {
                var next = row.Clone();
                foreach (var pair in ops)
                {
                    string k = pair.Key;
                    double delta = pair.Value[i];
                    if (Math.Abs(delta) < 1e-12) continue;
                    var pivot = next.P["foot" + k];
                    var axis = next.R["sole" + k];
                    var rot = GaitMat3.Multiply(GaitMat3.Multiply(axis, GaitMat3.Rotation(-delta)), axis.Transpose());
                    foreach (string name in next.P.Keys.ToArray())
                    {
                        if (!name.Contains(k) || !IsFootPoint(name)) continue;
                        next.P[name] = pivot + rot.Multiply(next.P[name] - pivot);
                        if (next.R.TryGetValue(name, out var existing))
                            next.R[name] = GaitMat3.Multiply(rot, existing);
                    }
                    next.L["foot" + k] = GaitMat3.Relative(next.R["shin" + k], next.R["foot" + k]).ToEulerZyx();
                }
                return next;
            }

            var output = new PoseFrame[n];
            for (int i = 0; i < n; i++) output[i] = Adjust(i, rows[i]);
            return (output, Adjust);
        }

        static double[] HeadTargets(GaitParams w, PoseFrame[] rows)
        {
            int n = w.CycleFrames;
            var root = rows.Select(r => r.P["hips"].X).ToArray();
            double mid = root.Average();
            var wanted = new double[n];
            for (int i = 0; i < n; i++) wanted[i] = SteadyTarget(w, (double)i / n);
            double limit = 0.95 * (root.Max() - root.Min());
            for (int j = 20; j >= 0; j--)
            {
                double gain = j / 20.0;
                var shift = new double[n];
                double minRes = double.PositiveInfinity, maxRes = double.NegativeInfinity;
                for (int i = 0; i < n; i++)
                {
                    shift[i] = gain * wanted[i] - (1.0 - gain) * 0.21 * (root[i] - mid);
                    double res = root[i] + shift[i];
                    if (res < minRes) minRes = res;
                    if (res > maxRes) maxRes = res;
                }
                if (maxRes - minRes <= limit + 1e-9) return shift;
            }
            return new double[n];
        }

        static GaitProjectedFrame[] ProjectTo29Joints(GaitParams w, List<TreeNode> tree, PoseFrame[] rows, out double maxAnchorDriftCm)
        {
            int n = w.CycleFrames;
            var byName = tree.ToDictionary(node => node.Name);
            var chainNames = new[] { "hips", "L5", "L4", "L3", "L2", "L1", "lower_chest", "mid_chest", "chest", "neck", "head" };
            var offsets = new GaitVec3[chainNames.Length];
            for (int i = 0; i < chainNames.Length - 1; i++) offsets[i] = byName[chainNames[i + 1]].Offset;
            offsets[chainNames.Length - 1] = new GaitVec3(0, byName["head"].Tip.Value.Y * 0.5, 0);
            var shifts = HeadTargets(w, rows);
            maxAnchorDriftCm = 0.0;
            var result = new GaitProjectedFrame[n];

            for (int i = 0; i < n; i++)
            {
                var row = rows[i];
                var root = row.P["hips"];
                var rotations = new Dictionary<string, GaitMat3>(row.R);
                var chain = chainNames.Select(name => row.R[name]).ToArray();
                double tilt = SolveSteadyRoll(chain, offsets, SteadyWeights29, shifts[i]);
                for (int c = 0; c < chainNames.Length; c++)
                    if (SteadyWeights29[c] != 0.0)
                        rotations[chainNames[c]] = GaitMat3.Multiply(GaitMat3.Rotation(0, 0, tilt * SteadyWeights29[c]), chain[c]);

                var legHips = new GaitVec3[2];
                var legAnkles = new GaitVec3[2];
                var legPhases = new double[2];
                double dy = 0.0;
                for (int j = 0; j < 2; j++)
                {
                    var (s, k) = Sides[j];
                    legHips[j] = root + row.R["hips"].Multiply(byName["thigh" + k].Offset);
                    legAnkles[j] = row.P["sole" + k];
                    legPhases[j] = Timing(w, (double)i / n, s).Phase;
                    dy = Math.Min(dy, HeightAt(w, legHips[j], legAnkles[j], 3.0));
                }
                root = root + new GaitVec3(0, dy, 0);
                for (int j = 0; j < 2; j++)
                {
                    var (s, k) = Sides[j];
                    var (thigh, shin) = InverseLeg(w, legHips[j] + new GaitVec3(0, dy, 0), legAnkles[j], s, legPhases[j], s * w.ToeOut + w.FootBias);
                    rotations["thigh" + k] = thigh;
                    rotations["shin" + k] = shin;
                    rotations["foot" + k] = row.R["sole" + k];
                }

                var local = RelativeAngles(tree, rotations);
                var (rebuiltR, rebuiltP) = Forward(w, tree, root, local);
                foreach (var (_, k) in Sides)
                {
                    foreach (string anchor in new[] { "heel" + k, "toe" + k, "toe" + k + "_end" })
                        maxAnchorDriftCm = Math.Max(maxAnchorDriftCm, GaitVec3.Distance(rebuiltP[anchor], row.P[anchor]));
                }

                var world29 = new GaitMat3[GaitJoints.Count];
                var unity29 = new (float, float, float, float)[GaitJoints.Count];
                for (int j = 0; j < GaitJoints.Count; j++)
                {
                    var m = rebuiltR[GaitJoints.Names[j]];
                    world29[j] = m;
                    unity29[j] = m.ToUnityQuaternion();
                }

                var tL = Timing(w, (double)i / n, 1);
                var tR = Timing(w, (double)i / n, -1);
                result[i] = new GaitProjectedFrame
                {
                    RootCm = root,
                    WorldRotations = world29,
                    UnityRotations = unity29,
                    LeftAnkleCm = rebuiltP["foot.L"],
                    RightAnkleCm = rebuiltP["foot.R"],
                    LeftHeelCm = rebuiltP["heel.L"],
                    RightHeelCm = rebuiltP["heel.R"],
                    LeftBallCm = rebuiltP["toe.L"],
                    RightBallCm = rebuiltP["toe.R"],
                    LeftTipCm = rebuiltP["toe.L_end"],
                    RightTipCm = rebuiltP["toe.R_end"],
                    LeftGrounded = tL.Phase <= tL.End + 1e-9,
                    RightGrounded = tR.Phase <= tR.End + 1e-9,
                    LeftKneeDeg = local["shin.L"].X,
                    RightKneeDeg = local["shin.R"].X
                };
            }
            return result;
        }

        static double MeasureMaxSlipMm(GaitParams w, GaitProjectedFrame[] frames)
        {
            int n = frames.Length;
            double dz = 2.0 * w.Step / n;
            double maxSlip = 0.0;
            for (int i = 0; i < n; i++)
            {
                var prev = frames[(i + n - 1) % n];
                var curr = frames[i];
                CheckAnchor(prev.LeftHeelCm, curr.LeftHeelCm);
                CheckAnchor(prev.LeftBallCm, curr.LeftBallCm);
                CheckAnchor(prev.LeftTipCm, curr.LeftTipCm);
                CheckAnchor(prev.RightHeelCm, curr.RightHeelCm);
                CheckAnchor(prev.RightBallCm, curr.RightBallCm);
                CheckAnchor(prev.RightTipCm, curr.RightTipCm);
            }
            return maxSlip;

            void CheckAnchor(GaitVec3 prevPt, GaitVec3 currPt)
            {
                if (prevPt.Y < 1e-4 && currPt.Y < 1e-4)
                    maxSlip = Math.Max(maxSlip, 10.0 * GaitVec3.Distance(currPt + new GaitVec3(0, 0, dz), prevPt));
            }
        }
    }
}
