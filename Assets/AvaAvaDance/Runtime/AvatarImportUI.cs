using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using AvaAvaDance.Import;
using UniGLTF;
using UniVRM10;
using UnityEngine;
using AvaAvaDance.Bindings;

namespace AvaAvaDance
{
    public sealed partial class DanceApp
    {
        private GameObject previewRig;
        private Camera previewCamera;
        private RenderTexture previewTexture;
        private WorkspaceNode importDialog;
        private Button loadButton, removeButton;

        private bool importing;

        private void SetupAvatarImport(WorkspaceNode model, WorkspaceNode target)
        {
            SetupShaders();
            loadButton = model.Query<Button>().First(b => b.text == "読込");
            loadButton.SetEnabled(true);
            loadButton.tooltip = "VRM、glTF / GLB、unitypackage の Humanoid アバター、エフェクトの制御モデルを読み込みます";
            loadButton.clicked += PickPackage;
            removeButton = model.Query<Button>().First(b => b.text == "削除");
            removeButton.tooltip = "読み込んだ表示モデルを削除";
            removeButton.clicked += RemoveCurrentAvatar;
            removeButton.SetEnabled(false);
            var resize = target.schedule.Execute(ResizePreview);
            resize.Pause();
            target.RegisterCallback<GeometryChangedEvent>(_ => resize.ExecuteLater(0));
            SetupViewportInput(target);
        }

        private void PickPackage() => ImportPickedPackage(null);

        private async void ImportPickedPackage(string droppedFile, WorkspaceNode dropTarget = null, bool windowDrop = false,
            (Actor owner, int? frame) drop = default)
        {
            if (importing || shaderInstalling) return;
            try
            {
                string path = droppedFile ?? PackageFileDialog.Open("モデルを選択", string.Join(";",new[]{"unitypackage","vrm","gltf","glb","avaeffect"}.Concat(modelEffectFormats.Values.SelectMany(f=>f.Extensions))));
                if (string.IsNullOrEmpty(path)) return;
                if (UnsupportedMmdFile(path)) { status.text = UnsupportedMmdMessage; return; }
                importing = true; loadButton.SetEnabled(false);
                if(FindModelEffect(path)!=null){ImportModelEffect(path);return;}
                if (GltfAvatar.Supports(path) || IsController(path))
                {
                    status.text = "モデル読込中…";
                    await ImportModelFileAsync(path);
                    return;
                }
                status.text = "パッケージ検査中（外部送信なし）…";
                var assets = await Task.Run(() => UnityPackageReader.Read(path));
                if (this == null) return;
                var installer = assets.FirstOrDefault(a => a.Path == VpmInstaller.ConfigPath);
                if (installer != null && !assets.Any(a => a.HasFile(".fbx") || a.HasFile(".anim")) &&
                    !await Task.Run(() => UnityMeshAvatar.Choices(assets).Any()))
                {
                    status.text = await InstallVpm(installer);
                    return;
                }
                if (windowDrop && IsShaderPackageDrop(assets,dropTarget==null || dropTarget==viewport))
                {
                    status.text=await LoadShaderAssets(assets);
                    return;
                }
                if (windowDrop && dropTarget == null)
                {
                    status.text = "アバターやモーション素材は対応する領域にドロップしてください。";
                    return;
                }
                if (dropTarget != null && dropTarget != viewport)
                {
                    OpenMotionMaterial(path, assets, drop);
                    return;
                }
                if (dropTarget == viewport && drawOrder.Count > 0)
                {
                    ShowDialog(Path.GetFileName(path), out var body);
                    Action(body, AnimationLabel("モーション素材として挿入", "Insert motion material"), true, () => { CloseDialog(); OpenMotionMaterial(path, assets, drop); });
                    Action(body, AnimationLabel("アバターとして読み込む", "Import avatar"), true, () => { CloseDialog(); ImportPickedPackage(path); });
                    Action(body, AnimationLabel("キャンセル", "Cancel"), true, CloseDialog);
                    return;
                }
                var choices = await Task.Run(() => PackageAvatar.Choices(assets, assets.Where(IsHumanoidFbx))
                    .Concat(UnityMeshAvatar.Choices(assets))
                    .GroupBy(choice => choice.Prefab ?? choice.Model).Select(group => group.First()).ToList());
                if (choices.Count == 0) throw new InvalidDataException("パッケージ内に Humanoid FBX、VRM、またはスキン付き Mesh を参照する Prefab がありません。");
                if (this != null) ShowModelSelection(assets, choices);
            }
            catch (Exception ex) { if (this != null) ReportActionError("読込中止: ", ex); }
            finally { importing = false; if (loadButton != null) loadButton.SetEnabled(true); }
        }

