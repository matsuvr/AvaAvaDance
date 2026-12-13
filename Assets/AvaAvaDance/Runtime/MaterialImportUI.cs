using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using AvaAvaDance.Import;
using UnityEngine;
using UnityEngine.Rendering;
using UniGLTF;
using AvaAvaDance.Bindings;
namespace AvaAvaDance
{
    public sealed partial class DanceApp
    {
        private ShaderLibrary shaderLibrary;
        private string installedLilToonVersion;
        private string materialReport = "";
        private readonly HashSet<string> restoredOfficialShaders = new HashSet<string>(StringComparer.Ordinal);
        private bool deferredShaderRestoreScheduled;
        private bool triedLocalShaders;
        private void SetupShaders()
        {
            shaderLibrary = new ShaderLibrary();
            installedLilToonVersion = null;
            triedLocalShaders = false;
            restoredOfficialShaders.Clear();
            deferredShaderRestoreScheduled = false;
            shaderNames = PackageDependency.ReadNames(Resources.Load<TextAsset>("ShaderLicenses/ShaderNames")?.text ?? "");
            var root = MenuRoot;
            shaderAddButton = new Button(OpenShaderMenu) { name="shader-add", text="シェーダー追加", tooltip=ShaderButtonHint };
            root.Q("workspace-tools").Insert(0, shaderAddButton);
            SetupDependencyNotice(root.Q("status-line"));
            var targetLibrary = shaderLibrary;
            targetLibrary.SetDeferredRestore(
                () => RestoreRemainingOfficialShaders(targetLibrary),
                () => OfficialShaderStore.PreloadedDigests(restoredOfficialShaders));
        }

        private void RestoreOfficialRelease(OfficialShaderRelease release, ShaderLibrary target)
        {
            if (target != shaderLibrary || !restoredOfficialShaders.Add(release.Id)) return;
            try { OfficialShaderStore.Restore(release, target); }
            catch (Exception ex) { Debug.LogWarning("保存済みシェーダーを復元できません: " + ex.Message); }
        }

        private void RestoreRemainingOfficialShaders(ShaderLibrary target)
        {
            RestoreLocalShaders(target);
            foreach (var release in OfficialShaderCatalog.All)
                RestoreOfficialRelease(release, target);
        }

        void RestoreLocalShaders(ShaderLibrary target)
        {
            if (triedLocalShaders) return;
            triedLocalShaders=true;
            string path=Path.Combine(WorkspacePreferences.VpmDirectory,VpmInstaller.LilToon,PackageShaderCompiler.OutputFile);
            if (!File.Exists(path)) return;
            var compiled=new ShaderLibrary();
            try
            {
                compiled.LoadLocalBytes(Ava.Extensions.BoundedFile.Read(path,(int)ShaderLibrary.MaxBytes));
                if (string.IsNullOrEmpty(compiled.LocalSourceDigest))
                    throw new InvalidDataException("lilToon のシェーダーソースがありません。再導入してください。");
                installedLilToonVersion = VpmInstaller.InstalledVersion(WorkspacePreferences.VpmDirectory)
                    ?? throw new InvalidDataException("lilToon の package.json がありません。再導入してください。");
                target.ReplaceLocalSource(VpmInstaller.LilToon,compiled)?.Dispose();
            }
            catch(Exception ex){compiled.Dispose();Debug.LogWarning("保存済みシェーダーの復元に失敗しました。"+ex.Message);}
        }

        private void ScheduleDeferredOfficialShaderRestore()
        {
            if (deferredShaderRestoreScheduled || shaderLibrary == null) return;
            deferredShaderRestoreScheduled = true;
            StartCoroutine(RestoreOfficialShadersAfterStartup(shaderLibrary));
        }

        private System.Collections.IEnumerator RestoreOfficialShadersAfterStartup(ShaderLibrary target)
        {
            yield return null;
            yield return null;
            while (!OfficialShaderStore.PreloadCompleted) yield return null;
            foreach (var release in OfficialShaderCatalog.All)
            {
                if (this == null || target != shaderLibrary) yield break;
                if (restoredOfficialShaders.Contains(release.Id)) continue;
                RestoreOfficialRelease(release, target);
                yield return null;
            }
            if (target == shaderLibrary) { RestoreLocalShaders(target); target.SetDeferredRestore(null); }
        }

        private async Task<bool> ConfirmShaderChange(string title, string message)
        {
            var answer = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            using var cancelled = destroyCancellationToken.Register(() => answer.TrySetCanceled());
            var dialog = ShowDialog(title, out var body);
            var prompt = new Label(message);
            prompt.style.whiteSpace = WhiteSpace.Normal;
            body.Add(prompt);
            body.Add(new Label("読み込み中のモデルにも適用します。"));
            void Finish(bool accept)
            {
                CloseDialog();
                answer.TrySetResult(accept);
            }
            dialog.userData = (Action)(() => Finish(false));
            var row = Box(body, "shader-version-actions", "row");
            Action(row, "キャンセル", true, () => Finish(false));
            Action(row, "切り替えて導入", true, () => Finish(true));
            return await answer.Task;
        }

        private sealed class ModelShaderImport : IDisposable
        {
            readonly DanceApp app;
            internal readonly ShaderLibrary.PackageChange Package = new();
            internal readonly Dictionary<Material, Shader> Updates = new();
            internal VpmInstaller.PendingInstall Installation;
            internal string Version;
            internal string Warning { get; private set; } = "";
            ShaderLibrary previous;
            bool stagedLocal, disposed;

            internal ModelShaderImport(DanceApp app) => this.app = app;

            internal void StageLocal(ShaderLibrary candidate)
            {
                previous = app.shaderLibrary.ReplaceLocalSource(VpmInstaller.LilToon, candidate);
                stagedLocal = true;
            }

            internal int Commit()
            {
                if (disposed || Version == null && Package.Finish == null) return 0;
                Package.Approve();
                Installation?.Commit();
                Package.Commit();
                stagedLocal = false;
                if (Version != null) app.installedLilToonVersion = Version;
                try
                {
                    if (Updates.Count > 0)
                    {
                        ApplyShaderUpdates(Updates);
                        app.BindShadowRenderers();
                    }
                    return app.ReapplyPackageShaders();
                }
                catch (Exception ex)
                {
                    Warning = " シェーダーを導入しましたが、一部の材質に適用できませんでした。" + ex.Message;
                    Debug.LogWarning(Warning);
                    return 0;
                }
                finally { previous?.Retire(); }
            }

