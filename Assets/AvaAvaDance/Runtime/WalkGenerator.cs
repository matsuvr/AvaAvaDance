using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Ava.Extensions;
using AvaAvaDance.Bindings;
using AvaAvaDance.Gait;
using UnityEngine;
using Stopwatch = System.Diagnostics.Stopwatch;

namespace AvaAvaDance
{
    public sealed partial class DanceApp
    {
        bool CanGenerateWalk() => modelMode && actor?.avatar != null && actor.hipsHeight > 1e-5f &&
            actor.humanBones != null &&
            actor.humanBones.ContainsKey(HumanBodyBones.Hips) &&
            actor.humanBones.ContainsKey(HumanBodyBones.LeftUpperLeg) &&
            actor.humanBones.ContainsKey(HumanBodyBones.LeftLowerLeg) &&
            actor.humanBones.ContainsKey(HumanBodyBones.LeftFoot) &&
            actor.humanBones.ContainsKey(HumanBodyBones.RightUpperLeg) &&
            actor.humanBones.ContainsKey(HumanBodyBones.RightLowerLeg) &&
            actor.humanBones.ContainsKey(HumanBodyBones.RightFoot);

        string WalkGeneratorTitle => AnimationLabel("歩行モーションを生成", "Generate walk motion");

        void ShowWalkGenerator()
        {
            if (!CanGenerateWalk()) return;
            var gap = MotionGap(actor, frame);
            if (gap.HasValue)
            {
                ShowWalkGenerator(gap.Value.first, gap.Value.last, true);
                return;
            }
            if (rangeSelected)
            {
                var range = FootPlantRange(frame);
                if (range.last > range.first)
                {
                    ShowWalkGenerator(range.first, range.last, false);
                    return;
                }
            }
            int last = Math.Min(MaxFrame, frame + 4 * TimelineFps - 1);
            ShowWalkGenerator(frame, Math.Max(frame + 1, last), false);
        }

        void ShowWalkGenerator(int firstBoundary, int lastBoundary, bool isGap)
        {
            if (!CanGenerateWalk()) return;
            new WalkGeneratorDialog(this, firstBoundary, lastBoundary, isGap);
        }

        /// <summary>Retargets a solved GaitCycle onto a selected Humanoid avatar with floor contact and IK handles.</summary>
        sealed class WalkRig
        {
            readonly struct MappedBone
            {
                internal readonly BoneBinding Binding;
                internal readonly int GaitJoint;
                internal readonly Quaternion BindToGaitWorld;

                internal MappedBone(BoneBinding binding, int gaitJoint, Quaternion bindToGaitWorld)
                {
                    Binding = binding;
                    GaitJoint = gaitJoint;
                    BindToGaitWorld = bindToGaitWorld;
                }
            }

            readonly DanceApp app;
            readonly Actor owner;
            readonly Transform root;
            readonly Transform[] sampledTransforms;
            readonly (Vector3 Position, Quaternion Rotation)[] transformState;
            readonly BonePose[] draft;
            readonly MappedBone[] mapped;
            readonly BoneBinding[] edited;
            readonly LimbIK[] handles;
            readonly Quaternion facing;
            readonly Vector3 origin;
            readonly float floor;
            readonly float hipsToThighY;
            readonly Vector3 leftSoleLocal, rightSoleLocal;
            readonly Transform leftFoot, rightFoot, leftToes, rightToes;

            internal readonly MotionTrack[] Tracks;
            internal readonly double MeasuredHeightCm;
            internal readonly double MeasuredLegCm;
            internal readonly double MeasuredUpperRatio;
            internal readonly double MeasuredHipWidthCm;
            internal readonly double MeasuredShoulderWidthCm;
            internal readonly double MeasuredAnkleHeightCm;
            internal readonly double MeasuredBallLengthCm;