        static bool IsHumanoidFbx(UnityPackageReader.PackageAsset model) =>
            model.HasFile(".fbx") && FbxNative.HasModelImporter(model.Meta) &&
            Regex.IsMatch(model.Meta, @"(?m)^  animationType: 3[ \t]*\r?$") &&
            !Regex.IsMatch(model.Meta, @"(?m)^  avatarSetup: 0[ \t]*\r?$");

        internal static bool IsShaderPackageDrop(List<UnityPackageReader.PackageAsset> assets,bool acceptMixed)
        {
            if (!assets.Any(asset => asset.HasFile(".shader")) || assets.Any(asset => asset.HasFile(".anim"))) return false;
            if (UnityMeshAvatar.Choices(assets).Any()) return false;
            var models = assets.Where(asset => asset.HasFile(".fbx")).ToArray();
            if (models.Length == 0) return true;
            return acceptMixed && PackageAvatar.Choices(assets,models).All(choice => choice.Prefab == null) &&
                models.All(m => m.Meta != null && Regex.IsMatch(m.Meta, @"(?m)^  externalObjects: \{\}\r?$") &&
                    !Regex.IsMatch(m.Meta, @"(?m)^  animationType: 3\r?$"));
        }

        private void ShowModelSelection(List<UnityPackageReader.PackageAsset> assets, List<PackageAvatar> models)
        {
            importDialog?.RemoveFromHierarchy();
            importDialog = new ScrollView(ScrollViewMode.Vertical); importDialog.AddToClassList("import-dialog");
            var root = MenuRoot; root.Add(importDialog);
            importDialog.Add(new Label("読み込むアバターを選択"));
            var list = new ScrollView(ScrollViewMode.Vertical);
            list.AddToClassList("fbx-list");
            importDialog.Add(list);
            var choice = new RadioButtonGroup(null, models.Select(m => m.Model.HasFile(".fbx") ? m.Label : m.Model.Path).ToList());
            list.Add(choice);
            choice.value = 0;
            var warning = new Label("利用・変換が許可されたアバターのみ読み込んでください。"); importDialog.Add(warning);
            var consent = new Toggle("このアプリで利用できるアバターです"); importDialog.Add(consent);
            var row = Box(importDialog, "import-actions", "row");
            var load = new Button(async () =>
            {
                if (importing || shaderInstalling) return;
                try
                {
                    var selected=models[choice.value];
                    importing = true;
                    importDialog.SetEnabled(false);
                    status.text = "モデル読込中…";
                    await ImportModelAsync(selected.Model, assets, selected.Prefab);
                    importDialog.RemoveFromHierarchy(); importDialog = null;
                    ShowImportDependencies(actor);
                }
                catch (Exception ex) { ReportActionError("アバター読込失敗: ", ex); }
                finally { importing = false; importDialog?.SetEnabled(true); }
            }) { text = "読み込む" }; load.SetEnabled(false); row.Add(load);
            consent.RegisterValueChangedCallback(e => load.SetEnabled(e.newValue));
            row.Add(new Button(() => { importDialog.RemoveFromHierarchy(); importDialog = null; status.text = "読込をキャンセルしました。"; }) { text = "キャンセル" });
            status.text = models.Count + " 件の読込候補を検出。パッケージ内のコードは実行しません。";
        }