            public void Dispose()
            {
                if (disposed) return;
                disposed = true;
                try
                {
                    Package.Dispose();
                    if (stagedLocal) app.shaderLibrary.ReplaceLocalSource(VpmInstaller.LilToon, previous)?.Dispose();
                }
                finally { Installation?.Dispose(); }
            }
        }

        private async Task<string> InstallVpm(UnityPackageReader.PackageAsset config)
        {
            using var transaction = new ModelShaderImport(this);
            string report = await PrepareVpm(config, null, transaction);
            return ShaderInstallResult(report, transaction.Commit()) + transaction.Warning;
        }

        void PrepareShaderUpdates(ShaderLibrary previous, ShaderLibrary candidate, ModelShaderImport transaction)
        {
            Shader RequireShader(string guid, string name) => candidate.Resolve(guid) ??
                throw new InvalidDataException("更新したパッケージに使用中のシェーダーがありません: " + name);

            foreach (var guid in AssignedShaderGuids().Distinct(StringComparer.OrdinalIgnoreCase))
                if (previous.Resolve(guid) is Shader current) RequireShader(guid, current.name);

            foreach (var material in ActiveShaderMaterials())
            {
                var original = previous.BaseOf(material.shader);
                var entry = previous.GetEntry(original.name);
                if (entry == null || previous.Resolve(entry.guid) != original) continue;
                var next = RequireShader(entry.guid, entry.name);
                transaction.Updates[material] = candidate.ForKeywords(next, ShaderLibrary.KeywordsOf(material));
            }
        }

        private async Task<string> PrepareVpm(UnityPackageReader.PackageAsset config,
            List<UnityPackageReader.PackageAsset> local, ModelShaderImport transaction)
        {
            status.text = "lilToon のバージョンを確認中…";
            string root = WorkspacePreferences.VpmDirectory;
            var token=destroyCancellationToken;
            shaderLibrary.EnsureRestored();
            var compiler=CreateShaderCompiler();
            var context = SynchronizationContext.Current;
            ShaderLibrary candidate=null;
            try
            {
                var scheduler = TaskScheduler.FromCurrentSynchronizationContext();
                Task<bool> Confirm(string previous, string next) => Task.Factory.StartNew(
                    () => ConfirmShaderChange("lilToon の切り替え", previous == next
                        ? $"lilToon {next} の配布元または内容が異なります。入れ替えますか？"
                        : $"lilToon {previous} から {next} に切り替えますか？"),
                    token, TaskCreationOptions.None, scheduler).Unwrap();
                async Task Prepare(string stage)
                {
                    await compiler.PrepareHeaders(Path.Combine(root,"CompilerHeaders"),token).ConfigureAwait(false);
                    byte[] bytes = local == null ? compiler.Build(stage,VpmInstaller.LilToon,token) : compiler.Build(local,token);
                    string digest = OfficialShaderCatalog.Hash(bytes);
                    using(var stream=new FileStream(Path.Combine(stage,PackageShaderCompiler.OutputFile),FileMode.CreateNew))
                        stream.Write(bytes,0,bytes.Length);
                    var ready = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                    using var cancelled=token.Register(()=>ready.TrySetCanceled());
                    context.Post(_=>{
                        try{token.ThrowIfCancellationRequested();
                            var previous = shaderLibrary.LocalSource(VpmInstaller.LilToon);
                            if (previous?.ContainsPack(digest) == true) { ready.TrySetResult(true); return; }
                            candidate=new ShaderLibrary();candidate.LoadLocalBytes(bytes);
                            if (previous != null) PrepareShaderUpdates(previous, candidate, transaction);
                            foreach (var request in drawOrder.SelectMany(a => a.missingShaders))
                                request.Resolve(candidate);
                            ready.TrySetResult(true);}
                        catch(Exception ex){ready.TrySetException(ex);}
                    },null);
                    await ready.Task.ConfigureAwait(false);
                }
                if (local == null)
                    transaction.Version = await VpmInstaller.Install(config.Data, Application.unityVersion, root, token,
                        Prepare, Confirm, WorkspacePreferences.ShaderCacheDirectory);
                else
                {
                    transaction.Installation = await VpmInstaller.PrepareLocal(config.Data,
                        await Task.Run(() => PackageShaderCompiler.PackageHash(local), token), root, token, Prepare, Confirm);
                    if (transaction.Installation != null) transaction.Version = VpmInstaller.LocalVersion(config.Data);
                }
                if (transaction.Version == null) throw new OperationCanceledException("lilToon の切り替えをキャンセルしました。");
                if (candidate != null)
                {
                    transaction.StageLocal(candidate);
                    candidate = null;
                }
                int count = shaderLibrary.LocalSource(VpmInstaller.LilToon).Count;
                string result = compiler.Reused ? " 件をキャッシュから読み込みました。" : " 件をコンパイルしました。";
                return "lilToon " + transaction.Version + " のシェーダー " + count + result;
            }
            finally { candidate?.Dispose(); }
        }

        Material[] ActiveShaderMaterials() => drawOrder.SelectMany(a => a.avatar == null ? Enumerable.Empty<Material>() :
            a.avatar.GetComponentsInChildren<Renderer>(true).SelectMany(r =>
                a.originals.TryGetValue(r, out var original) ? original : r.sharedMaterials))
            .Where(m => m != null && m.shader != null).Distinct().ToArray();

        static void ApplyShaderUpdates(Dictionary<Material, Shader> updates)
        {
            foreach (var pair in updates)
            {
                if (pair.Key == null) continue;
                var keys = ShaderLibrary.KeywordsOf(pair.Key);
                pair.Key.shader = pair.Value;
                pair.Key.shaderKeywords = keys.Where(k => pair.Value.keywordSpace.FindKeyword(k).isValid).ToArray();
            }
        }

        static PackageShaderCompiler CreateShaderCompiler() => new PackageShaderCompiler(Resources.Load<TextAsset>("ShaderAssetSchema").bytes, WorkspacePreferences.ShaderCacheDirectory);

