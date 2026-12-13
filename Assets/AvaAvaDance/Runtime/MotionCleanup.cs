using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

namespace AvaAvaDance
{
    public sealed partial class DanceApp
    {
        [Flags]
        enum CleanupSide { Neither = 0, Left = 1, Right = 2 }

        enum CleanupPart { LeftArm, RightArm, LeftLeg, RightLeg, Torso }

        sealed class CleanupChannel
        {
            internal BoneBinding Bone;
            internal CleanupPart? Part;
            internal CleanupSide Supports;
            internal bool[] IKEnabled;
            internal bool IKHandle;
            internal Quaternion[] Rotations;
            internal Vector3 MetersPerUnit, UnitsPerMeter;
            internal Vector3[] PositionsInMeters;
        }

        sealed class CleanupGesture
        {
            internal Vector3[] Positions;
            internal Quaternion[] Proximal, Distal;
            internal bool[] Allowed;
        }

        sealed class CleanupTake
        {
            internal MotionContext Context;
            internal int First => Context.Start;
            internal int Last => Context.End;
            internal CleanupChannel[] Channels;
            internal CleanupSide[] Support;
            internal int ContactOffset;
            internal readonly Dictionary<CleanupPart, CleanupGesture> Gestures = new();
            internal readonly Dictionary<CleanupPart, int[]> Stops = new();
            internal bool CanAccentAt(CleanupPart part, int at) => at > First && at < Last &&
                Gestures.TryGetValue(part, out var gesture) && (gesture.Allowed == null || gesture.Allowed[at - First]);
        }

        sealed class CleanupResult
        {
            internal CleanupTake Take;
            internal LayerKey[][] Deltas;
        }

        struct CleanupFootPose
        {
            internal Vector3 Sole, Toe;
            internal float AnkleY, Reach;
            internal float Low => Mathf.Min(Sole.y, Toe.y);
        }

        sealed class CleanupFoot
        {
            internal CleanupSide Side;
            internal PlantLeg Foot;
            internal Transform Toe;
            internal bool[] ContactRisk, LegIK, ToeIK;
            internal CleanupFootPose[] Poses;
            internal bool HasToe;

            internal void Sample(CleanupTake take, int i)
            {
                var next = SampleFoot(Foot);
                Vector3 toe = Toe != null ? Toe.position : next.Sole;
                var state = take.Context.Owner.modelSwitch.Current;
                LegIK[i] = state.Enabled(Foot.Leg.Handle.Track.Name);
                ToeIK[i] = Foot.Toe != null && state.Enabled(Foot.Toe.Handle.Track.Name);
                Poses[i] = new CleanupFootPose { Sole = next.Sole, Toe = toe, AnkleY = next.Ankle.y, Reach = next.Reach };
            }

            /// <summary>Looks for consecutive samples of one foot marker resting near one height.</summary>
            internal float RestingHeight(int i, int radius)
            {
                if (i < radius || i + radius >= Poses.Length) return float.PositiveInfinity;
                var mid = Poses[i];
                float Height(bool toe)
                {
                    var center = toe ? mid.Toe : mid.Sole;
                    if (center.y > mid.Low + .06f * mid.Reach) return float.PositiveInfinity;
                    float lo = center.y, hi = center.y, sum = 0;
                    float maxDriftSquared = .007f * (radius * radius / 4f) * mid.Reach * mid.Reach;
                    for (int j = i - radius; j <= i + radius; j++)
                    {
                        var point = toe ? Poses[j].Toe : Poses[j].Sole;
                        var drift = point - center;
                        if (drift.x * drift.x + drift.z * drift.z > maxDriftSquared)
                            return float.PositiveInfinity;
                        lo = Mathf.Min(lo, point.y); hi = Mathf.Max(hi, point.y);
                        sum += point.y;
                    }
                    return hi - lo <= .0225f * radius * mid.Reach ? sum / (2 * radius + 1) : float.PositiveInfinity;
                }
                float height = Height(false);
                return HasToe ? Mathf.Min(height, Height(true)) : height;
            }