        private async Task PreparePackageShadersAsync(List<UnityPackageReader.PackageAsset> assets,
            HashSet<string> needed, ModelShaderImport stage)
        {
            try { await CompilePackageShaders(assets, needed, stage); }
            catch (InvalidDataException ex) when (ex.Message.Contains("X1507") || ex.Message.Contains(" needs UsePass "))
            {
                foreach (var source in assets.Where(a => a.HasFile(".shader") && needed.Contains(a.Guid)))
                {
                    var active = shaderLibrary.Resolve(source.Guid);
                    if (active == null) continue;
                    var digest = shaderLibrary.GetEntry(active.name)?.variantSource;
                    string cache = Path.Combine(WorkspacePreferences.VpmDirectory, "CompilerHeaders", "VariantSources");
                    if (!ShaderVariantSources.MatchesShader(cache, digest, source))
                        throw new InvalidDataException("同梱シェーダーは導入済みの版と異なり、依存ファイルが不足しています。必要な版を先に追加してください。", ex);
                }
                Debug.LogWarning("同梱シェーダーの依存ファイルが不足しています。"+ex.Message);
            }
        }

        private async Task ImportModelFileAsync(string path)
        {
            var cancellation = destroyCancellationToken;
            var model = await Task.Run(() => ReadModelFile(path), cancellation);
            cancellation.ThrowIfCancellationRequested();
            await ImportModelAsync(model, new List<UnityPackageReader.PackageAsset> { model }, null);
        }

        private async Task ImportModelAsync(UnityPackageReader.PackageAsset model, List<UnityPackageReader.PackageAsset> assets,
            UnityPackageReader.PackageAsset prefab, IAwaitCaller caller = null, bool newImport = true)
        {
            caller ??= new RuntimeOnlyAwaitCaller(1f / 120f);
            if (IsController(model.Path))
            {
                await AttachModelAsync(model, assets, prefab, caller);
                return;
            }
            if (drawOrder.Count >= 255) throw new InvalidDataException("モデルは255体までです。");
            var missing = new List<MissingMaterialShader>();
            var cancellation = destroyCancellationToken;
            Vrm10Instance vrm = null;
            bool useMeshMorphs = false;
            GameObject candidate;
            var assembly = prefab == null ? default : await caller.Run(() => PackageAvatar.ReadParts(assets, model, prefab));
            cancellation.ThrowIfCancellationRequested();
            if (GltfAvatar.Supports(model.Path))
            {
                (vrm, useMeshMorphs) = await LoadVrmAsync(model, missing, caller, cancellation, newImport);
                candidate = vrm.gameObject;
            }
            else if (model.HasFile(".prefab") && model == prefab)
                candidate = await UnityMeshAvatar.LoadAsync(assembly.Expanded, assets, caller);
            else
            {
                if (newImport && !IsHumanoidFbx(model))
                    throw new InvalidDataException("Unity で Humanoid に設定された FBX を選択してください。");
                candidate = await FbxNative.LoadAsync(model.Data, Path.GetFileNameWithoutExtension(model.Path), FbxNative.HasModelImporter(model.Meta), caller);
            }
            Dictionary<HumanBodyBones, Transform> human;
            try
            {
                cancellation.ThrowIfCancellationRequested();
                human = MapHumanBones(candidate, vrm, model.Meta);
                if (newImport) RequireHumanoid(candidate, vrm, human);
                if (prefab != null)
                    await AttachAvatarParts(candidate, human, model, assets, assembly, caller);
                cancellation.ThrowIfCancellationRequested();
            }
            catch
            {
                Destroy(candidate);
                throw;
            }
            using var stage = newImport && vrm == null ? new ModelShaderImport(this) : null;
            await AttachModelAsync(model, assets, assembly.Expanded, caller, candidate, human, vrm, missing, useMeshMorphs, stage);
        }