        private async Task<string> LoadShaderFile(string path)
        {
            if (path.EndsWith(".shader", StringComparison.OrdinalIgnoreCase))
            {
                string meta = Encoding.UTF8.GetString(Ava.Extensions.BoundedFile.Read(path + ".meta", 1024 * 1024));
                var guid = System.Text.RegularExpressions.Regex.Match(meta, @"(?m)^guid: ([0-9a-fA-F]{32})\s*$");
                if (!guid.Success) throw new InvalidDataException("シェーダーの .meta に GUID がありません。");
                var source = new UnityPackageReader.PackageAsset(guid.Groups[1].Value, "Assets/" + Path.GetFileName(path),
                    Ava.Extensions.BoundedFile.Read(path, 16 * 1024 * 1024), meta);
                return await CompilePackageShaders(new List<UnityPackageReader.PackageAsset> { source }, null);
            }
            if (!string.Equals(Path.GetExtension(path), ".unitypackage", StringComparison.OrdinalIgnoreCase))
            {
                int count = shaderLibrary.Load(path);
                int applied = ReapplyPackageShaders();
                return ShaderInstallResult(count + " 個のシェーダーを読み込みました。", applied);
            }
            var assets = await Task.Run(() => UnityPackageReader.Read(path));
            return await LoadShaderAssets(assets);
        }

        private async Task<string> LoadShaderAssets(List<UnityPackageReader.PackageAsset> assets)
        {
            var config = assets.FirstOrDefault(a => a.Path == VpmInstaller.ConfigPath);
            if (config != null) return await InstallVpm(config);
            string message = assets.Any(asset => asset.HasFile(".shader")) ? await CompilePackageShaders(assets, null) : null;
            int added = ApplyDependencyAssets(assets);
            if (added > 0) return (message == null ? "" : message+" ") + "不足していた素材 "+added+" 件をモデルに追加しました。";
            return message ?? "このパッケージには、読込中のモデルが必要とするマテリアル・テクスチャ、または ShaderLab シェーダーがありません。";
        }

        private async Task<string> CompilePackageShaders(List<UnityPackageReader.PackageAsset> assets,
            ISet<string> targetGuids, ModelShaderImport transaction = null)
        {
            using var standalone = transaction == null ? new ModelShaderImport(this) : null;
            transaction ??= standalone;
            try
            {
                string report = await StagePackageShaders(assets, targetGuids, transaction);
                return standalone == null ? report : ShaderInstallResult(report, standalone.Commit()) + standalone.Warning;
            }
            catch
            {
                transaction.Dispose();
                throw;
            }
        }

        private async Task<string> StagePackageShaders(List<UnityPackageReader.PackageAsset> assets,
            ISet<string> targetGuids, ModelShaderImport transaction)
        {
            string prefix = "";
            var manifest = assets.FirstOrDefault(a => a.HasAsset && a.Path == "Assets/lilToon/package.json");
            if (manifest != null)
            {
                var local = assets.Where(a => a.Path == PackageShaderCompiler.SettingsPath ||
                    a.Path.StartsWith("Assets/lilToon/", StringComparison.Ordinal)).ToList();
                if (local.Any(a => a.HasFile(".shader") && (targetGuids == null || targetGuids.Contains(a.Guid))))
                {
                    prefix = await PrepareVpm(manifest, local, transaction);
                    targetGuids = assets.Except(local).Where(a => a.HasFile(".shader") &&
                        (targetGuids == null || targetGuids.Contains(a.Guid))).Select(a => a.Guid)
                        .ToHashSet(StringComparer.OrdinalIgnoreCase);
                    if (targetGuids.Count == 0) return prefix;
                    prefix += " ";
                }
            }
            status.text="ShaderLab をコンパイル中…";
            if (targetGuids == null && (assets.Any(IsHumanoidFbx) || UnityMeshAvatar.Choices(assets).Any()))
                targetGuids = assets.Where(a => a.HasFile(".shader")).Select(a => a.Guid).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var compiler=CreateShaderCompiler();
            var token=destroyCancellationToken;
            await compiler.PrepareHeaders(Path.Combine(WorkspacePreferences.VpmDirectory,"CompilerHeaders"),token);
            var output = await Task.Run(() => compiler.Build(assets, token, targetGuids), token);
            if (targetGuids != null && targetGuids.All(guid => shaderLibrary.Resolve(guid) is Shader active &&
                shaderLibrary.GetEntry(active.name)?.variantSource == compiler.SourceDigest))
                return prefix + "同じ内容のシェーダーが導入済みです。";
            foreach (var guid in compiler.ShaderGuids)
            {
                if (targetGuids != null && !targetGuids.Contains(guid)) continue;
                var current = shaderLibrary.Resolve(guid);
                if (current == null || shaderLibrary.GetEntry(current.name)?.variantSource == compiler.SourceDigest) continue;
                if (shaderLibrary.LocalSource(VpmInstaller.LilToon)?.Resolve(guid) != null)
                    throw new InvalidDataException("導入済みの lilToon と内容が異なります。先に「シェーダー追加」で必要な版を導入してください。");
                if (!await ConfirmShaderChange("シェーダーの切り替え",
                    current.name + " のソースまたは依存ファイルが導入済みの内容と異なります。パッケージを入れ替えますか？"))
                    throw new OperationCanceledException("シェーダーの切り替えをキャンセルしました。");
                break;
            }
            int count = shaderLibrary.StageCompiledPackage(output, transaction.Updates, ActiveShaderMaterials(),
                drawOrder.SelectMany(a => a.missingShaders).ToArray(), transaction.Package);
            string report = count + (compiler.Reused ? " 個のシェーダーをキャッシュから読み込みました。" : " 個のシェーダーを読み込みました。");
            if (compiler.UnsupportedSurfaceShaders.Count != 0)
                report += " Surface Shader 未対応: " + string.Join("、",compiler.UnsupportedSurfaceShaders) + "。";
            return prefix + report;
        }

