using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AvaAvaDance.Inbetween;
using Unity.Mathematics;
using UnityEngine;

namespace AvaAvaDance
{
    public sealed partial class DanceApp
    {
        sealed class InbetweenRig
        {
            sealed class Plant
            {
                internal LimbIK Leg;
                internal Transform Toe;
                internal Vector3 Point;
                internal bool Active, UseToe;
            }

            readonly DanceApp app;
            readonly Actor owner;
            readonly BoneBinding[] bones = new BoneBinding[SomaSkeleton.JointCount];
            readonly BoneBinding[] edited;
            readonly LimbIK[] handles;
            readonly Plant[] plants;
            readonly Transform root;
            readonly Transform[] sampledTransforms;
            readonly (Vector3 position, Quaternion rotation)[] transformState;
            readonly BonePose[] draft;
            readonly MotionBricksRetarget transfer;
            readonly Quaternion[] sampled = new Quaternion[SomaSkeleton.JointCount];
            readonly int[] sorted;
            readonly float floor, height;
            readonly float[] worldLengths;
            readonly int[] editedParents;

            internal readonly MotionTrack[] Tracks;

            internal InbetweenRig(DanceApp app, Actor owner, int first, int last, bool wrists, Vector3[] sourceReference = null)
            {
                this.app = app;
                this.owner = owner;
                root = owner.avatar.transform;
                sampledTransforms = owner.bones.Select(b => b.Joint).Prepend(root).Distinct().ToArray();
                transformState = new (Vector3, Quaternion)[sampledTransforms.Length];
                draft = new BonePose[owner.bones.Count];
                var mapped = new bool[bones.Length];
                var positions = new Vector3[bones.Length];
                var rotations = new Quaternion[bones.Length];
                var facing = Quaternion.Euler(owner.placementAngles) * owner.humanForward;
                var inverseFacing = Quaternion.Inverse(owner.humanForward);
                var bindings = owner.bones.ToDictionary(b => b.Joint);
                var rest = owner.bindPositions;
                var localFacing = Quaternion.identity;
                if (owner.humanBones.TryGetValue(HumanBodyBones.LeftUpperArm, out var leftArm) &&
                    owner.humanBones.TryGetValue(HumanBodyBones.RightUpperArm, out var rightArm))
                {
                    var direction = Vector3.Cross(rest[rightArm] - rest[leftArm], Vector3.up);
                    if (direction.sqrMagnitude > 1e-8f) localFacing = Quaternion.LookRotation(direction);
                }
                for (int i = 0; i < bones.Length; i++)
                {
                    rotations[i] = Quaternion.identity;
                    if (!(MotionBricksRetarget.Roles[i] is HumanBodyBones role) ||
                        !owner.humanBones.TryGetValue(role, out var joint) || !bindings.TryGetValue(joint, out bones[i]))
                        continue;
                    mapped[i] = true;
                    positions[i] = Quaternion.Inverse(localFacing) * rest[joint];
                    rotations[i] = inverseFacing * owner.bindPose[joint].WorldBasis;
                }
                if (!mapped[0]) throw new InvalidOperationException("Humanoid hips are unavailable.");
                sorted = Enumerable.Range(0, bones.Length).Where(i => mapped[i] && !(wrists && (i == 13 || i == 19)))
                    .OrderBy(i => Depth(bones[i].Joint)).ToArray();
                var selected = sorted.Select(i => bones[i]).ToArray();
                var joints = selected.Select(b => b.Joint).ToHashSet();
                handles = owner.ikChains.Where(chain => joints.Contains(chain.Tip)).ToArray();
                edited = selected.Concat(handles.Select(chain => chain.Handle)).ToArray();
                Tracks = edited.Select(b => (MotionTrack)b.Track).ToArray();
                plants = new[] { MakePlant(24, 25), MakePlant(28, 29) };
                height = owner.hipsHeight * owner.placementScale;

                Vector3 origin = default;
                float lowest = float.PositiveInfinity;
                void Observe(bool start)
                {
                    app.SolveIK(owner.modelSwitch?.Sample(start ? first : last));
                    if (start)
                    {
                        var hips = bones[0].Joint;
                        origin = hips.position;
                        if (sourceReference != null)
                        {
                            var bindForward = Quaternion.Inverse(owner.bindPose[hips].WorldBasis) * owner.humanForward * Vector3.forward;
                            var heading = Vector3.ProjectOnPlane(HumanoidBindRotation.RotationBasis(hips) * bindForward, Vector3.up);
                            if (heading.sqrMagnitude > 1e-8f) facing = Quaternion.LookRotation(heading);
                        }
                    }
                    foreach (int index in new[] { 24, 25, 28, 29 })
                    {
                        if (!mapped[index]) continue;
                        float clearance = Mathf.Max(0, positions[index].y) * root.lossyScale.y;
                        lowest = Mathf.Min(lowest, bones[index].Joint.position.y - clearance);
                    }
                }
                At(first, () => Observe(true));
                At(last, () => Observe(false));
                float sceneFloor = app.shadowFloor == null ? owner.placementPosition.y : app.shadowFloor.transform.position.y;
                floor = float.IsFinite(lowest) && Mathf.Abs(lowest - sceneFloor) > height * .08f ? lowest : sceneFloor;
                origin.y = floor;
                float sourceHeight = sourceReference == null ? SomaSkeleton.LocalPositions[0].y :
                    sourceReference[0].y - Mathf.Min(sourceReference[25].y, sourceReference[29].y);
                if (!(sourceHeight > 1e-5f)) throw new InvalidDataException("Invalid SOMA30 reference height.");
                transfer = new MotionBricksRetarget(mapped, rotations, positions, facing, origin, height / sourceHeight, sourceReference);

                var known = edited.Select((bone, index) => (bone.Joint, index)).ToDictionary(x => x.Joint, x => x.index);
                editedParents = new int[edited.Length];
                worldLengths = new float[edited.Length];
                for (int i = 0; i < edited.Length; i++)
                {
                    var joint = edited[i].Joint;
                    var parent = joint.parent;
                    while (parent != null && !known.ContainsKey(parent)) parent = parent.parent;
                    editedParents[i] = parent == null ? -1 : known[parent];
                    if (parent != null)
                        worldLengths[i] = rest.TryGetValue(joint, out var a) && rest.TryGetValue(parent, out var b)
                            ? root.TransformVector(a - b).magnitude : Vector3.Distance(joint.position, parent.position);
                }
            }

