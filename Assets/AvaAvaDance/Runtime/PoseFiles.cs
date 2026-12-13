using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEngine;

namespace AvaAvaDance
{
    public sealed partial class DanceApp
    {
        [Serializable] sealed class SavedPose
        {
            public string format, rigHash;
            public SavedHumanPose[] humanoid;
            public Vector3 hipsOffset;
            public bool hasIkState;
            public string[] disabledIK;
            public SavedPoseBone[] bones;
            public SavedPoseMorph[] morphs;
        }
        [Serializable] sealed class SavedHumanPose
        {
            public string role;
            public Quaternion worldDelta;
        }
        [Serializable] sealed class SavedPoseBone
        {
            public string name;
            public string[] path;
            public Vector3 position;
            public Quaternion rotation;
        }
        [Serializable] sealed class SavedPoseMorph
        {
            public string name;
            public float weight;
        }

        static string[] PoseBonePath(Actor owner, Transform joint)
        {
            var names = new List<string>();
            for (var node = joint; node != null; node = node.parent)
            {
                if (node == owner.avatar.transform) { names.Reverse(); return names.ToArray(); }
                names.Add(node.name);
            }
            return null;
        }
        static string PosePathKey(string[] path) => path == null ? null :
            string.Join("/", path.Select(name => name.Replace("~", "~0").Replace("/", "~1")));