        private int ApplyDependencyAssets(List<UnityPackageReader.PackageAsset> package)
        {
            var incoming = package.Where(a=>a.HasAsset).ToDictionary(a=>a.Guid,StringComparer.OrdinalIgnoreCase);
            var changes = new List<(Actor target,List<UnityPackageReader.PackageAsset> previous,List<UnityPackageReader.PackageAsset> next)>();
            int count = 0;
            foreach (var target in drawOrder.Where(a=>a.missingAssets.Count!=0))
            {
                var additions = new Dictionary<string,UnityPackageReader.PackageAsset>(StringComparer.OrdinalIgnoreCase);
                var known = new HashSet<string>(target.modelAssets.Where(a=>a.HasAsset).Select(a=>a.Guid),StringComparer.OrdinalIgnoreCase);
                void AddTexture(string guid, bool retry = false)
                {
                    if (!PackageDependency.External(guid) || !incoming.TryGetValue(guid,out var texture)) return;
                    if (known.Contains(guid) && (!retry || !target.modelAssets.Any(a => a.Guid == guid &&
                        (ShaderVariantSources.IsTexture(a.Path) || a.Meta?.Contains("TextureImporter:") == true)))) return;
                    if (!PreviewTextures.TryDimensions(texture,out _,out _))
                        throw new InvalidDataException("追加テクスチャの形式またはサイズが未対応です。PNG は8192²、JPEG・EXR・PSD・TGA は4096²までです。"+texture.Path);
                    additions[guid]=texture;
                }
                foreach (var request in target.missingAssets)
                {
                    if (request.Kind==DependencyKind.Texture) { AddTexture(request.Guid, true); continue; }
                    if (additions.ContainsKey(request.Guid) || !incoming.TryGetValue(request.Guid,out var material) ||
                        !material.IsMaterial) continue;
                    var parsed = ParsePackageMaterial(material);
                    additions.Add(request.Guid,material);
                    var shader = shaderLibrary.ResolveMaterial(parsed.ShaderGuid,parsed.ShaderFileId,null,parsed.Keywords);
                    foreach (var texture in parsed.Textures)
                        if (texture.Value.FileId!=0 && (shader==null || TextureProperty(shader,texture.Key)))
                            AddTexture(texture.Value.Guid);
                }
                if (additions.Count==0) continue;
                var merged = target.modelAssets.Where(a=>!additions.ContainsKey(a.Guid)).Concat(additions.Values).ToList();
                changes.Add((target,target.modelAssets,merged));
                count += additions.Count;
            }
            var previousActor=actor;
            int started=0;
            try
            {
                foreach (var change in changes)
                {
                    actor=change.target;
                    actor.modelAssets=change.next;
                    started++;
                    ReloadTextures();
                    var failed = actor.missingAssets.FirstOrDefault(d => d.TextureFailure != null && d.Guid != null &&
                        incoming.TryGetValue(d.Guid, out var added) && change.next.Contains(added));
                    if (failed != null) throw new InvalidDataException(failed.Name + "　" + failed.TextureFailure);
                }
                if (count>0) sourceRevision++;
            }
            catch
            {
                foreach (var change in changes.Take(started)) change.target.modelAssets=change.previous;
                foreach (var change in changes.Take(started)) { actor=change.target; ReloadTextures(); }
                throw;
            }
            finally { actor=previousActor; RefreshMissingShaderButton(); }
            return count;
        }

        private Dictionary<string,(string pack,string name)> shaderNames;

        private static UnityMaterialData ParsePackageMaterial(UnityPackageReader.PackageAsset entry)
        {
            if (entry.Data.Length > UnityMaterialData.MaxUtf8Bytes) throw new InvalidDataException("Material exceeds size limit.");
            return UnityMaterialData.Parse(new UTF8Encoding(false,true).GetString(entry.Data));
        }