            internal WalkRig(DanceApp app, Actor owner, int anchorFrame, int endAnchorFrame)
            {
                this.app = app;
                this.owner = owner;
                root = owner.avatar.transform;
                sampledTransforms = owner.bones.Select(b => b.Joint).Prepend(root).Distinct().ToArray();
                transformState = new (Vector3, Quaternion)[sampledTransforms.Length];
                draft = new BonePose[owner.bones.Count];

                var bindings = owner.bones.ToDictionary(b => b.Joint);
                var rest = owner.bindPositions;
                var inverseForward = Quaternion.Inverse(owner.humanForward);
                var localFacing = Quaternion.identity;
                if (owner.humanBones.TryGetValue(HumanBodyBones.LeftUpperArm, out var leftArm) &&
                    owner.humanBones.TryGetValue(HumanBodyBones.RightUpperArm, out var rightArm))
                {
                    var direction = Vector3.Cross(rest[rightArm] - rest[leftArm], Vector3.up);
                    if (direction.sqrMagnitude > 1e-8f) localFacing = Quaternion.LookRotation(direction);
                }
                var toModelSpace = Quaternion.Inverse(localFacing);

                Vector3 ModelPos(HumanBodyBones role) => toModelSpace * rest[owner.humanBones[role]];
                bool TryModelPos(HumanBodyBones role, out Vector3 p)
                {
                    if (owner.humanBones.TryGetValue(role, out var j) && rest.TryGetValue(j, out var raw))
                    {
                        p = toModelSpace * raw;
                        return true;
                    }
                    p = default;
                    return false;
                }

                float scaleToCm = Math.Max(1e-4f, root.lossyScale.y) * 100f;
                var lHip = ModelPos(HumanBodyBones.LeftUpperLeg);
                var lKnee = ModelPos(HumanBodyBones.LeftLowerLeg);
                var lFoot = ModelPos(HumanBodyBones.LeftFoot);
                var rHip = ModelPos(HumanBodyBones.RightUpperLeg);
                var rKnee = ModelPos(HumanBodyBones.RightLowerLeg);
                var rFoot = ModelPos(HumanBodyBones.RightFoot);
                var hipsPos = ModelPos(HumanBodyBones.Hips);

                float thighLen = 0.5f * (Vector3.Distance(lHip, lKnee) + Vector3.Distance(rHip, rKnee));
                float shinLen = 0.5f * (Vector3.Distance(lKnee, lFoot) + Vector3.Distance(rKnee, rFoot));
                MeasuredLegCm = (thighLen + shinLen) * scaleToCm;
                MeasuredUpperRatio = (thighLen + shinLen) > 1e-5f ? thighLen / (thighLen + shinLen) : 0.515;
                MeasuredHipWidthCm = Vector3.Distance(lHip, rHip) * scaleToCm;
                MeasuredShoulderWidthCm = TryModelPos(HumanBodyBones.LeftUpperArm, out var lShoulder) &&
                    TryModelPos(HumanBodyBones.RightUpperArm, out var rShoulder)
                    ? Vector3.Distance(lShoulder, rShoulder) * scaleToCm
                    : 0.0;

                leftFoot = owner.humanBones[HumanBodyBones.LeftFoot];
                rightFoot = owner.humanBones[HumanBodyBones.RightFoot];
                owner.humanBones.TryGetValue(HumanBodyBones.LeftToes, out leftToes);
                owner.humanBones.TryGetValue(HumanBodyBones.RightToes, out rightToes);
                leftSoleLocal = MeasureSoleLocal(owner, leftFoot, "left");
                rightSoleLocal = MeasureSoleLocal(owner, rightFoot, "right");

                float soleRestY = EstimateRestSoleY(owner, rest, lFoot, rFoot);
                MeasuredAnkleHeightCm = Math.Max(0.0, (0.5f * (lFoot.y + rFoot.y) - soleRestY) * scaleToCm);
                MeasuredBallLengthCm = TryModelPos(HumanBodyBones.LeftToes, out var lToe) &&
                    TryModelPos(HumanBodyBones.RightToes, out var rToe)
                    ? 0.5f * (new Vector2(lToe.x - lFoot.x, lToe.z - lFoot.z).magnitude +
                        new Vector2(rToe.x - rFoot.x, rToe.z - rFoot.z).magnitude) * scaleToCm
                    : 0.0;
                MeasuredHeightCm = EstimateRestHeightCm(owner, rest, soleRestY, scaleToCm);
                hipsToThighY = (hipsPos.y - 0.5f * (lHip.y + rHip.y)) * root.lossyScale.y;

                bool hasChest = owner.humanBones.ContainsKey(HumanBodyBones.Chest);
                bool hasUpperChest = owner.humanBones.ContainsKey(HumanBodyBones.UpperChest);
                var roleMap = new (HumanBodyBones Role, int Gait, HumanBodyBones? Child, Vector3? GaitRestDir)[]
                {
                    (HumanBodyBones.Hips, GaitJoints.Hips, null, null),
                    (HumanBodyBones.Spine, hasUpperChest ? GaitJoints.L3 : hasChest ? GaitJoints.L2 : GaitJoints.Chest,
                        hasChest ? HumanBodyBones.Chest : HumanBodyBones.Neck, Vector3.up),
                    (HumanBodyBones.Chest, hasUpperChest ? GaitJoints.LowerChest : GaitJoints.Chest,
                        hasUpperChest ? HumanBodyBones.UpperChest : HumanBodyBones.Neck, Vector3.up),
                    (HumanBodyBones.UpperChest, GaitJoints.Chest, HumanBodyBones.Neck, Vector3.up),
                    (HumanBodyBones.Neck, GaitJoints.Neck, HumanBodyBones.Head, Vector3.up),
                    (HumanBodyBones.Head, GaitJoints.Head, null, null),
                    (HumanBodyBones.LeftShoulder, GaitJoints.ClavicleL, null, null),
                    (HumanBodyBones.LeftUpperArm, GaitJoints.UpperArmL, HumanBodyBones.LeftLowerArm, Vector3.down),
                    (HumanBodyBones.LeftLowerArm, GaitJoints.ForearmL, HumanBodyBones.LeftHand, Vector3.down),
                    (HumanBodyBones.LeftHand, GaitJoints.HandL, null, null),
                    (HumanBodyBones.RightShoulder, GaitJoints.ClavicleR, null, null),
                    (HumanBodyBones.RightUpperArm, GaitJoints.UpperArmR, HumanBodyBones.RightLowerArm, Vector3.down),
                    (HumanBodyBones.RightLowerArm, GaitJoints.ForearmR, HumanBodyBones.RightHand, Vector3.down),
                    (HumanBodyBones.RightHand, GaitJoints.HandR, null, null),
                    (HumanBodyBones.LeftUpperLeg, GaitJoints.ThighL, HumanBodyBones.LeftLowerLeg, Vector3.down),
                    (HumanBodyBones.LeftLowerLeg, GaitJoints.ShinL, HumanBodyBones.LeftFoot, Vector3.down),
                    (HumanBodyBones.LeftFoot, GaitJoints.FootL, null, null),
                    (HumanBodyBones.LeftToes, GaitJoints.ToeL, null, null),
                    (HumanBodyBones.RightUpperLeg, GaitJoints.ThighR, HumanBodyBones.RightLowerLeg, Vector3.down),
                    (HumanBodyBones.RightLowerLeg, GaitJoints.ShinR, HumanBodyBones.RightFoot, Vector3.down),
                    (HumanBodyBones.RightFoot, GaitJoints.FootR, null, null),
                    (HumanBodyBones.RightToes, GaitJoints.ToeR, null, null)
                };

                var aligns = new Dictionary<HumanBodyBones, Quaternion>();
                var list = new List<MappedBone>(roleMap.Length);
                foreach (var entry in roleMap)
                {
                    if (!owner.humanBones.TryGetValue(entry.Role, out var joint) || !bindings.TryGetValue(joint, out var binding))
                        continue;
                    var align = Quaternion.identity;
                    if (entry.GaitRestDir.HasValue && entry.Child.HasValue &&
                        TryModelPos(entry.Role, out var from) && TryModelPos(entry.Child.Value, out var to))
                    {
                        var dir = to - from;
                        if (dir.sqrMagnitude > 1e-8f)
                            align = Quaternion.FromToRotation(dir.normalized, entry.GaitRestDir.Value);
                    }
                    else if (entry.Role == HumanBodyBones.LeftHand && aligns.TryGetValue(HumanBodyBones.LeftLowerArm, out var leftHandAlign))
                    {
                        align = leftHandAlign;
                    }
                    else if (entry.Role == HumanBodyBones.RightHand && aligns.TryGetValue(HumanBodyBones.RightLowerArm, out var rightHandAlign))
                    {
                        align = rightHandAlign;
                    }
                    aligns[entry.Role] = align;
                    var bindBasis = inverseForward * owner.bindPose[joint].WorldBasis;
                    list.Add(new MappedBone(binding, entry.Gait, (align * bindBasis).normalized));
                }

                mapped = list.OrderBy(item => Depth(item.Binding.Joint)).ToArray();
                if (mapped.Length == 0 || !mapped.Any(item => item.GaitJoint == GaitJoints.Hips))
                    throw new InvalidOperationException("Humanoid hips are unavailable.");

                var drivenJoints = mapped.Select(item => item.Binding.Joint).ToHashSet();
                handles = owner.ikChains.Where(chain => drivenJoints.Contains(chain.Tip)).ToArray();
                edited = mapped.Select(item => item.Binding).Concat(handles.Select(chain => chain.Handle)).ToArray();
                Tracks = edited.Select(b => (MotionTrack)b.Track).ToArray();

                var observedFacing = Quaternion.Euler(owner.placementAngles) * owner.humanForward;
                Vector3 observedOrigin = default;
                float lowest = float.PositiveInfinity;
                void Observe(int at, bool captureHeading)
                {
                    app.SolveIK(owner.modelSwitch?.Sample(at));
                    if (captureHeading)
                    {
                        var hips = owner.humanBones[HumanBodyBones.Hips];
                        observedOrigin = hips.position;
                        var bindForward = Quaternion.Inverse(owner.bindPose[hips].WorldBasis) * owner.humanForward * Vector3.forward;
                        var heading = Vector3.ProjectOnPlane(HumanoidBindRotation.RotationBasis(hips) * bindForward, Vector3.up);
                        if (heading.sqrMagnitude > 1e-8f) observedFacing = Quaternion.LookRotation(heading);
                    }
                    lowest = Mathf.Min(lowest, leftFoot.TransformPoint(leftSoleLocal).y, rightFoot.TransformPoint(rightSoleLocal).y);
                }

                At(anchorFrame, () => Observe(anchorFrame, true));
                if (endAnchorFrame != anchorFrame) At(endAnchorFrame, () => Observe(endAnchorFrame, false));
                facing = observedFacing;
                float heightWorld = owner.hipsHeight * owner.placementScale;
                float sceneFloor = app.shadowFloor == null ? owner.placementPosition.y : app.shadowFloor.transform.position.y;
                floor = float.IsFinite(lowest) && Mathf.Abs(lowest - sceneFloor) > heightWorld * 0.08f ? lowest : sceneFloor;
                origin = new Vector3(observedOrigin.x, floor, observedOrigin.z);
            }

