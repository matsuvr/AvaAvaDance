using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using AvaAvaDance.Bindings;

namespace AvaAvaDance
{
    public sealed partial class DanceApp
    {
        bool extendedHandles;
        BoneBinding handleTip, handleUpper, handleLower, handlePersistentGoal;
        Actor handleActor;
        PoseIk handleSolver;
        Vector3 handleGoal;
        Plane handlePlane;
        Vector2 handlePointer;
        Vector3 handleOffset;
        bool handleMiddle;
        (BoneBinding bone, BonePose pose)[] handleStart;
        SwitchPose? handleSwitch;
        int gizmoAxis=-1;
        Vector2 gizmoDirection;

        IEnumerable<(BoneBinding upper, BoneBinding lower, BoneBinding tip, bool leg)> PoseLimbs()
        {
            if (actor.humanBones == null) yield break;
            BoneBinding Find(HumanBodyBones role) => actor.humanBones.TryGetValue(role, out var joint)
                ? actor.bones.Find(b => b.Joint == joint) : null;
            foreach (var roles in new[] {
                (HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftLowerArm, HumanBodyBones.LeftHand, false),
                (HumanBodyBones.RightUpperArm, HumanBodyBones.RightLowerArm, HumanBodyBones.RightHand, false),
                (HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg, HumanBodyBones.LeftFoot, true),
                (HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg, HumanBodyBones.RightFoot, true) })
            {
                var upper = Find(roles.Item1); var lower = Find(roles.Item2); var tip = Find(roles.Item3);
                if (upper != null && lower != null && tip != null && lower.Joint.IsChildOf(upper.Joint) && tip.Joint.IsChildOf(lower.Joint))
                    yield return (upper, lower, tip, roles.Item4);
            }
        }

        IEnumerable<BoneBinding> PosePoints() => PoseLimbs().SelectMany(l => new[] { l.lower, l.tip });

        bool BeginPoseHandle(Vector2 point)
        {
            if (actor.avatar == null || !actor.avatar.activeInHierarchy || !CanEditChannels || physicsBaking) return false;
            float nearest = 13 * 13;
            BoneBinding upper = null, lower = null, tip = null;
            bool middle = false, leg = false;
            foreach (var limb in PoseLimbs())
                foreach (var grip in new[] { limb.lower, limb.tip })
                {
                    if (hiddenBoneMarkers.Contains(grip.Track) || !ProjectJoint(grip.Joint, out var at)) continue;
                    float distance = (point - at).sqrMagnitude;
                    if (distance > nearest) continue;
                    nearest = distance; upper = limb.upper; lower = limb.lower; tip = limb.tip;
                    middle = grip == limb.lower; leg = limb.leg;
                }
            if (tip == null) return false;
            var activeGoal = middle || actor.modelSwitch == null ? null : actor.ikChains.FirstOrDefault(c =>
                c.Tip == tip.Joint && actor.modelSwitch.Current.Enabled(c.Handle.Track.Name))?.Handle;
            if (activeGoal != null)
            {
                if (!CanRegisterAt(activeGoal.Track, frame))
                {
                    status.text = SceneLabel("現在の登録先ではこのIK目標を編集できません。", "This IK target cannot be edited at the current key destination.");
                    return true;
                }
                handleTip = tip; handleActor = actor; handlePersistentGoal = activeGoal;
                handleGoal = activeGoal.Joint.position;
                SelectTrack(activeGoal.Track);
                BeginPosePlane(point);
                BeginDraftGesture(new[] { activeGoal.Track }, true);
                return true;
            }
            var affected = new HashSet<BoneBinding> { upper, lower, tip };
            SwitchPose? nextSwitch = null;
            if (actor.modelSwitch != null)
            {
                var state = actor.modelSwitch.Current;
                var saved = actor.modelSwitch.Sample(frame);
                var disabled = new HashSet<string>(state.DisabledIK ?? Array.Empty<string>());
                foreach (var chain in actor.ikChains)
                {
                    var name = chain.Handle.Track.Name;
                    if (!state.Enabled(name) && !saved.Enabled(name)) continue;
                    if (!affected.Any(b => b.Joint == chain.Upper || b.Joint == chain.Lower || b.Joint == chain.Tip)) continue;
                    disabled.Add(name);
                    nextSwitch = state;
                    foreach (var binding in actor.bones)
                        if (binding.Joint == chain.Upper || binding.Joint == chain.Lower || binding.Joint == chain.Tip) affected.Add(binding);
                }
                if (disabled.Count != (state.DisabledIK?.Length ?? 0))
                {
                    state.DisabledIK = disabled.ToArray(); nextSwitch = state;
                }
            }
            var tracks = affected.Select(b => (MotionTrack)b.Track).ToList();
            if (nextSwitch.HasValue) tracks.Add(actor.modelSwitch);
            if (tracks.Any(t => !CanRegisterAt(t, frame)))
            {
                status.text = SceneLabel("現在の登録先ではこの関節を編集できません。", "This joint cannot be edited at the current key destination.");
                return true;
            }
            handleUpper = upper; handleLower = lower; handleTip = tip;
            handleActor = actor; handleMiddle = middle; handleSwitch = nextSwitch;
            var facing = actor.avatar.transform.rotation * actor.humanForward;
            handleSolver = new PoseIk(upper.Joint, lower.Joint, tip.Joint, facing * (leg ? Vector3.forward : Vector3.back));
            handleStart = affected.OrderBy(b => HierarchyDepth(b.Joint)).Select(b => {
                var pose = b.Track.Current;
                pose.Rotation = Quaternion.Inverse(b.RestRotation) * b.Joint.localRotation;
                return (b, pose);
            }).ToArray();
            var lead = middle ? lower : tip;
            handleGoal = lead.Joint.position;
            SelectSceneTracks(lead.Track, tracks);
            BeginPosePlane(point);
            BeginDraftGesture(tracks, true);
            return true;
        }

