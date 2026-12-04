using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

namespace AvaAvaDance.Import
{
    internal sealed class VideoPoseMotion
    {
        internal const int MaxFrames = 36000;
        const float MinVisibility = 0.4f;

        readonly struct Joint
        {
            internal readonly HumanBodyBones Role;
            internal readonly int Parent, Start, End;
            internal readonly Vector3 Offset, RestDirection;

            internal Joint(HumanBodyBones role, int parent, Vector3 offset,
                int start = -1, int end = -1, Vector3 restDirection = default)
            {
                Role = role;
                Parent = parent;
                Offset = offset;
                Start = start;
                End = end;
                RestDirection = restDirection;
            }
        }

        static readonly Joint[] Skeleton =
        {
            new Joint(HumanBodyBones.Hips,          -1, new Vector3(0, 95, 0)),
            new Joint(HumanBodyBones.Spine,          0, new Vector3(0, 18, 0)),
            new Joint(HumanBodyBones.Neck,           1, new Vector3(0, 32, 0)),
            new Joint(HumanBodyBones.Head,           2, new Vector3(0, 10, 0)),
            new Joint(HumanBodyBones.LeftUpperArm,   1, new Vector3(-18, 29, 0), 11, 13, Vector3.left),
            new Joint(HumanBodyBones.LeftLowerArm,   4, new Vector3(-28, 0, 0), 13, 15, Vector3.left),
            new Joint(HumanBodyBones.LeftHand,       5, new Vector3(-25, 0, 0)),
            new Joint(HumanBodyBones.RightUpperArm,  1, new Vector3(18, 29, 0), 12, 14, Vector3.right),
            new Joint(HumanBodyBones.RightLowerArm,  7, new Vector3(28, 0, 0), 14, 16, Vector3.right),
            new Joint(HumanBodyBones.RightHand,      8, new Vector3(25, 0, 0)),
            new Joint(HumanBodyBones.LeftUpperLeg,   0, new Vector3(-10, 0, 0), 23, 25, Vector3.down),
            new Joint(HumanBodyBones.LeftLowerLeg,  10, new Vector3(0, -43, 0), 25, 27, Vector3.down),
            new Joint(HumanBodyBones.LeftFoot,      11, new Vector3(0, -43, 0), 27, 31, Vector3.forward),
            new Joint(HumanBodyBones.RightUpperLeg,  0, new Vector3(10, 0, 0), 24, 26, Vector3.down),
            new Joint(HumanBodyBones.RightLowerLeg, 13, new Vector3(0, -43, 0), 26, 28, Vector3.down),
            new Joint(HumanBodyBones.RightFoot,     14, new Vector3(0, -43, 0), 28, 32, Vector3.forward)
        };

        internal static IReadOnlyList<HumanBodyBones> Roles { get; } =
            Array.AsReadOnly(Skeleton.Select(joint => joint.Role).ToArray());

        readonly List<(Quaternion[] rotations, Vector3 translation)> frames = new();
        readonly Quaternion[] worldRotations = new Quaternion[Skeleton.Length];
        Quaternion[] rotations = Enumerable.Repeat(Quaternion.identity, Skeleton.Length).ToArray();
        Vector3 translation;
        Vector2 initialHipCenter, initialImageSize;
        float initialTorsoHeight;
        bool detected;

        internal void Append(VideoPoseObservation observation, int width, int height, int repeat)
        {
            if (repeat < 1) throw new ArgumentOutOfRangeException(nameof(repeat));
            if (repeat > MaxFrames - frames.Count)
                throw new InvalidDataException("人物動画の解析は 20 分までです。");
            if (observation != null)
            {
                UpdatePose(observation, width, height);
                detected = true;
            }
            for (int i = 0; i < repeat; i++) frames.Add((rotations, translation));
        }