            internal void Classify(CleanupTake take, float[] floors)
            {
                bool planted = false;
                for (int i = 0; i < Poses.Length; i++)
                {
                    var next = Poses[i];
                    ContactRisk[i] = next.Low - floors[i] <= next.Reach * .095f ||
                        next.AnkleY - floors[i] <= next.Reach * (HasToe ? .14f : .22f);
                    if (i == 0) continue;
                    var previous = Poses[i - 1];
                    float reach = Mathf.Min(next.Reach, previous.Reach);
                    bool Contact(Vector3 a, Vector3 b)
                    {
                        var velocity = (b - a) * TimelineFps;
                        return AvaAvaDance.FootContact.NearFloor(Mathf.Max(a.y - floors[i - 1], b.y - floors[i]), velocity.y,
                            new Vector2(velocity.x, velocity.z).magnitude, reach, planted);
                    }
                    bool contact = Contact(previous.Sole, next.Sole) || (HasToe && Contact(previous.Toe, next.Toe));
                    if (!contact && LegIK[i] && LegIK[i - 1])
                    {
                        float tolerance = .0005f * reach;
                        contact = Vector3.Distance(previous.Sole, next.Sole) <= tolerance ||
                            (HasToe && Vector3.Distance(previous.Toe, next.Toe) <= tolerance);
                    }
                    if (contact)
                    {
                        int at = i - take.ContactOffset;
                        if (at > 0 && at <= take.Support.Length) take.Support[at - 1] |= Side;
                        if (at >= 0 && at < take.Support.Length) take.Support[at] |= Side;
                    }
                    planted = contact;
                }
            }

            internal bool[] SwingFrames(CleanupFoot other, int offset, int count)
            {
                var allowed = new bool[count];
                for (int i = 0; i < allowed.Length; i++)
                {
                    allowed[i] = true;
                    int start = Math.Max(0, offset + i - 2), end = Math.Min(ContactRisk.Length - 1, offset + i + 2);
                    for (int j = start; j <= end; j++)
                    {
                        if (ContactRisk[j] || (j > 0 && (LegIK[j] != LegIK[j - 1] || ToeIK[j] != ToeIK[j - 1] ||
                            (other != null && other.ContactRisk[j] != other.ContactRisk[j - 1]))))
                        {
                            allowed[i] = false;
                            break;
                        }
                    }
                }
                return allowed;
            }
        }

        /// <summary>Estimates the support height from sustained low foot positions. The inferred plane is used only for contact classification.</summary>
        static float[] CleanupSupportHeights(CleanupFoot[] feet, float sceneFloor)
        {
            int count = feet[0].Poses.Length;
            var low = new float[count];
            var rest = new float[count];
            float reach = feet.Min(f => f.Poses[0].Reach);
            int radius = count < 8 ? 1 : 2;
            for (int i = 0; i < count; i++)
            {
                low[i] = rest[i] = float.PositiveInfinity;
                foreach (var foot in feet)
                {
                    low[i] = Mathf.Min(low[i], foot.Poses[i].Low);
                    rest[i] = Mathf.Min(rest[i], foot.RestingHeight(i, radius));
                }
            }

            float Estimate(int start, int end, out int dwell)
            {
                int length = end - start + 1;
                var heights = new float[length];
                Array.Copy(low, start, heights, 0, length);
                Array.Sort(heights);
                float cutoff = heights[(length - 1) / 5] + .065f * reach;
                dwell = 0;
                for (int i = start; i <= end; i++)
                    if (rest[i] <= cutoff) heights[dwell++] = rest[i];
                if (dwell < Mathf.Clamp(count - 2 * radius, 1, 4)) return float.NaN;
                Array.Sort(heights, 0, dwell);
                return heights[dwell / 2];
            }

            float baseline = Estimate(0, count - 1, out _);
            if (float.IsNaN(baseline)) baseline = sceneFloor;
            float LocalHeight(int i)
            {
                int start = Math.Max(0, i - 45), end = Math.Min(count - 1, i + 45);
                float height = Estimate(start, end, out int dwell);
                if (float.IsNaN(height) || (height > baseline + .12f * reach && dwell < Math.Max(10, (end - start + 1) / 3)))
                    height = baseline;
                return Mathf.Abs(height - sceneFloor) <= .1f * reach ? Mathf.Max(height, sceneFloor) : height;
            }

            var floors = new float[count];
            floors[0] = LocalHeight(0);
            for (int start = 0; start < count - 1;)
            {
                int end = Math.Min(start + 15, count - 1);
                floors[end] = LocalHeight(end);
                for (int i = start + 1; i < end; i++)
                    floors[i] = Mathf.Lerp(floors[start], floors[end], (i - start) / (float)(end - start));
                start = end;
            }
            return floors;
        }