            static int Depth(Transform joint)
            {
                int depth = 0;
                for (; joint != null; joint = joint.parent) depth++;
                return depth;
            }

            static Vector3 MeasureSoleLocal(Actor owner, Transform foot, string side)
            {
                var rig = owner.rigProfile;
                if (rig != null && owner.rigJointIndices.TryGetValue(foot, out int jointIndex))
                {
                    var footJoint = rig.joints[jointIndex];
                    var point = rig.Find(side + "Sole") ?? rig.Find(side + "Toes");
                    Vector3 Pos(RigJoint j) => new Vector3((float)j.x, (float)j.y, (float)j.z);
                    var rest = Matrix4x4.TRS(Pos(footJoint), new Quaternion(footJoint.qx, footJoint.qy, footJoint.qz, footJoint.qw),
                        new Vector3(footJoint.scaleX, footJoint.scaleY, footJoint.scaleZ));
                    var sole = point == null ? new Vector3((float)footJoint.x, (float)rig.joints[0].y, (float)footJoint.z) : Pos(point);
                    return rest.inverse.MultiplyPoint3x4(sole);
                }
                return Vector3.zero;
            }

            static float EstimateRestSoleY(Actor owner, Dictionary<Transform, Vector3> rest, Vector3 lFoot, Vector3 rFoot)
            {
                var rig = owner.rigProfile;
                if (rig != null && rig.joints != null && rig.joints.Length > 0)
                {
                    float rigScale = Math.Max(1e-4f, rig.joints[0].scaleY);
                    var left = rig.Find("leftSole");
                    var right = rig.Find("rightSole");
                    if (left != null && right != null)
                        return (0.5f * ((float)left.y + (float)right.y) - (float)rig.joints[0].y) / rigScale;
                    if (left != null) return ((float)left.y - (float)rig.joints[0].y) / rigScale;
                    if (right != null) return ((float)right.y - (float)rig.joints[0].y) / rigScale;
                }
                float minY = Math.Min(lFoot.y, rFoot.y);
                if (owner.humanBones.TryGetValue(HumanBodyBones.LeftToes, out var lt) && rest.TryGetValue(lt, out var ltp))
                    minY = Math.Min(minY, ltp.y);
                if (owner.humanBones.TryGetValue(HumanBodyBones.RightToes, out var rt) && rest.TryGetValue(rt, out var rtp))
                    minY = Math.Min(minY, rtp.y);
                return Math.Min(0f, minY);
            }

