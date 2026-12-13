using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

namespace AvaAvaDance.Import
{
    internal sealed class HumanoidSkeletonMotion
    {
        internal readonly int[] Parents;
        internal readonly Dictionary<HumanBodyBones, int> Bones;
        internal readonly Matrix4x4[] Rest;
        internal readonly Matrix4x4[] World;
        internal readonly Quaternion Facing;
        internal readonly float Height;
        internal readonly double Duration;
        readonly Action<double, Matrix4x4[]> sample;

        internal HumanoidSkeletonMotion(string[] names, int[] parents, Matrix4x4[] local, double duration,
            Action<double, Matrix4x4[]> sample, Dictionary<string,string> meta = null)
        {
            Parents = parents;
            Bones = Map(names, meta);
            Rest = local;
            ToWorld(Rest);
            World = new Matrix4x4[names.Length];
            Duration = duration;
            this.sample = sample;
            if (!Bones.TryGetValue(HumanBodyBones.Hips, out int hip))
                throw new InvalidDataException("Humanoid の腰ボーンを特定できません。");
            Vector3 Point(int i) => Rest[i].GetColumn(3);
            Height = Point(hip).y;
            if (Height < 1e-5f && Bones.TryGetValue(HumanBodyBones.LeftFoot, out int foot))
                Height = Point(hip).y - Point(foot).y;
            if (!(Height > 1e-5f)) throw new InvalidDataException("腰の基準高を取得できません。");
            Facing = Quaternion.identity;
            if ((Bones.TryGetValue(HumanBodyBones.LeftUpperArm, out int l) && Bones.TryGetValue(HumanBodyBones.RightUpperArm, out int r)) ||
                (Bones.TryGetValue(HumanBodyBones.LeftUpperLeg, out l) && Bones.TryGetValue(HumanBodyBones.RightUpperLeg, out r)))
            {
                var forward = Vector3.Cross(Point(r) - Point(l), Vector3.up);
                if (forward.sqrMagnitude > 1e-10f) Facing = Quaternion.LookRotation(forward);
            }
        }

        void ToWorld(Matrix4x4[] matrices)
        {
            for (int i = 0; i < matrices.Length; i++)
            {
                int p = Parents[i];
                if (p >= i || p < -1) throw new InvalidDataException("モーションの親子関係が不正です。");
                if (p >= 0) matrices[i] = matrices[p] * matrices[i];
            }
        }

        internal void Sample(double seconds)
        {
            sample(Math.Min(seconds, Duration), World);
            ToWorld(World);
        }

        static readonly Dictionary<string,HumanBodyBones> aliases = BoneAliases();
        static Dictionary<string,HumanBodyBones> BoneAliases()
        {
            var names = new Dictionary<string,HumanBodyBones>(StringComparer.OrdinalIgnoreCase);
            for (var id = HumanBodyBones.Hips; id < HumanBodyBones.LastBone; id++) names[id.ToString()] = id;
            void Alias(string name, string role) => names[name] = (HumanBodyBones)Enum.Parse(typeof(HumanBodyBones), role);
            Alias("Pelvis","Hips"); Alias("Spine1","Chest"); Alias("Spine2","UpperChest");
            foreach (string side in new[] {"Left","Right"})
            {
                foreach (var (source,role) in new[] {("UpLeg","UpperLeg"),("Leg","LowerLeg"),("ToeBase","Toes"),
                    ("Arm","UpperArm"),("ForeArm","LowerArm"),("Collar","Shoulder"),("Thigh","UpperLeg"),("Shin","LowerLeg")})
                    Alias(side+source, side+role);
                foreach (string finger in new[] {"Thumb","Index","Middle","Ring","Little","Pinky"})
                    for (int n=0; n<3; n++)
                        Alias(side+"Hand"+finger+(n+1), side+(finger=="Pinky"?"Little":finger)+new[]{"Proximal","Intermediate","Distal"}[n]);
            }
            return names;
        }

        internal static Dictionary<string, string> ResolveFbxBoneNames(string[] names, string meta)
        {
            var mapping = HumanoidPreview.BoneMap(meta);
            var missing = mapping.Values.Except(names).ToHashSet();
            if (missing.Count == 0) return mapping;

            var duplicates = new Dictionary<string, int>();
            for (int i = 1; i < names.Length; i++)
            {
                string name = names[i];
                if (duplicates.TryAdd(name, 0)) continue;
                string numbered = name + " " + ++duplicates[name];
                if (missing.Contains(numbered)) names[i] = numbered;
            }
            return mapping;
        }

        static string SkeletonPrefix(string[] names)
        {
            var nodes = new HashSet<string>(names, StringComparer.OrdinalIgnoreCase);
            string prefix = null;
            foreach (var name in nodes)
            {
                if (!name.EndsWith("_Hips", StringComparison.OrdinalIgnoreCase)) continue;
                string candidate = name.Substring(0, name.Length - "Hips".Length);
                bool HasLeg(string side) => nodes.Contains(candidate + side + "UpLeg") || nodes.Contains(candidate + side + "UpperLeg");
                if (!nodes.Contains(candidate + "Spine") || !HasLeg("Left") || !HasLeg("Right")) continue;
                if (prefix != null) return null;
                prefix = candidate;
            }
            return prefix;
        }

        internal static Dictionary<HumanBodyBones,int> Map(string[] names, Dictionary<string,string> meta)
        {
            var result = new Dictionary<HumanBodyBones,int>();
            if (meta != null)
                foreach (var pair in meta)
                    if (aliases.TryGetValue(pair.Key.Replace(" ",""), out var role))
                    {
                        int i = Array.IndexOf(names, pair.Value);
                        if (i >= 0) result[role] = i;
                    }
            var explicitRoles = result.Keys.ToHashSet();
            var explicitNodes = result.Values.ToHashSet();
            var ambiguous = new HashSet<HumanBodyBones>();
            string prefix = SkeletonPrefix(names);
            for (int i=0; i<names.Length; i++)
            {
                int start = prefix != null && names[i].StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                    ? prefix.Length : names[i].LastIndexOf(':') + 1;
                string name = names[i].Substring(start).Replace("_","").Replace(" ","");
                if (name.StartsWith("JBipC", StringComparison.Ordinal)) name = name.Substring(5);
                else if (name.StartsWith("JBipL", StringComparison.Ordinal)) name = "Left" + name.Substring(5);
                else if (name.StartsWith("JBipR", StringComparison.Ordinal)) name = "Right" + name.Substring(5);
                if (!aliases.TryGetValue(name, out var id) || explicitRoles.Contains(id) || explicitNodes.Contains(i)) continue;
                if (!result.TryAdd(id, i)) ambiguous.Add(id);
            }
            foreach (var id in ambiguous) result.Remove(id);
            return result;
        }
    }
}
