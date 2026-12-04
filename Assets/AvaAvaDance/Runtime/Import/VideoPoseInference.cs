using System;
using System.IO;
using System.Linq;
using System.Threading;
using Microsoft.ML.OnnxRuntime;
using UnityEngine;

namespace AvaAvaDance.Import
{
    internal sealed class VideoPoseObservation
    {
        internal readonly Vector3[] World = new Vector3[33];
        internal readonly Vector3[] Image = new Vector3[33];
        internal readonly float[] Visibility = new float[33];
    }

    internal sealed class VideoPoseInference : IDisposable
    {
        const int DetectorSize = 224, PoseSize = 256;
        static readonly long[] DetectorShape = { 1, 3, DetectorSize, DetectorSize };
        static readonly long[] PoseShape = { 1, PoseSize, PoseSize, 3 };
        static readonly string[] DetectorOutputs = { "Identity_1:0", "Identity:0" };
        static readonly string[] PoseOutputs = { "Identity", "Identity_1", "Identity_4" };

        readonly float[] detectorPixels = new float[DetectorSize * DetectorSize * 3];
        readonly float[] posePixels = new float[PoseSize * PoseSize * 3];
        readonly InferenceSession detector, pose;
        readonly OneEuro[] worldFilters = new OneEuro[33], imageFilters = new OneEuro[33];
        readonly float[] visibility = new float[33];
        OneEuro hipFilter, topFilter;
        double previousTime;
        int previousWidth, previousHeight;
        Crop? tracked;

        struct OneEuro
        {
            Vector3 raw, filtered, velocity;

            internal Vector3 Apply(Vector3 sample, double elapsed, double scale, double minCutoff, double beta)
            {
                if (elapsed == 0)
                {
                    velocity = Vector3.zero;
                    raw = filtered = sample;
                    return sample;
                }
                var derivative = (sample - raw) * (float)(scale / elapsed);
                velocity += (derivative - velocity) * Alpha(elapsed, 1);
                raw = sample;
                for (int axis = 0; axis < 3; axis++)
                {
                    double cutoff = minCutoff + beta * Math.Abs(velocity[axis]);
                    filtered[axis] += (sample[axis] - filtered[axis]) * Alpha(elapsed, cutoff);
                }
                return filtered;
            }

            static float Alpha(double elapsed, double cutoff) =>
                (float)(1 / (1 + 1 / (2 * Math.PI * elapsed * cutoff)));
        }

        readonly struct Crop
        {
            internal readonly float X, Y, Radius, Cos, Sin;

            internal Crop(float x, float y, float dx, float dy, float margin)
            {
                X = x;
                Y = y;
                float length = (float)Math.Sqrt(dx * dx + dy * dy);
                Radius = length * margin;
                Cos = -dy / length;
                Sin = dx / length;
            }

            internal bool Usable(int width, int height) =>
                Radius >= 2 && Radius <= 4f * Math.Max(width, height) &&
                X > -Radius && X < width + Radius && Y > -Radius && Y < height + Radius;

            internal Vector2 ToImage(float x, float y)
            {
                float scale = Radius * (2f / PoseSize);
                x = (x - PoseSize / 2f) * scale;
                y = (y - PoseSize / 2f) * scale;
                return new Vector2(X + Cos * x - Sin * y, Y + Sin * x + Cos * y);
            }
        }

        internal VideoPoseInference(string modelDirectory)
        {
            using var options = new SessionOptions {
                IntraOpNumThreads = Math.Min(4, Math.Max(1, Environment.ProcessorCount / 2))
            };
            detector = new InferenceSession(Path.Combine(modelDirectory, "person_detection_mediapipe_2023mar.onnx"), options);
            try
            {
                pose = new InferenceSession(Path.Combine(modelDirectory, "pose_estimation_mediapipe_2023mar.onnx"), options);
            }
            catch
            {
                detector.Dispose();
                throw;
            }
        }