        void BeginPosePlane(Vector2 point)
        {
            handlePointer = point;
            handlePlane = new Plane(previewCamera.transform.forward, handleGoal);
            var ray = SceneRay(point);
            handleOffset = handlePlane.Raycast(ray, out float distance) ? handleGoal - ray.GetPoint(distance) : Vector3.zero;
        }

        bool PoseGestureCurrent() => gestureBefore != null && gestureFrame == frame && gestureDocument == documentGeneration &&
            actor == handleActor && modelMode && showHandles && boneTool == BoneTool.Move &&
            !playing && !importing && !exporting && !physicsBaking && modal == null && importDialog == null &&
            gestureContexts.All(p => p.Value == (p.Key.Revision, p.Key.ActiveLayer, p.Key.ActiveClip) && CanRegisterAt(p.Key, frame));

        bool ProjectPoint(Vector3 world,out Vector2 screen)
        {
            var p=previewCamera.WorldToViewportPoint(world);
            screen=ProjectInScene(p);
            return p.z>previewCamera.nearClipPlane;
        }
        bool CanScaleProp => !modelMode && selectedTrack is MotionTrack<AccessoryPose> && selectedTrack.Target == null;
        bool ShowPropHandles => !modelMode && !playing && boneTool != BoneTool.Select && (boneTool != BoneTool.Scale || CanScaleProp) &&
            activeProp != null && selectedTrack == activeProp.Track && activeProp.Object.activeInHierarchy;

        Transform HandleTarget => modelMode ? actor.selectedBone?.Joint : activeProp?.Object.transform;

        Vector3 HandleAxis(int axis)
        {
            var v=Vector3.zero;v[axis]=1;
            if (!localAxes) return v;
            if (modelMode) return HandleTarget.TransformDirection(actor.selectedBone.EditingBasis * v);
            return HandleTarget.rotation * Quaternion.Inverse(activeProp.Data.MeshBasis) * v;
        }
        bool AxisSegment(int index,out Vector2 start,out Vector2 end)
        {
            var target = HandleTarget;
            start=end=default;
            if(target==null || !ProjectJoint(target,out start))return false;
            return ProjectPoint(target.position+HandleAxis(index)*WorldPerPixel()*(extendedHandles?65:43),out end) &&
                (end-start).sqrMagnitude>50;
        }
        bool RotationRing(int index, float radians, out Vector2 point)
        {
            var joint = HandleTarget;
            point = default;
            if (joint == null) return false;
            var axis = HandleAxis(index);
            var first = Vector3.Cross(axis, Mathf.Abs(axis.y) < .9f ? Vector3.up : Vector3.right).normalized;
            var second = Vector3.Cross(axis, first);
            var radius = WorldPerPixel() * (extendedHandles ? 58 : 41);
            return ProjectPoint(joint.position + (Mathf.Cos(radians) * first + Mathf.Sin(radians) * second) * radius, out point);
        }

        bool HitRotationRing(Vector2 point)
        {
            const int samples = 36;
            float nearest = 6;
            int axis = -1;
            Vector2 tangent = default;
            for (int i = 0; i < 3; i++)
            {
                if (!RotationRing(i, 0, out var first)) continue;
                for (int j = 1; j <= samples; j++)
                {
                    if (!RotationRing(i, j * 2 * Mathf.PI / samples, out var second)) break;
                    var delta = second - first;
                    float along = Mathf.Clamp01(Vector2.Dot(point - first, delta) / Mathf.Max(.01f, delta.sqrMagnitude));
                    float distance = (point - first - along * delta).magnitude;
                    if (distance < nearest) { nearest = distance; axis = i; tangent = delta.normalized; }
                    first = second;
                }
            }
            if (axis < 0) return false;
            gizmoAxis = axis; gizmoDirection = tangent; BeginDraftGesture();
            return true;
        }

