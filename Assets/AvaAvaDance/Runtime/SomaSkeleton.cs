using Unity.Mathematics;

namespace AvaAvaDance.Inbetween
{
    /// <summary>
    /// Adapted from NVIDIA’s MotionBricks Unity sample, Apache-2.0.
    /// The 30-joint SOMA skeleton of the MotionBricks SOMA model.
    /// SOMA model space is Y up, in meters and right-handed. The rest pose faces +Z.
    /// </summary>
    internal static class SomaSkeleton
    {
        public const int JointCount = 30;
        public const int LeftLeg = 22;
        public const int RightLeg = 26;

        public static readonly string[] JointNames =
        {
            "Hips",
            "Spine1",
            "Spine2",
            "Chest",
            "Neck1",
            "Neck2",
            "Head",
            "Jaw",
            "LeftEye",
            "RightEye",
            "LeftShoulder",
            "LeftArm",
            "LeftForeArm",
            "LeftHand",
            "LeftHandThumbEnd",
            "LeftHandMiddleEnd",
            "RightShoulder",
            "RightArm",
            "RightForeArm",
            "RightHand",
            "RightHandThumbEnd",
            "RightHandMiddleEnd",
            "LeftLeg",
            "LeftShin",
            "LeftFoot",
            "LeftToeBase",
            "RightLeg",
            "RightShin",
            "RightFoot",
            "RightToeBase",
        };

        /// <summary>Parent joint index, or -1 for the root (Hips).</summary>
        public static readonly int[] Parents =
        {
            -1, 0, 1, 2, 3, 4, 5, 6, 6, 6, 3, 10, 11, 12, 13, 13, 3, 16, 17, 18, 19, 19, 0, 22, 23, 24, 0, 26, 27, 28,
        };

        /// <summary>
        /// Offset of each joint from its parent, in the parent's space.
        /// Joint 0 holds the hips position of the idle pose.
        /// </summary>
        public static readonly float3[] LocalPositions =
        {
            new(0.000000f, 1.012054f, 0.000000f),
            new(0.051311f, 0.000593f, -0.000000f),
            new(0.072061f, 0.000000f, -0.000000f),
            new(0.072620f, -0.000666f, 0.000000f),
            new(0.263508f, 0.000000f, -0.000000f),
            new(0.078721f, -0.000000f, -0.000000f),
            new(0.066593f, 0.000000f, -0.000000f),
            new(0.001112f, 0.030213f, -0.000000f),
            new(0.042952f, 0.082240f, 0.031058f),
            new(0.042952f, 0.082240f, -0.031058f),
            new(0.233884f, 0.050382f, 0.016136f),
            new(0.157430f, 0.000000f, -0.000000f),
            new(0.289160f, 0.000000f, -0.000000f),
            new(0.270262f, 0.000000f, -0.000000f),
            new(0.121344f, 0.052353f, 0.023663f),
            new(0.189128f, -0.000099f, 0.000048f),
            new(0.233885f, 0.050382f, -0.016167f),
            new(-0.157431f, -0.000000f, 0.000000f),
            new(-0.289151f, -0.000000f, 0.000000f),
            new(-0.270262f, -0.000000f, 0.000000f),
            new(-0.121346f, -0.052353f, -0.023664f),
            new(-0.189129f, 0.000099f, -0.000048f),
            new(-0.083079f, 0.021259f, 0.100069f),
            new(0.433003f, -0.000000f, -0.000000f),
            new(0.424241f, 0.000000f, -0.000000f),
            new(0.141328f, -0.000000f, 0.000000f),
            new(-0.083079f, 0.021259f, -0.100015f),
            new(-0.433004f, 0.000000f, -0.000000f),
            new(-0.424240f, -0.000000f, -0.000000f),
            new(-0.141328f, 0.000000f, -0.000000f),
        };