            Plant MakePlant(int foot, int toe) => new Plant
            {
                Leg = handles.FirstOrDefault(chain => chain.Lower != null && chain.Tip == bones[foot]?.Joint),
                Toe = bones[toe]?.Joint
            };

            static int Depth(Transform joint)
            {
                int depth = 0;
                for (; joint != null; joint = joint.parent) depth++;
                return depth;
            }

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

            internal void ResetContacts()
            {
                foreach (var plant in plants) plant.Active = false;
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
                        sampledTransforms[i].localPosition = state.position;
                        sampledTransforms[i].localRotation = state.rotation;
                    }
                }
            }

            internal SomaPose Capture(int at)
            {
                SomaPose result = null;
                At(at, () =>
                {
                    app.SolveIK(owner.modelSwitch?.Sample(at));
                    for (int i = 0; i < bones.Length; i++)
                        if (bones[i] != null) sampled[i] = HumanoidBindRotation.RotationBasis(bones[i].Joint);
                    result = transfer.Encode(bones[0].Joint.position, sampled);
                });
                return result;
            }

            internal LayerKey[] ToKeys(int at, SomaPose pose, float4 contacts, bool feet, float envelope)
            {
                var keys = new LayerKey[edited.Length];
                Array.Fill(keys, LayerKey.Identity);
                if (!math.all(math.isfinite(pose.RootPosition)) || !math.all(math.isfinite(contacts)))
                    throw new InvalidDataException("MotionBricks returned a non-finite pose.");
                At(at, () =>
                {
                    ApplyPose(at, pose, contacts, feet, envelope, keys);
                    for (int i = 0; i < keys.Length; i++)
                    {
                        var composed = LayerKey.From(edited[i].Track.Current);
                        composed.Append(keys[i], 1);
                        composed.frame = at;
                        composed.curves = null;
                        keys[i] = composed;
                    }
                });
                return keys;
            }

            internal void RenderPreview(int at, LayerKey[] pose, Camera camera)
            {
                At(at, () =>
                {
                    for (int i = 0; i < edited.Length; i++)
                    {
                        var track = edited[i].Track;
                        track.Preview((BonePose)pose[i].Into(track.Current));
                    }
                    app.SolveIK(owner.modelSwitch?.Sample(at));
                    ApplyVrmNodeConstraints(owner);
                    camera.Render();
                });
            }

