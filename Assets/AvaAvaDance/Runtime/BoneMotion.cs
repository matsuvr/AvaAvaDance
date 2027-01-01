using Newtonsoft.Json.Linq;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using AvaAvaDance.Bindings;

namespace AvaAvaDance
{
    public sealed partial class DanceApp
    {
        sealed class BoneBinding
        {
            public Transform Joint;
            public MotionTrack<BonePose> Track;
            public Quaternion RestRotation, EditingBasis;
            public Vector3 RestPosition;
            public string MotionRole;
            public int RigJointIndex=-1;
            public bool AddedForVrmConstraint;
        }
        enum BoneTool { Select, Move, Rotate, Scale }


        BoneTool boneTool;
        DropdownField boneList;
        Button[] toolButtons;
        Button posePaste;
        BonePose? poseClipboard;
        WorkspaceNode overlay, axisTools;
        bool dragging;
        int dragButton;
        bool dragCamera;
        Vector2 lastPoint;

        void BuildBoneControls(WorkspaceNode parent)
        {
            bone = Panel(parent, "bone", "ボーン操作");
            boneList = Choice(bone, new[] { "ボーンなし" }, "ボーン");
            boneList.RegisterValueChangedCallback(_ =>
            {
                if (boneList.index >= 0 && boneList.index < actor.bones.Count) SelectTrack(actor.bones[boneList.index].Track);
            });
            var tools = Box(bone, "bone-tools", "row");
            string[] names = { "選択", "移動", "回転", "スケール" };
            toolButtons = new Button[names.Length];
            for (int i = 0; i < names.Length; i++)
            {
                BoneTool tool = (BoneTool)i;
                toolButtons[i] = Action(tools, names[i], true, () => SelectBoneTool(tool));
            }
            var copy = Box(bone, "pose-copy", "row");
            Action(copy, "コピー", true, () => { poseClipboard = actor.selectedBone.Track.Current; SyncBoneControls(); });
            posePaste = Action(copy, "ペースト", false, () => { if (poseClipboard.HasValue) PreviewBone(poseClipboard.Value); });
            var actions = Box(bone, "bone-actions", "row");
            Action(actions, "登録", true, RegisterSelection).name = "bone-register";
            Action(actions, "初期化", true, () => PreviewBone(BonePose.Rest));
            bonePhysicsButton = Action(bone, "物理", false, () => {
                var p=actor.selectedBone.Track.Current; p.PhysicsOff=!p.PhysicsOff; PreviewBone(p);
            });
            bonePhysicsButton.AddToClassList("advanced-tool");
        }

        void SelectBoneTool(BoneTool tool)
        {
            if (tool == BoneTool.Scale && !CanScaleProp)
            {
                status.text = SceneLabel("スケールを変更する小物か3Dリリックのベース行を選択してください。",
                    "Select the base track of a prop or 3D lyric to scale it.");
                return;
            }
            boneTool = tool;
            SyncBoneControls();
            RedrawOverlay();
        }

