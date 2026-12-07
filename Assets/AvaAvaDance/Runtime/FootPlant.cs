using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using Ava.Extensions;
using AvaAvaDance.Bindings;
using UnityEngine;

namespace AvaAvaDance
{
    public sealed partial class DanceApp
    {
        (string owner, long document, long selection, int first, int last) selectedTimeRange;

        void RememberTimeRange(int a, int b)
        {
            UpdateTimeSelectionMap();
            selectedTimeRange = (actor.id, documentGeneration, timeSelectionVersion,
                Mathf.Clamp(Math.Min(a, b), 0, MaxFrame), Mathf.Clamp(Math.Max(a, b), 0, MaxFrame));
        }

        (int first, int last) FootPlantRange(int at)
        {
            if (!rangeSelected) return RemainingFootRange(at);
            UpdateTimeSelectionMap();
            var saved = selectedTimeRange;
            if (saved.owner == actor.id && saved.document == documentGeneration &&
                saved.selection == timeSelectionVersion && saved.first < saved.last) return (saved.first, saved.last);
            var frames = selectedKeys.Where(k => actor.modelTracks.Contains(k.track)).GroupBy(k => k.track)
                .SelectMany(group => {
                    var track = group.Key;
                    var local = group.Select(k => k.frame).ToHashSet();
                    return track.Target?.clips.Count > 0 ? DocumentKeys(track, track.Target, 0, track.LastFrame)
                        .Where(f => track.LocalTime(f, out int source) && local.Contains(source)) : local.AsEnumerable();
                }).ToArray();
            if (frames.Length > 1 && frames.Min() < frames.Max()) return (frames.Min(), frames.Max());
            return RemainingFootRange(at);
        }

        (int first, int last) RemainingFootRange(int at) =>
            (at, Math.Max(at, actor.modelTracks.Select(t => t.LastFrame).DefaultIfEmpty(at).Max()));

        bool CanPlantFeet() => modelMode && actor.avatar != null && actor.ikChains.Any(c => c.FootRole.HasValue);

        void ShowFootPlant((int first, int last) range)
        {
            if (!CanPlantFeet()) return;
            var owner = actor;
            long document = documentGeneration;
            string title = AnimationLabel("足IKの自動設定", "Automatic foot IK");
            var dialog = ShowDialog(title, out var body);
            body.Add(new Label(AnimationLabel("足裏の高さと移動速度から接地区間を判定し、左右の足をそれぞれ床に固定します。",
                "Detect contact from sole height and speed and pin each planted foot to the floor.")));
            var first = new IntegerField(AnimationLabel("開始フレーム", "First frame")) { name = "foot-ik-first", value = range.first };
            var last = new IntegerField(AnimationLabel("終了フレーム", "Last frame")) { name = "foot-ik-last", value = range.last };
            var floor = new FloatField(AnimationLabel("床の高さ（シーンY・m）", "Floor height (scene Y, m)")) { name = "foot-ik-floor", value = propFloor.y };
            body.Add(first); body.Add(last); body.Add(floor);
            var info = new Label { name = "foot-ik-status" }; body.Add(info);
            var run = Action(body, AnimationLabel("適用", "Apply"), true); run.name = "foot-ik-apply";
            run.clicked += () => {
                if (document != documentGeneration || owner != actor || !CanPlantFeet()) { CloseDialog(); return; }
                if (first.value < 0 || last.value <= first.value || last.value > MaxFrame || !float.IsFinite(floor.value))
                { info.text = AnimationLabel("2フレーム以上の区間と床の高さを指定してください。", "Choose at least two frames and a finite floor height."); return; }
                run.SetEnabled(false); first.SetEnabled(false); last.SetEnabled(false); floor.SetEnabled(false);
                RunProjectAction(ApplyFootPlant(owner, first.value, last.value, floor.value, dialog, info));
            };
            Action(body, AnimationLabel("キャンセル", "Cancel"), true, CloseDialog).name = "foot-ik-cancel";
        }

        sealed class PlantLeg
        {
            internal LimbIK Leg, Toe;
            internal Vector3 Sole, Anchor;
            internal Quaternion Rotation;
            internal int Contacts;
        }

        struct FootSample
        {
            internal Vector3 Sole, Ankle, Upper, HandleLocal;
            internal Quaternion Rotation, HandleRotation;
            internal Matrix4x4 WorldToHandleParent;
            internal float Reach;
        }