        bool CanCleanMotion() => modelMode && actor.avatar != null && actor.humanBones?.Count > 0;

        void VerifyCleanup(CleanupTake take)
        {
            if (actor != take.Context.Owner || !CanCleanMotion())
                throw new InvalidOperationException(AnimationLabel("対象モデルが変更されました。", "The selected model changed."));
            VerifyMotionContext(take.Context);
        }

        async Task<CleanupTake> SampleCleanup(int first, int last, Func<bool> current)
        {
            if (!CanCleanMotion() || first < 0 || last <= first || last > MaxFrame)
                throw new ArgumentException(AnimationLabel("2フレーム以上の区間を選んでください。", "Select at least two frames."));
            var owner = actor;
            var dependencies = MotionDependencies(owner);
            int count = last - first + 1;
            var take = new CleanupTake { Context = new MotionContext { Owner = owner, Start = first, End = last,
                Document = documentGeneration, Last = LastFrame(), Configuration = MotionConfiguration(dependencies),
                Revisions = MotionInputs(dependencies).ToDictionary(t => t, t => t.Revision) } };
            int padding = count < 12 ? 8 : 0;
            int sampleFirst = Math.Max(0, first - padding);
            int sampleLast = Math.Min(Math.Max(last, take.Context.Last), last + padding);
            int sampleCount = sampleLast - sampleFirst + 1;
            take.ContactOffset = first - sampleFirst;
            var human = owner.humanBones;
            Transform Joint(HumanBodyBones role) => human.TryGetValue(role, out var joint) ? joint : null;
            var mapped = human.Where(pair => pair.Key != HumanBodyBones.LeftEye && pair.Key != HumanBodyBones.RightEye &&
                pair.Key != HumanBodyBones.Jaw).Select(pair => pair.Value).ToHashSet();
            var feet = owner.ikChains.Where(c => c.FootRole.HasValue).Select(leg =>
            {
                bool left = leg.FootRole == HumanBodyBones.LeftFoot;
                var toe = owner.ikChains.Find(c => c.Upper == leg.Tip && c.Lower == null);
                var toeJoint = toe?.Tip ?? Joint(left ? HumanBodyBones.LeftToes : HumanBodyBones.RightToes);
                return new CleanupFoot { Side = left ? CleanupSide.Left : CleanupSide.Right,
                    Foot = new PlantLeg { Leg = leg, Toe = toe, Sole = SoleInFoot(owner, leg) },
                    Toe = toeJoint, HasToe = toeJoint != null, ContactRisk = new bool[sampleCount],
                    Poses = new CleanupFootPose[sampleCount], LegIK = new bool[sampleCount], ToeIK = new bool[sampleCount] };
            }).ToArray();
            var goals = feet.SelectMany(f => new[] { f.Foot.Leg.Handle, f.Foot.Toe?.Handle }).Where(b => b != null).ToHashSet();
            var bones = owner.bones.Where(b => mapped.Contains(b.Joint) || owner.logicalControls.Contains(b.Track) || goals.Contains(b)).ToArray();
            if (bones.Length == 0 || (long)count * bones.Length > MaxBakeKeys)
                throw new InvalidOperationException(AnimationLabel("対象ボーンを含む短い区間を選んでください。",
                    "Choose a shorter range with mapped humanoid bones."));
            take.Support = new CleanupSide[count];
            take.Channels = bones.Select(b =>
            {
                var scale = b.Joint.parent != null ? b.Joint.parent.lossyScale : Vector3.one;
                float InverseScale(float value) => Mathf.Abs(value) > 1e-9f ? 1f / value : 0;
                var channel = new CleanupChannel { Bone = b, IKHandle = goals.Contains(b), MetersPerUnit = scale,
                    UnitsPerMeter = new Vector3(InverseScale(scale.x), InverseScale(scale.y), InverseScale(scale.z)),
                    PositionsInMeters = new Vector3[count], Rotations = new Quaternion[count] };
                foreach (var foot in feet)
                    if (owner.logicalControls.Contains(b.Track) || foot.Foot.Leg.Tip.IsChildOf(b.Joint) ||
                        (foot.Toe != null && foot.Toe.IsChildOf(b.Joint))) channel.Supports |= foot.Side;
                return channel;
            }).ToArray();

            var channels = take.Channels.ToDictionary(c => c.Bone.Joint);
            CleanupChannel Find(Transform joint) => joint != null && channels.TryGetValue(joint, out var channel) ? channel : null;
            var beforeIK = new List<Action<int>>();
            var afterSolve = new List<Action<int>>();
            var hips = Joint(HumanBodyBones.Hips);
            var chest = Joint(HumanBodyBones.UpperChest) ?? Joint(HumanBodyBones.Chest) ?? Joint(HumanBodyBones.Spine) ?? owner.avatar.transform;
            void Limb(CleanupPart part, CleanupChannel upper, CleanupChannel lower, CleanupChannel end, CleanupFoot foot = null)
            {
                if (upper == null || lower == null || end == null || (foot != null && hips == null)) return;
                upper.Part = lower.Part = end.Part = part;
                var gesture = new CleanupGesture { Positions = new Vector3[count],
                    Proximal = foot == null ? upper.Rotations : new Quaternion[count],
                    Distal = foot == null ? lower.Rotations : new Quaternion[count] };
                take.Gestures.Add(part, gesture);
                var reference = foot == null ? chest : hips;
                void Sample(int i)
                {
                    var a = upper.Bone.Joint; var b = lower.Bone.Joint; var tip = end.Bone.Joint;
                    float length = Vector3.Distance(a.position, b.position) + Vector3.Distance(b.position, tip.position);
                    var basis = Quaternion.Inverse(reference.rotation);
                    gesture.Positions[i] = basis * (tip.position - reference.position) / Mathf.Max(length, .00001f);
                    if (foot == null) return;
                    gesture.Proximal[i] = basis * a.rotation;
                    gesture.Distal[i] = Quaternion.Inverse(a.rotation) * b.rotation;
                }
                (foot == null ? beforeIK : afterSolve).Add(Sample);
            }
            void Arm(CleanupPart part, HumanBodyBones shoulder, HumanBodyBones upper, HumanBodyBones lower, HumanBodyBones hand)
            {
                Limb(part, Find(Joint(upper)), Find(Joint(lower)), Find(Joint(hand)));
                var clavicle = Find(Joint(shoulder));
                if (take.Gestures.ContainsKey(part) && clavicle != null) clavicle.Part = part;
            }
            Arm(CleanupPart.LeftArm, HumanBodyBones.LeftShoulder, HumanBodyBones.LeftUpperArm,
                HumanBodyBones.LeftLowerArm, HumanBodyBones.LeftHand);
            Arm(CleanupPart.RightArm, HumanBodyBones.RightShoulder, HumanBodyBones.RightUpperArm,
                HumanBodyBones.RightLowerArm, HumanBodyBones.RightHand);
            foreach (var foot in feet)
            {
                var part = foot.Side == CleanupSide.Left ? CleanupPart.LeftLeg : CleanupPart.RightLeg;
                var leg = foot.Foot.Leg;
                var upper = Find(leg.Upper); var lower = Find(leg.Lower); var ankle = Find(leg.Tip);
                Limb(part, upper, lower, ankle, foot);
                if (!take.Gestures.ContainsKey(part)) continue;
                upper.IKEnabled = lower.IKEnabled = ankle.IKEnabled = foot.LegIK;
                void Goal(LimbIK chain, bool[] enabled)
                {
                    if (chain == null) return;
                    var channel = channels[chain.Handle.Joint];
                    channel.Part = part;
                    channel.IKEnabled = enabled;
                    channel.Supports = foot.Side;
                }
                Goal(leg, foot.LegIK);
                Goal(foot.Foot.Toe, foot.ToeIK);
                var toes = Find(foot.Toe);
                if (toes != null) toes.Part = part;
            }
            var trunk = new[] { HumanBodyBones.Spine, HumanBodyBones.Chest, HumanBodyBones.UpperChest }
                .Select(role => Find(Joint(role))).Where(c => c != null && c.Supports == CleanupSide.Neither &&
                    hips != null && c.Bone.Joint != hips && c.Bone.Joint.IsChildOf(hips)).ToArray();
            if (trunk.Length > 0)
            {
                var gesture = new CleanupGesture { Positions = new Vector3[count], Proximal = new Quaternion[count], Distal = new Quaternion[count] };
                take.Gestures.Add(CleanupPart.Torso, gesture);
                foreach (var channel in trunk) channel.Part = CleanupPart.Torso;
                var low = trunk[0].Bone.Joint;
                var high = trunk[trunk.Length - 1].Bone.Joint;
                float restLength = 1;
                afterSolve.Add(i =>
                {
                    var basis = Quaternion.Inverse(hips.rotation);
                    var relative = basis * (high.position - hips.position);
                    if (i == 0) restLength = Mathf.Max(.05f, relative.magnitude);
                    gesture.Positions[i] = relative / restLength;
                    gesture.Proximal[i] = basis * low.rotation;
                    gesture.Distal[i] = basis * high.rotation;
                });
            }
            int at = sampleFirst, offset = 0;
            void ReadTracks()
            {
                foreach (var channel in take.Channels)
                {
                    BonePose pose = channel.Bone.Track.Current;
                    channel.PositionsInMeters[offset] = Vector3.Scale(pose.Position, channel.MetersPerUnit);
                    channel.Rotations[offset] = pose.Rotation;
                }
                foreach (var sample in beforeIK) sample(offset);
            }
            while (at <= sampleLast)
            {
                if (!current()) throw new OperationCanceledException();
                VerifyCleanup(take);
                var slice = Stopwatch.StartNew();
                using (new MotionEvaluationScope(this))
                {
                    do
                    {
                        offset = at - first;
                        bool selected = at >= first && at <= last;
                        EvaluateMotionAt(at, null, selected ? ReadTracks : (Action)null);
                        if (selected)
                            foreach (var sample in afterSolve) sample(offset);
                        foreach (var foot in feet) foot.Sample(take, at - sampleFirst);
                        at++;
                    } while (at <= sampleLast && slice.ElapsedMilliseconds < BakeSliceMilliseconds);
                }
                if (at <= sampleLast) await Task.Yield();
            }
            float sceneFloor = propFloor.y;
            await Task.Run(() =>
            {
                if (feet.Length > 0)
                {
                    var floors = CleanupSupportHeights(feet, sceneFloor);
                    foreach (var foot in feet) foot.Classify(take, floors);
                }
                foreach (var foot in feet)
                {
                    var part = foot.Side == CleanupSide.Left ? CleanupPart.LeftLeg : CleanupPart.RightLeg;
                    if (take.Gestures.TryGetValue(part, out var gesture))
                    {
                        gesture.Allowed = foot.SwingFrames(feet.FirstOrDefault(other => other.Side != foot.Side), take.ContactOffset, count);
                        for (int i = 0; i < count; i++)
                            if (!gesture.Allowed[i]) take.Support[i] |= foot.Side;
                    }
                }
                foreach (var entry in take.Gestures)
                {
                    var g = entry.Value;
                    take.Stops[entry.Key] = MotionCleanupFilter.DetectStops(g.Positions, g.Proximal, g.Distal, g.Allowed)
                        .Select(i => first + i).ToArray();
                }
            });
            if (!current()) throw new OperationCanceledException();
            VerifyCleanup(take);
            return take;
        }