        private async Task<int> ApplyPackageMaterialsAsync(GameObject candidate, List<UnityEngine.Object> resources, UnityPackageReader.PackageAsset model,
            List<UnityPackageReader.PackageAsset> assets, UnityPackageReader.PackageAsset prefab, List<MissingMaterialShader> missing,
            List<PackageDependency> missingAssets, IAwaitCaller caller, ModelShaderImport stage = null)
        {
            var cancellation = destroyCancellationToken;
            var byGuid = assets.ToDictionary(a => a.Guid, StringComparer.OrdinalIgnoreCase);
            var models = new Dictionary<(string guid, long instance), AvatarMaterialBindings>();
            var materialsByGuid = new Dictionary<string,UnityMaterialData>(StringComparer.OrdinalIgnoreCase);
            var materialsByName = new Dictionary<string,UnityMaterialData>(StringComparer.OrdinalIgnoreCase);
            await caller.Run(() =>
            {
                foreach (var entry in assets.Where(a => a.IsMaterial))
                {
                    try
                    {
                        var data = ParsePackageMaterial(entry);
                        materialsByGuid.Add(entry.Guid, data);
                        var aliases = new[] { Path.GetFileNameWithoutExtension(entry.Path), data.Name };
                        foreach (string alias in aliases.Distinct(StringComparer.OrdinalIgnoreCase))
                            if (!string.IsNullOrEmpty(alias)) materialsByName[alias] = materialsByName.ContainsKey(alias) ? null : data;
                    }
                    catch (Exception ex) { Debug.LogWarning("Material skipped " + entry.Path + ": " + ex.Message); }
                }
            });
            cancellation.ThrowIfCancellationRequested();
            var plan = new List<(Renderer renderer, Material[] materials, int index, UnityMaterialData data, string name)>();
            var assignments = new List<(Renderer renderer, Material[] materials)>();
            int restored = 0, unsupported = 0;
            var owner = candidate.GetComponent<FbxOwnedResources>();
            var textureCache = owner.PackageTextures;
            textureCache.Clear();
            missing.Clear();
            missingAssets.Clear();
            bool Absent(string guid) => PackageDependency.External(guid) && (!byGuid.TryGetValue(guid,out var asset) || !asset.HasAsset);
            foreach (var renderer in candidate.GetComponentsInChildren<Renderer>(true))
            {
                var source = owner.ModelGuids.TryGetValue(renderer, out string guid) ? byGuid[guid] : model;
                owner.InstanceIds.TryGetValue(renderer, out long instanceId);
                var key = (source.Guid, instanceId);
                if (!models.TryGetValue(key, out var bindings))
                {
                    bindings = await caller.Run(() => AvatarMaterialBindings.Read(source, prefab, instanceId: instanceId));
                    models.Add(key, bindings);
                }
                await caller.NextFrameIfTimedOut();
                var materials = renderer.sharedMaterials;
                owner.RendererPaths.TryGetValue(renderer, out string rendererPath);
                var slots = bindings.Resolve(renderer.name, materials.Length, rendererPath);
                if (slots == null && bindings.ExplicitMeshes && !bindings.Renderers.ContainsKey(renderer.name))
                {
                    renderer.enabled = false;
                    continue;
                }
                if (slots != null)
                {
                    if (!slots.Visible) { renderer.enabled = false; continue; }
                    renderer.shadowCastingMode = (ShadowCastingMode)slots.CastShadows;
                    renderer.receiveShadows = slots.ReceiveShadows;
                    if (source.HasFile(".fbx") && candidate != actor.avatar && renderer is SkinnedMeshRenderer skin)
                        foreach (var (index, weight) in slots.Weights)
                            if (index < skin.sharedMesh.blendShapeCount) skin.SetBlendShapeWeight(index, weight);
                }
                if (!owner.FbxMaterialNames.TryGetValue(renderer, out var names))
                    owner.FbxMaterialNames.Add(renderer, names = materials.Select(m => m?.name).ToArray());
                if (slots != null && slots.Materials.Length != materials.Length)
                {
                    int previous = materials.Length;
                    Array.Resize(ref materials, slots.Materials.Length);
                    for (int i = previous; i < materials.Length; i++)
                    {
                        materials[i] = new Material(Shader.Find("AvaAvaDance/Preview")) { name = renderer.name };
                        resources.Add(materials[i]);
                    }
                }

                for (int i = 0; i < materials.Length; i++)
                {
                    if (slots != null && slots.Materials[i] == null) { materials[i] = null; continue; }
                    UnityMaterialData data = null;
                    string name = i < names.Length ? names[i] : null;
                    string materialGuid = null;
                    if (slots != null && slots.Materials[i] != "") materialGuid = slots.Materials[i];
                    else if (name != null && !bindings.Remaps.TryGetValue(name,out materialGuid))
                    {
                        materialsByName.TryGetValue(name,out data);
                        if (data == null && System.Text.RegularExpressions.Regex.IsMatch(name,@"\.[0-9]{3}$") &&
                            bindings.Remaps.TryGetValue(name.Substring(0,name.Length-4),out materialGuid))
                            name=name.Substring(0,name.Length-4);
                    }
                    if (materialGuid != null) materialsByGuid.TryGetValue(materialGuid,out data);
                    if (data == null && name != null && Absent(materialGuid) && (slots == null || slots.Materials[i] == ""))
                        materialsByName.TryGetValue(name, out data);
                    if (data == null)
                    {
                        unsupported++;
                        if (Absent(materialGuid)) missingAssets.Add(new PackageDependency { Kind=DependencyKind.Material, Guid=materialGuid,
                            Name=slots==null ? name : null, UsedBy=renderer.name+" ["+(i+1)+"]"+(slots==null || name==null ? "" : " "+name) });
                        continue;
                    }
                    plan.Add((renderer, materials, i, data, name));
                }
                assignments.Add((renderer, materials));
            }

            var selected = plan.Select(item => item.data).Distinct().ToArray();
            if (stage != null)
            {
                var needed = selected.Select(data => data.ShaderGuid)
                    .Where(guid => guid != null && byGuid.TryGetValue(guid, out var source) && source.HasFile(".shader"))
                    .ToHashSet(StringComparer.OrdinalIgnoreCase);
                if (needed.Count > 0) await PreparePackageShadersAsync(assets, needed, stage);
                status.text = "材質とテクスチャを適用中…";
            }
            if (caller is not ImmediateCaller) await shaderLibrary.PrepareVariantsAsync(selected, cancellation);
            shaderLibrary.ResolveTextures(selected.SelectMany(m => m.Textures.Values)
                .Where(t => t.FileId != 0).Select(t => t.Guid), byGuid);
            using var textures = new PreviewTextures(byGuid, resources, textureCache);
            foreach (var (renderer, materials, i, data, name) in plan)
            {
                await caller.NextFrameIfTimedOut();
                cancellation.ThrowIfCancellationRequested();
                var material = materials[i];
                string usedBy = data.Name ?? name ?? renderer.name;
                var shader = shaderLibrary.ResolveMaterial(data.ShaderGuid,data.ShaderFileId,null,data.Keywords);
                var textureRequests = new List<PackageDependency>();

                if (shader != null)
                {
                    if (material.shader != shader)
                    {
                        materials[i] = material = new Material(shader) { name = material.name };
                        resources.Add(material);
                    }
                    restored++;
                }
                else
                {
                    unsupported++;
                    if (data.ShaderFileId != 0)
                    {
                        UnityPackageReader.PackageAsset shaderAsset = null;
                        if (data.ShaderGuid != null) byGuid.TryGetValue(data.ShaderGuid,out shaderAsset);
                        var dependency = PackageDependency.Shader(data.ShaderGuid,usedBy,shaderAsset,shaderNames);
                        if (dependency.Name==null && data.Tags.TryGetValue("OriginalShader",out var declared) &&
                            !string.IsNullOrWhiteSpace(declared) && declared.Length<=256) dependency.Name=declared;
                        string identity = dependency.Name ?? data.ShaderGuid ?? ("fileID " + data.ShaderFileId);
                        int slot = i;
                        missing.Add(new MissingMaterialShader { Guid=data.ShaderGuid, FileId=data.ShaderFileId, Material=material, Keywords=data.Keywords,
                            Label=usedBy + " → " + identity, Dependency=dependency,
                            Apply=(resolved,owned) =>
                            {
                                shaderLibrary.ResolveTextures(textureRequests.Select(t => t.Guid), byGuid);
                                using var loaded = new PreviewTextures(byGuid,owned,textureCache);
                                var replacement = new Material(resolved) { name=data.Name ?? material.name };
                                try
                                {
                                    var unresolved = new List<PackageDependency>();
                                    ApplyPropertiesAsync(replacement, data, loaded, usedBy, unresolved, new ImmediateCaller())
                                        .GetAwaiter().GetResult();
                                    var slotsNow=renderer.sharedMaterials;
                                    slotsNow[slot]=replacement;
                                    renderer.sharedMaterials=slotsNow;
                                    owned.Add(replacement);
                                    foreach (var request in textureRequests) missingAssets.Remove(request);
                                    missingAssets.AddRange(unresolved);
                                }
                                catch { Destroy(replacement); throw; }
                            }
                        });
                    }
                }
                if (!string.IsNullOrEmpty(data.Name)) material.name = data.Name;
                await ApplyPropertiesAsync(material, data, textures, usedBy, textureRequests, caller, shader == null);
                cancellation.ThrowIfCancellationRequested();
                missingAssets.AddRange(textureRequests);
            }
            foreach (var (renderer, materials) in assignments) renderer.sharedMaterials = materials;
            materialReport = "shader適用 " + restored + " / 未対応・材質不明 " + unsupported;
            int failures = missingAssets.Where(d => d.TextureFailure != null).Select(d => d.Guid ?? d.UsedBy).Distinct().Count();
            if (failures != 0) materialReport += " / 画像読込失敗 " + failures + " 件（不足の詳細を確認）";
            Debug.Log("AVA_MATERIAL " + materialReport + " / textures=" + textures.Count);
            return textures.Count;
        }