        /// <summary>
        /// Standing idle pose, made from the rest T-pose by lowering the arms.
        /// Joint 0 is the world rotation of the hips. The others are relative to their parent.
        /// </summary>
        public static readonly quaternion[] IdleLocalRotations =
        {
            new(0.496573f, 0.503404f, 0.496573f, 0.503404f),
            new(-0.000000f, -0.000000f, -0.004111f, 0.999992f),
            new(-0.000000f, -0.000000f, -0.029529f, 0.999564f),
            new(0.000000f, 0.000000f, 0.038697f, 0.999251f),
            new(0.000000f, 0.000000f, 0.150518f, 0.988607f),
            new(0.000000f, 0.000000f, 0.000000f, 1.000000f),
            new(-0.000000f, -0.000000f, -0.211553f, 0.977367f),
            new(-0.000000f, -0.000000f, 0.004970f, 0.999988f),
            new(0.033096f, 0.001000f, 0.097265f, 0.994708f),
            new(-0.033096f, -0.001000f, 0.097265f, 0.994708f),
            new(0.125499f, -0.695881f, -0.123036f, 0.696320f),
            new(0.108197f, -0.606080f, 0.138486f, 0.775746f),
            new(-0.029483f, -0.000000f, 0.118249f, 0.992546f),
            new(0.084666f, 0.000114f, 0.000298f, 0.996409f),
            new(0.644700f, -0.000292f, -0.000130f, 0.764436f),
            new(-0.084666f, -0.000114f, -0.000298f, 0.996409f),
            new(0.695881f, 0.125499f, 0.696320f, 0.123036f),
            new(0.108197f, -0.606080f, 0.138486f, 0.775746f),
            new(-0.029483f, -0.000000f, 0.118249f, 0.992546f),
            new(0.084666f, 0.000114f, 0.000298f, 0.996409f),
            new(0.644700f, -0.000292f, -0.000130f, 0.764436f),
            new(-0.084666f, -0.000114f, -0.000298f, 0.996409f),
            new(-0.000000f, 0.000000f, -0.999977f, 0.006830f),
            new(0.000000f, 0.000000f, 0.000000f, 1.000000f),
            new(0.000000f, 0.000000f, -0.566943f, 0.823757f),
            new(0.000235f, 0.000699f, -0.041260f, 0.999148f),
            new(0.000000f, 0.000000f, 0.006830f, 0.999977f),
            new(-0.000000f, -0.000000f, 0.000000f, 1.000000f),
            new(-0.000000f, -0.000000f, -0.566943f, 0.823757f),
            new(0.000235f, 0.000699f, -0.041258f, 0.999148f),
        };

        /// <summary>
        /// World rotation of each joint in the bind pose (an A-pose) of the SOMA character mesh.
        /// </summary>
        public static readonly quaternion[] BindRotations =
        {
            new(0.496573f, 0.503404f, 0.496573f, 0.503404f),
            new(0.494499f, 0.505441f, 0.494499f, 0.505441f),
            new(0.479358f, 0.519823f, 0.479358f, 0.519823f),
            new(0.499115f, 0.500884f, 0.499115f, 0.500884f),
            new(0.568820f, 0.420052f, 0.568820f, 0.420052f),
            new(0.568820f, 0.420052f, 0.568820f, 0.420052f),
            new(0.467083f, 0.530880f, 0.467083f, 0.530880f),
            new(0.469716f, 0.528552f, 0.469716f, 0.528552f),
            new(0.533350f, 0.498629f, 0.499144f, 0.466650f),
            new(0.499144f, 0.466650f, 0.533350f, 0.498629f),
            new(0.704278f, 0.063204f, -0.188002f, 0.681655f),
            new(0.475748f, -0.248032f, -0.354606f, 0.765766f),
            new(0.409415f, -0.346750f, -0.177187f, 0.825075f),
            new(0.552918f, -0.454232f, -0.093736f, 0.692220f),
            new(0.666354f, -0.578321f, 0.308491f, 0.355457f),
            new(0.423901f, -0.565958f, -0.335988f, 0.622183f),
            new(-0.681655f, -0.188005f, -0.063194f, 0.704277f),
            new(-0.765767f, -0.354595f, 0.248031f, 0.475757f),
            new(-0.825072f, -0.177180f, 0.346749f, 0.409425f),
            new(-0.692217f, -0.093743f, 0.454232f, 0.552921f),
            new(-0.355451f, 0.308494f, 0.578324f, 0.666353f),
            new(-0.622189f, -0.335978f, 0.565957f, 0.423902f),
            new(-0.535543f, 0.472471f, -0.491797f, 0.498098f),
            new(-0.461986f, 0.544613f, -0.415008f, 0.563678f),
            new(-0.759832f, 0.140315f, -0.624243f, 0.115276f),
            new(-0.764510f, 0.108778f, -0.629031f, 0.089502f),
            new(0.498098f, 0.491797f, 0.472471f, 0.535542f),
            new(0.563679f, 0.415008f, 0.544613f, 0.461986f),
            new(0.115276f, 0.624243f, 0.140315f, 0.759832f),
            new(0.089503f, 0.629031f, 0.108780f, 0.764510f),
        };
    }
}