        Task<CleanupResult> PrepareCleanup(CleanupTake take, float smooth, float accent, Dictionary<CleanupPart, int[]> stops,
            CancellationToken token = default)
        {
            VerifyCleanup(take);
            var offsets = stops.ToDictionary(p => p.Key, p => p.Value.Where(f => take.CanAccentAt(p.Key, f)).Select(f => f - take.First).ToArray());
            return Task.Run(() =>
            {
                var deltas = new LayerKey[take.Channels.Length][];
                for (int j = 0; j < deltas.Length; j++)
                {
                    token.ThrowIfCancellationRequested();
                    var channel = take.Channels[j];
                    var anchors = channel.Part.HasValue && offsets.TryGetValue(channel.Part.Value, out var selected)
                        ? selected : Array.Empty<int>();
                    if (channel.IKEnabled != null)
                        anchors = anchors.Where(i => channel.IKEnabled[take.ContactOffset + i] == channel.IKHandle).ToArray();
                    float smoothing = channel.IKHandle ? 0 : smooth;
                    if (smoothing == 0 && (accent == 0 || anchors.Length == 0)) continue;
                    var allowed = channel.Part.HasValue ? take.Gestures[channel.Part.Value].Allowed : null;
                    var positions = MotionCleanupFilter.Smooth(channel.PositionsInMeters, smoothing, allowed);
                    var rotations = MotionCleanupFilter.Smooth(channel.Rotations, smoothing, allowed);
                    if (anchors.Length > 0 && accent > 0)
                    {
                        positions = MotionCleanupFilter.Accent(positions, anchors, accent, allowed);
                        rotations = MotionCleanupFilter.Accent(rotations, anchors, accent, allowed);
                    }
                    var keys = new LayerKey[positions.Length];
                    bool changed = false;
                    for (int i = 0; i < keys.Length; i++)
                    {
                        var key = LayerKey.Identity;
                        key.frame = take.First + i;
                        float weight = 1f;
                        for (int d = 0; channel.Supports != 0 && d <= 2; d++)
                            if (((take.Support[Math.Max(0, i - d)] | take.Support[Math.Min(keys.Length - 1, i + d)]) & channel.Supports) != 0)
                            { weight = d / 3f; break; }
                        if (weight > 0 && i > 0 && i < keys.Length - 1)
                        {
                            var dp = positions[i] - channel.PositionsInMeters[i];
                            var dq = Quaternion.Normalize(Quaternion.Inverse(channel.Rotations[i]) * rotations[i]);
                            if (dp.sqrMagnitude > 1e-14f) { key.position = Vector3.Scale(dp, channel.UnitsPerMeter) * weight; changed = true; }
                            if (dq.x * dq.x + dq.y * dq.y + dq.z * dq.z > 1e-12f)
                            { key.rotation = Quaternion.Slerp(Quaternion.identity, dq, weight); changed = true; }
                        }
                        keys[i] = key;
                    }
                    if (changed) deltas[j] = keys;
                }
                return new CleanupResult { Take = take, Deltas = deltas };
            }, token);
        }