            static double EstimateRestHeightCm(Actor owner, Dictionary<Transform, Vector3> rest, float soleRestY, float scaleToCm)
            {
                var rig = owner.rigProfile;
                if (rig != null && rig.joints != null && rig.joints.Length > 0)
                {
                    var headTop = rig.Find("headTop", "頭頂実体", "頭頂");
                    if (headTop != null)
                    {
                        float rigScale = Math.Max(1e-4f, rig.joints[0].scaleY);
                        float headLocalY = ((float)headTop.y - (float)rig.joints[0].y) / rigScale;
                        return Math.Max(0.0, (headLocalY - soleRestY) * scaleToCm);
                    }
                }
                if (owner.humanBones.TryGetValue(HumanBodyBones.Head, out var head) && rest.TryGetValue(head, out var hp))
                {
                    float crown = owner.humanBones.TryGetValue(HumanBodyBones.Neck, out var neck) && rest.TryGetValue(neck, out var np)
                        ? Math.Max(0.05f, (hp.y - np.y) * 1.8f)
                        : (hp.y - soleRestY) * 0.14f;
                    return Math.Max(0.0, (hp.y + crown - soleRestY) * scaleToCm);
                }
                return 0.0;
            }

            internal GaitParams BuildParams(GaitPace pace, double strideScale) =>
                GaitParams.FromAvatarBody(
                    MeasuredHeightCm,
                    MeasuredLegCm,
                    MeasuredUpperRatio,
                    MeasuredHipWidthCm,
                    MeasuredShoulderWidthCm,
                    MeasuredAnkleHeightCm,
                    MeasuredBallLengthCm,
                    pace,
                    strideScale);

            internal SortedDictionary<int, LayerKey>[] CreateCurves() =>
                Tracks.Select(_ => new SortedDictionary<int, LayerKey>()).ToArray();

            internal LayerKey[] SampleKeys(int at)
            {
                var keys = new LayerKey[edited.Length];
                for (int i = 0; i < keys.Length; i++)
                {
                    keys[i] = LayerKey.From(edited[i].Track.Sample(at));
                    keys[i].frame = at;
                }
                return keys;
            }

