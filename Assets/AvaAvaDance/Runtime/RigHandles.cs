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
        BoneBinding handleTip,handleUpper,handleLower,handleIK;
        Vector3 handleGoal;
        Quaternion handleRotation;
        int gizmoAxis=-1;
        Vector2 gizmoDirection;

        IEnumerable<BoneBinding> PosePoints()
        {
            if(actor.humanBones==null)yield break;
            foreach(var role in new[]{HumanBodyBones.LeftHand,HumanBodyBones.RightHand,HumanBodyBones.LeftFoot,HumanBodyBones.RightFoot})
                if(actor.humanBones.TryGetValue(role,out var joint)){
                    var b=actor.bones.Find(item=>item.Joint==joint);if(b!=null)yield return b;
                }
        }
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
            if (modelMode && showHandles)
                foreach (var bone in PosePoints())
                    if (ProjectJoint(bone.Joint, out var tip)) tips.Add(new JArray(tip.x, tip.y));
        }
        bool BeginRigHandle(Vector2 point)
        {
            if(!ShowPropHandles && (!ribbonProfile || !modelMode || playing))return false;
            if (boneTool == BoneTool.Select) return false;
            if(modelMode && showHandles)foreach(var tip in PosePoints())
            {
                if(!ProjectJoint(tip.Joint,out var at))continue;
                float distance=(point-at).magnitude;
                if(distance<6 || distance>13)continue;
                var lower=actor.bones.Find(b=>b.Joint==tip.Joint.parent);
                var upper=lower==null?null:actor.bones.Find(b=>b.Joint==lower.Joint.parent);
                if(upper==null)continue;
                var ik=actor.ikChains.FirstOrDefault(c=>c.Tip==tip.Joint && actor.modelSwitch.Current.Enabled(c.Handle.Track.Name));
                handleTip=tip;handleLower=lower;handleUpper=upper;handleIK=ik?.Handle;
                handleGoal=tip.Joint.position;handleRotation=tip.Joint.rotation;
                SelectTrack(handleIK?.Track??tip.Track);
                var affected=handleIK!=null?new[]{handleIK}:new[]{upper,lower,tip};
                boneSelection.AddRange(affected);BeginDraftGesture();return true;
            }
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
            if(handleTip==null)return false;
            handleGoal+=(previewCamera.transform.right*delta.x-previewCamera.transform.up*delta.y)*WorldPerPixel()*(fine?.1f:1);
            if(handleIK!=null)
            {
                var pose=handleIK.Track.Current;
                pose.Position+=handleIK.Joint.parent.InverseTransformVector(handleGoal-handleIK.Joint.position);
                handleIK.Track.Preview(pose);
            }
            else
            {
                for(int i=0;i<12;i++){
                    if((handleTip.Joint.position-handleGoal).sqrMagnitude<1e-10f)break;
                    Aim(handleLower.Joint,handleTip.Joint.position,handleGoal);Aim(handleUpper.Joint,handleTip.Joint.position,handleGoal);
                }
                handleTip.Joint.rotation=handleRotation;
                foreach(var b in new[]{handleUpper,handleLower,handleTip}){
                    var pose=b.Track.Current;pose.Rotation=Quaternion.Inverse(b.RestRotation)*b.Joint.localRotation;b.Track.Preview(pose);
                }
            }
            InvalidateDynamics();RefreshRigPreview();SyncControls();RedrawOverlay();return true;
        }
        void EndRigHandle(){gizmoAxis=-1;handleTip=handleUpper=handleLower=handleIK=null;FinishDraftGesture();}
    }
}