        void PreviewCleanup(CleanupTake take, CleanupResult result, int at)
        {
            int offset = at - take.First;
            if (take.Context.Document != documentGeneration || take.Context.Owner != actor || actor.avatar == null ||
                offset < 0 || at > take.Last || (result != null && result.Take != take))
            { previewCamera.Render(); return; }
            RenderMotionScene(at, () =>
            {
                if (result == null) return;
                for (int j = 0; j < result.Deltas.Length; j++)
                {
                    var keys = result.Deltas[j];
                    if (keys == null) continue;
                    var track = take.Channels[j].Bone.Track;
                    var pose = track.Current;
                    pose.Position += keys[offset].position;
                    pose.Rotation *= keys[offset].rotation;
                    track.Preview(pose);
                }
            });
        }

        void RenderMotionScene(int at, Action beforeIK)
        {
            float previousTime = evaluationTime;
            var scene = sceneTracks.Select(t => (track: t, value: t.CurrentValue)).ToArray();
            var drafts = finishTracks.Select(t => t.Draft).ToArray();
            try
            {
                using var scope = new MotionEvaluationScope(this);
                evaluationTime = at;
                EvaluateMotionAt(at, null, beforeIK);
                foreach (var track in compositionTracks) track.Seek(at);
                foreach (var track in sceneTracks) track.Seek(at);
                previewCamera.Render();
            }
            finally
            {
                evaluationTime = previousTime;
                foreach (var track in compositionTracks) track.Seek(previousTime);
                for (int i = 0; i < drafts.Length; i++) finishTracks[i].Draft = drafts[i];
                finishSampleDirty = true;
                foreach (var item in scene) item.track.Restore(item.value);
            }
        }

        int ApplyCleanup(CleanupTake take, CleanupResult result)
        {
            VerifyCleanup(take);
            if (result.Take != take) throw new InvalidOperationException("The preview belongs to a different motion range.");
            var changed = Enumerable.Range(0, result.Deltas.Length).Where(i => result.Deltas[i] != null).ToArray();
            return CommitMotionLayers(take.Context.Owner, changed.Select(i => (MotionTrack)take.Channels[i].Bone.Track).ToArray(),
                changed.Select(i => result.Deltas[i]).ToArray(), take.First, take.Last, AnimationLabel("モーション補正", "Motion cleanup"));
        }
    }
}
