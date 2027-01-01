using UnityEngine;

namespace AvaAvaDance
{
    /// <summary>Runtime adaptation of Yan-K Avatar Toolbox's PoseSolver.Reach and Draw (MIT, Copyright (c) 2024 Yan-K).
    /// Source: Yan-K/AvatarToolbox, PoseSolver.cs at 5e91a14984fd641144fba3dc7fd34e6d8bba6257. See ThirdPartyNotices/AvatarToolbox-MIT.txt. Angles are solved from the grip's initial pose, not accumulated per pointer event.</summary>
    internal readonly struct PoseIk
    {
        readonly Vector3 root, middle, end, hinge;
        readonly Quaternion upperRotation, lowerRotation, endRotation;

        internal PoseIk(Transform upper, Transform lower, Transform tip, Vector3 bendHint)
            : this(upper.position, lower.position, tip.position, upper.rotation, lower.rotation, tip.rotation, bendHint) { }

        internal PoseIk(Vector3 root, Vector3 middle, Vector3 end, Quaternion upperRotation,
            Quaternion lowerRotation, Quaternion endRotation, Vector3 bendHint)
        {
            this.root = root; this.middle = middle; this.end = end;
            this.upperRotation = upperRotation; this.lowerRotation = lowerRotation; this.endRotation = endRotation;
            var u = middle - root;
            var l = end - middle;
            var axis = Vector3.Cross(u, l);
            if (axis.sqrMagnitude <= u.sqrMagnitude * l.sqrMagnitude * 1e-8f)
            {
                var way = (end - root).sqrMagnitude > 1e-12f ? end - root : u;
                axis = Vector3.Cross(bendHint, way);
                if (axis.sqrMagnitude < 1e-12f)
                    axis = Vector3.Cross(Mathf.Abs(way.normalized.y) < .9f ? Vector3.up : Vector3.right, way);
            }
            hinge = axis.normalized;
        }

        internal bool Solve(Vector3 target, bool middleGrip, out Quaternion upper, out Quaternion lower, out Quaternion tip)
        {
            upper = upperRotation; lower = lowerRotation; tip = endRotation;
            Vector3 u = middle - root, l = end - middle;
            float a = u.magnitude, b = l.magnitude;
            if (a < 1e-6f || b < 1e-6f || hinge.sqrMagnitude < .5f) return false;
            Vector3? toward = null;
            if (middleGrip)
            {
                var way = target - root;
                if (way.sqrMagnitude < 1e-12f) return false;
                var joint = root + way.normalized * a;
                var on = end - joint;
                if (on.sqrMagnitude < 1e-12f) on = l;
                toward = joint;
                target = joint + on.normalized * b;
            }
            Vector3 aim = target - root;
            if (aim.sqrMagnitude < 1e-12f) aim = (end - root).sqrMagnitude > 1e-12f ? end - root : u;
            float length = Mathf.Clamp((target - root).magnitude, Mathf.Abs(a - b), a + b);
            float bend = Mathf.Acos(Mathf.Clamp((length * length - a * a - b * b) / (2f * a * b), -1f, 1f)) * Mathf.Rad2Deg;
            var flex = Quaternion.AngleAxis(bend - AngleAround(u, l, hinge), hinge);
            var reach = u + flex * l;
            var original = end - root;
            if (original.sqrMagnitude < 1e-12f) original = u;
            var swing = Turn(reach.sqrMagnitude > 1e-12f ? reach : original, aim, hinge);
            var transported = Turn(original, aim, hinge) * hinge;
            float roll = toward.HasValue
                ? AngleAround(swing * u, toward.Value - root, aim)
                : AngleAround(swing * hinge, transported, aim);
            var whole = Quaternion.AngleAxis(roll, aim.normalized) * swing;
            upper = whole * upperRotation;
            lower = whole * flex * lowerRotation;
            return true;
        }

        static Quaternion Turn(Vector3 from, Vector3 to, Vector3 axis)
        {
            if (Vector3.Dot(from.normalized, to.normalized) > -.999999f) return Quaternion.FromToRotation(from, to);
            var perpendicular = Vector3.ProjectOnPlane(axis, from).normalized;
            if (perpendicular.sqrMagnitude < .5f) return Quaternion.FromToRotation(from, to);
            var halfTurn = Quaternion.AngleAxis(180f, perpendicular);
            return Quaternion.FromToRotation(halfTurn * from, to) * halfTurn;
        }

        static float AngleAround(Vector3 from, Vector3 to, Vector3 axis)
        {
            from = Vector3.ProjectOnPlane(from, axis);
            to = Vector3.ProjectOnPlane(to, axis);
            return from.sqrMagnitude > 1e-9f && to.sqrMagnitude > 1e-9f ? Vector3.SignedAngle(from, to, axis) : 0f;
        }
    }
}