            internal float CalibrateSoleBias(int sourceFrame, GaitCycle cycle, float positionScale)
            {
                var sample = default(GaitSamplePose);
                cycle.SampleAt(cycle.PeriodSeconds * 0.25, true, ref sample);
                var startSample = default(GaitSamplePose);
                cycle.SampleAt(0.0, true, ref startSample);
                float bias = 0f;
                At(sourceFrame, () =>
                {
                    ApplyWorldPose(sample, startSample.RootMeters, positionScale, 0f);
                    float leftY = leftFoot.TransformPoint(leftSoleLocal).y;
                    if (leftToes != null) leftY = Mathf.Min(leftY, leftToes.position.y);
                    bias = floor - leftY;
                });
                return float.IsFinite(bias) ? bias : 0f;
            }

            internal LayerKey[] ToKeys(int sourceFrame, int targetFrame, GaitSamplePose sample, (float X, float Y, float Z) startRoot, float positionScale, float soleBiasY)
            {
                var keys = new LayerKey[edited.Length];
                Array.Fill(keys, LayerKey.Identity);
                At(sourceFrame, () =>
                {
                    var hips = owner.humanBones[HumanBodyBones.Hips];
                    var originalPosition = hips.localPosition;
                    var originalRotation = hips.localRotation;
                    app.ApplyPelvisControls();
                    var pelvisOffset = hips.localPosition - originalPosition;
                    var pelvisRotation = hips.localRotation * Quaternion.Inverse(originalRotation);
                    var state = owner.modelSwitch?.Sample(sourceFrame) ?? default;

                    ApplyWorldPose(sample, startRoot, positionScale, soleBiasY);

                    for (int i = 0; i < mapped.Length; i++)
                    {
                        var bone = mapped[i].Binding;
                        var current = bone.Track.Current;
                        var localRotation = bone.Joint.localRotation;
                        if (mapped[i].GaitJoint == GaitJoints.Hips)
                        {
                            localRotation = Quaternion.Inverse(pelvisRotation) * localRotation;
                            keys[i].position = bone.Joint.localPosition - originalPosition - pelvisOffset;
                        }
                        keys[i].rotation = (Quaternion.Inverse(bone.RestRotation * current.Rotation) * localRotation).normalized;
                    }
                    foreach (var chain in handles)
                    {
                        if (!state.Enabled(chain.Handle.Track.Name)) continue;
                        var handle = chain.Handle.Joint;
                        int index = Array.IndexOf(edited, chain.Handle);
                        keys[index].position = handle.parent.InverseTransformPoint(chain.Tip.position) - handle.localPosition;
                        keys[index].rotation = (Quaternion.Inverse(handle.rotation) * chain.Tip.rotation).normalized;
                        handle.SetPositionAndRotation(chain.Tip.position, chain.Tip.rotation);
                    }
                    for (int i = 0; i < keys.Length; i++)
                    {
                        var composed = LayerKey.From(edited[i].Track.Current);
                        composed.Append(keys[i], 1);
                        composed.frame = targetFrame;
                        composed.curves = null;
                        keys[i] = composed;
                    }
                });
                return keys;
            }

            internal void RenderPreview(int at, LayerKey[] pose)
            {
                app.RenderMotionScene(at, () =>
                {
                    for (int i = 0; i < edited.Length; i++)
                    {
                        var track = edited[i].Track;
                        track.Preview((BonePose)pose[i].Into(track.Current));
                    }
                });
            }

            void ApplyWorldPose(GaitSamplePose sample, (float X, float Y, float Z) startRoot, float positionScale, float soleBiasY)
            {
                var hips = owner.humanBones[HumanBodyBones.Hips];
                var relRoot = new Vector3(
                    (sample.RootMeters.X - startRoot.X) * positionScale,
                    sample.RootMeters.Y * positionScale + hipsToThighY + soleBiasY,
                    (sample.RootMeters.Z - startRoot.Z) * positionScale);
                hips.position = origin + facing * relRoot;

                for (int i = 0; i < mapped.Length; i++)
                {
                    var item = mapped[i];
                    var q = sample.WorldRotations[item.GaitJoint];
                    var gaitRot = new Quaternion(q.X, q.Y, q.Z, q.W);
                    var desired = facing * gaitRot * item.BindToGaitWorld;
                    var joint = item.Binding.Joint;
                    joint.rotation = desired * Quaternion.Inverse(HumanoidBindRotation.RotationBasis(joint)) * joint.rotation;
                }
            }

            void At(int at, Action evaluate)
            {
                for (int i = 0; i < sampledTransforms.Length; i++)
                    transformState[i] = (sampledTransforms[i].localPosition, sampledTransforms[i].localRotation);
                for (int i = 0; i < draft.Length; i++) draft[i] = owner.bones[i].Track.Current;
                try
                {
                    foreach (var bone in owner.bones) bone.Track.Seek(at);
                    evaluate();
                }
                finally
                {
                    for (int i = 0; i < draft.Length; i++) owner.bones[i].Track.Preview(draft[i]);
                    for (int i = 0; i < sampledTransforms.Length; i++)
                    {
                        var state = transformState[i];
                        sampledTransforms[i].localPosition = state.Position;
                        sampledTransforms[i].localRotation = state.Rotation;
                    }
                }
            }
        }