        private static bool TextureEnabled(UnityMaterialData data, string property)
        {
            string toggle = property switch
            {
                "_MatCapTex" or "_MatCapBlendMask" => "_UseMatCap",
                "_MatCap2ndTex" or "_MatCap2ndBlendMask" => "_UseMatCap2nd",
                "_BumpMap" => "_UseBumpMap",
                "_Bump2ndMap" => "_UseBump2ndMap",
                "_EmissionMap" or "_EmissionBlendMask" => "_UseEmission",
                "_Emission2ndMap" or "_Emission2ndBlendMask" => "_UseEmission2nd",
                "_BacklightColorTex" => "_UseBacklight",
                "_ParallaxMap" => "_UseParallax",
                "_AngelRing_Sampler" => "_AngelRing",
                "_MatCap_Sampler" => "_MatCap",
                "_AlphaMask" => "_AlphaMaskMode",
                "_1st_ShadeMap" => "_Use_BaseAs1st",
                "_2nd_ShadeMap" => "_Use_1stAs2nd",
                _ => null
            };
            if (toggle == null || !data.Floats.TryGetValue(toggle, out float value)) return true;
            return property == "_1st_ShadeMap" || property == "_2nd_ShadeMap" ? value != 1 : value != 0;
        }

        private static bool RequiredTexture(Shader shader, string name)
        {
            if (name == "_BaseMap" && shader.name.StartsWith("UnityChanToonShader/", StringComparison.Ordinal)) return false;
            if ((name == "_OutlineTex" || name == "_OutlineWidthMask") &&
                shader.name.IndexOf("lilToon", StringComparison.OrdinalIgnoreCase) >= 0 &&
                shader.name.IndexOf("Outline", StringComparison.OrdinalIgnoreCase) < 0 &&
                shader.name.IndexOf("Multi", StringComparison.OrdinalIgnoreCase) < 0) return false;
            return TextureProperty(shader, name);
        }

        private static bool TextureProperty(Shader shader, string name)
        {
            int index = shader.FindPropertyIndex(name);
            return index >= 0 && shader.GetPropertyType(index) == ShaderPropertyType.Texture;
        }

        private async Task ApplyPropertiesAsync(Material material, UnityMaterialData data, PreviewTextures textures,
            string usedBy, List<PackageDependency> missing, IAwaitCaller caller, bool preview = false)
        {
            async Task SetTextureAsync(string property, string guid, bool linear)
            {
                if (guid != null && !PackageDependency.External(guid)) return;
                string failure = null;
                UnityPackageReader.PackageAsset asset = null;
                if (guid == null)
                    failure = "画像の GUID がなく参照を解決できません。画像を別ファイルとして含むパッケージからモデルを読み直してください。";
                else if (textures.Assets.TryGetValue(guid, out asset) && asset.HasAsset)
                {
                    if (!TextureProperty(material.shader, property)) return;
                    Texture2D texture;
                    (texture, failure) = await textures.GetAsync(asset, linear, caller);
                    if (texture != null)
                    {
                        material.SetTexture(property, texture);
                        return;
                    }
                }
                if (!TextureEnabled(data, property) || !preview && !RequiredTexture(material.shader, property)) return;
                missing.Add(new PackageDependency
                {
                    Kind = DependencyKind.Texture, Guid = guid, UsedBy = usedBy + " / " + property,
                    Name = asset == null ? null : Path.GetFileName(asset.Path), TextureFailure = failure
                });
            }

            ShaderLibrary.RememberKeywords(material,data.Keywords);
            material.shaderKeywords = Array.Empty<string>();
            foreach (var name in data.Keywords)
                if (material.shader.keywordSpace.FindKeyword(name).isValid) material.EnableKeyword(name);
            foreach (var item in data.Floats)
                if (material.HasFloat(item.Key)) material.SetFloat(item.Key, item.Value);
            foreach (var item in data.Ints)
                if (material.HasInteger(item.Key)) material.SetInteger(item.Key, item.Value);
                else if (material.HasFloat(item.Key)) material.SetInt(item.Key, item.Value);
            foreach (var item in data.Colors)
                if (material.HasProperty(item.Key))
                {
                    var v = item.Value;
                    var type = material.shader.GetPropertyType(material.shader.FindPropertyIndex(item.Key));
                    if (type == ShaderPropertyType.Vector)
                        material.SetVector(item.Key, new Vector4(v.R,v.G,v.B,v.A));
                    else if (type == ShaderPropertyType.Color) material.SetColor(item.Key, new Color(v.R,v.G,v.B,v.A));
                }
            foreach (string pass in data.DisabledPasses) material.SetShaderPassEnabled(pass, false);
            foreach (var tag in data.Tags) material.SetOverrideTag(tag.Key, tag.Value);
            material.renderQueue = data.CustomRenderQueue >= 0 && data.CustomRenderQueue <= 5000 ? data.CustomRenderQueue : -1;
            var defaults = shaderLibrary.GetEntry(material.shader.name)?.textureDefaults;
            if (defaults != null)
            {
                shaderLibrary.ResolveTextures(defaults.Select(t => t.guid),textures.Assets);
                foreach (var value in defaults)
                {
                    if (!TextureProperty(material.shader,value.property) ||
                        !value.locked && data.Textures.TryGetValue(value.property,out var authored) && authored.FileId != 0) continue;
                    await SetTextureAsync(value.property, value.guid, false);
                }
            }
            foreach (var item in data.Textures)
            {
                if (TextureProperty(material.shader, item.Key))
                {
                    material.SetTextureScale(item.Key, new Vector2(item.Value.Scale.X, item.Value.Scale.Y));
                    material.SetTextureOffset(item.Key, new Vector2(item.Value.Offset.X, item.Value.Offset.Y));
                }
                else if (!preview) continue;
                if (item.Value.FileId == 0 || defaults != null && defaults.Any(t => t.locked && t.property == item.Key)) continue;
                bool linear = item.Key.IndexOf("Bump", StringComparison.OrdinalIgnoreCase) >= 0 ||
                              item.Key.IndexOf("Mask", StringComparison.OrdinalIgnoreCase) >= 0;
                await SetTextureAsync(item.Key, item.Value.Guid, linear);
            }
        }

