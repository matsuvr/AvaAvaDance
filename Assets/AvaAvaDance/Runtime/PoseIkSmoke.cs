using System;
using System.Linq;
using System.Threading.Tasks;
using UnityEngine;

namespace AvaAvaDance
{
    public sealed partial class DanceApp
    {
        static void CheckPoseIkGeometry()
        {
            void Check(bool condition, string test) { if (!condition) throw new InvalidOperationException("Pose IK: " + test); }
            var root = Vector3.zero;
            var middle = Vector3.right;
            var end = new Vector3(2, 0, 0);
            var initial = Quaternion.identity;
            var solve = new PoseIk(root, middle, end, initial, initial, initial, Vector3.up);
            void CheckTarget(Vector3 target, Vector3 expected, bool middleGrip = false)
            {
                Check(solve.Solve(target, middleGrip, out var upper, out var lower, out var tip), "solve");
                Vector3 elbow = upper * Vector3.right, reached = elbow + lower * Vector3.right;
                Check(Vector3.Distance(middleGrip ? elbow : reached, expected) < .002f, "reach or joint grip " + target);
                Check(Mathf.Abs(elbow.magnitude - 1) < .0001f && Mathf.Abs((reached - elbow).magnitude - 1) < .0001f, "preserve bone lengths");
                Check(Quaternion.Angle(tip, initial) < .01f, "preserve end orientation");
                Check(solve.Solve(target, middleGrip, out var repeatUpper, out var repeatLower, out _) &&
                    Quaternion.Angle(upper, repeatUpper) < .01f && Quaternion.Angle(lower, repeatLower) < .01f, "path-independent solve");
            }
            CheckTarget(new Vector3(1, 0, 0), Vector3.right);
            CheckTarget(new Vector3(4, 0, 0), end);
            CheckTarget(new Vector3(-1, 0, 0), -Vector3.right);
            CheckTarget(Vector3.zero, Vector3.zero);
            CheckTarget(new Vector3(.6f, .8f, 0), new Vector3(.6f, .8f, 0), true);
            Check(solve.Solve(Vector3.right, false, out var bend, out _, out _) && (bend * Vector3.right).y > 0, "straight limb bends toward its guide");
            var random = new System.Random(42);
            for (int i = 0; i < 300; i++)
            {
                var target = new Vector3((float)random.NextDouble() * 6 - 3, (float)random.NextDouble() * 6 - 3, (float)random.NextDouble() * 6 - 3);
                CheckTarget(target, Vector3.ClampMagnitude(target, 2));
            }
        }

        async Task CheckPoseIkEditing(string path)
        {
            CheckPoseIkGeometry();
            void Check(bool condition, string test) { if (!condition) throw new InvalidOperationException(test); }
            var model = ReadModelFile(path);
            await ImportModelAsync(model, new() { model }, null);
            for (int i = 0; i < 10; i++) await Task.Yield();
            ApplyProfile(true);
            ChooseMode(actor.label);
            SetFrame(12);
            showHandles = true;
            SelectBoneTool(BoneTool.Move);
            FrameViewport(false);
            var arm = PoseLimbs().First(l => !l.leg);
            var unchanged = actor.bones.First(b => b.Joint == actor.humanBones[HumanBodyBones.Head]).Track;
            var old = arm.tip.Joint.position;
            float a = Vector3.Distance(arm.upper.Joint.position, arm.lower.Joint.position);
            float b = Vector3.Distance(arm.lower.Joint.position, arm.tip.Joint.position);
            Check(ProjectJoint(arm.tip.Joint, out var point), "Visible hand grip");
            Check(ProjectJoint(arm.upper.Joint, out var root), "Visible arm origin");
            autoKey = true;
            int depth = undo.Count;
            Check(BeginRigHandle(point) && handleTip == arm.tip && !handleMiddle, "Hand grip starts a limb gesture");
            dragging = true;
            var delta = (root - point) * .25f;
            Check(DragRigHandle(delta, false, RotationGesture.Normal), "Hand pointer drag");
            dragging = false;
            EndRigHandle();
            var edited = arm.tip.Joint.position;
            Check(Vector3.Distance(old, edited) > a * .05f, "IK drag moves the hand");
            Check(Mathf.Abs(Vector3.Distance(arm.upper.Joint.position, arm.lower.Joint.position) - a) < .001f &&
                Mathf.Abs(Vector3.Distance(arm.lower.Joint.position, arm.tip.Joint.position) - b) < .001f, "IK keeps segment lengths");
            Check(undo.Count == depth + 1 && arm.upper.Track.KeyAt(12) != null && arm.lower.Track.KeyAt(12) != null &&
                unchanged.KeyAt(12) == null, "One current-frame key operation and no unrelated head key");
            ApplyHistory(false);
            Check(arm.upper.Track.KeyAt(12) == null && Vector3.Distance(arm.tip.Joint.position, old) < .002f, "Undo restores the pose");
            ApplyHistory(true);
            Check(Vector3.Distance(arm.tip.Joint.position, edited) < .002f, "Redo reproduces the pose");
            SetFrame(13);
            autoKey = false;
            Check(ProjectJoint(arm.lower.Joint, out point) && BeginRigHandle(point) && handleMiddle, "Elbow grip starts a middle-joint gesture");
            Check(DragRigHandle(new Vector2(0, 12), false, RotationGesture.Normal), "Elbow pointer drag");
            EndRigHandle();
            Check(arm.lower.Track.KeyAt(13) == null, "With Auto Key off the IK result is a draft");
            RegisterSelection();
            Check(arm.lower.Track.KeyAt(13) != null, "Register the affected bones with S");
            depth = undo.Count;
            ToggleHandles();
            Check(!showHandles && undo.Count == depth, "Mode change alone does not edit motion");
            ToggleHandles();
            Check(showHandles && boneTool == BoneTool.Move, "IK mode reactivates move grips");
            Check(ProjectJoint(arm.tip.Joint, out point) && BeginRigHandle(point), "Start a fresh drag");
            SetFrame(14);
            DragRigHandle(new Vector2(24, 0), false, RotationGesture.Normal);
            EndRigHandle();
            Check(arm.upper.Track.KeyAt(14) == null && arm.lower.Track.KeyAt(14) == null && undo.Count == depth, "Stale drag cannot write another frame");
        }
    }
}