        void ProjectRigHandles(JObject rig)
        {
            var axes = new JArray();
            rig["axes"] = axes;
            bool rotate = boneTool == BoneTool.Rotate;
            rig["rotate"] = rotate;
            rig["scale"] = boneTool == BoneTool.Scale;
            rig["extended"] = extendedHandles;
            for (int axis = 0; axis < 3; axis++)
            {
                var points = new JArray();
                axes.Add(points);
                if (rotate)
                {
                    if (!RotationRing(axis, 0, out var first)) continue;
                    points.Add(first.x); points.Add(first.y);
                    for (int segment = 1; segment <= 48; segment++)
                        if (RotationRing(axis, segment * 2 * Mathf.PI / 48, out var next))
                        { points.Add(next.x); points.Add(next.y); }
                }
                else if (boneTool != BoneTool.Select && AxisSegment(axis, out var start, out var end))
                { points.Add(start.x); points.Add(start.y); points.Add(end.x); points.Add(end.y); }
            }
            var tips = new JArray();
            rig["tips"] = tips;
            if (modelMode && showHandles && boneTool == BoneTool.Move)
                foreach (var bone in PosePoints())
                    if (!hiddenBoneMarkers.Contains(bone.Track) && ProjectJoint(bone.Joint, out var tip)) tips.Add(new JArray(tip.x, tip.y));
        }
        bool BeginRigHandle(Vector2 point, bool allowPose = true)
        {
            if (boneTool == BoneTool.Select) return false;
            if (allowPose && modelMode && showHandles && boneTool == BoneTool.Move && BeginPoseHandle(point)) return true;
            if(!ShowPropHandles && (!ribbonProfile || !modelMode || playing))return false;
            if (boneTool == BoneTool.Rotate) return HitRotationRing(point);
            for(int i=0;i<3;i++)
            {
                if(!AxisSegment(i,out var start,out var end))continue;
                var v=end-start;float t=Vector2.Dot(point-start,v)/v.sqrMagnitude;
                if(t<.18f || t>1.1f || Vector2.Distance(point,start+v*t)>5)continue;
                gizmoAxis=i;gizmoDirection=v.normalized;BeginDraftGesture();return true;
            }
            return false;
        }
        bool DragRigHandle(Vector2 delta,bool fine,RotationGesture gesture)
        {
            if(gizmoAxis>=0)
            {
                float pixels = Vector2.Dot(delta, gizmoDirection) * (fine && gesture == RotationGesture.Normal ? .1f : 1);
                if (boneTool == BoneTool.Scale)
                {
                    var pose = activeProp.Track.Current;
                    pose.Scale = Mathf.Clamp((pose.Scale + .01f) * Mathf.Exp(pixels * .012f) - .01f, 0, 100000);
                    activeProp.Track.Preview(pose);
                    SyncControls();
                    RedrawOverlay();
                }
                else DragAxis(gizmoAxis, boneTool == BoneTool.Rotate, pixels, gesture);
                return true;
            }
            if (handleTip == null) return false;
            if (!PoseGestureCurrent())
            {
                gestureBefore = null;
                EndRigHandle();
                return true;
            }
            handlePointer += delta * (fine ? .1f : 1);
            var ray = SceneRay(handlePointer);
            if (!handlePlane.Raycast(ray, out float distance)) return true;
            handleGoal = ray.GetPoint(distance) + handleOffset;
            if (handlePersistentGoal != null)
            {
                var pose = handlePersistentGoal.Track.Current;
                pose.Position += handlePersistentGoal.Joint.parent.InverseTransformVector(handleGoal - handlePersistentGoal.Joint.position);
                handlePersistentGoal.Track.Preview(pose);
                RefreshDraftPreview();
                return true;
            }
            if (!handleSolver.Solve(handleGoal, handleMiddle, out var upper, out var lower, out var tip)) return true;
            if (handleSwitch.HasValue) actor.modelSwitch.Preview(handleSwitch.Value);
            foreach (var item in handleStart) item.bone.Track.Preview(item.pose);
            handleUpper.Joint.rotation = upper;
            handleLower.Joint.rotation = lower;
            handleTip.Joint.rotation = tip;
            foreach (var b in new[] { handleUpper, handleLower, handleTip })
            {
                var pose = b.Track.Current;
                pose.Rotation = Quaternion.Inverse(b.RestRotation) * b.Joint.localRotation;
                b.Track.Preview(pose);
            }
            RefreshDraftPreview();
            return true;
        }

        void EndRigHandle()
        {
            gizmoAxis = -1;
            if (handleTip != null)
            {
                if (!PoseGestureCurrent()) gestureBefore = null;
                else if (gestureAutoKey && gestureBefore.Any(p => !Equals(p.Value, p.Key.CurrentValue) &&
                         p.Key.RegistrationValue(frame) == null))
                {
                    gestureAutoKey = false;
                    status.text = SceneLabel("IKの結果は下書きに残しました。登録先のクリップを確認してください。",
                        "The IK result remains a draft. Check the destination clips before registering.");
                }
            }
            handleTip = handleUpper = handleLower = handlePersistentGoal = null;
            handleActor = null; handleStart = null; handleSwitch = null;
            FinishDraftGesture();
        }
    }
}
