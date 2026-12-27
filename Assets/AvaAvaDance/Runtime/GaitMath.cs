using System;

namespace AvaAvaDance.Gait
{
    /// <summary>
    /// Three-dimensional double-precision vector in solver coordinates (cm, +X left, +Y up, +Z forward).
    /// </summary>
    internal readonly struct GaitVec3
    {
        internal readonly double X, Y, Z;

        internal GaitVec3(double x, double y, double z)
        {
            X = x;
            Y = y;
            Z = z;
        }

        internal static GaitVec3 Zero => default;

        internal double Length => Math.Sqrt(X * X + Y * Y + Z * Z);
        internal double LengthSquared => X * X + Y * Y + Z * Z;

        public static GaitVec3 operator +(GaitVec3 a, GaitVec3 b) => new GaitVec3(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
        public static GaitVec3 operator -(GaitVec3 a, GaitVec3 b) => new GaitVec3(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
        public static GaitVec3 operator *(GaitVec3 v, double s) => new GaitVec3(v.X * s, v.Y * s, v.Z * s);
        public static GaitVec3 operator *(double s, GaitVec3 v) => new GaitVec3(v.X * s, v.Y * s, v.Z * s);

        internal static double Dot(GaitVec3 a, GaitVec3 b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;
        internal static double Distance(GaitVec3 a, GaitVec3 b) => (a - b).Length;
        internal static GaitVec3 Lerp(GaitVec3 a, GaitVec3 b, double t) => new GaitVec3(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t, a.Z + (b.Z - a.Z) * t);
    }

    /// <summary>
    /// Right-handed 3x3 rotation matrix using column vectors and Rz * Ry * Rx Euler convention.
    /// Adapted from na-bey/gait-motion and na-bey/gait-motion-lab (MIT License).
    /// </summary>
    internal readonly struct GaitMat3
    {
        internal readonly double M00, M01, M02;
        internal readonly double M10, M11, M12;
        internal readonly double M20, M21, M22;

        internal GaitMat3(
            double m00, double m01, double m02,
            double m10, double m11, double m12,
            double m20, double m21, double m22)
        {
            M00 = m00; M01 = m01; M02 = m02;
            M10 = m10; M11 = m11; M12 = m12;
            M20 = m20; M21 = m21; M22 = m22;
        }

        internal static GaitMat3 Identity => new GaitMat3(1, 0, 0, 0, 1, 0, 0, 0, 1);

        internal GaitMat3 Transpose() => new GaitMat3(
            M00, M10, M20,
            M01, M11, M21,
            M02, M12, M22);

        internal GaitVec3 Multiply(GaitVec3 v) => new GaitVec3(
            M00 * v.X + M01 * v.Y + M02 * v.Z,
            M10 * v.X + M11 * v.Y + M12 * v.Z,
            M20 * v.X + M21 * v.Y + M22 * v.Z);

        internal static GaitMat3 Multiply(GaitMat3 a, GaitMat3 b) => new GaitMat3(
            a.M00 * b.M00 + a.M01 * b.M10 + a.M02 * b.M20,
            a.M00 * b.M01 + a.M01 * b.M11 + a.M02 * b.M21,
            a.M00 * b.M02 + a.M01 * b.M12 + a.M02 * b.M22,
            a.M10 * b.M00 + a.M11 * b.M10 + a.M12 * b.M20,
            a.M10 * b.M01 + a.M11 * b.M11 + a.M12 * b.M21,
            a.M10 * b.M02 + a.M11 * b.M12 + a.M12 * b.M22,
            a.M20 * b.M00 + a.M21 * b.M10 + a.M22 * b.M20,
            a.M20 * b.M01 + a.M21 * b.M11 + a.M22 * b.M21,
            a.M20 * b.M02 + a.M21 * b.M12 + a.M22 * b.M22);

        internal static GaitMat3 Relative(GaitMat3 parent, GaitMat3 child) => Multiply(parent.Transpose(), child);

        internal static GaitMat3 Rotation(double xDeg = 0, double yDeg = 0, double zDeg = 0)
        {
            double x = xDeg * GaitMath.Deg2Rad;
            double y = yDeg * GaitMath.Deg2Rad;
            double z = zDeg * GaitMath.Deg2Rad;
            double a = Math.Cos(x), b = Math.Sin(x);
            double c = Math.Cos(y), d = Math.Sin(y);
            double e = Math.Cos(z), f = Math.Sin(z);
            return new GaitMat3(
                e * c, e * d * b - f * a, e * d * a + f * b,
                f * c, f * d * b + e * a, f * d * a - e * b,
                -d, c * b, c * a);
        }

        /// <summary>Extracts (z, y, x) Euler angles in degrees matching the Rz * Ry * Rx order.</summary>
        internal (double Z, double Y, double X) ToEulerZyx()
        {
            double z = Math.Atan2(M10, M00) * GaitMath.Rad2Deg;
            double y = Math.Asin(GaitMath.Clamp(-M20, -1.0, 1.0)) * GaitMath.Rad2Deg;
            double x = Math.Atan2(M21, M22) * GaitMath.Rad2Deg;
            return (z, y, x);
        }

        /// <summary>Converts this right-handed rotation matrix (+X left, +Y up, +Z forward) to a Unity left-handed quaternion (x, y, z, w).</summary>
        internal (float X, float Y, float Z, float W) ToUnityQuaternion()
        {
            double r00 = M00, r01 = -M01, r02 = -M02;
            double r10 = -M10, r11 = M11, r12 = M12;
            double r20 = -M20, r21 = M21, r22 = M22;
            double trace = r00 + r11 + r22;
            double qx, qy, qz, qw;
            if (trace > 0.0)
            {
                double s = Math.Sqrt(trace + 1.0) * 2.0;
                qw = 0.25 * s;
                qx = (r21 - r12) / s;
                qy = (r02 - r20) / s;
                qz = (r10 - r01) / s;
            }
            else if (r00 > r11 && r00 > r22)
            {
                double s = Math.Sqrt(Math.Max(0.0, 1.0 + r00 - r11 - r22)) * 2.0;
                qw = (r21 - r12) / s;
                qx = 0.25 * s;
                qy = (r01 + r10) / s;
                qz = (r02 + r20) / s;
            }
            else if (r11 > r22)
            {
                double s = Math.Sqrt(Math.Max(0.0, 1.0 + r11 - r00 - r22)) * 2.0;
                qw = (r02 - r20) / s;
                qx = (r01 + r10) / s;
                qy = 0.25 * s;
                qz = (r12 + r21) / s;
            }
            else
            {
                double s = Math.Sqrt(Math.Max(0.0, 1.0 + r22 - r00 - r11)) * 2.0;
                qw = (r10 - r01) / s;
                qx = (r02 + r20) / s;
                qy = (r12 + r21) / s;
                qz = 0.25 * s;
            }
            double len = Math.Sqrt(qx * qx + qy * qy + qz * qz + qw * qw);
            if (len > 1e-12)
            {
                qx /= len; qy /= len; qz /= len; qw /= len;
            }
            return ((float)qx, (float)qy, (float)qz, (float)qw);
        }
    }

    /// <summary>
    /// Scalar, interpolation, smoothing and periodic linear algebra helpers for gait generation.
    /// Adapted from na-bey/gait-motion-lab (MIT License).
    /// </summary>
    internal static class GaitMath
    {
        internal const double Tau = 2.0 * Math.PI;
        internal const double Deg2Rad = Math.PI / 180.0;
        internal const double Rad2Deg = 180.0 / Math.PI;
        internal const double Gravity = 9.80665;
        internal const int SolverFps = 60;

        internal static double Clamp(double value, double lo, double hi) => value < lo ? lo : value > hi ? hi : value;
        internal static double Mix(double a, double b, double w) => a + (b - a) * w;

        internal static double Ease(double x)
        {
            x = Clamp(x, 0.0, 1.0);
            return x * x * (3.0 - 2.0 * x);
        }

        internal static double Softmax(double a, double b, double r = 0.32)
        {
            double m = Math.Max(a, b);
            double d = Math.Max(r - Math.Abs(a - b), 0.0);
            return m + d * d / (4.0 * r);
        }

        internal static double Mod1(double x)
        {
            double r = x % 1.0;
            return r < 0.0 ? r + 1.0 : r;
        }

        internal static int WrapIndex(int i, int n)
        {
            int r = i % n;
            return r < 0 ? r + n : r;
        }

        internal static double Hypot(double a, double b) => Math.Sqrt(a * a + b * b);
        internal static double Hypot(double a, double b, double c) => Math.Sqrt(a * a + b * b + c * c);

        /// <summary>Periodic piecewise cubic interpolation with harmonic tangents and flat extrema.</summary>
        internal static double SamplePeriodic((double T, double V)[] rows, double t)
        {
            t = Mod1(t);
            int last = rows.Length - 1;
            int i = 0;
            while (i < last - 1 && rows[i + 1].T < t) i++;
            var a = rows[i];
            var b = rows[i + 1];
            double h = b.T - a.T;
            double s = (t - a.T) / h;

            double Tangent(int j)
            {
                j = WrapIndex(j, last);
                var p = j > 0 ? rows[j - 1] : rows[last - 1];
                var q = rows[j];
                var r = rows[j + 1];
                double u = (q.V - p.V) / (q.T - p.T + (j == 0 ? 1.0 : 0.0));
                double v = (r.V - q.V) / (r.T - q.T);
                return u * v > 0.0 ? 2.0 * u * v / (u + v) : 0.0;
            }

            return Mix(a.V, b.V, s * s * (3.0 - 2.0 * s)) +
                h * s * (1.0 - s) * ((1.0 - s) * Tangent(i) - s * Tangent(i + 1));
        }

        /// <summary>Non-looping cubic interpolation with zero tangents at both endpoints.</summary>
        internal static double Arc((double T, double V)[] rows, double x)
        {
            int count = rows.Length;
            var padded = new (double T, double V)[count + 3];
            padded[0] = (0.0, rows[0].V);
            for (int i = 0; i < count; i++) padded[i + 1] = (0.1 + 0.8 * rows[i].T, rows[i].V);
            padded[count + 1] = (0.96, rows[count - 1].V);
            padded[count + 2] = (1.0, rows[0].V);
            return SamplePeriodic(padded, 0.1 + 0.8 * Clamp(x, 0.0, 1.0));
        }

        /// <summary>Zero-phase cyclic Gaussian smoothing filter.</summary>
        internal static double[] Smooth(double[] values, double sigma)
        {
            int n = values.Length;
            int r = (int)Math.Round(4.0 * sigma, MidpointRounding.ToEven);
            if (r <= 0)
            {
                var copy = new double[n];
                Array.Copy(values, copy, n);
                return copy;
            }
            var kernel = new double[2 * r + 1];
            double norm = 0.0;
            for (int j = -r; j <= r; j++)
            {
                double w = Math.Exp(-0.5 * (j / sigma) * (j / sigma));
                kernel[j + r] = w;
                norm += w;
            }
            var output = new double[n];
            for (int i = 0; i < n; i++)
            {
                double acc = 0.0;
                for (int j = 0; j < kernel.Length; j++)
                    acc += kernel[j] * values[WrapIndex(i + j - r, n)];
                output[i] = acc / norm;
            }
            return output;
        }

        /// <summary>Cyclic second-order finite difference scaled for 60 Hz.</summary>
        internal static double[] SecondDifference(double[] v)
        {
            int n = v.Length;
            var output = new double[n];
            for (int i = 0; i < n; i++)
                output[i] = (v[(i + 1) % n] + v[(i + n - 1) % n] - 2.0 * v[i]) * 3600.0;
            return output;
        }

        /// <summary>Solves the positive-definite periodic system (diag(a) - D2) x = b using conjugate gradients.</summary>
        internal static double[] SolvePeriodicCG(double[] a, double[] b)
        {
            int n = a.Length;
            var x = new double[n];
            var r = new double[n];
            var p = new double[n];
            Array.Copy(b, r, n);
            Array.Copy(b, p, n);
            double rr = Dot(r, r);
            int limit = Math.Max(n * 3, 24);
            for (int iter = 0; iter < limit; iter++)
            {
                if (rr < 1e-21) return x;
                var d2p = SecondDifference(p);
                var ap = new double[n];
                for (int i = 0; i < n; i++) ap[i] = a[i] * p[i] - d2p[i];
                double pAp = Dot(p, ap);
                if (Math.Abs(pAp) < 1e-30) return x;
                double alpha = rr / pAp;
                for (int i = 0; i < n; i++)
                {
                    x[i] += alpha * p[i];
                    r[i] -= alpha * ap[i];
                }
                double nr = Dot(r, r);
                double beta = nr / rr;
                for (int i = 0; i < n; i++) p[i] = r[i] + beta * p[i];
                rr = nr;
            }
            return x;
        }

        static double Dot(double[] x, double[] y)
        {
            double sum = 0.0;
            for (int i = 0; i < x.Length; i++) sum += x[i] * y[i];
            return sum;
        }
    }

    /// <summary>Walking pace preset.</summary>
    internal enum GaitPace
    {
        Slow = 0,
        Normal = 1,
        Brisk = 2
    }

    /// <summary>
    /// Body dimensions and walking style parameters in centimetres, degrees, kilograms and 60 Hz frames.
    /// Adapted from na-bey/gait-motion-lab (MIT License).
    /// </summary>
    internal sealed class GaitParams
    {
        internal string Code = "C00";
        internal int Age;
        internal double Mass = 65.0;
        internal double Height = 168.0;
        internal double Leg = 81.0;
        internal double Hip = 17.6;
        internal double Asis = 23.0;
        internal double Shoulders = 34.0;
        internal double Upper = 0.515;
        internal int CycleFrames = 64;
        internal double Step = 65.0;
        internal double Width = 10.0;
        internal double DoubleSupport = 0.102;
        internal double TimeBias = 0.0;
        internal double LengthBias = 0.0;
        internal double ToeOut = 5.0;
        internal double FootBias = 0.0;
        internal double Landing = 15.0;
        internal double Push = 48.0;
        internal double Flex = 61.0;
        internal double Lift = 1.75;
        internal double Sweep = 1.2;
        internal double Load = 16.0;
        internal double Bend = 5.0;
        internal double Yaw = 5.2;
        internal double Roll = 3.0;
        internal double Tilt = 3.0;
        internal double Sway = 2.8;
        internal double Offset = 0.0;
        internal double Lean = 4.0;
        internal double Curve = 2.0;
        internal double Twist = 5.0;
        internal double Side = 1.1;
        internal double Lag = 0.035;
        internal double Gaze = 1.0;
        internal double Arm = 16.0;
        internal double ArmBias;
        internal double Elbow = 21.0;
        internal double Spread = 9.0;
        internal double CustomAnkleHeight;
        internal double CustomBallLength;

        internal GaitParams Clone() => (GaitParams)MemberwiseClone();

        internal GaitSize Dimensions()
        {
            double f = Height / 168.0;
            double a = CustomAnkleHeight > 1e-4 ? CustomAnkleHeight : Leg * 0.102;
            double ball = CustomBallLength > 1e-4 ? CustomBallLength : 13.2 * f;
            return new GaitSize(
                a,
                5.6 * f,
                ball,
                6.8 * f,
                Leg * Upper,
                Leg * (1.0 - Upper));
        }

        /// <summary>Creates walking parameters adapted to measured avatar dimensions in centimetres.</summary>
        internal static GaitParams FromAvatarBody(
            double heightCm,
            double legCm,
            double upperRatio,
            double hipWidthCm,
            double shoulderWidthCm,
            double ankleHeightCm,
            double ballLengthCm,
            GaitPace pace,
            double strideScale)
        {
            double leg = GaitMath.Clamp(legCm, 40.0, 140.0);
            double ankle = ankleHeightCm > 1e-3 ? GaitMath.Clamp(ankleHeightCm, leg * 0.04, leg * 0.16) : leg * 0.102;
            double minHeight = Math.Max(leg * 1.78 + ankle, 95.0);
            double maxHeight = Math.Max(minHeight + 20.0, leg * 2.55);
            double height = GaitMath.Clamp(heightCm > 1e-3 ? heightCm : leg / 0.482, minHeight, maxHeight);
            double f = height / 168.0;
            double upper = GaitMath.Clamp(upperRatio > 0.1 ? upperRatio : 0.515, 0.44, 0.58);
            double hip = GaitMath.Clamp(hipWidthCm > 1e-3 ? hipWidthCm : 17.6 * f, height * 0.085, height * 0.135);
            double asis = GaitMath.Clamp(hip * 1.31, hip + 2.0 * f, height * 0.175);
            double shoulders = GaitMath.Clamp(shoulderWidthCm > 1e-3 ? shoulderWidthCm : 34.0 * f, height * 0.18, height * 0.255);
            double ball = ballLengthCm > 1e-3 ? GaitMath.Clamp(ballLengthCm, 6.0 * f, 20.0 * f) : 13.2 * f;
            double scale = Math.Sqrt(height / 168.0);
            double stride = GaitMath.Clamp(strideScale, 0.70, 1.25);

            double baseStepRatio, doubleSupport, arm, lean, twist, sway, yaw, roll, elbow, spread, lift;
            int baseFrames;
            switch (pace)
            {
                case GaitPace.Slow:
                    baseFrames = 74;
                    baseStepRatio = 0.68;
                    doubleSupport = 0.118;
                    arm = 11.5;
                    lean = 2.8;
                    twist = 3.8;
                    sway = 2.5 * f;
                    yaw = 4.2;
                    roll = 2.5;
                    elbow = 17.0;
                    spread = 8.5;
                    lift = 1.55 * f;
                    break;
                case GaitPace.Brisk:
                    baseFrames = 56;
                    baseStepRatio = 0.87;
                    doubleSupport = 0.088;
                    arm = 21.0;
                    lean = 5.4;
                    twist = 6.5;
                    sway = 2.6 * f;
                    yaw = 5.8;
                    roll = 3.2;
                    elbow = 26.0;
                    spread = 9.0;
                    lift = 1.95 * f;
                    break;
                default:
                    baseFrames = 64;
                    baseStepRatio = 0.79;
                    doubleSupport = 0.102;
                    arm = 16.0;
                    lean = 4.0;
                    twist = 5.0;
                    sway = 2.7 * f;
                    yaw = 5.0;
                    roll = 2.9;
                    elbow = 21.0;
                    spread = 8.8;
                    lift = 1.75 * f;
                    break;
            }

            int cycleFrames = (int)Math.Round(baseFrames * scale / 2.0) * 2;
            cycleFrames = Math.Max(40, Math.Min(116, cycleFrames));
            double step = GaitMath.Clamp(leg * baseStepRatio * stride, leg * 0.44, leg * 0.92);
            double width = GaitMath.Clamp(leg * 0.115, 5.5 * f, 14.0 * f);

            return new GaitParams
            {
                Code = "AVATAR",
                Mass = 65.0 * f * f * f,
                Height = height,
                Leg = leg,
                Hip = hip,
                Asis = asis,
                Shoulders = shoulders,
                Upper = upper,
                CycleFrames = cycleFrames,
                Step = step,
                Width = width,
                DoubleSupport = doubleSupport,
                ToeOut = 4.0,
                Landing = 14.5,
                Push = 48.0,
                Flex = 61.0,
                Lift = lift,
                Sweep = 1.4 * f,
                Load = 15.5,
                Bend = 5.0,
                Yaw = yaw,
                Roll = roll,
                Tilt = 3.2,
                Sway = sway,
                Lean = lean,
                Curve = 2.2,
                Twist = twist,
                Side = 1.0,
                Lag = 0.035,
                Gaze = 1.0,
                Arm = arm,
                Elbow = elbow,
                Spread = spread,
                CustomAnkleHeight = ankle,
                CustomBallLength = ball
            };
        }

        /// <summary>Creates the reference adult female preset F01 from gait-motion-lab for parity testing.</summary>
        internal static GaitParams PresetF01() => new GaitParams
        {
            Code = "F01",
            Age = 21,
            Height = 158.63,
            Mass = 53.5,
            Leg = 73.6,
            Hip = 16.6,
            Asis = 22.4,
            Shoulders = 32.0,
            Upper = 0.512,
            CycleFrames = 62,
            Step = 56.71,
            Width = 7.8,
            ToeOut = 3.2,
            Sweep = 2.74,
            Yaw = 4.9,
            Roll = 2.52,
            Tilt = 3.9,
            Sway = 2.3,
            Lean = 4.2,
            Curve = 2.6,
            Twist = 4.15,
            Side = 0.86,
            Arm = 14.15,
            ArmBias = 0.46,
            Elbow = 19.0,
            Spread = 7.8
        };

        /// <summary>Creates the reference adult male preset P10 from gait-motion-lab for parity testing.</summary>
        internal static GaitParams PresetP10() => new GaitParams
        {
            Code = "P10",
            Age = 27,
            Height = 178.0,
            Mass = 73.0,
            Leg = 86.0,
            Hip = 18.9,
            Asis = 25.0,
            Shoulders = 38.0,
            CycleFrames = 59,
            Step = 73.0,
            Width = 12.0,
            Yaw = 4.0,
            Lean = 7.0,
            Twist = 8.0,
            Lag = -0.02,
            Arm = 20.0,
            ArmBias = 3.0
        };
    }

    /// <summary>Derived limb and foot geometry lengths in centimetres.</summary>
    internal readonly struct GaitSize
    {
        internal readonly double AnkleHeight, Heel, Ball, Tip, Thigh, Shin;

        internal GaitSize(double ankleHeight, double heel, double ball, double tip, double thigh, double shin)
        {
            AnkleHeight = ankleHeight;
            Heel = heel;
            Ball = ball;
            Tip = tip;
            Thigh = thigh;
            Shin = shin;
        }
    }
}