        sealed class WalkGeneratorDialog
        {
            readonly DanceApp app;
            readonly Actor owner;
            readonly long document;
            readonly Matrix4x4 placement;
            readonly (MotionTrack Track, long Revision)[] revisions;
            readonly bool hasGap;
            readonly int gapStart, gapEnd;
            readonly WorkspaceNode dialog;
            readonly IntegerField first, last;
            readonly Label durationLabel, info;
            readonly DropdownField pace, mode;
            readonly Slider stride;
            readonly Toggle inPlace, blend;
            readonly Button apply;

            CancellationTokenSource cancellation;
            int version;
            WalkRig rig;
            LayerKey[][] poses;
            int[] fitAnchors = Array.Empty<int>();
            int builtStart, builtEnd;
            MotionPlacement builtPlacement;
            double previewStarted;

            string Text(string ja, string en) => app.AnimationLabel(ja, en);

            bool Current() => app.modal == dialog && dialog.panel != null && app.CanGenerateWalk() &&
                app.actor == owner && app.documentGeneration == document &&
                owner.rigToScene == placement && owner.modelTracks.Count == revisions.Length &&
                revisions.All(item => item.Track.Revision == item.Revision);

            internal WalkGeneratorDialog(DanceApp app, int firstBoundary, int lastBoundary, bool isGap)
            {
                this.app = app;
                owner = app.actor;
                document = app.documentGeneration;
                placement = owner.rigToScene;
                revisions = owner.modelTracks.Select(track => (track, track.Revision)).ToArray();
                hasGap = isGap && firstBoundary >= 0 && lastBoundary <= MaxFrame && lastBoundary - firstBoundary > 1;
                gapStart = firstBoundary;
                gapEnd = lastBoundary;

                int initialFirst = hasGap ? gapStart + 1 : Mathf.Clamp(firstBoundary, 0, MaxFrame - 1);
                int initialLast = hasGap ? gapEnd - 1 : Mathf.Clamp(lastBoundary, initialFirst + 1, MaxFrame);

                dialog = app.ShowDialog(app.WalkGeneratorTitle, out var body);
                dialog.AddToClassList("walk-generator-dialog");

                first = new IntegerField(Text("開始フレーム", "First frame")) { name = "walk-first", value = initialFirst, isDelayed = true };
                last = new IntegerField(Text("終了フレーム", "Last frame")) { name = "walk-last", value = initialLast, isDelayed = true };
                durationLabel = new Label { name = "walk-duration" };
                pace = new DropdownField(Text("歩き方", "Walking pace"), new List<string> {
                    Text("ゆっくり", "Slow"),
                    Text("ふつう", "Normal"),
                    Text("早歩き", "Brisk")
                }, 1) { name = "walk-pace" };
                stride = new Slider(Text("歩幅", "Stride length"), 0.70f, 1.25f) { name = "walk-stride", value = 1.0f, showInputField = true };
                inPlace = new Toggle(Text("その場で歩く（前進しない）", "Walk in place")) { name = "walk-in-place", value = false };

                body.Add(first);
                body.Add(last);
                body.Add(durationLabel);
                body.Add(pace);
                body.Add(stride);
                body.Add(inPlace);

                mode = app.MotionPlacementField(body, "walk-placement", hasGap, hasGap);
                if (!hasGap) mode.index = (int)MotionPlacement.Overwrite;
                blend = new Toggle(Text("前後の姿勢となじませる", "Blend with boundary poses")) { name = "walk-blend", value = true };
                if (hasGap) body.Add(blend);
                info = new Label { name = "walk-status" };
                body.Add(info);

                var actions = Box(body, "walk-actions", "row");
                apply = Action(actions, "", true, Apply);
                apply.name = "walk-apply";
                apply.SetEnabled(false);
                Action(actions, Text("キャンセル", "Cancel"), true, app.CloseDialog).name = "walk-cancel";
                dialog.userData = (Action)app.CloseDialog;

                first.RegisterValueChangedCallback(_ => TriggerRebuild());
                last.RegisterValueChangedCallback(_ => TriggerRebuild());
                pace.RegisterValueChangedCallback(_ => TriggerRebuild());
                stride.RegisterValueChangedCallback(_ => TriggerRebuild());
                inPlace.RegisterValueChangedCallback(_ => TriggerRebuild());
                blend.RegisterValueChangedCallback(_ => TriggerRebuild());
                mode.RegisterValueChangedCallback(_ =>
                {
                    if (PlacementOf(mode) == MotionPlacement.FitGap && hasGap)
                    {
                        first.SetValueWithoutNotify(gapStart + 1);
                        last.SetValueWithoutNotify(gapEnd - 1);
                    }
                    SyncControls();
                    TriggerRebuild();
                });
                dialog.RegisterCallback<DetachFromPanelEvent>(_ =>
                {
                    ++version;
                    CancelWork();
                    if (app.renderMotionPreview == Render) app.renderMotionPreview = null;
                });

                SyncControls();
                TriggerRebuild();
            }