        void UpdatePose(VideoPoseObservation observation, int width, int height)
        {
            var points = observation.World;
            bool Visible(int index) => observation.Visibility[index] > MinVisibility;

            bool torsoVisible = Visible(11) && Visible(12) && Visible(23) && Visible(24);
            Vector3 torsoUp = (points[23] + points[24] - points[11] - points[12]) * 0.5f;
            Vector3 neckUp = (points[11] + points[12] - points[7] - points[8]) * 0.5f;
            var next = (Quaternion[])rotations.Clone();
            for (int i = 0; i < Skeleton.Length; i++)
            {
                Joint joint = Skeleton[i];
                var parent = joint.Parent < 0 ? Quaternion.identity : worldRotations[joint.Parent];
                var inverse = Quaternion.Inverse(parent);
                if (joint.Role == HumanBodyBones.Hips && torsoVisible &&
                    TryBasis(points[23] - points[24], torsoUp, out var hips))
                    next[i] = inverse * hips;
                else if (joint.Role == HumanBodyBones.Spine && torsoVisible &&
                    TryBasis(points[11] - points[12], torsoUp, out var spine))
                    next[i] = inverse * spine;
                else if (joint.Role == HumanBodyBones.Neck && Visible(7) && Visible(8) && Visible(0) &&
                    TryBasis(points[7] - points[8], neckUp, out var neck))
                    next[i] = inverse * neck;
                else if (joint.Start >= 0 && Visible(joint.Start) && Visible(joint.End))
                {
                    var direction = inverse * (points[joint.Start] - points[joint.End]);
                    if (direction.sqrMagnitude >= 1e-12f)
                        next[i] = Quaternion.FromToRotation(joint.RestDirection, direction / direction.magnitude);
                }
                worldRotations[i] = parent * next[i];
            }
            rotations = next;
            if (torsoVisible)
            {
                var image = observation.Image;
                var hips = (image[23] + image[24]) * 0.5f;
                var center = new Vector2(-hips.x, -hips.y);
                if (initialTorsoHeight == 0)
                {
                    initialHipCenter = center;
                    initialImageSize = new Vector2(width, height);
                    initialTorsoHeight = Mathf.Max(10f, Mathf.Abs((image[11].y + image[12].y) * 0.5f - hips.y) * height);
                }
                translation = Vector2.Scale(center - initialHipCenter, initialImageSize) * (50f / initialTorsoHeight);
            }
        }

        static bool TryBasis(Vector3 right, Vector3 up, out Quaternion result)
        {
            result = Quaternion.identity;
            if (right.sqrMagnitude < 1e-12f) return false;
            right /= right.magnitude;
            var forward = Vector3.Cross(right, up);
            if (forward.sqrMagnitude < 1e-12f) return false;
            forward /= forward.magnitude;
            result = Quaternion.LookRotation(forward, Vector3.Cross(forward, right));
            return true;
        }

        internal HumanoidSkeletonMotion Build()
        {
            if (!detected) throw new InvalidDataException("動画から人物を検出できませんでした。");
            var poses = frames.ToArray();
            void Sample(double seconds, Matrix4x4[] local)
            {
                double position = Math.Max(0, Math.Min(seconds * 30, poses.Length - 1));
                int first = (int)position;
                var a = poses[first];
                var b = poses[Math.Min(first + 1, poses.Length - 1)];
                float weight = (float)(position - first);
                var movement = Vector3.Lerp(a.translation, b.translation, weight);
                for (int i = 0; i < Skeleton.Length; i++)
                {
                    var offset = Skeleton[i].Offset;
                    if (i == 0) offset += movement;
                    local[i] = Matrix4x4.TRS(offset, Quaternion.Slerp(a.rotations[i], b.rotations[i], weight), Vector3.one);
                }
            }
            return new HumanoidSkeletonMotion(Skeleton.Select(j => j.Role.ToString()).ToArray(),
                Skeleton.Select(j => j.Parent).ToArray(), Skeleton.Select(j => Matrix4x4.Translate(j.Offset)).ToArray(),
                (poses.Length - 1) / 30.0, Sample);
        }
    }
}