        private static async Task AttachAvatarParts(GameObject candidate, Dictionary<HumanBodyBones, Transform> human,
            UnityPackageReader.PackageAsset model, List<UnityPackageReader.PackageAsset> assets,
            (UnityPackageReader.PackageAsset Expanded, long PrimaryInstance, List<PackageAvatar.Part> Parts) assembly, IAwaitCaller caller)
        {
            var owner = candidate.GetComponent<FbxOwnedResources>();
            static string NodePath(Transform root, Transform child)
            {
                var names = new Stack<string>();
                for (var node = child; node != root; node = node.parent)
                    if (!string.IsNullOrEmpty(node.name)) names.Push(node.name);
                return string.Join("/", names);
            }
            void RecordRenderers(GameObject root, string guid, long instanceId)
            {
                foreach (var renderer in root.GetComponentsInChildren<Renderer>(true))
                {
                    owner.RendererPaths.Add(renderer, NodePath(root.transform, renderer.transform));
                    owner.ModelGuids.Add(renderer, guid);
                    owner.InstanceIds.Add(renderer, instanceId);
                }
            }
            if (model.HasFile(".fbx")) RecordRenderers(candidate, model.Guid, assembly.PrimaryInstance);
            var primary = candidate.GetComponentsInChildren<Transform>(true)
                .Where(t => t.name.Length != 0 && !t.TryGetComponent<Renderer>(out _))
                .GroupBy(t => t.name, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() == 1)
                .ToDictionary(g => g.Key, g => g.Single(), StringComparer.OrdinalIgnoreCase);
            Dictionary<long, Transform> sourceBones = null;
            Transform SourceBone(long id)
            {
                if (sourceBones == null)
                {
                    sourceBones = new Dictionary<long, Transform>
                    {
                        [ModelFileId.Hash("Type:Transform->//RootNode/root/Transform0")] = candidate.transform
                    };
                    foreach (var joint in primary.Values)
                    {
                        string path = NodePath(candidate.transform, joint);
                        if (path.Length == 0) continue;
                        sourceBones[ModelFileId.Hash("Type:Transform->//RootNode/root/" + path + "/Transform0")] = joint;
                    }
                    foreach (var bone in PackageAvatar.BoneNames(model.Meta))
                        if (primary.TryGetValue(bone.Value, out var mapped)) sourceBones.TryAdd(bone.Key, mapped);
                }
                return sourceBones.TryGetValue(id, out var result) ? result : null;
            }
            if (model.HasFile(".fbx"))
                await UnityMeshAvatar.AttachAsync(candidate, assembly.Expanded, assets, caller, model, primary, SourceBone);
            foreach (var instance in assembly.Parts)
            {
                await caller.NextFrameIfTimedOut();
                var part = instance.Model;
                Transform parent = null;
                if (instance.Placement is { } placement)
                {
                    if (placement.ParentSource != 0) parent = SourceBone(placement.ParentSource);
                    if (parent == null) primary.TryGetValue(placement.Parent, out parent);
                    if (parent == null && !instance.Rigged) continue;
                }
                var extra = await FbxNative.LoadAsync(part.Data, Path.GetFileNameWithoutExtension(part.Path),
                    FbxNative.HasModelImporter(part.Meta), caller);
                extra.transform.SetParent(candidate.transform, false);
                RecordRenderers(extra, part.Guid, instance.InstanceId);
                if (instance.Placement is { } local && parent != null)
                {
                    var imported = extra.transform.GetChild(0);
                    if (imported.childCount == 1 && imported.GetChild(0).TryGetComponent<MeshRenderer>(out var renderer) &&
                        !Regex.IsMatch(part.Meta ?? "", @"(?m)^  preserveHierarchy: 1\r?$"))
                    {
                        owner.RendererPaths[renderer] = "";
                        var pivot = imported.GetChild(0);
                        pivot.localPosition = Vector3.zero;
                        pivot.localRotation = Quaternion.identity;
                    }
                    extra.transform.SetParent(parent, false);
                    extra.transform.localPosition = new Vector3(local.Position[0], local.Position[1], local.Position[2]);
                    extra.transform.localRotation = new Quaternion(local.Rotation[0], local.Rotation[1], local.Rotation[2], local.Rotation[3]).normalized;
                    extra.transform.localScale = new Vector3(local.Scale[0], local.Scale[1], local.Scale[2]);
                    continue;
                }
                var bindings = new Dictionary<Transform, Transform>();
                foreach (var bone in MapHumanBones(extra, null, part.Meta))
                    if (human.TryGetValue(bone.Key, out var target)) bindings[bone.Value] = target;
                foreach (var transform in extra.GetComponentsInChildren<Transform>(true))
                    if (!transform.TryGetComponent<Renderer>(out _) && primary.TryGetValue(transform.name, out var target) &&
                        Vector3.Distance(transform.position, target.position) < .01f)
                        bindings.TryAdd(transform,target);
                foreach (var renderer in extra.GetComponentsInChildren<Renderer>(true))
                {
                    if (!(renderer is SkinnedMeshRenderer skin)) continue;
                    var bones = skin.bones;
                    var poses = skin.sharedMesh.bindposes;
                    for (int i = 0; i < bones.Length; i++)
                    {
                        if (!bindings.TryGetValue(bones[i], out var target)) continue;
                        poses[i] = target.worldToLocalMatrix * bones[i].localToWorldMatrix * poses[i];
                        bones[i] = target;
                    }
                    skin.bones = bones;
                    skin.sharedMesh.bindposes = poses;
                }
                foreach (var pair in bindings)
                {
                    var joint = pair.Key;
                    for (int i = joint.childCount - 1; i >= 0; i--)
                    {
                        var child = joint.GetChild(i);
                        if (!bindings.ContainsKey(child)) child.SetParent(pair.Value, true);
                    }
                    joint.name = extra.name + "/" + joint.name;
                }
            }
        }

