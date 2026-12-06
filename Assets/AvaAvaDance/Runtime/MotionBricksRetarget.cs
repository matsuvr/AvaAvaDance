using System;
using Unity.Mathematics;
using UnityEngine;

namespace AvaAvaDance.Inbetween
{
    internal sealed class MotionBricksRetarget
    {
        internal static readonly HumanBodyBones?[] Roles =
        {
            HumanBodyBones.Hips, HumanBodyBones.Spine, HumanBodyBones.Chest, HumanBodyBones.UpperChest,
            HumanBodyBones.Neck, null, HumanBodyBones.Head, null, null, null,
            HumanBodyBones.LeftShoulder, HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftLowerArm, HumanBodyBones.LeftHand,
            null, null, HumanBodyBones.RightShoulder, HumanBodyBones.RightUpperArm, HumanBodyBones.RightLowerArm,
            HumanBodyBones.RightHand, null, null, HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg,
            HumanBodyBones.LeftFoot, HumanBodyBones.LeftToes, HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg,
            HumanBodyBones.RightFoot, HumanBodyBones.RightToes
        };

        static readonly int[] DirectionChild =
        {
            -1, 2, 3, 4, 6, -1, -1, -1, -1, -1, 11, 12, 13, -1, -1, -1,
            17, 18, 19, -1, -1, -1, 23, 24, 25, -1, 27, 28, 29, -1
        };

        readonly Quaternion[] toSoma = new Quaternion[SomaSkeleton.JointCount];
        readonly Quaternion[] unmapped = new Quaternion[SomaSkeleton.JointCount];
        readonly bool[] mapped;
        readonly Quaternion facing;
        readonly Vector3 origin;
        readonly float scale;

        internal MotionBricksRetarget(bool[] mapped, Quaternion[] bindRotations, Vector3[] bindPositions,
            Quaternion facing, Vector3 origin, float scale, Vector3[] sourceReference = null)
        {
            this.mapped = mapped;
            this.facing = facing;
            this.origin = origin;
            this.scale = scale;
            var adjustments = new Quaternion[SomaSkeleton.JointCount];
            for (int i = 0; i < mapped.Length; i++)
            {
                int parent = SomaSkeleton.Parents[i];
                adjustments[i] = parent < 0 ? Quaternion.identity : adjustments[parent];
                if (mapped[i])
                {
                    for (int child = DirectionChild[i]; child >= 0; child = DirectionChild[child])
                    {
                        if (!mapped[child]) continue;
                        Vector3 from = Vector3.zero;
                        if (sourceReference != null)
                            from = sourceReference[child] - sourceReference[i];
                        else
                            for (int j = child; j != i; j = SomaSkeleton.Parents[j])
                                from += Unity(SomaSkeleton.BindRotations[SomaSkeleton.Parents[j]]) * Unity(SomaSkeleton.LocalPositions[j]);
                        var to = Reflect(bindPositions[child] - bindPositions[i]);
                        if (from.sqrMagnitude > 1e-8f && to.sqrMagnitude > 1e-8f)
                            adjustments[i] = Quaternion.FromToRotation(from, to);
                        break;
                    }
                }
                var reference = sourceReference == null
                    ? adjustments[i] * Unity(SomaSkeleton.BindRotations[i]) : adjustments[i];
                toSoma[i] = (Quaternion.Inverse(Reflect(bindRotations[i])) * reference).normalized;
                unmapped[i] = i == 0 ? reference : sourceReference != null ? Quaternion.identity :
                    Quaternion.Inverse(Unity(SomaSkeleton.BindRotations[parent])) * Unity(SomaSkeleton.BindRotations[i]);
            }
        }

        internal SomaPose Encode(Vector3 hips, Quaternion[] rotations)
        {
            var pose = new SomaPose { RootPosition = Soma(Reflect(Quaternion.Inverse(facing) * (hips - origin)) / scale) };
            var world = new Quaternion[SomaSkeleton.JointCount];
            for (int i = 0; i < world.Length; i++)
            {
                int parent = SomaSkeleton.Parents[i];
                var basis = parent < 0 ? Quaternion.identity : world[parent];
                world[i] = mapped[i] ? Reflect(Quaternion.Inverse(facing) * rotations[i]) * toSoma[i] : basis * unmapped[i];
                pose.LocalRotations[i] = Soma((Quaternion.Inverse(basis) * world[i]).normalized);
            }
            return pose;
        }

        internal Vector3 DecodeRoot(SomaPose pose) => origin + facing * (scale * Reflect(Unity(pose.RootPosition)));

        internal Quaternion DecodeRotation(int joint, quaternion rotation) =>
            (facing * Reflect(Unity(rotation) * Quaternion.Inverse(toSoma[joint]))).normalized;

        internal static Vector3 Reflect(Vector3 p) => new Vector3(-p.x, p.y, p.z);
        internal static Quaternion Reflect(Quaternion q) => new Quaternion(q.x, -q.y, -q.z, q.w);
        internal static Vector3 Unity(float3 p) => new Vector3(p.x, p.y, p.z);
        internal static Quaternion Unity(quaternion q) => new Quaternion(q.value.x, q.value.y, q.value.z, q.value.w);
        internal static float3 Soma(Vector3 p) => new float3(p.x, p.y, p.z);
        internal static quaternion Soma(Quaternion q) => new quaternion(q.x, q.y, q.z, q.w);
    }
}