        static Vector3 SoleInFoot(Actor owner, LimbIK leg)
        {
            var rig = owner.rigProfile;
            var foot = rig.joints[owner.rigJointIndices[leg.Tip]];
            string side = leg.FootRole == HumanBodyBones.LeftFoot ? "left" : "right";
            var point = rig.Find(side + "Sole") ?? rig.Find(side + "Toes");
            Vector3 Position(RigJoint joint) => new Vector3((float)joint.x, (float)joint.y, (float)joint.z);
            var rest = Matrix4x4.TRS(Position(foot), new Quaternion(foot.qx, foot.qy, foot.qz, foot.qw),
                new Vector3(foot.scaleX, foot.scaleY, foot.scaleZ));
            var sole = point == null ? new Vector3((float)foot.x, (float)rig.joints[0].y, (float)foot.z) : Position(point);
            return rest.inverse.MultiplyPoint3x4(sole);
        }

        static FootSample SampleFoot(PlantLeg foot)
        {
            var leg = foot.Leg;
            var handle = leg.Handle.Joint;
            return new FootSample {
                Sole = leg.Tip.TransformPoint(foot.Sole), Ankle = leg.Tip.position, Rotation = leg.Tip.rotation,
                Upper = leg.Upper.position, HandleLocal = handle.localPosition, HandleRotation = handle.rotation,
                WorldToHandleParent = handle.parent.worldToLocalMatrix,
                Reach = Vector3.Distance(leg.Upper.position, leg.Lower.position) + Vector3.Distance(leg.Lower.position, leg.Tip.position)
            };
        }

        static bool GroundedStep(FootSample a, FootSample b, float floor, bool planted)
        {
            float length = Mathf.Min(a.Reach, b.Reach);
            Vector3 velocity = (b.Sole - a.Sole) * TimelineFps;
            return AvaAvaDance.FootContact.NearFloor(Mathf.Max(a.Sole.y, b.Sole.y) - floor, velocity.y,
                new Vector2(velocity.x, velocity.z).magnitude, length, planted);
        }

