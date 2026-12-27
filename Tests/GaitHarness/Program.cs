using System;
using System.Diagnostics;
using AvaAvaDance.Gait;

namespace GaitHarness
{
    /// <summary>Verifies gait mechanics, contact, zero-slip, cycle closure, avatar adaptation and 30 fps sampling.</summary>
    internal static class Program
    {
        static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }

        static void CheckCycle(string label, GaitParams input, double maxFitMmLimit)
        {
            var sw = Stopwatch.StartNew();
            var cycle = GaitSolver.Solve(input);
            sw.Stop();
            int n = cycle.Frames.Length;
            Require(n == input.CycleFrames, $"{label}: unexpected frame count {n}");
            Require(double.IsFinite(cycle.ClosureErrorCm) && cycle.ClosureErrorCm < 1e-5,
                $"{label}: periodic closure error {cycle.ClosureErrorCm:G6} cm");
            Require(double.IsFinite(cycle.MaxAnchorDriftCm) && cycle.MaxAnchorDriftCm < 1e-5,
                $"{label}: 29-joint anchor drift {cycle.MaxAnchorDriftCm:G6} cm");
            Require(double.IsFinite(cycle.MaxSlipMm) && cycle.MaxSlipMm < 1e-3,
                $"{label}: stance foot slip {cycle.MaxSlipMm:G6} mm");
            Require(double.IsFinite(cycle.MaxFitMm) && cycle.MaxFitMm < maxFitMmLimit,
                $"{label}: COM fit error {cycle.MaxFitMm:F2} mm exceeds {maxFitMmLimit:F1} mm");

            int leftStance = 0, rightStance = 0, doubleSupport = 0;
            double minKnee = double.PositiveInfinity, maxKnee = 0.0;
            for (int i = 0; i < n; i++)
            {
                var f = cycle.Frames[i];
                if (f.LeftGrounded) leftStance++;
                if (f.RightGrounded) rightStance++;
                if (f.LeftGrounded && f.RightGrounded) doubleSupport++;

                double lowL = Math.Min(f.LeftHeelCm.Y, Math.Min(f.LeftBallCm.Y, f.LeftTipCm.Y));
                double lowR = Math.Min(f.RightHeelCm.Y, Math.Min(f.RightBallCm.Y, f.RightTipCm.Y));
                Require(double.IsFinite(lowL) && double.IsFinite(lowR), $"{label} frame {i}: non-finite foot height");
                if (f.LeftGrounded)
                    Require(Math.Abs(lowL) < 1e-3, $"{label} frame {i}: left stance low {lowL:G6} cm");
                else
                    Require(lowL > 0.0, $"{label} frame {i}: left swing penetrates floor ({lowL:G6} cm)");
                if (f.RightGrounded)
                    Require(Math.Abs(lowR) < 1e-3, $"{label} frame {i}: right stance low {lowR:G6} cm");
                else
                    Require(lowR > 0.0, $"{label} frame {i}: right swing penetrates floor ({lowR:G6} cm)");

                minKnee = Math.Min(minKnee, Math.Min(f.LeftKneeDeg, f.RightKneeDeg));
                maxKnee = Math.Max(maxKnee, Math.Max(f.LeftKneeDeg, f.RightKneeDeg));

                for (int j = 0; j < GaitJoints.Count; j++)
                {
                    var q = f.UnityRotations[j];
                    double qLen = Math.Sqrt(q.X * q.X + q.Y * q.Y + q.Z * q.Z + q.W * q.W);
                    Require(double.IsFinite(qLen) && Math.Abs(qLen - 1.0) < 1e-4,
                        $"{label} frame {i} joint {j}: invalid quaternion length {qLen}");
                }
            }
            Require(leftStance > n / 2 && rightStance > n / 2 && doubleSupport >= 2,
                $"{label}: invalid support counts L={leftStance} R={rightStance} DS={doubleSupport}");
            Require(minKnee >= 2.5 && maxKnee <= 95.0,
                $"{label}: knee flexion range [{minKnee:F2}, {maxKnee:F2}] out of bounds");

            var sampleA = default(GaitSamplePose);
            var sampleB = default(GaitSamplePose);
            cycle.SampleAt(0.0, false, ref sampleA);
            cycle.SampleAt(cycle.PeriodSeconds, false, ref sampleB);
            double expectedTravelM = 2.0 * cycle.Params.Step * 0.01;
            double actualTravelM = sampleB.RootMeters.Z - sampleA.RootMeters.Z;
            Require(Math.Abs(actualTravelM - expectedTravelM) < 1e-4,
                $"{label}: forward travel {actualTravelM:F5} m != expected {expectedTravelM:F5} m");
            Require(Math.Abs(sampleB.RootMeters.X - sampleA.RootMeters.X) < 1e-4 &&
                Math.Abs(sampleB.RootMeters.Y - sampleA.RootMeters.Y) < 1e-4,
                $"{label}: periodic root X/Y mismatch");

            var inPlaceA = default(GaitSamplePose);
            var inPlaceB = default(GaitSamplePose);
            cycle.SampleAt(0.0, true, ref inPlaceA);
            cycle.SampleAt(cycle.PeriodSeconds, true, ref inPlaceB);
            Require(Math.Abs(inPlaceB.RootMeters.Z - inPlaceA.RootMeters.Z) < 1e-4,
                $"{label}: in-place root drifted along Z");

            for (int f30 = 0; f30 < 120; f30++)
            {
                cycle.SampleAt(f30 / 30.0, false, ref sampleA);
                Require(float.IsFinite(sampleA.RootMeters.X) && float.IsFinite(sampleA.RootMeters.Y) && float.IsFinite(sampleA.RootMeters.Z),
                    $"{label}: non-finite 30fps sample at {f30}");
                for (int j = 0; j < GaitJoints.Count; j++)
                {
                    var q = sampleA.WorldRotations[j];
                    double len = Math.Sqrt(q.X * q.X + q.Y * q.Y + q.Z * q.Z + q.W * q.W);
                    Require(Math.Abs(len - 1.0) < 1e-3, $"{label}: non-unit slerp quaternion at frame {f30} joint {j}");
                }
            }

            Console.WriteLine($"  OK {label}: {n}f @60Hz, speed={cycle.SpeedCmPerSec * 0.01:F2}m/s, fit={cycle.MaxFitMm:F2}mm, slip={cycle.MaxSlipMm:F4}mm, knee=[{minKnee:F1},{maxKnee:F1}]deg ({sw.ElapsedMilliseconds}ms)");
        }