        private async Task AttachModelAsync(UnityPackageReader.PackageAsset model, List<UnityPackageReader.PackageAsset> assets,
            UnityPackageReader.PackageAsset prefab, IAwaitCaller caller, GameObject candidate = null, Dictionary<HumanBodyBones, Transform> human = null,
            Vrm10Instance vrm = null, List<MissingMaterialShader> missing = null, bool useMeshMorphs = false,
            ModelShaderImport stage = null)
        {
            if (drawOrder.Count >= 255)
            {
                if (candidate != null) Destroy(candidate);
                throw new InvalidDataException("モデルは255体までです。");
            }
            var previousActor=actor;
            var previousFront = front;
            var previousView = modelView;
            var previousCameraView = useCameraView;
            string name = Path.GetFileNameWithoutExtension(model.Path);
            missing ??= new List<MissingMaterialShader>();
            var descriptor=IsController(model.Path)?Controller(model.Data):null;
            if (descriptor?.modelEffectProvider != null) name = descriptor.alias;
            var controlJoints=new List<Transform>();
            if (descriptor != null) candidate = BuildController(descriptor, name, out controlJoints);
            candidate.name = name;
            var resources = new List<UnityEngine.Object>();
            try
            {
                var physBones = PrefabPhysBones.Read(prefab, candidate, model);
                human ??= MapHumanBones(candidate, vrm, model.Meta);
                var jointsInFileOrder = candidate.GetComponentsInChildren<Transform>(true);
                var rigJointIndices = new Dictionary<Transform, int>(jointsInFileOrder.Length);
                for (int i = 0; i < jointsInFileOrder.Length; i++) rigJointIndices.Add(jointsInFileOrder[i], i);
                var rawRig = RigFiles.FromHierarchy(candidate.name, jointsInFileOrder, rigJointIndices, human);
                rawRig.sourceId=prefab==null?model.Guid:prefab.Guid+"/"+model.Guid;
                rawRig.shapes=vrm!=null?RigFiles.SpringShapes(candidate,rigJointIndices):physBones.Shapes.ToArray();
                RigMeasurements.FromScene(candidate,rawRig,rigJointIndices);
                rawRig.sourceHash = await caller.Run(() =>
                {
                    using var hash = System.Security.Cryptography.SHA256.Create();
                    return Convert.ToBase64String(hash.ComputeHash(model.Data));
                });
                var bindPose = human.Values.Distinct().ToDictionary(t => t, t => new HumanoidBindRotation(t));
                var bindPositions = bindPose.Keys.ToDictionary(t => t, t => candidate.transform.InverseTransformPoint(t.position));
                var facing = Vector3.forward;
                int textures = 0;
                var missingAssets = new List<PackageDependency>();
                if (vrm == null && descriptor==null)
                {
                    HumanoidPreview.TryPose(candidate, model.Meta, out facing);
                    if (stage != null) status.text = "材質とシェーダーを確認中…";
                    textures = await ApplyPackageMaterialsAsync(candidate, resources, model, assets, prefab, missing, missingAssets, caller, stage);
                    destroyCancellationToken.ThrowIfCancellationRequested();
                }
                rawRig.editRest=RigMeasurements.EditRest(rawRig,
                    RigFiles.FromHierarchy(candidate.name, jointsInFileOrder, rigJointIndices, human).joints);
                EnsurePreview();
                foreach (var t in candidate.GetComponentsInChildren<Transform>()) t.gameObject.layer = 30;
                var renderers = candidate.GetComponentsInChildren<Renderer>().Where(r => r.enabled).ToArray();
                if(descriptor==null)
                {
                    if (renderers.Length == 0) throw new InvalidDataException("表示可能なメッシュがありません。");
                    var bounds = renderers[0].bounds;
                    foreach (var renderer in renderers.Skip(1)) bounds.Encapsulate(renderer.bounds);
                    float size = Mathf.Max(bounds.size.x, bounds.size.y, bounds.size.z);
                    if (!float.IsFinite(size) || size < 0.00001f) throw new InvalidDataException("不正なモデル寸法です。");
                    candidate.transform.localScale *= 2f / size;
                    candidate.transform.position -= bounds.center * (2f / size);
                }
                else if(descriptor.coordinateSpace=="motion"){
                    candidate.transform.SetPositionAndRotation(propFloor,Quaternion.Euler(0,180,0));
                }
                BeginActor(candidate);actor.controller=descriptor;actor.rigProfile=rawRig;actor.rigJointIndices=rigJointIndices;
                var rigRoot=rawRig.editRest[0];
                var authoredRoot=Matrix4x4.TRS(new Vector3((float)rigRoot.x,(float)rigRoot.y,(float)rigRoot.z),
                    new Quaternion(rigRoot.qx,rigRoot.qy,rigRoot.qz,rigRoot.qw),
                    new Vector3(rigRoot.scaleX,rigRoot.scaleY,rigRoot.scaleZ));
                actor.rigToScene=candidate.transform.localToWorldMatrix*authoredRoot.inverse;
                actor.vrm = vrm;
                if (vrm != null)
                {
                    BindVrmNodeConstraints(actor);
                    BindSpringBoneLimits(actor);
                }
                actor.missingShaders = missing;
                actor.missingAssets = missingAssets;
                actor.humanBones = human;
                actor.bindPose = bindPose;
                actor.bindPositions = bindPositions;
                actor.humanForward = HumanoidFacing(human, facing);
                actor.motionFacing = Quaternion.Inverse(candidate.transform.rotation) * actor.humanForward;
                if (human.TryGetValue(HumanBodyBones.Hips, out var hips))
                {
                    actor.hipsParentInverse = hips.parent.worldToLocalMatrix;
                    actor.hipsHeight = hips.position.y - candidate.transform.position.y;
                }
                actor.importedResources.AddRange(resources);
                actor.importFacing = facing;
                var dynamics = BuildPhysBoneLinks(physBones, actor.physBoneJoints);
                var stretchChildren=dynamics.Values.Where(d=>d.MaxStretch>0 || d.MaxSquish>0).SelectMany(d=>d.Children);
                var joints = dynamics.Keys.Concat(stretchChildren).Concat(controlJoints).Concat(human.Values);
                if (vrm != null)
                {
                    actor.gaze = new GameObject("両目").transform;
                    actor.gaze.SetParent(human[HumanBodyBones.Head], false);
                    joints = joints.Append(actor.gaze);
                }
                BindBones(joints, actor.vrmNodeConstraints?.Joints); BindLogicalRig(); BindMorphs(useMeshMorphs);
                if(descriptor!=null)foreach(var m in descriptor.morphs){
                    var marker=m.name=="モデル消去"?candidate.transform.Find("ベース/センター/Marker"):null;
                    AddMorph(m.name,value=>{if(marker!=null)marker.localScale=Vector3.one*(1-Mathf.Clamp01(value));},m.value);
                }
                BindRig(model.Meta, dynamics);
                rawRig.morphs=actor.modelTracks.OfType<MotionTrack<float>>().Select(MorphName).ToArray();
                if(descriptor!=null)RefreshActorUI();
                actor.shadowCasters = renderers;
                foreach (var r in renderers) if (r.receiveShadows) actor.sourceShadowReceivers.Add(r);
                ApplyDrawOrder(); BindShadowRenderers(); ApplyModelDisplay();
                RememberModel(model,assets,prefab);
                RefreshMissingShaderButton();
                viewportNote.EnableInClassList("hidden", true);
                removeButton.SetEnabled(true);
                if (drawOrder.Count == 1 && cameraTrack.LastFrame == 0 && cameraTrack.Sample(0).Equals(CameraPose.Initial) && shotTrack == null)
                {
                    front = facing;
                    modelView = CameraPose.Initial;
                    useCameraView = false;
                }
                ChangeMode(true);
                if(descriptor!=null){status.text=model.Path+" / 制御ボーン "+descriptor.bones.Length+" / モーフ "+descriptor.morphs.Length;return;}
                if (vrm != null)
                {
                    ApplyVrmNodeConstraints(actor);
                    status.text = model.Path + " / " + human.Count + " ヒューマノイドボーン";
                    return;
                }
                status.text = (prefab?.Path ?? model.Path) + " / " + renderers.Length + " renderer / " + textures + " texture / " + materialReport;
                status.text += $" / PhysBone {physBones.Chains.Count}/{physBones.Components} 設定・{actor.dynamicLinks.Count} 関節";
                if(physBones.DisabledComponents>0) status.text += $"・無効 {physBones.DisabledComponents}";
                if(physBones.UnmappedComponents>0) status.text += $"・選択FBXに対応するボーンなし {physBones.UnmappedComponents}";
                Debug.Log($"AVA_PHYSBONE prefab={prefab?.Path} components={physBones.Components} mappedRoots={physBones.Chains.Count} joints={actor.dynamicLinks.Count} disabled={physBones.DisabledComponents} unmapped={physBones.UnmappedComponents}");
                int skipped = actor.avatar.GetComponent<FbxOwnedResources>().SkippedShapes;
                if (skipped > 0) status.text += " / 表情読込対象外 " + skipped;
                if (stage != null)
                {
                    stage.Commit();
                    status.text += stage.Warning;
                }
            }
            catch
            {
                if (actor.avatar == candidate)
                {
                    ClearAvatar();
                    actor = previousActor;
                    front = previousFront;
                    modelView = previousView;
                    useCameraView = previousCameraView;
                    RefreshActorUI();
                    ChangeMode(actor.avatar != null);
                }
                else
                {
                    Destroy(candidate);
                    foreach (var resource in resources) Destroy(resource);
                }
                throw;
            }
        }