        async Task ApplyFootPlant(Actor owner, int first, int last, float floor, WorkspaceNode dialog, Label info)
        {
            var legs = owner.ikChains.Where(c => c.FootRole.HasValue).Select(leg => new PlantLeg {
                Leg = leg, Sole = SoleInFoot(owner, leg), Toe = owner.ikChains.Find(c => c.Upper == leg.Tip && c.Lower == null)
            }).ToArray();
            var pelvis = owner.logicalPelvis ?? owner.bones.Find(b => owner.humanBones != null &&
                owner.humanBones.TryGetValue(HumanBodyBones.Hips, out var hips) && b.Joint == hips);
            var tracks = legs.Select(p => (MotionTrack)p.Leg.Handle.Track).ToList();
            if (pelvis != null) tracks.Add(pelvis.Track);
            var curves = tracks.Select(_ => new SortedDictionary<int, LayerKey>()).ToArray();
            var switches = new List<KeyChange>();
            long doc = documentGeneration;
            var dependencies = MotionDependencies(owner);
            var motion = new MotionContext { Owner = owner, Document = doc, Last = LastFrame(),
                Configuration = MotionConfiguration(dependencies), Revisions = MotionInputs(dependencies).ToDictionary(t => t, t => t.Revision) };
            var previous = new FootSample[legs.Length];
            var next = new FootSample[legs.Length];
            var incoming = new bool[legs.Length];
            var previousDown = Vector3.zero;
            var switchTrack = owner.modelSwitch;
            var priorState = switchTrack.Sample(Math.Max(0, first - 1));

            void SwitchAt(int at, SwitchPose desired)
            {
                var existing = switchTrack.KeyAt(at);
                var baseline = existing is SwitchPose key ? key : priorState;
                if (baseline.Hidden != desired.Hidden ||
                    !(baseline.DisabledIK ?? Array.Empty<string>()).SequenceEqual(desired.DisabledIK ?? Array.Empty<string>()))
                    switches.Add(new KeyChange { Track = switchTrack, Frame = at, Before = existing, After = desired });
                priorState = desired;
            }

            void Place(int at, bool hasNext)
            {
                var state = switchTrack.Sample(at);
                var disabled = new List<string>(state.DisabledIK ?? Array.Empty<string>());
                float lowerBy = 0;
                for (int i = 0; i < legs.Length; i++)
                {
                    var foot = legs[i]; var sample = previous[i];
                    bool outgoing = hasNext && GroundedStep(sample, next[i], floor, incoming[i]);
                    var key = LayerKey.Identity; key.frame = at;
                    if (incoming[i] || outgoing)
                    {
                        if (!incoming[i])
                        {
                            foot.Contacts++;
                            foot.Anchor = sample.Ankle + Vector3.up * (floor - sample.Sole.y);
                            foot.Rotation = sample.Rotation;
                        }
                        disabled.Remove(foot.Leg.Handle.Track.Name);
                        if (foot.Toe != null && !disabled.Contains(foot.Toe.Handle.Track.Name)) disabled.Add(foot.Toe.Handle.Track.Name);
                        key.position = sample.WorldToHandleParent.MultiplyPoint3x4(foot.Anchor) - sample.HandleLocal;
                        key.rotation = Quaternion.Inverse(sample.HandleRotation) * foot.Rotation;
                        var d = sample.Upper - foot.Anchor;
                        float reach = sample.Reach - .00001f;
                        float verticalSquared = reach * reach - d.x * d.x - d.z * d.z;
                        if (!(verticalSquared >= 0))
                            throw new InvalidOperationException(AnimationLabel($"{at} フレームで足が固定位置に届きません。区間を短くしてください。",
                                $"The planted foot is out of reach at frame {at}. Shorten the range."));
                        lowerBy = Mathf.Max(lowerBy, d.y - Mathf.Sqrt(verticalSquared));
                    }
                    curves[i].Add(at, key);
                    incoming[i] = outgoing;
                }
                if (pelvis != null)
                {
                    var key = LayerKey.Identity; key.frame = at;
                    key.position = previousDown * lowerBy;
                    curves[^1].Add(at, key);
                }
                else if (lowerBy > .0001f)
                    throw new InvalidOperationException(AnimationLabel("床に届くよう腰を調整するには、Hipsボーンが必要です。",
                        "A mapped hips bone is needed to reach the floor."));
                state.DisabledIK = disabled.ToArray();
                SwitchAt(at, state);
            }

            try
            {
                if ((long)(last - first + 1) * tracks.Count > MaxBakeKeys)
                    throw new InvalidOperationException(AnimationLabel("区間が長すぎます。分割して適用してください。", "Split the range into shorter sections."));
                int at = first;
                while (at <= last)
                {
                    if (this == null || modal != dialog) return;
                    if (actor != owner || !modelMode || documentGeneration != doc) throw new InvalidOperationException("対象モデルが変更されました。");
                    VerifyMotionContext(motion);
                    var clock = Stopwatch.StartNew();
                    using (new MotionEvaluationScope(this))
                    {
                        do
                        {
                            EvaluateMotionAt(at, null);
                            for (int i = 0; i < legs.Length; i++) next[i] = SampleFoot(legs[i]);
                            if (at > first) Place(at - 1, true);
                            (previous, next) = (next, previous);
                            if (pelvis != null) previousDown = pelvis.Joint.parent.InverseTransformVector(Vector3.down);
                            at++;
                        } while (at <= last && clock.ElapsedMilliseconds < BakeSliceMilliseconds);
                    }
                    if (at <= last)
                    {
                        info.text = AnimationLabel($"接地を判定中　{at - first}/{last - first + 1}", $"Detecting contacts   {at - first}/{last - first + 1}");
                        await Task.Yield();
                    }
                }
                Place(last, false);
                if (last < MaxFrame) SwitchAt(last + 1, switchTrack.Sample(last + 1));
                int contacts = legs.Sum(p => p.Contacts);
                int keys = contacts == 0 ? 0 : CommitMotionLayers(owner, tracks.ToArray(), curves.Select(c => c.Values).ToArray(), first, last,
                    AnimationLabel("足IK接地", "Foot IK contact"), switches);
                CloseDialog();
                status.text = contacts == 0 ? AnimationLabel("指定区間に接地した足はありません。", "No foot contacts in this range.") :
                    AnimationLabel($"足IK　{first}～{last} フレーム・接地 {contacts} 区間・{keys} キー",
                        $"Foot IK   frames {first}–{last}, {contacts} contacts, {keys} keys");
            }
            catch (Exception ex)
            {
                if (this != null && modal == dialog) { CloseDialog(); status.text = AnimationLabel("足IKの自動設定を中止　", "Foot IK cancelled   ") + ex.Message; }
            }
        }
    }
}