        static (double X, double Y, double Z) RotateUnity((float X, float Y, float Z, float W) q, (double X, double Y, double Z) v)
        {
            double tx = 2.0 * (q.Y * v.Z - q.Z * v.Y);
            double ty = 2.0 * (q.Z * v.X - q.X * v.Z);
            double tz = 2.0 * (q.X * v.Y - q.Y * v.X);
            return (
                v.X + q.W * tx + (q.Y * tz - q.Z * ty),
                v.Y + q.W * ty + (q.Z * tx - q.X * tz),
                v.Z + q.W * tz + (q.X * ty - q.Y * tx));
        }

        static void CheckUnityHandedness()
        {
            var thighForward = RotateUnity(GaitMat3.Rotation(-22.0).ToUnityQuaternion(), (0, -1, 0));
            Require(thighForward.Z > 0.35 && thighForward.Y < -0.9, "Left-handed thigh flexion must swing forward (+Z)");

            var shinBend = RotateUnity(GaitMat3.Rotation(45.0).ToUnityQuaternion(), (0, -1, 0));
            Require(shinBend.Z < -0.65 && shinBend.Y < -0.65, "Left-handed knee flexion must bend backward (-Z)");

            var heelStrike = RotateUnity(GaitMat3.Rotation(-15.0).ToUnityQuaternion(), (0, 0, 1));
            Require(heelStrike.Y > 0.25 && heelStrike.Z > 0.95, "Heel strike pitch must lift toe (+Y)");

            var pushOff = RotateUnity(GaitMat3.Rotation(30.0).ToUnityQuaternion(), (0, 0, 1));
            Require(pushOff.Y < -0.45 && pushOff.Z > 0.85, "Push-off pitch must point toe down (-Y)");

            var leftToeOut = RotateUnity(GaitMat3.Rotation(0.0, 10.0, 0.0).ToUnityQuaternion(), (0, 0, 1));
            Require(leftToeOut.X < -0.15 && leftToeOut.Z > 0.95, "Left toe-out must rotate toward Unity left (-X)");

            var rightToeOut = RotateUnity(GaitMat3.Rotation(0.0, -10.0, 0.0).ToUnityQuaternion(), (0, 0, 1));
            Require(rightToeOut.X > 0.15 && rightToeOut.Z > 0.95, "Right toe-out must rotate toward Unity right (+X)");

            var cycle = GaitSolver.Solve(GaitParams.PresetF01());
            var strike = cycle.Frames[0];
            var lThighDir = RotateUnity(strike.UnityRotations[GaitJoints.ThighL], (0, -1, 0));
            var rThighDir = RotateUnity(strike.UnityRotations[GaitJoints.ThighR], (0, -1, 0));
            var lArmDir = RotateUnity(strike.UnityRotations[GaitJoints.UpperArmL], (0, -1, 0));
            var rArmDir = RotateUnity(strike.UnityRotations[GaitJoints.UpperArmR], (0, -1, 0));
            var lForeDir = RotateUnity(strike.UnityRotations[GaitJoints.ForearmL], (0, -1, 0));
            Require(lThighDir.Z > 0.2 && rThighDir.Z < -0.15, "At left heel strike, left thigh must lead and right thigh must trail");
            Require(rArmDir.Z > lArmDir.Z, "Arm swing must be counter-phase to legs at left heel strike");
            Require(lForeDir.Z > lArmDir.Z, "Elbow flexion must bend forearm forward relative to upper arm");
        }

        static void Main()
        {
            CheckUnityHandedness();
            CheckCycle("Preset-F01", GaitParams.PresetF01(), 12.0);
            CheckCycle("Preset-P10", GaitParams.PresetP10(), 12.0);

            var bodies = new (string Name, double H, double Leg, double Upper, double Hip, double Shoulders, double Ankle, double Ball)[]
            {
                ("Petite-145", 145, 68, 0.50, 15.5, 29, 7.2, 11.2),
                ("Standard-168", 168, 81, 0.515, 17.6, 34, 8.3, 13.2),
                ("Tall-190", 190, 93, 0.52, 20.0, 41, 9.5, 15.0),
                ("Stylized-ShortLeg", 130, 50, 0.48, 16.0, 26, 6.0, 9.8),
                ("Miniature-50", 50, 24, 0.50, 5.5, 11, 2.5, 4.0)
            };

            foreach (var b in bodies)
            {
                foreach (GaitPace pace in Enum.GetValues(typeof(GaitPace)))
                {
                    foreach (double stride in new[] { 0.70, 1.0, 1.25 })
                    {
                        var p = GaitParams.FromAvatarBody(b.H, b.Leg, b.Upper, b.Hip, b.Shoulders, b.Ankle, b.Ball, pace, stride);
                        CheckCycle($"{b.Name}/{pace}/x{stride:0.00}", p, 18.0);
                    }
                }
            }

            Console.WriteLine("PASS gait harness: reference presets and 45 avatar body/pace/stride combinations verified.");
        }
    }
}