        private void EnsurePreview()
        {
            if (previewRig != null) return;
            previewRig = new GameObject("Runtime preview");
            previewCamera = new GameObject("Preview camera").AddComponent<Camera>();
            previewCamera.transform.SetParent(previewRig.transform, false);
            previewCamera.cullingMask=1<<30;
            previewCamera.clearFlags=CameraClearFlags.SolidColor; previewCamera.backgroundColor=Color.white;
            previewCamera.nearClipPlane=.01f; previewCamera.farClipPlane=100; previewCamera.fieldOfView=45;
            var lamp = new GameObject("Preview light"); lamp.transform.SetParent(previewRig.transform);
            lamp.transform.rotation=Quaternion.Euler(35, -25, 0);
            previewLamp = lamp.AddComponent<Light>(); previewLamp.type = LightType.Directional; previewLamp.cullingMask = 1<<30;
            MakeFloor();
            ResizePreview();
        }
        private void ResizePreview()
        {
            if (previewCamera == null || exporting) return;
            var size = viewport.contentRect.size;
            if (!(size.x > 0 && size.y > 0))
            {
                if (previewTexture != null) return;
                size = new Vector2(640, 480);
            }
            float scale = Mathf.Min(desktopScale, 2048f / Mathf.Max(size.x, size.y));
            int w = Mathf.Max(1, Mathf.RoundToInt(size.x * scale));
            int h = Mathf.Max(1, Mathf.RoundToInt(size.y * scale));
            previewCamera.aspect = size.x / size.y;
            var desc = new RenderTextureDescriptor(w,h,RenderTextureFormat.ARGB32,24) { msaaSamples = CameraSamples };
            desc.msaaSamples = SystemInfo.GetRenderTextureSupportedMSAASampleCount(desc);
            if (previewTexture == null || previewTexture.width != w || previewTexture.height != h || previewTexture.antiAliasing != desc.msaaSamples)
            {
                if (previewTexture != null) { previewTexture.Release(); Destroy(previewTexture); }
                previewTexture = new RenderTexture(desc); previewTexture.Create();
                previewCamera.targetTexture = previewTexture;
            }
            ApplyView();
        }
        void RemoveCurrentAvatar()
        {
            if(actor.avatar==null)return;
            StopPlayback();
            ReleasePropBindings(actor);
            ClearAvatar();ChangeMode(false);status.text="モデルを削除しました。";
        }
        private void ClearAvatar(bool refresh = true)
        {
            StopPlayback();
            ReleaseModelEffect(actor);
            ReleaseBones(); ClearRig(); actor.modelAssets.Clear(); actor.modelGuid=null; actor.prefabGuid=null;
            ClearToons(); actor.modelOverrides=new ModelOverrides();
            RestoreModelDisplay(); actor.shadowCasters = Array.Empty<Renderer>(); ClearShadowRenderers();
            if (actor.avatar != null) { actor.avatar.SetActive(false); Destroy(actor.avatar); }
            if (actor.placementRoot != null) Destroy(actor.placementRoot.gameObject);
            actor.placementRoot = null;
            actor.avatar = null;
            viewportNote?.EnableInClassList("hidden", false);
            removeButton?.SetEnabled(false);
            foreach (var resource in actor.importedResources) if (resource != null) Destroy(resource);
            actor.importedResources.Clear();
            externalParents.RemoveAll(l=>l.owner==actor.id || l.parentOwner==actor.id);
            RemoveOwnerLooks(actor.id);
            sourceRevision++;drawOrder.Remove(actor);calculationOrder.Remove(actor);actor=drawOrder.LastOrDefault()??new Actor();
            if (refresh)
            {
                if (actor.avatar != null) RefreshActorUI();
                else RefreshPropParents();
                BindShadowRenderers();
                RefreshMissingShaderButton();
            }
        }
        private void DisposePreview()
        {
            shaderDownloadCancellation?.Cancel();
            ClearAllActors(refresh: false);
            DisposeShadowRendering();
            if (shadowFloor!=null) Destroy(shadowFloor.GetComponent<MeshFilter>().sharedMesh);
            if (groundMaterial != null) Destroy(groundMaterial);
            if (floorMesh != null) Destroy(floorMesh);
            if (floorMaterial != null) Destroy(floorMaterial);
            shaderLibrary?.Dispose(); if (previewRig != null) Destroy(previewRig);
            if (previewTexture != null) { previewTexture.Release(); Destroy(previewTexture); }
        }
    }
}
