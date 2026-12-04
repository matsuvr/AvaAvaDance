using System;

namespace AvaAvaDance
{
    internal static class FootContact
    {
        internal static bool NearFloor(float clearance, float verticalSpeed, float planarSpeed, float legLength, bool planted) =>
            legLength > 1e-5f && clearance <= legLength * (planted ? .095f : .055f) &&
            Math.Abs(verticalSpeed) <= legLength * (planted ? .8f : .45f) &&
            planarSpeed <= legLength * (planted ? 1.3f : .85f);
    }
}
