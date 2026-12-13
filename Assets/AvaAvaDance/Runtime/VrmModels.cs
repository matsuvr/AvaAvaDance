using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AvaAvaDance.Import;
using UniGLTF;
using UniHumanoid;
using UniVRM10;
using UniJSON;
using UnityEngine;
using Asset = AvaAvaDance.Import.UnityPackageReader.PackageAsset;

namespace AvaAvaDance
{
    public sealed partial class DanceApp
    {
        static Asset ReadModelFile(string path, bool effect = false)
        {
            var bytes = !effect && GltfAvatar.Supports(path) ? GltfAvatar.Read(path) :
                Ava.Extensions.BoundedFile.Read(path, (int)UnityPackageReader.MaxFileBytes);
            if (bytes.Length == 0) throw new InvalidDataException("ファイルが空です。");
            string name = Path.GetFileName(path);
            if (!effect && name.EndsWith(".gltf", StringComparison.OrdinalIgnoreCase)) name = Path.ChangeExtension(name, ".glb");
            return new Asset(Guid.NewGuid().ToString("N"), name, bytes, null) { ContainerPath = Path.GetFullPath(path) };
        }

        static IEnumerable<HumanBodyBones> MissingAvatarBones(Func<HumanBodyBones, bool> present)
        {
            for (int i = 0; i < (int)HumanBodyBones.LastBone; ++i)
                if (HumanTrait.RequiredBone(i) && !present((HumanBodyBones)i)) yield return (HumanBodyBones)i;
        }

        static void RequireAvatarBones(Func<HumanBodyBones, bool> present)
        {
            var missing = MissingAvatarBones(present).ToArray();
            if (missing.Length > 0)
                throw new InvalidDataException("Humanoid アバターの必須ボーンがありません。 " + string.Join(", ", missing));
        }

        static void RequireHumanoid(GameObject root, Vrm10Instance vrm, Dictionary<HumanBodyBones, Transform> bones)
        {
            RequireAvatarBones(bones.ContainsKey);
            var avatar = vrm != null
                ? root.GetComponent<Animator>()?.avatar
                : HumanoidLoader.BuildHumanAvatarFromMap(root.transform, bones.Select(b => (b.Value, b.Key)));
            try { RequireValidHumanAvatar(avatar); }
            finally
            {
                if (vrm == null) Destroy(avatar);
            }
        }

        static void RequireValidHumanAvatar(Avatar avatar)
        {
            if (!avatar || !avatar.isValid || !avatar.isHuman)
                throw new InvalidDataException("Unity Humanoid Avatar を構築できません。ボーンの割り当てと親子関係を確認してください。");
        }

        async Task<(Vrm10Instance vrm, bool useMeshMorphs)> LoadVrmAsync(Asset model, List<MissingMaterialShader> missing, IAwaitCaller caller, CancellationToken cancellation, bool requireHumanoid)
        {
            using var data = await caller.Run(() => new GlbBinaryParser((byte[])model.Data.Clone(), "avatar").Parse());
            cancellation.ThrowIfCancellationRequested();
            if (data.GLTF.buffers.Any(b => !Embedded(b.uri)) || data.GLTF.images.Any(i => !Embedded(i.uri)))
                throw new InvalidDataException("画像とバッファを内蔵した VRM を選択してください。");
            RigFiles.ValidateHierarchy(RigFiles.GltfParents(data.GLTF.nodes));
            bool useMeshMorphs = GltfAvatar.ResolveHumanoid(data.GLTF, model.Path);
            if (requireHumanoid && data.GLTF.extensions is glTFExtensionImport extensions)
            {
                foreach (var extension in extensions.ObjectItems())
                {
                    string name = extension.Key.GetString();
                    if (name != "VRM" && name != "VRMC_vrm") continue;
                    var roles = RigFiles.VrmHumanNodes(name, extension.Value)
                        .Where(b => (uint)b.node < data.GLTF.nodes.Count)
                        .Select(b => b.role).ToHashSet(StringComparer.OrdinalIgnoreCase);
                    RequireAvatarBones(role => roles.Contains(role.ToString()));
                }
            }
            var vrm = await Vrm10.LoadGltfDataAsync(data, canLoadVrm0X: true,
                controlRigGenerationOption: ControlRigGenerationOption.None, awaitCaller: caller,
                materialGenerator: new VrmMaterialGenerator(data,shaderLibrary,missing), ct: cancellation);
            if (vrm == null) throw new InvalidDataException("VRM モデルを読み込めません。");
            if(missing.Count>0)
            {
                var used=vrm.GetComponentsInChildren<Renderer>(true).SelectMany(r=>r.sharedMaterials).ToHashSet();
                missing.RemoveAll(request=>!used.Contains(request.Material));
            }
            if (vrm.TryGetComponent<Animator>(out var animator)) animator.enabled = false;
            return (vrm, useMeshMorphs);
        }

        static bool Embedded(string uri) => string.IsNullOrEmpty(uri) || uri.StartsWith("data:", StringComparison.Ordinal);

        static Dictionary<HumanBodyBones, Transform> MapHumanBones(GameObject root, Vrm10Instance vrm, string meta)
        {
            var result = new Dictionary<HumanBodyBones, Transform>();
            if (vrm == null)
            {
                var nodes = root.GetComponentsInChildren<Transform>(true);
                var names = nodes.Select(t => t.name).ToArray();
                var mapping = HumanoidSkeletonMotion.ResolveFbxBoneNames(names, meta);
                var bones = HumanoidSkeletonMotion.Map(names, mapping);
                foreach (int i in bones.Values)
                    if (nodes[i].name != names[i]) nodes[i].name = names[i];
                return bones.ToDictionary(k => k.Key, k => nodes[k.Value]);
            }
            for (var id = HumanBodyBones.Hips; id < HumanBodyBones.LastBone; id++)
            {
                if (vrm.TryGetBoneTransform(id, out var t)) result.Add(id, t);
            }
            return result;
        }

        static Quaternion HumanoidFacing(Dictionary<HumanBodyBones, Transform> bones, Vector3 forward)
        {
            if (bones.TryGetValue(HumanBodyBones.RightUpperArm, out var right) &&
                bones.TryGetValue(HumanBodyBones.LeftUpperArm, out var left))
            {
                var facing = Vector3.Cross(right.position - left.position, Vector3.up);
                if (facing.sqrMagnitude > 1e-10f) forward = facing.normalized;
            }
            return Quaternion.LookRotation(forward, Vector3.up);
        }
    }
}