        private sealed class PreviewTextures : IDisposable
        {
            private readonly Dictionary<string,UnityPackageReader.PackageAsset> assets;
            private readonly List<UnityEngine.Object> owned;
            private readonly Dictionary<(string guid, bool linear), Texture2D> cache;
            private readonly Dictionary<(string guid, bool linear), string> failures = new();
            private const string RetryTexture = "同じ GUID の修正済み画像を含むパッケージを追加してください。";
            private const string DecodeFailure = "画像をデコードできません。" + RetryTexture;
            private readonly PackageTextureSettings.Cache settingsCache = new();
            private Texture2D linearScratch, colorScratch;
            private byte[] compositePixels;
            private long remaining = 512L * 1024 * 1024;
            internal int Count => cache.Count;
            internal Dictionary<string,UnityPackageReader.PackageAsset> Assets => assets;

            internal PreviewTextures(Dictionary<string,UnityPackageReader.PackageAsset> assets, List<UnityEngine.Object> owned,
                Dictionary<(string guid, bool linear), Texture2D> cache)
            {
                this.assets = assets; this.owned = owned; this.cache = cache;
                foreach (var t in cache.Values) remaining -= ByteSize(t.width,t.height,t.mipmapCount > 1) * (t.format == TextureFormat.RGBAFloat ? 4 : 1);
            }
            static long ByteSize(int w,int h,bool mips)
            {
                long bytes=(long)w*h*4;
                while (mips && (w>1 || h>1))
                { w=Math.Max(1,w/2); h=Math.Max(1,h/2); bytes+=(long)w*h*4; }
                return bytes;
            }

            internal static bool SupportedPng(byte[] bytes)
            {
                if (bytes.Length < 33 || bytes.Length > 32*1024*1024 || bytes[0] != 137 || bytes[1] != 80 ||
                    bytes[2] != 78 || bytes[3] != 71 || bytes[4] != 13 || bytes[5] != 10 || bytes[6] != 26 ||
                    bytes[7] != 10 || bytes[12] != 'I' || bytes[13] != 'H' || bytes[14] != 'D' || bytes[15] != 'R') return false;
                int w=PngDimension(bytes,16), h=PngDimension(bytes,20);
                return w >= 1 && h >= 1 && w <= 8192 && h <= 8192;
            }

            internal static bool TryDimensions(UnityPackageReader.PackageAsset asset,out int w,out int h) =>
                TryDimensions(asset, out w, out h, out _);

            static bool TryDimensions(UnityPackageReader.PackageAsset asset, out int w, out int h, out PackageTexturePixels source)
            {
                w = h = 0;
                byte[] bytes = asset.Data;
                if (PackageTexturePixels.TryRead(asset, out source))
                {
                    w = source.Width;
                    h = source.Height;
                    return true;
                }
                if (bytes == null || bytes.Length < 12 || bytes.Length > 32*1024*1024) return false;
                if (SupportedPng(bytes)) { w=PngDimension(bytes,16); h=PngDimension(bytes,20); return true; }
                if (bytes[0] == 0xff && bytes[1] == 0xd8)
                {
                    int pos=2;
                    while (pos+4 <= bytes.Length && bytes[pos++] == 0xff)
                    {
                        while (pos < bytes.Length && bytes[pos] == 0xff) pos++;
                        if (pos+3 > bytes.Length) return false;
                        int marker = bytes[pos++];
                        if (marker == 0xda || marker == 0xd9) return false;
                        int size = bytes[pos]*256 + bytes[pos+1];
                        if (size < 2 || size > bytes.Length-pos) return false;
                        if (marker == 0xc0 || marker == 0xc1 || marker == 0xc2)
                        {
                            if (size < 8) return false;
                            h = bytes[pos+3]*256 + bytes[pos+4];
                            w = bytes[pos+5]*256 + bytes[pos+6];
                            break;
                        }
                        pos += size;
                    }
                }
                else if (IsExr(bytes))
                {
                    if (TinyEXR.Exr.ParseEXRHeaderFromMemory(bytes,out _,out var header) != TinyEXR.ResultCode.Success ||
                        header.IsDeep || header.IsMultipart || header.Channels.Count > 8) return false;
                    w = header.DataWindow.Width; h = header.DataWindow.Height;
                }
                return w > 0 && w <= 4096 && h > 0 && h <= 4096;
            }

            private static bool IsExr(byte[] bytes) => bytes.Length >= 8 && bytes[0]==0x76 && bytes[1]==0x2f && bytes[2]==0x31 && bytes[3]==1;

            private static async Task<Texture2D> DecodeExrAsync(byte[] bytes,int w,int h,int width,int height,bool mipmaps,
                IAwaitCaller caller)
            {
                var rgba = await caller.Run(() =>
                {
                    if (TinyEXR.Exr.LoadEXRFromMemory(bytes, out var pixels, out int actualWidth, out int actualHeight) != TinyEXR.ResultCode.Success ||
                        actualWidth != w || actualHeight != h) throw new InvalidDataException("EXR texture decode failed.");
                    return pixels;
                });
                var full = new Texture2D(w,h,TextureFormat.RGBAFloat,mipmaps,true);
                RenderTexture target = null;
                Texture2D resized = null;
                var previous = RenderTexture.active;
                try
                {
                    var pixels = full.GetPixelData<float>(0);
                    for (int y=0;y<h;y++)
                        Unity.Collections.NativeArray<float>.Copy(rgba,(h-y-1)*w*4,pixels,y*w*4,w*4);
                    full.Apply(mipmaps,true);
                    if (w == width && h == height) { var result=full; full=null; return result; }
                    target = RenderTexture.GetTemporary(width,height,0,RenderTextureFormat.ARGBFloat,RenderTextureReadWrite.Linear);
                    Graphics.Blit(full,target);
                    RenderTexture.active=target;
                    resized = new Texture2D(width,height,TextureFormat.RGBAFloat,mipmaps,true);
                    resized.ReadPixels(new Rect(0,0,width,height),0,0,false);
                    resized.Apply(mipmaps,true);
                    return resized;
                }
                catch { if (resized != null) Destroy(resized); throw; }
                finally
                {
                    RenderTexture.active=previous;
                    if (target != null) RenderTexture.ReleaseTemporary(target);
                    if (full != null) Destroy(full);
                }
            }