            void ApplyPose(int at, SomaPose pose, float4 contacts, bool feet, float envelope, LayerKey[] keys)
            {
                var hips = bones[0].Joint;
                var originalPosition = hips.localPosition;
                var originalRotation = hips.localRotation;
                app.ApplyPelvisControls();
                var pelvisOffset = hips.localPosition - originalPosition;
                var pelvisRotation = hips.localRotation * Quaternion.Inverse(originalRotation);
                var state = owner.modelSwitch?.Sample(at) ?? default;
                Span<float3> points = stackalloc float3[SomaSkeleton.JointCount];
                Span<quaternion> rotations = stackalloc quaternion[SomaSkeleton.JointCount];
                pose.ComputeWorld(points, rotations);
                hips.position = transfer.DecodeRoot(pose);

                foreach (int i in sorted)
                {
                    var joint = bones[i].Joint;
                    var desired = transfer.DecodeRotation(i, rotations[i]);
                    joint.rotation = desired * Quaternion.Inverse(HumanoidBindRotation.RotationBasis(joint)) * joint.rotation;
                }

                if (feet)
                {
                    PlantFoot(plants[0], contacts.x, contacts.y, envelope);
                    PlantFoot(plants[1], contacts.z, contacts.w, envelope);
                }
                for (int i = 0; i < sorted.Length; i++)
                {
                    var bone = bones[sorted[i]];
                    var current = bone.Track.Current;
                    Quaternion localRotation = bone.Joint.localRotation;
                    if (sorted[i] == 0)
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
            }

            void PlantFoot(Plant plant, float heel, float toe, float envelope)
            {
                var chain = plant.Leg;
                if (chain == null || envelope <= 0) return;
                if (Mathf.Max(heel, toe) <= .5f)
                {
                    plant.Active = false;
                    return;
                }
                if (!plant.Active)
                {
                    plant.UseToe = plant.Toe != null && toe > heel;
                    plant.Point = (plant.UseToe ? plant.Toe : chain.Tip).position;
                    plant.Active = true;
                }
                var point = (plant.UseToe ? plant.Toe : chain.Tip).position;
                var planted = plant.Point;
                planted.y = Mathf.Max(planted.y, floor);
                var target = chain.Tip.position + envelope * (planted - point);
                SolveLimb(chain, target, chain.Tip.rotation);
            }

            internal IEnumerable<int> Thin(List<LayerKey[]> frames)
            {
                var kept = new SortedSet<int> { 0, frames.Count - 1 };
                var pending = new Stack<(int first, int last)>();
                pending.Push((0, frames.Count - 1));
                while (pending.Count > 0)
                {
                    var (first, last) = pending.Pop();
                    float worst = 1;
                    int split = -1;
                    for (int f = first + 1; f < last; f++)
                    {
                        float error = Error(frames[first], frames[last], frames[f], (float)(f - first) / (last - first));
                        if (error <= worst) continue;
                        worst = error;
                        split = f;
                    }
                    if (split < 0) continue;
                    kept.Add(split);
                    pending.Push((first, split));
                    pending.Push((split, last));
                }
                return kept;
            }

            float Error(LayerKey[] first, LayerKey[] last, LayerKey[] actual, float t)
            {
                Span<float> position = stackalloc float[edited.Length];
                Span<float> angle = stackalloc float[edited.Length];
                float worst = 0;
                for (int i = 0; i < edited.Length; i++)
                {
                    var scale = edited[i].Joint.parent.lossyScale;
                    float radius = Mathf.Max(Mathf.Abs(scale.x), Mathf.Max(Mathf.Abs(scale.y), Mathf.Abs(scale.z)));
                    position[i] = Vector3.Distance(Vector3.Lerp(first[i].position, last[i].position, t), actual[i].position) * radius;
                    var rotation = Quaternion.Slerp(first[i].rotation, last[i].rotation, t);
                    angle[i] = Quaternion.Angle(rotation, actual[i].rotation);
                    worst = Mathf.Max(worst, angle[i] / 1.2f, position[i] / (.003f * height));
                    int parent = editedParents[i];
                    if (parent >= 0)
                    {
                        position[i] += position[parent] + angle[parent] * Mathf.Deg2Rad * worldLengths[i];
                        angle[i] += angle[parent];
                        worst = Mathf.Max(worst, position[i] / (.007f * height));
                    }
                }
                return worst;
            }
        }
    }
}