        void BindBones(IEnumerable<Transform> dynamicJoints, IEnumerable<Transform> constraintJoints = null)
        {
            var joints = new HashSet<Transform>(dynamicJoints);
            foreach (var skin in actor.avatar.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                foreach (var joint in skin.bones)
                {
                    if (joint == null || joint == skin.transform) continue;
                    for (var t = joint; t != null && t != actor.avatar.transform; t = t.parent) joints.Add(t);
                }
            var labels = new HashSet<string>();
            var hierarchy = actor.avatar.GetComponentsInChildren<Transform>(true);
            var editable = hierarchy.Where(joints.Contains);
            var extra = constraintJoints == null ? null : new HashSet<Transform>(constraintJoints);
            if (extra != null)
            {
                extra.ExceptWith(joints);
                editable = editable.Concat(hierarchy.Where(extra.Contains));
            }
            foreach (var joint in editable)
            {
                joint.GetLocalPositionAndRotation(out var restPosition, out var restRotation);
                var vrmGaze = joint == actor.gaze ? actor.vrm : null;
                string name = string.IsNullOrWhiteSpace(joint.name) ? "ボーン" : joint.name;
                string label = name;
                for (int n = 2; !labels.Add(label); n++) label = name + " (" + n + ")";
                var track = new MotionTrack<BonePose>(label, BonePose.Rest, BonePose.Blend, pose =>
                {
                    joint.SetLocalPositionAndRotation(restPosition + pose.Position, restRotation * pose.Rotation);
                    if (vrmGaze != null)
                    {
                        var angles = SignedAngles(pose.Rotation);
                        vrmGaze.Runtime.LookAt.SetYawPitchManually(angles.y, -angles.x);
                    }
                });
                actor.bones.Add(new BoneBinding { Joint = joint, Track = track, RestPosition = restPosition, RestRotation = restRotation, EditingBasis=ChildBasis(joint),
                    RigJointIndex=actor.rigJointIndices.TryGetValue(joint,out int rigIndex)?rigIndex:-1,
                    AddedForVrmConstraint=extra?.Contains(joint)==true }); actor.modelTracks.Add(track);
            }
            var weighted = new HashSet<Transform>(actor.avatar.GetComponentsInChildren<SkinnedMeshRenderer>(true)
                .SelectMany(s => s.bones.Where(j => j != null && j != s.transform)));
            actor.selectedBone = (actor.vrm != null ? actor.bones.Find(b => b.Joint == actor.humanBones[HumanBodyBones.Hips]) : null) ??
                actor.bones.Find(b => b.Joint.name == "センター") ??
                actor.bones.Find(b => b.Joint.name.Equals("Hips", System.StringComparison.OrdinalIgnoreCase)) ??
                actor.bones.Find(b => weighted.Contains(b.Joint)) ?? actor.bones.FirstOrDefault();
            boneList.choices = actor.bones.Select(b => b.Track.Name).ToList();
            boneList.authoredChoiceStart = 0;
            boneTool = BoneTool.Select;
        }

        void ReleaseBones()
        {
            if (actor.modelTracks.Count > 0)
            {
                DiscardHistory(undo, actor.modelTracks.Contains); DiscardHistory(redo, actor.modelTracks.Contains);
                if (keyClipboard.Any(k => actor.modelTracks.Contains(k.Track))) keyClipboard.Clear();
                selectedKeys.Clear();
            }
            foreach (var group in morphGroups) group?.Tracks.Clear();
            boneSelection.Clear(); actor.modelSelection = null; actor.modelTracks.Clear(); actor.bones.Clear(); actor.selectedBone = null; poseClipboard = null;
        }

        static void DiscardHistory(Stack<KeyChange[]> history, System.Predicate<MotionTrack> discard)
        {
            var retained = history.Where(group => !group.Any(change => change.Track != null && discard(change.Track))).Reverse().ToArray();
            history.Clear(); foreach (var change in retained) history.Push(change);
        }

        void SyncBoneControls()
        {
            bone.SetEnabled(actor.selectedBone != null);
            boneList.SetEnabled(actor.bones.Count > 1);
            boneList.SetValueWithoutNotify(actor.selectedBone?.Track.Name ?? "ボーンなし");
            if (boneTool == BoneTool.Scale && !CanScaleProp) boneTool = BoneTool.Select;
            toolButtons[(int)BoneTool.Scale].SetEnabled(CanScaleProp);
            for (int i = 0; i < toolButtons.Length; i++)
                toolButtons[i].EnableInClassList("active-tool", i == (int)boneTool);
            posePaste.SetEnabled(poseClipboard.HasValue);
        }

        static Vector3 SignedAngles(Quaternion rotation)
        {
            var a = rotation.eulerAngles;
            return new Vector3(Mathf.DeltaAngle(0,a.x), Mathf.DeltaAngle(0,a.y), Mathf.DeltaAngle(0,a.z));
        }

        void PreviewBone(BonePose pose)
        {
            if (actor.selectedBone == null) return;
            StopPlayback();
            var before=actor.selectedBone.Track.Current;
            bool group=ribbonProfile && boneSelection.Contains(actor.selectedBone) && boneSelection.Count>1;
            if(group)PoseSelection(pose);
            else if(boneSelection.Contains(actor.selectedBone))foreach(var other in boneSelection) {
                if(other==actor.selectedBone)continue;
                var value=other.Track.Current;value.Position+=pose.Position-before.Position;
                value.Rotation*=Quaternion.Inverse(before.Rotation)*pose.Rotation;other.Track.Preview(value);
            }
            if(!group)actor.selectedBone.Track.Preview(pose); InvalidateDynamics(); RefreshRigPreview();
            if (selectedTrack != actor.selectedBone.Track) SelectTrack(actor.selectedBone.Track);
            else { SyncControls(); RedrawOverlay(); }
        }

        void SelectViewportTrack(MotionTrack track, bool shift, bool control)
        {
            if (!shift && !control)
            {
                SelectSceneTracks(track);
                return;
            }
            var selection = SelectedRegistrationTracks().ToList();
            if (shift && (control || !selection.Contains(track)))
            {
                SelectSceneTracks(track, selection);
                return;
            }
            if (selection.Remove(track)) SelectSceneTracks(selection.LastOrDefault(), selection);
        }

        void SetupViewportInput(WorkspaceNode target)
        {
            target.focusable=true;
            overlay = Box(target, "bones-overlay", "bones-overlay");
            overlay.pickingMode = PickingMode.Ignore;
            plotData.Add(overlay, ProjectRig);
            BuildAxisTools(target);
            bool pickModelOnRelease = false;
            bool dragSelectedBone = false;
            target.RegisterCallback<PointerDownEvent>(e =>
            {
                if (!e.altKey || e.button < 0 || e.button > 2 || dragging) return;
                if (importing || exporting || modal != null) return;
                FocusHeading(null);
                target.Focus(); StopPlayback();
                pickModelOnRelease = false;
                dragCamera = true; dragging = true; dragButton = e.button; lastPoint = e.position;
                target.CapturePointer(e.pointerId); e.StopImmediatePropagation(); e.PreventDefault();
            }, TrickleDown.TrickleDown);
            target.RegisterCallback<PointerDownEvent>(e =>
            {
                if (e.button < 0 || e.button > 2 || importing || exporting || modal != null) return;
                target.Focus(); StopPlayback();
                dragCamera = false;
                dragSelectedBone = false;
                if(ribbonProfile && e.button==1 && e.clickCount==2){FocusViewportPoint(e.localPosition,PickBone(e.localPosition)?.Joint.position);e.StopPropagation();return;}
                if(e.button==0 && BeginRigHandle(e.localPosition, !e.shiftKey && !e.ctrlKey)){
                    dragging=true;dragButton=0;lastPoint=e.position;target.CapturePointer(e.pointerId);e.StopPropagation();return;
                }
                if (modelMode && e.button == 0 && (!ribbonProfile || showMarkers))
                {
                    var hit = PickBone(e.localPosition);
                    if (hit != null && (boneTool == BoneTool.Select || hit != actor.selectedBone || e.shiftKey || e.ctrlKey)) {
                        SelectViewportTrack(hit.Track, e.shiftKey, e.ctrlKey);
                        e.StopPropagation();return;
                    }
                    dragSelectedBone = hit != null && hit == actor.selectedBone && boneTool != BoneTool.Select;
                }
                if (dragSelectedBone) BeginDraftGesture();
                if (e.button != 0 && EditingShotView)
                    BeginDraftGesture(new MotionTrack[] { EditingCamera }, EditingCamera.Target == null);
                pickModelOnRelease = !dragSelectedBone && (ribbonProfile || props.Count > 0) && e.button == 0 && !KeysCaptured();
                dragging = true; dragButton = e.button; lastPoint = e.position;
                target.CapturePointer(e.pointerId); e.StopPropagation();
            });
            target.RegisterCallback<PointerMoveEvent>(e =>
            {
                if (!dragging) return;
                Vector2 now = e.position;
                var delta = now - lastPoint; lastPoint = now;
                if (delta.sqrMagnitude == 0) return;
                pickModelOnRelease = false;
                if(!dragCamera && DragRigHandle(delta,e.ctrlKey && !e.shiftKey,RotationMode(e.altKey,e.ctrlKey,e.shiftKey))){e.StopPropagation();return;}
                if (!dragCamera && dragSelectedBone && modelMode && boneTool != BoneTool.Select && actor.selectedBone != null)
                    DragBone(delta,RotationMode(e.altKey,e.ctrlKey,e.shiftKey));
                else if (dragButton != 0 || dragCamera) DragViewportCamera(delta, dragButton, dragCamera, e.ctrlKey, e.shiftKey);
                e.StopPropagation();
            });
            target.RegisterCallback<PointerUpEvent>(e =>
            {
                bool pick = pickModelOnRelease && dragging && !dragCamera && e.button == 0;
                pickModelOnRelease = false;
                if (target.HasPointerCapture(e.pointerId)) target.ReleasePointer(e.pointerId);
                dragging = false;
                if (pick)
                {
                    var track = PickSceneTrack(e.localPosition, out var owner, out _, includeRig: false);
                    if (ribbonProfile && owner != null || track is MotionTrack<AccessoryPose>) SelectViewportTrack(track, e.shiftKey, e.ctrlKey);
                }
            });
            target.RegisterCallback<PointerCaptureOutEvent>(_ => { pickModelOnRelease = false; dragging = false; EndRigHandle(); });
            target.RegisterCallback<WheelEvent>(e =>
            {
                var pose = ViewportView;
                pose.Distance = Mathf.Clamp(pose.Distance * Mathf.Exp(e.delta.y * .04f), .1f, 10000);
                NavigateViewport(pose); e.StopPropagation();
            });
        }

        bool CanDragAxes => ChannelIsEditable(selectedTrack, 0) &&
            (modelMode ? actor.selectedBone != null : selectedTrack is MotionTrack<AccessoryPose> || EditingShotView);

        void BuildAxisTools(WorkspaceNode target)
        {
            axisTools = Box(target, "axis-tools", "axis-tools");
            for (int row = 0; row < 2; row++)
            {
                bool rotate = row == 0;
                var group = Box(axisTools, rotate ? "rotate-axis" : "move-axis", "row");
                group.Add(new Label(rotate ? "回転" : "移動"));
                for (int axis = 0; axis < 3; axis++)
                {
                    int index = axis;
                    var handle = new Label("XYZ"[axis].ToString());
                    handle.AddToClassList("axis-handle"); handle.AddToClassList("axis-" + axis);
                    handle.tooltip = handle.text + "軸" + (rotate ? "回転" : "移動") + "をドラッグ";
                    group.Add(handle);
                    Vector2 start = default;
                    handle.RegisterCallback<PointerDownEvent>(e =>
                    {
                        if (e.button != 0 || !CanDragAxes) return;
                        StopPlayback(); BeginDraftGesture(); start = e.position; handle.CapturePointer(e.pointerId); e.StopPropagation();
                    });
                    handle.RegisterCallback<PointerMoveEvent>(e =>
                    {
                        if (!handle.HasPointerCapture(e.pointerId)) return;
                        Vector2 now = e.position; var delta = now - start; start = now;
                        float pixels = Mathf.Abs(delta.x) >= Mathf.Abs(delta.y) ? delta.x : -delta.y;
                        var gesture=rotate?RotationMode(e.altKey,e.ctrlKey,e.shiftKey):RotationGesture.Normal;
                        float scale=gesture==RotationGesture.Normal?(e.shiftKey?10:e.ctrlKey?.1f:1):1;
                        if(pixels!=0)DragAxis(index,rotate,pixels*scale,gesture);
                        e.StopPropagation();
                    });
                    handle.RegisterCallback<PointerCaptureOutEvent>(_ => FinishDraftGesture());
                    handle.RegisterCallback<PointerUpEvent>(e =>
                    {
                        if (handle.HasPointerCapture(e.pointerId)) handle.ReleasePointer(e.pointerId);
                        e.StopPropagation();
                    });
                }
            }
        }

        void DragAxis(int index, bool rotate, float pixels,RotationGesture gesture=RotationGesture.Normal,bool keyboard=false)
        {
            if (!CanDragAxes) return;
            float degrees=pixels * (keyboard ? .025f*Mathf.Rad2Deg : .5f);
            float distance=rotate?0:pixels*(keyboard?HeldTranslationScale():WorldPerPixel());
            Vector3 axis = Vector3.zero; axis[index] = 1;
            if (modelMode && actor.selectedBone != null)
            {
                var pose = actor.selectedBone.Track.Current;
                var editAxis=ribbonProfile?actor.selectedBone.EditingBasis*axis:axis;
                if(rotate && gesture!=RotationGesture.Normal){
                    var worldAxis=localAxes?actor.selectedBone.Joint.TransformDirection(editAxis):axis;
                    RotateParentAndBone(actor.selectedBone,Quaternion.AngleAxis(degrees,worldAxis),gesture);return;
                }
                if (rotate) pose.Rotation *= Quaternion.AngleAxis(degrees, localAxes ? editAxis : actor.selectedBone.Joint.InverseTransformDirection(axis));
                else
                {
                    var joint = actor.selectedBone.Joint;
                    var world = (localAxes ? joint.TransformDirection(editAxis) : axis) * distance;
                    pose.Position += joint.parent.InverseTransformVector(world);
                }
                PreviewBone(pose);
            }
            else if (!modelMode && selectedTrack is MotionTrack<AccessoryPose> propTrack)
            {
                var pose = propTrack.Current;
                var rotation = Quaternion.Euler(pose.Rotation);
                var parent = PropFrame(activeProp, pose, out float scale);
                var direction = localAxes ? rotation * axis : Quaternion.Inverse(parent.rotation) * axis;
                if (rotate) pose.Rotation = SignedAngles(Quaternion.AngleAxis(degrees, direction) * rotation);
                else if (pose.ScreenSpace)
                {
                    var size = ScreenFrameSize(pose.Position.z * SceneUnit);
                    pose.Position += new Vector3(direction.x * 100 / size.x, direction.y * 100 / size.y, direction.z / SceneUnit) * distance;
                }
                else pose.Position += direction * (distance / (SceneUnit * scale));
                if (!ValidPose(pose)) return;
                propTrack.Preview(pose);
                SyncControls();
                RedrawOverlay();
            }
            else if (EditingShotView)
            {
                var pose = EditingCamera.Current;
                if (rotate) pose.Angles += axis * degrees;
                else pose.Center += axis * (distance / SceneUnit);
                PreviewCameraPose(pose);
            }
        }

        float HeldTranslationScale()
        {
            Transform target=modelMode?actor.selectedBone?.Joint:selectedTrack==activeProp?.Track?activeProp?.Object.transform:null;
            float distance=target==null?Mathf.Abs(ActiveView.Distance)*SceneUnit:Vector3.Distance(previewCamera.transform.position,target.position);
            return distance*.0025f;
        }

        float WorldPerPixel()
        {
            float height = previewCamera.orthographic ? previewCamera.orthographicSize :
                Mathf.Abs(ViewportView.Distance * SceneUnit) * Mathf.Tan(previewCamera.fieldOfView * Mathf.Deg2Rad * .5f);
            return 2 * height / Mathf.Max(1, TraceSceneArea(viewport.contentRect).height);
        }

        void DragBone(Vector2 delta,RotationGesture gesture=RotationGesture.Normal)
        {
            var pose = actor.selectedBone.Track.Current;
            var joint = actor.selectedBone.Joint;
            if(boneTool==BoneTool.Rotate){
                var turn=Quaternion.Euler(-delta.y*.5f,delta.x*.5f,0);
                if(gesture!=RotationGesture.Normal){
                    RotateParentAndBone(actor.selectedBone,joint.rotation*turn*Quaternion.Inverse(joint.rotation),gesture);return;
                }
                pose.Rotation*=turn;
            }
            else
            {
                Vector3 offset = (previewCamera.transform.right * delta.x - previewCamera.transform.up * delta.y) * WorldPerPixel();
                pose.Position += joint.parent.InverseTransformVector(offset);
            }
            PreviewBone(pose);
        }

        bool ProjectJoint(Transform joint, out Vector2 point)
        {
            var v = previewCamera.WorldToViewportPoint(joint.position);
            point = ProjectInScene(v);
            return v.z > previewCamera.nearClipPlane && v.x >= 0 && v.x <= 1 && v.y >= 0 && v.y <= 1;
        }

        BoneBinding PickBone(Vector2 point)
        {
            if (actor.avatar == null || !actor.avatar.activeSelf || playing) return null;
            BoneBinding hit = null;
            float closest = 10 * 10;
            foreach (var boneBinding in actor.bones)
            {
                if (hiddenBoneMarkers.Contains(boneBinding.Track) || !ProjectJoint(boneBinding.Joint, out var projected)) continue;
                float d = (projected - point).sqrMagnitude;
                if (d < closest) { closest = d; hit = boneBinding; }
            }
            return hit;
        }

        void RedrawOverlay()
        {
            orientationAxes?.MarkDirtyRepaint();
            overlay?.MarkDirtyRepaint();
            axisTools?.EnableInClassList("hidden", playing || !CanDragAxes);
        }

        JObject ProjectRig()
        {
            var bodies = new JArray();
            var joints = new JArray();
            var rig = new JObject { ["type"] = "rig", ["bodies"] = bodies, ["joints"] = joints };
            if (previewCamera != null && ShowPropHandles) ProjectRigHandles(rig);
            if (actor.avatar == null || !actor.avatar.activeSelf || previewCamera == null) return rig;
            ProjectPhysicsBodies(bodies);
            if (!modelMode || playing) return rig;
            if (ribbonProfile && boneTool != BoneTool.Select || showHandles && boneTool == BoneTool.Move) ProjectRigHandles(rig);
            if (ribbonProfile && !showMarkers) return rig;
            HashSet<BoneBinding> dynamicBones=null, ikHandles=null;
            if(showBodies && actor.dynamicLinks.Count>0){
                dynamicBones=new HashSet<BoneBinding>();
                foreach(var link in actor.dynamicLinks)dynamicBones.Add(link.Bone);
            }
            if(actor.ikChains.Count>0){
                ikHandles=new HashSet<BoneBinding>();
                foreach(var chain in actor.ikChains)ikHandles.Add(chain.Handle);
            }
            foreach (var binding in actor.bones)
            {
                if (hiddenBoneMarkers.Contains(binding.Track) || !ProjectJoint(binding.Joint, out var point)) continue;
                bool selected = actor.selectedBone == binding || boneSelection.Contains(binding);
                string role = dynamicBones?.Contains(binding) == true ? "dynamic" :
                    ikHandles?.Contains(binding) == true && !selected ? "ik" : selected ? "selected" : "bone";
                var joint = new JArray(point.x, point.y, selected, role);
                if (binding.Joint.parent != actor.avatar.transform && ProjectJoint(binding.Joint.parent, out var parent))
                { joint.Add(parent.x); joint.Add(parent.y); }
                joints.Add(joint);
            }
            return rig;
        }
    }
}