        internal VideoPoseObservation Detect(byte[] bgra, int width, int height, double timeSeconds, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (bgra == null || width < 1 || height < 1 || bgra.LongLength != 4L * width * height)
                throw new InvalidDataException("姿勢推定に渡された動画フレームの画素数が不正です。");
            if (!double.IsFinite(timeSeconds) || (tracked.HasValue && timeSeconds <= previousTime))
                throw new InvalidDataException("動画フレームの表示時刻が不正です。");
            if (width != previousWidth || height != previousHeight) tracked = null;
            previousWidth = width;
            previousHeight = height;
            double elapsed = timeSeconds - previousTime;
            previousTime = timeSeconds;
            if (tracked.HasValue)
            {
                var observation = ReadPose(bgra, width, height, tracked.Value, elapsed, token);
                if (observation != null) return observation;
            }
            var crop = FindPerson(bgra, width, height, token);
            return crop.HasValue ? ReadPose(bgra, width, height, crop.Value, 0, token) : null;
        }

        Crop? FindPerson(byte[] bgra, int width, int height, CancellationToken token)
        {
            float scale = Math.Max(width, height) / (float)DetectorSize;
            float padX = (DetectorSize - width / scale) * .5f;
            float padY = (DetectorSize - height / scale) * .5f;
            const int plane = DetectorSize * DetectorSize;
            for (int y = 0; y < DetectorSize; y++)
            {
                token.ThrowIfCancellationRequested();
                for (int x = 0; x < DetectorSize; x++)
                {
                    float u = (x + .5f - padX) * scale, v = (y + .5f - padY) * scale;
                    var rgb = Vector3.zero;
                    if (u >= 0 && u < width && v >= 0 && v < height)
                        rgb = Sample(bgra, width, height, u, v) * 2f - Vector3.one;
                    int pixel = y * DetectorSize + x;
                    detectorPixels[pixel] = rgb.x;
                    detectorPixels[plane + pixel] = rgb.y;
                    detectorPixels[2 * plane + pixel] = rgb.z;
                }
            }
            using var input = OrtValue.CreateTensorValueFromMemory(detectorPixels, DetectorShape);
            using var run = new RunOptions();
            using var outputs = detector.Run(run, detector.InputNames, new[] { input }, DetectorOutputs);
            var scores = outputs.First().GetTensorDataAsSpan<float>();
            int best = -1;
            float bestScore = 0;
            for (int i = 0; i < scores.Length; i++)
                if (scores[i] > bestScore) { bestScore = scores[i]; best = i; }
            if (best < 0) return null;

            var anchor = Anchor(best);
            var points = outputs.Last().GetTensorDataAsSpan<float>().Slice(best * 12 + 4, 4);
            var crop = new Crop((anchor.x + points[0] - padX) * scale, (anchor.y + points[1] - padY) * scale,
                (points[2] - points[0]) * scale, (points[3] - points[1]) * scale, 1);
            return crop.Usable(width, height) ? crop : (Crop?)null;
        }

        static Vector2 Anchor(int index)
        {
            int grid = 28, repeats = 2;
            if (index >= grid * grid * repeats)
            {
                index -= grid * grid * repeats;
                grid = 14;
                if (index >= grid * grid * repeats)
                {
                    index -= grid * grid * repeats;
                    grid = 7;
                    repeats = 6;
                }
            }
            int cell = index / repeats;
            return new Vector2(cell % grid + .5f, cell / grid + .5f) * (DetectorSize / grid);
        }