            internal async Task<(Texture2D, string)> GetAsync(UnityPackageReader.PackageAsset entry, bool linear, IAwaitCaller caller)
            {
                var settings = settingsCache.Read(entry, linear);
                var key = (entry.Guid, settings.Linear);
                if (failures.TryGetValue(key, out string failure)) return (null, failure);
                if (cache.TryGetValue(key, out var texture)) return (texture, null);
                await caller.NextFrameIfTimedOut();
                try
                {
                    (texture, failure) = await LoadAsync(entry, settings, caller);
                }
                catch (Exception ex) when (ex is InvalidDataException or ArgumentException or UnityException or OverflowException)
                {
                    Debug.LogWarning(entry.Path + ": " + ex.Message);
                    failure = DecodeFailure;
                }
                if (texture == null) failures.Add(key, failure);
                else
                {
                    cache.Add(key, texture);
                    owned.Add(texture);
                }
                return (texture, failure);
            }

            private async Task<(Texture2D, string)> LoadAsync(UnityPackageReader.PackageAsset entry, PackageTextureSettings settings,
                IAwaitCaller caller)
            {
                if (Count >= 128) return (null, "モデルあたりのテクスチャ上限（128 枚）に達しました。画像の枚数を減らしてモデルを読み直してください。");
                byte[] bytes = entry.Data;
                if (!TryDimensions(entry,out int w,out int h, out var source))
                    return (null, "画像の形式またはサイズが未対応です。PNG は 8192²、JPEG・EXR・PSD・TGA は 4096² までです。" + RetryTexture);
                bool hdr = IsExr(bytes);
                int factor = hdr ? 4 : 1;
                int width = w, height = h;
                while (Math.Max(width, height) > settings.MaxSize || ByteSize(width,height,settings.Mipmaps) * factor > remaining)
                {
                    if (width == 1 && height == 1)
                        return (null, "モデルのテクスチャ容量上限（512 MiB）に達しました。画像の解像度を下げてモデルを読み直してください。");
                    width = Math.Max(1,width/2); height = Math.Max(1,height/2);
                }
                long size = ByteSize(width,height,settings.Mipmaps) * factor;

                bool linear = settings.Linear;
                Texture2D texture = null;
                if (source.Width != 0)
                {
                    bool decoded = await caller.Run(() =>
                    {
                        int length = w * h * 4;
                        if (compositePixels == null || compositePixels.Length < length) compositePixels = new byte[length];
                        return source.Decode(compositePixels);
                    });
                    if (!decoded) return (null, DecodeFailure);
                    bool resize = width != w || height != h || settings.NormalMap || settings.IgnoreAlpha;
                    var full = new Texture2D(w, h, TextureFormat.RGBA32, resize || settings.Mipmaps, linear);
                    try
                    {
                        full.SetPixelData(compositePixels, 0);
                        full.Apply(resize || settings.Mipmaps, true);
                        texture = resize ? Downsample(full, width, height, settings) : full;
                    }
                    finally { if (texture != full) Destroy(full); }
                }
                else if (hdr) texture = await DecodeExrAsync(bytes,w,h,width,height,settings.Mipmaps,caller);
                else if (width == w && height == h && !settings.NormalMap && !settings.IgnoreAlpha)
                {
                    texture = new Texture2D(2, 2, TextureFormat.RGBA32, settings.Mipmaps, linear);
                    try
                    {
                        if (!ImageConversion.LoadImage(texture, bytes, true)) { Destroy(texture); return (null, DecodeFailure); }
                    }
                    catch { Destroy(texture); throw; }
                }
                else
                {
                    var scratch = linear ? linearScratch : colorScratch;
                    if (scratch == null)
                    {
                        scratch = new Texture2D(2, 2, TextureFormat.RGBA32, true, linear) { filterMode = FilterMode.Trilinear };
                        if (linear) linearScratch = scratch;
                        else colorScratch = scratch;
                    }
                    if (!ImageConversion.LoadImage(scratch, bytes, false)) return (null, DecodeFailure);
                    texture = Downsample(scratch, width, height, settings);
                }
                texture.name = Path.GetFileNameWithoutExtension(entry.Path);
                texture.filterMode = (FilterMode)settings.Filter;
                texture.wrapModeU = (TextureWrapMode)settings.WrapU;
                texture.wrapModeV = (TextureWrapMode)settings.WrapV;
                texture.anisoLevel = settings.Aniso;
                texture.mipMapBias = settings.MipBias;
                remaining -= size;
                return (texture, null);
            }

            private static int PngDimension(byte[] bytes, int offset) =>
                (bytes[offset]<<24) | (bytes[offset+1]<<16) | (bytes[offset+2]<<8) | bytes[offset+3];

            private static Texture2D Downsample(Texture2D full, int width, int height, PackageTextureSettings settings)
            {
                var previous = RenderTexture.active;
                bool linear = settings.Linear, previousWrite = GL.sRGBWrite;
                var target = RenderTexture.GetTemporary(width, height, 0, RenderTextureFormat.ARGB32,
                    linear ? RenderTextureReadWrite.Linear : RenderTextureReadWrite.sRGB);
                Texture2D preview = null;
                try
                {
                    GL.sRGBWrite = !linear && QualitySettings.activeColorSpace == UnityEngine.ColorSpace.Linear;
                    Graphics.Blit(full, target);
                    RenderTexture.active = target;
                    preview = new Texture2D(width, height, TextureFormat.RGBA32, settings.Mipmaps, linear);
                    preview.ReadPixels(new Rect(0, 0, width, height), 0, 0, false);
                    if (settings.NormalMap || settings.IgnoreAlpha)
                    {
                        var pixels = preview.GetPixelData<Color32>(0);
                        for (int i=0; i<pixels.Length; i++)
                        {
                            var c = pixels[i];
                            pixels[i] = settings.NormalMap ? new Color32(255,settings.FlipGreen?(byte)(255-c.g):c.g,255,c.r)
                                                          : new Color32(c.r,c.g,c.b,255);
                        }
                    }
                    preview.Apply(settings.Mipmaps, true);
                    return preview;
                }
                catch { if (preview != null) Destroy(preview); throw; }
                finally { GL.sRGBWrite = previousWrite; RenderTexture.active = previous; RenderTexture.ReleaseTemporary(target); }
            }

            public void Dispose()
            {
                if (colorScratch != null) Destroy(colorScratch);
                if (linearScratch != null) Destroy(linearScratch);
            }
        }
    }
}