            void SyncControls()
            {
                bool fitGap = PlacementOf(mode) == MotionPlacement.FitGap;
                blend.SetEnabled(fitGap);
                int frames = Math.Max(0, last.value - first.value + 1);
                durationLabel.text = Text(
                    $"{frames} フレーム（{frames / (float)TimelineFps:0.00} 秒）",
                    $"{frames} frames ({frames / (float)TimelineFps:0.00} s)");
                apply.text = fitGap ? Text("区間に適用", "Apply to gap") : mode.value;
                apply.tooltip = apply.text;
            }

            void CancelWork()
            {
                cancellation?.Cancel();
                cancellation?.Dispose();
                cancellation = null;
            }

            void TriggerRebuild()
            {
                SyncControls();
                app.RunProjectAction(RebuildAsync());
            }

            async Task RebuildAsync()
            {
                int myVersion = ++version;
                CancelWork();
                if (app.renderMotionPreview == Render) app.renderMotionPreview = null;
                poses = null;
                rig = null;
                apply.SetEnabled(false);

                if (!Current()) { TargetChanged(); return; }
                int start = first.value;
                int end = last.value;
                var selectedPlacement = PlacementOf(mode);
                bool fitGap = selectedPlacement == MotionPlacement.FitGap;
                if (start < 0 || end > MaxFrame || end < start)
                {
                    info.text = Text("有効な開始・終了フレームを指定してください。", "Enter a valid first and last frame.");
                    return;
                }
                int frames = end - start + 1;
                if (fitGap && (start <= gapStart || end >= gapEnd))
                {
                    info.text = Text($"生成範囲を {gapStart + 1}～{gapEnd - 1} F に収めてください。",
                        $"Keep the generated motion within frames {gapStart + 1}–{gapEnd - 1}.");
                    return;
                }

                var cts = new CancellationTokenSource();
                cancellation = cts;
                var token = cts.Token;
                bool StillValid() => !token.IsCancellationRequested && myVersion == version && Current();

                info.text = Text("歩行モーションを計算中…", "Generating walk motion…");
                WalkRig nextRig;
                GaitParams gaitParams;
                try
                {
                    int leftBoundary = fitGap ? Math.Max(0, start - 1) : start;
                    int rightBoundary = fitGap ? end + 1 : leftBoundary;
                    nextRig = new WalkRig(app, owner, leftBoundary, rightBoundary);
                    if ((long)frames * nextRig.Tracks.Length > MaxBakeKeys)
                    {
                        info.text = Text("区間が長すぎます。もう少し短い範囲を指定してください。",
                            "The frame range is too long. Choose a shorter range.");
                        return;
                    }
                    gaitParams = nextRig.BuildParams((GaitPace)pace.index, stride.value);
                }
                catch (Exception ex)
                {
                    info.text = ex.Message;
                    return;
                }

                GaitCycle cycle;
                try
                {
                    cycle = await Task.Run(() => GaitSolver.Solve(gaitParams), token);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
                catch (Exception ex)
                {
                    if (StillValid()) info.text = Text("歩行モーションの計算に失敗しました。", "Failed to compute walk motion.") + "\n" + ex.Message;
                    return;
                }
                if (!StillValid()) return;

                try
                {
                    float positionScale = gaitParams.Leg > 1e-4 ? (float)(nextRig.MeasuredLegCm / gaitParams.Leg) : 1f;
                    int anchorSource = selectedPlacement == MotionPlacement.Insert ? start : Math.Max(0, start - 1);
                    float soleBiasY = nextRig.CalibrateSoleBias(anchorSource, cycle, positionScale);
                    var startSample = default(GaitSamplePose);
                    cycle.SampleAt(0.0, inPlace.value, ref startSample);

                    int[] anchors = Array.Empty<int>();
                    LayerKey[][] boundaryPoses = null;
                    if (fitGap)
                    {
                        anchors = app.InbetweenAnchors(owner, start - 1, end + 1, true);
                        boundaryPoses = anchors.Select(nextRig.SampleKeys).ToArray();
                    }

                    var generated = new LayerKey[frames][];
                    var sample = default(GaitSamplePose);
                    var clock = Stopwatch.StartNew();
                    int segment = 0;
                    for (int f = 0; f < frames; f++)
                    {
                        if (!StillValid()) return;
                        int at = start + f;
                        if (fitGap)
                        {
                            while (segment + 1 < anchors.Length - 1 && at > anchors[segment + 1]) segment++;
                            if (at == anchors[segment + 1])
                            {
                                generated[f] = boundaryPoses[segment + 1];
                                continue;
                            }
                        }

                        cycle.SampleAt(f / (double)TimelineFps, inPlace.value, ref sample);
                        int source = selectedPlacement == MotionPlacement.Insert ? start : at;
                        var keys = nextRig.ToKeys(source, at, sample, startSample.RootMeters, positionScale, soleBiasY);

                        if (fitGap && blend.value)
                        {
                            int left = anchors[segment];
                            int right = anchors[segment + 1];
                            float mix = (float)(at - left) / Math.Max(1, right - left);
                            float weight = Mathf.SmoothStep(0f, 1f, Mathf.Min(at - left, right - at) / 6f);
                            if (weight < 1f)
                            {
                                for (int i = 0; i < keys.Length; i++)
                                {
                                    var from = boundaryPoses[segment][i];
                                    var to = boundaryPoses[segment + 1][i];
                                    keys[i].position = Vector3.Lerp(Vector3.Lerp(from.position, to.position, mix), keys[i].position, weight);
                                    keys[i].rotation = Quaternion.Slerp(Quaternion.Slerp(from.rotation, to.rotation, mix), keys[i].rotation, weight);
                                }
                            }
                        }
                        generated[f] = keys;
                        if (clock.ElapsedMilliseconds >= 8)
                        {
                            await Task.Yield();
                            clock.Restart();
                        }
                    }
                    if (!StillValid()) return;

                    rig = nextRig;
                    poses = generated;
                    fitAnchors = anchors;
                    builtStart = start;
                    builtEnd = end;
                    builtPlacement = selectedPlacement;
                    previewStarted = Time.realtimeSinceStartupAsDouble;
                    app.renderMotionPreview = Render;
                    double speedMs = cycle.SpeedCmPerSec * positionScale * 0.01;
                    info.text = inPlace.value
                        ? Text($"{start}〜{end} フレームを試写中（その場歩行）", $"Previewing frames {start}–{end} (in place)")
                        : Text($"{start}〜{end} フレームを試写中（約 {speedMs:0.00} m/s）", $"Previewing frames {start}–{end} (about {speedMs:0.00} m/s)");
                    apply.SetEnabled(true);
                }
                catch (Exception ex)
                {
                    if (StillValid()) info.text = Text("モデルに歩行モーションを適用できません。", "Could not retarget walk motion to the avatar.") + "\n" + ex.Message;
                }
            }

            void Render()
            {
                if (!Current() || rig == null || poses == null || poses.Length == 0)
                {
                    if (!Current()) TargetChanged();
                    app.previewCamera.Render();
                    return;
                }
                int f = (int)((Time.realtimeSinceStartupAsDouble - previewStarted) * TimelineFps) % poses.Length;
                int source = builtPlacement == MotionPlacement.Insert ? builtStart : builtStart + f;
                rig.RenderPreview(source, poses[f]);
            }

            void TargetChanged()
            {
                if (app.modal != dialog) return;
                app.CloseDialog();
                app.status.text = Text("対象モデルが変更されたため歩行生成を取り消しました。",
                    "Walk generation cancelled because the target changed.");
            }

            void Apply()
            {
                if (!Current()) { TargetChanged(); return; }
                if (rig == null || poses == null || poses.Length == 0) return;
                try
                {
                    int count;
                    if (builtPlacement == MotionPlacement.FitGap)
                    {
                        var curves = rig.CreateCurves();
                        int leftAnchor = builtStart - 1;
                        int rightAnchor = builtEnd + 1;
                        var left = rig.SampleKeys(leftAnchor);
                        var right = rig.SampleKeys(rightAnchor);
                        for (int i = 0; i < curves.Length; i++)
                        {
                            curves[i][leftAnchor] = left[i];
                            foreach (var pose in poses) curves[i][pose[i].frame] = pose[i];
                            curves[i][rightAnchor] = right[i];
                        }
                        count = app.CommitGeneratedGap(rig.Tracks, curves, fitAnchors.ToHashSet());
                    }
                    else
                    {
                        var edits = new List<KeyChange>(rig.Tracks.Length * poses.Length);
                        for (int i = 0; i < rig.Tracks.Length; i++)
                        {
                            var track = (MotionTrack<BonePose>)rig.Tracks[i];
                            foreach (var pose in poses)
                            {
                                var held = track.Sample(builtPlacement == MotionPlacement.Insert ? builtStart : pose[i].frame);
                                var desired = (BonePose)pose[i].Into(held, true);
                                edits.Add(new KeyChange { Track = track, Frame = pose[i].frame, After = desired });
                            }
                        }
                        app.PlaceMotion(builtPlacement, builtStart, poses.Length, edits);
                        count = edits.Count;
                    }
                    app.CloseDialog();
                    if (builtStart == builtEnd) app.SetFrame(builtStart);
                    else app.StartPlayback(PlaybackRange.Specified(builtStart, builtEnd));
                    app.status.text = Text($"歩行モーションを生成しました（{count} キー）。", $"Generated walk motion ({count} keys).");
                }
                catch (Exception error) when (error is InvalidOperationException || error is ArgumentException || error is InvalidDataException)
                {
                    info.text = error.Message;
                }
            }
        }
    }
}