        VideoPoseObservation ReadPose(byte[] bgra, int width, int height, Crop crop, double elapsed, CancellationToken token)
        {
            tracked = null;
            for (int y = 0; y < PoseSize; y++)
            {
                token.ThrowIfCancellationRequested();
                for (int x = 0; x < PoseSize; x++)
                {
                    var point = crop.ToImage(x + .5f, y + .5f);
                    var rgb = Sample(bgra, width, height, point.x, point.y);
                    int start = (y * PoseSize + x) * 3;
                    posePixels[start] = rgb.x;
                    posePixels[start + 1] = rgb.y;
                    posePixels[start + 2] = rgb.z;
                }
            }
            using var input = OrtValue.CreateTensorValueFromMemory(posePixels, PoseShape);
            using var run = new RunOptions();
            using var outputs = pose.Run(run, pose.InputNames, new[] { input }, PoseOutputs);
            var values = outputs.ToArray();
            if (!(values[1].GetTensorDataAsSpan<float>()[0] >= .5f)) return null;
            var image = values[0].GetTensorDataAsSpan<float>();
            var world = values[2].GetTensorDataAsSpan<float>();
            var hip = crop.ToImage(image[33 * 5], image[33 * 5 + 1]);
            var top = crop.ToImage(image[34 * 5], image[34 * 5 + 1]);
            float diameter = (top - hip).magnitude * 2;
            double scale = float.IsFinite(diameter) && diameter > 1e-6f ? 1.0 / diameter : 1.0 / (2 * crop.Radius);
            var observation = new VideoPoseObservation();
            for (int i = 0; i < observation.World.Length; i++)
            {
                int j = i * 5, k = i * 3;
                var xy = crop.ToImage(image[j], image[j + 1]);
                var position = new Vector3(crop.Cos * world[k] - crop.Sin * world[k + 1],
                    crop.Sin * world[k] + crop.Cos * world[k + 1], world[k + 2]);
                float depth = image[j + 2] * (2 * crop.Radius / PoseSize);
                float confidence = (float)(1 / (1 + Math.Exp(-image[j + 3])));
                if (!float.IsFinite(xy.x) || !float.IsFinite(xy.y) || !float.IsFinite(depth) || !float.IsFinite(position.x) ||
                    !float.IsFinite(position.y) || !float.IsFinite(position.z) || !float.IsFinite(confidence))
                    throw new InvalidDataException("姿勢推定モデルが不正な関節座標を返しました。");
                var pixel = imageFilters[i].Apply(new Vector3(xy.x, xy.y, depth), elapsed, scale, .05, 80);
                observation.Image[i] = new Vector3(pixel.x / width, pixel.y / height, pixel.z / width);
                observation.World[i] = worldFilters[i].Apply(position, elapsed, 1, .1, 40);
                visibility[i] = elapsed == 0 ? confidence : visibility[i] + .1f * (confidence - visibility[i]);
                observation.Visibility[i] = visibility[i];
            }
            hip = hipFilter.Apply(hip, elapsed, scale, .01, 10);
            top = topFilter.Apply(top, elapsed, scale, .01, 10);
            var next = new Crop(hip.x, hip.y, top.x - hip.x, top.y - hip.y, 1.25f);
            if (next.Usable(width, height)) tracked = next;
            return observation;
        }

        static Vector3 Sample(byte[] bgra, int width, int height, float x, float y)
        {
            if (!(x >= 0 && x < width && y >= 0 && y < height)) return Vector3.zero;
            x = Math.Max(0, x - .5f);
            y = Math.Max(0, y - .5f);
            int left = (int)x, top = (int)y;
            int a = (top * width + left) * 4;
            int b = a + (left < width - 1 ? 4 : 0);
            int row = top < height - 1 ? width * 4 : 0;
            float u = x - left, v = y - top;
            var upper = Rgb(bgra, a) * (1f - u) + Rgb(bgra, b) * u;
            var lower = Rgb(bgra, a + row) * (1f - u) + Rgb(bgra, b + row) * u;
            return (upper * (1f - v) + lower * v) * (1f / 255f);
        }

        static Vector3 Rgb(byte[] bgra, int index) => new Vector3(bgra[index + 2], bgra[index + 1], bgra[index]);

        public void Dispose()
        {
            pose.Dispose();
            detector.Dispose();
        }
    }
}
