using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace AvaAvaDance
{
    internal static class MotionCleanupFilter
    {
        internal static Quaternion[] Smooth(Quaternion[] rotations, float strength, bool[] allowed = null) =>
            Smooth(rotations, strength, 3f, 12f, Quaternion.Angle, Quaternion.Slerp, allowed);

        internal static Vector3[] Smooth(Vector3[] positions, float strength, bool[] allowed = null) =>
            Smooth(positions, strength, .015f, .06f, Vector3.Distance, Vector3.Lerp, allowed);

        /// <summary>Applies the symmetric binomial weights 1, 4, 6, 4, 1. Two-frame travel controls their influence.</summary>
        static T[] Smooth<T>(T[] input, float strength, float slow, float fast,
            Func<T, T, float> distance, Func<T, T, float, T> blend, bool[] allowed)
        {
            var result = (T[])input.Clone();
            strength = Mathf.Clamp01(strength);
            if (strength == 0) return result;
            for (int i = 1; i < input.Length - 1; i++)
            {
                int radius = Math.Min(2, Math.Min(i, input.Length - 1 - i));
                if (allowed != null)
                {
                    if (!allowed[i] || !allowed[i - 1] || !allowed[i + 1]) continue;
                    if (radius == 2 && (!allowed[i - 2] || !allowed[i + 2])) radius = 1;
                }
                var left = input[i - radius];
                var right = input[i + radius];
                float travel = Mathf.Max(distance(left, input[i]), distance(input[i], right)) * (2f / radius);
                float weight = strength * (1 - Mathf.InverseLerp(slow, fast, travel));
                if (weight <= 0) continue;
                var adjacent = blend(input[i - 1], input[i + 1], .5f);
                if (radius == 1) result[i] = blend(input[i], adjacent, .5f * weight);
                else
                {
                    var outer = blend(left, right, .5f);
                    var neighbors = blend(adjacent, outer, .2f);
                    result[i] = blend(input[i], neighbors, .625f * weight);
                }
            }
            return result;
        }

        /// <summary>Finds arrivals at 30 fps using body-relative positions in segment lengths and joint rotations.</summary>
        internal static int[] DetectStops(Vector3[] positions, Quaternion[] upper, Quaternion[] lower, bool[] allowed = null)
        {
            const int approachFrames = 6;
            const int settledFrames = 4;
            var points = Smooth(positions, 1f, allowed);
            var proximal = Smooth(upper, 1f, allowed);
            var distal = Smooth(lower, 1f, allowed);
            float Excursion(int a, int b) => Mathf.Max(Vector3.Distance(points[a], points[b]) / .04f,
                Mathf.Max(Quaternion.Angle(proximal[a], proximal[b]), Quaternion.Angle(distal[a], distal[b])) / 4f);

            var stops = new List<int>();
            int last = 0;
            for (int i = 1; i + settledFrames < positions.Length; i++)
            {
                if (allowed != null)
                {
                    if (!allowed[i]) { last = i + 1; continue; }
                    if (!allowed[i + 1] || !allowed[i + 2] || !allowed[i + 3] || !allowed[i + 4]) continue;
                }
                if (Excursion(Math.Max(last, i - approachFrames), i) < 3 ||
                    Excursion(Math.Max(last, i - 3), i) < 1) continue;
                bool settled = true;
                for (int next = i + 1; next <= i + settledFrames; next++)
                    if (Excursion(i, next) > 1) { settled = false; break; }
                if (!settled) continue;
                stops.Add(i);
                last = i;
                i += settledFrames;
            }
            return stops.ToArray();
        }

        internal static Quaternion[] Accent(Quaternion[] rotations, IEnumerable<int> stops, float strength, bool[] allowed = null) =>
            Accent(rotations, stops, strength, 4f, Quaternion.Angle, Quaternion.Slerp, allowed);

        internal static Vector3[] Accent(Vector3[] positions, IEnumerable<int> stops, float strength, bool[] allowed = null) =>
            Accent(positions, stops, strength, .025f, Vector3.Distance, Vector3.Lerp, allowed);

        /// <summary>Compresses the approach to each anchor, holds its pose, and eases back to the original clock.</summary>
        static T[] Accent<T>(T[] input, IEnumerable<int> stops, float strength, float settlingDistance,
            Func<T, T, float> distance, Func<T, T, float, T> blend, bool[] allowed)
        {
            var result = (T[])input.Clone();
            strength = Mathf.Clamp01(strength);
            if (strength == 0 || input.Length < 3) return result;
            int end = input.Length - 1;
            var anchors = stops.Where(i => i >= 0 && i <= end && (allowed == null || allowed[i])).Distinct().OrderBy(i => i).ToArray();
            for (int n = 0; n < anchors.Length; n++)
            {
                int anchor = anchors[n];
                int left = Math.Max(anchor - 6, n == 0 ? 0 : (anchors[n - 1] + anchor + 1) / 2);
                int right = Math.Min(anchor + 7, n + 1 == anchors.Length ? end : (anchor + anchors[n + 1]) / 2);
                if (allowed != null)
                {
                    for (int i = anchor - 1; i >= left; i--)
                        if (!allowed[i]) { left = i + 1; break; }
                    for (int i = anchor + 1; i <= right; i++)
                        if (!allowed[i]) { right = i - 1; break; }
                }
                var pose = input[anchor];
                if (anchor > 0 && anchor + 2 < right &&
                    distance(pose, input[anchor + 1]) <= settlingDistance &&
                    distance(pose, input[anchor + 2]) <= settlingDistance)
                    pose = blend(pose, blend(input[anchor + 1], input[anchor + 2], .5f), .5f);

                int release = right - anchor;
                int hold = Math.Max(0, Math.Min(2, release - 1));
                for (int frame = Math.Max(1, left); frame <= Math.Min(end - 1, right); frame++)
                {
                    float source;
                    if (frame < anchor)
                    {
                        float u = (frame - left) / (float)(anchor - left);
                        source = left + (anchor - left) * (u - u * u * (1 - u));
                    }
                    else if (frame <= anchor + hold) source = anchor;
                    else
                    {
                        float u = (frame - anchor - hold) / (float)(release - hold);
                        float slope = (release - hold) / (float)release;
                        source = anchor + release * u * u * (3 - slope + (slope - 2) * u);
                    }
                    int a = Mathf.Clamp(Mathf.FloorToInt(source), left, right);
                    int b = Math.Min(a + 1, right);
                    var target = blend(a == anchor ? pose : input[a], b == anchor ? pose : input[b], source - a);
                    result[frame] = blend(input[frame], target, strength);
                }
            }
            return result;
        }
    }
}