        void SavePoseFile(string path)
        {
            if (!path.EndsWith(".avapose", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("ポーズの保存には .avapose を指定してください。");
            var pose = new SavedPose
            {
                format = "AvaAvaDance pose 1",
                hasIkState = actor.modelSwitch != null,
                disabledIK = actor.modelSwitch?.Current.DisabledIK ?? Array.Empty<string>(),
                bones = actor.bones.Select(b => new SavedPoseBone
                {
                    name = b.Joint.name, path = PoseBonePath(actor, b.Joint),
                    position = b.Track.Current.Position, rotation = b.Track.Current.Rotation
                }).ToArray(),
                morphs = actor.modelTracks.OfType<MotionTrack<float>>().Select(t =>
                    new SavedPoseMorph { name = MorphName(t), weight = t.Current }).ToArray()
            };
            pose.rigHash = actor.rigProfile?.sourceHash;
            if (actor.humanBones != null && actor.humanBones.TryGetValue(HumanBodyBones.Hips, out var hip) && actor.hipsHeight > 0)
            {
                Quaternion facing = Quaternion.Inverse(actor.humanForward);
                Quaternion unplace = actor.placementRoot ? Quaternion.Inverse(actor.placementRoot.rotation) : Quaternion.identity;
                pose.humanoid = actor.humanBones.Select(entry => new SavedHumanPose {
                    role = entry.Key.ToString(),
                    worldDelta = (facing * unplace * HumanoidBindRotation.RotationBasis(entry.Value) *
                        Quaternion.Inverse(actor.bindPose[entry.Value].WorldBasis) * actor.humanForward).normalized
                }).ToArray();
                Vector3 world = hip.position;
                if (actor.placementRoot) world = actor.placementRoot.InverseTransformPoint(world);
                Vector3 rest = actor.avatar.transform.TransformPoint(actor.bindPositions[hip]);
                if (actor.placementRoot) rest = actor.placementRoot.InverseTransformPoint(rest);
                pose.hipsOffset = facing * (world - rest) / actor.hipsHeight;
            }
            ValidatePoseFile(pose);
            WriteFile(path, Encoding.UTF8.GetBytes(JsonUtility.ToJson(pose, true)));
        }

        static void ValidatePoseFile(SavedPose pose)
        {
            if (pose == null || pose.format != "AvaAvaDance pose 1" || pose.bones == null && pose.morphs == null)
                throw new InvalidDataException("AvaAvaDanceのポーズ形式を選択してください。");
            if (pose.hasIkState && pose.disabledIK != null &&
                (pose.disabledIK.Length > 2048 || pose.disabledIK.Any(string.IsNullOrEmpty)))
                throw new InvalidDataException("ポーズの IK 設定が不正です。");
            foreach (var bone in pose.bones ?? Array.Empty<SavedPoseBone>())
                if (bone == null || bone.name == null || bone.path != null && bone.path.Any(n => n == null) ||
                    !ValidPose(new BonePose { Position = bone.position, Rotation = bone.rotation }))
                    throw new InvalidDataException("ポーズのボーン名または位置・回転が不正です。");
            if (pose.humanoid != null)
            {
                var seen = new HashSet<HumanBodyBones>();
                foreach (var bone in pose.humanoid)
                    if (bone == null || !Enum.TryParse<HumanBodyBones>(bone.role, out var role) || role < 0 ||
                        role >= HumanBodyBones.LastBone || !seen.Add(role) ||
                        !ValidPose(new BonePose { Rotation = bone.worldDelta, Position = pose.hipsOffset }))
                        throw new InvalidDataException("ポーズの Humanoid 対応または姿勢が不正です。");
            }
            foreach (var morph in pose.morphs ?? Array.Empty<SavedPoseMorph>())
                if (morph == null || morph.name == null || !float.IsFinite(morph.weight))
                    throw new InvalidDataException("ポーズの表情名またはウェイトが不正です。");
        }

        void LoadPoseFile(string path)
        {
            if (!path.EndsWith(".avapose", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("ポーズの読み込みには .avapose を指定してください。");
            var values = ReadPoseValues(actor, ReadMmdFile(path), frame, out var report, draft: true);
            SetDraftValues(values);
            status.text = "ポーズ適用（未登録）　" + report;
        }

        static string[] DrivenIkHandles(Actor owner, IEnumerable<Transform> driven) =>
            owner.ikChains.Where(c => driven.Any(t => c.Tip.IsChildOf(t))).Select(c => c.Handle.Track.Name).ToArray();

        static Dictionary<MotionTrack, object> ReadPoseValues(Actor owner, byte[] bytes, int at, out string report, bool draft = false)
        {
            var pose = JsonUtility.FromJson<SavedPose>(Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF'));
            ValidatePoseFile(pose);
            var paths = owner.bones.ToLookup(b => PosePathKey(PoseBonePath(owner, b.Joint)), StringComparer.Ordinal);
            var names = owner.bones.ToLookup(b => b.Joint.name, StringComparer.Ordinal);
            var morphs = owner.modelTracks.OfType<MotionTrack<float>>().ToLookup(MorphName, StringComparer.Ordinal);
            var values = new Dictionary<MotionTrack, object>();
            int missing = 0, ambiguous = 0;
            bool retarget = pose.humanoid?.Length > 0 && !string.IsNullOrEmpty(pose.rigHash) &&
                pose.rigHash != owner.rigProfile?.sourceHash;
            if (retarget)
            {
                var bindings = owner.bones.ToDictionary(b => b.Joint);
                var mapped = pose.humanoid.Select(b => (id: (HumanBodyBones)Enum.Parse(typeof(HumanBodyBones), b.role), b.worldDelta))
                    .Where(pair => owner.humanBones.ContainsKey(pair.id) && bindings.ContainsKey(owner.humanBones[pair.id]))
                    .ToDictionary(pair => owner.humanBones[pair.id], pair => pair);
                missing = pose.humanoid.Length - mapped.Count;
                foreach (var entry in mapped)
                {
                    Transform joint = entry.Key;
                    var binding = bindings[joint];
                    var parent = joint.parent;
                    while (parent != null && !mapped.ContainsKey(parent)) parent = parent.parent;
                    var local = parent == null ? entry.Value.worldDelta : Quaternion.Inverse(mapped[parent].worldDelta) * entry.Value.worldDelta;
                    var bind = owner.bindPose[joint];
                    var basis = Quaternion.Inverse(owner.humanForward) * bind.WorldBasis;
                    var value = BonePose.Rest;
                    value.Rotation = (Quaternion.Inverse(binding.RestRotation) * bind.Local *
                        Quaternion.Inverse(basis) * local * basis).normalized;
                    if (entry.Value.id == HumanBodyBones.Hips)
                        value.Position = owner.hipsParentInverse.MultiplyVector(owner.humanForward * (pose.hipsOffset * owner.hipsHeight));
                    values.Add(binding.Track, value);
                }
            }
            foreach (var saved in retarget ? Array.Empty<SavedPoseBone>() : pose.bones ?? Array.Empty<SavedPoseBone>())
            {
                var matches = saved.path == null ? Array.Empty<BoneBinding>() : paths[PosePathKey(saved.path)].ToArray();
                if (matches.Length == 0) matches = names[saved.name].ToArray();
                if (matches.Length != 1) { if (matches.Length == 0) missing++; else ambiguous++; continue; }
                var track = matches[0].Track;
                if (values.ContainsKey(track)) throw new InvalidDataException("同じボーンがポーズ内で重複しています。");
                var value = draft ? track.Current : track.Sample(at); value.Position = saved.position; value.Rotation = saved.rotation;
                values.Add(track, value);
            }
            foreach (var saved in pose.morphs ?? Array.Empty<SavedPoseMorph>())
            {
                var matches = morphs[saved.name].ToArray();
                if (matches.Length != 1) { if (matches.Length == 0) missing++; else ambiguous++; continue; }
                if (values.ContainsKey(matches[0])) throw new InvalidDataException("同じ表情がポーズ内で重複しています。");
                values.Add(matches[0], saved.weight);
            }
            if (values.Count == 0)
                throw new InvalidDataException($"一致するボーン・表情がありません。一致なし {missing}、同名で特定できない項目 {ambiguous}");
            int applied = values.Count;
            if (owner.modelSwitch != null)
            {
                var state = draft ? owner.modelSwitch.Current : owner.modelSwitch.Sample(at);
                bool sameRig = pose.hasIkState && !string.IsNullOrEmpty(pose.rigHash) && pose.rigHash == owner.rigProfile?.sourceHash;
                var affected = sameRig ? pose.disabledIK ?? Array.Empty<string>() :
                    DrivenIkHandles(owner, owner.bones.Where(b => values.ContainsKey(b.Track)).Select(b => b.Joint));
                if (sameRig || affected.Length > 0)
                {
                    state.DisabledIK = sameRig ? affected : (state.DisabledIK ?? Array.Empty<string>()).Union(affected).ToArray();
                    values.Add(owner.modelSwitch, state);
                }
            }
            report = $"{applied} トラック適用　一致なし {missing}・同名未適用 {ambiguous}";
            return values;
        }
    }
}
