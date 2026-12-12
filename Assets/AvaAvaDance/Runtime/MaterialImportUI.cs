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
using AvaAvaDance.Bindings;
namespace AvaAvaDance
{
    public sealed partial class DanceApp
    {
        private ShaderLibrary shaderLibrary;
        private string materialReport = "";
        private readonly HashSet<string> restoredOfficialShaders = new HashSet<string>(StringComparer.Ordinal);
        private bool deferredShaderRestoreScheduled;
        private bool triedLocalShaders;
        private void SetupShaders()
        {
            shaderLibrary = new ShaderLibrary();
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
                () => OfficialShaderStore.CountPreloadedPacks(restoredOfficialShaders));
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
                if (!compiled.HasVariantSources)
                {
                    var compiler = CreateShaderCompiler();
                    compiler.PrepareHeaders(Path.Combine(WorkspacePreferences.VpmDirectory, "CompilerHeaders"), destroyCancellationToken).GetAwaiter().GetResult();
                    var bytes = compiler.Build(Path.GetDirectoryName(path), VpmInstaller.LilToon, destroyCancellationToken);
                    compiled.Dispose();
                    compiled = new ShaderLibrary();
                    compiled.LoadLocalBytes(bytes);
                    string temporary = path + "." + Guid.NewGuid().ToString("N");
                    try { File.WriteAllBytes(temporary, bytes); File.Replace(temporary, path, null); }
                    finally { if (File.Exists(temporary)) File.Delete(temporary); }
                }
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

        private async Task<string> InstallVpm(UnityPackageReader.PackageAsset config)
        {
            status.text = "公式 VPM から取得し、シェーダーをコンパイル中…";
            string root = WorkspacePreferences.VpmDirectory;
            var token=destroyCancellationToken;
            shaderLibrary.EnsureRestored();
            var compiler=CreateShaderCompiler();
            var context = SynchronizationContext.Current;
            ShaderLibrary candidate=null;
            var updates = new Dictionary<Material,Shader>();
            try
            {
                string version=await VpmInstaller.Install(config.Data,Application.unityVersion,root,token,async stage=>{
                    await compiler.PrepareHeaders(Path.Combine(root,"CompilerHeaders"),token).ConfigureAwait(false);
                    byte[] bytes=compiler.Build(stage,VpmInstaller.LilToon,token);
                    using(var stream=new FileStream(Path.Combine(stage,PackageShaderCompiler.OutputFile),FileMode.CreateNew))
                        stream.Write(bytes,0,bytes.Length);
                    var ready = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                    using var cancelled=token.Register(()=>ready.TrySetCanceled());
                    context.Post(_=>{
                        try{token.ThrowIfCancellationRequested();candidate=new ShaderLibrary();candidate.LoadLocalBytes(bytes);
                            var previous = shaderLibrary.LocalSource(VpmInstaller.LilToon);
                            if (previous != null)
                                foreach (var m in ActiveShaderMaterials())
                                    if (previous.BaseOf(m.shader) == previous.Resolve(null,m.shader.name))
                                        updates[m] = candidate.ResolveMaterial(null,0,m.shader.name,ShaderLibrary.KeywordsOf(m))
                                            ?? throw new InvalidDataException("更新したパッケージにシェーダーがありません: " + m.shader.name);
                            foreach (var request in drawOrder.SelectMany(a => a.missingShaders))
                                request.Resolve(candidate);
                            ready.TrySetResult(true);}
                        catch(Exception ex){ready.TrySetException(ex);}
                    },null);
                    await ready.Task.ConfigureAwait(false);
                });
                int count=candidate.Count;
                var prior=shaderLibrary.ReplaceLocalSource(VpmInstaller.LilToon,candidate);
                candidate=null;
                if(prior!=null){
                    try {
                        ApplyShaderUpdates(updates);
                        BindShadowRenderers();
                    } finally { prior.Retire(); }
                }
                return ShaderInstallResult("lilToon "+version+" のシェーダー "+count+" 件をコンパイルしました。",ReapplyPackageShaders());
            }
            finally { candidate?.Dispose(); }
        }

        Material[] ActiveShaderMaterials() => drawOrder.SelectMany(a => a.avatar == null ? Enumerable.Empty<Material>() :
            a.avatar.GetComponentsInChildren<Renderer>(true).SelectMany(r => r.sharedMaterials))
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

        static PackageShaderCompiler CreateShaderCompiler() => new PackageShaderCompiler(Resources.Load<TextAsset>("ShaderAssetSchema").bytes);

        private async Task<string> LoadShaderFile(string path)
        {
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

        private async Task<string> CompilePackageShaders(List<UnityPackageReader.PackageAsset> assets, ISet<string> targetGuids)
        {
            status.text="ShaderLab をコンパイル中…";
            var compiler=CreateShaderCompiler();
            var token=destroyCancellationToken;
            await compiler.PrepareHeaders(Path.Combine(WorkspacePreferences.VpmDirectory,"CompilerHeaders"),token);
            var output = await Task.Run(() => compiler.Build(assets, token, targetGuids), token);
            var replacements=new Dictionary<Material,Shader>();
            int count=shaderLibrary.LoadCompiledPackage(output,replacements,ActiveShaderMaterials(),drawOrder.SelectMany(a => a.missingShaders).ToArray());
            if(replacements.Count>0){
                ApplyShaderUpdates(replacements);
                BindShadowRenderers();
            }
            string report = count + " 個のシェーダーを読み込みました。";
            if (compiler.UnsupportedSurfaceShaders.Count != 0)
                report += " Surface Shader 未対応: " + string.Join("、",compiler.UnsupportedSurfaceShaders) + "。";
            return ShaderInstallResult(report,ReapplyPackageShaders());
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
                void AddTexture(string guid)
                {
                    if (!PackageDependency.External(guid) || known.Contains(guid) || !incoming.TryGetValue(guid,out var texture)) return;
                    if (!PreviewTextures.TryDimensions(texture,out _,out _))
                        throw new InvalidDataException("追加テクスチャには 4096×4096 以下・32 MiB 以下の PNG・JPEG・EXR が必要です: "+texture.Path);
                    additions[guid]=texture;
                }
                foreach (var request in target.missingAssets)
                {
                    if (request.Kind==DependencyKind.Texture) { AddTexture(request.Guid); continue; }
                    if (additions.ContainsKey(request.Guid) || !incoming.TryGetValue(request.Guid,out var material) ||
                        !material.Path.EndsWith(".mat",StringComparison.OrdinalIgnoreCase)) continue;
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

        private int ApplyPackageMaterials(GameObject candidate, List<UnityEngine.Object> resources, UnityPackageReader.PackageAsset model,
            List<UnityPackageReader.PackageAsset> assets, UnityPackageReader.PackageAsset prefab, List<MissingMaterialShader> missing,
            List<PackageDependency> missingAssets)
        {
            var byGuid = assets.ToDictionary(a => a.Guid, StringComparer.OrdinalIgnoreCase);
            var bindings = AvatarMaterialBindings.Read(model, prefab);
            var materialsByGuid = new Dictionary<string,UnityMaterialData>(StringComparer.OrdinalIgnoreCase);
            var materialsByName = new Dictionary<string,UnityMaterialData>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in assets.Where(a => a.HasFile(".mat")))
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

            shaderLibrary.ResolveTextures(materialsByGuid.Values.SelectMany(m => m.Textures.Values)
                .Where(t => t.FileId != 0).Select(t => t.Guid),byGuid);
            int restored = 0, unsupported = 0;
            var owner = candidate.GetComponent<FbxOwnedResources>();
            var textureCache = owner.PackageTextures;
            textureCache.Clear();
            missing.Clear();
            missingAssets.Clear();
            bool Absent(string guid) => PackageDependency.External(guid) && (!byGuid.TryGetValue(guid,out var asset) || !asset.HasAsset);
            using var textures = new PreviewTextures(byGuid, resources, textureCache);
            foreach (var renderer in candidate.GetComponentsInChildren<Renderer>(true))
            {
                bindings.Renderers.TryGetValue(renderer.name, out var slots);
                if (slots != null)
                {
                    if (!slots.Visible) { renderer.enabled = false; continue; }
                    renderer.shadowCastingMode = (ShadowCastingMode)slots.CastShadows;
                    renderer.receiveShadows = slots.ReceiveShadows;
                }
                var materials = renderer.sharedMaterials;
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
                    var material = materials[i];
                    if (slots != null && slots.Materials[i] == null) { materials[i] = null; continue; }
                    UnityMaterialData data = null;
                    string name = i < names.Length ? names[i] : null;
                    string materialGuid = null;
                    if (slots != null) materialGuid = slots.Materials[i];
                    else if (name != null && !bindings.Remaps.TryGetValue(name,out materialGuid))
                    {
                        materialsByName.TryGetValue(name,out data);
                        if (data == null && System.Text.RegularExpressions.Regex.IsMatch(name,@"\.[0-9]{3}$") &&
                            bindings.Remaps.TryGetValue(name.Substring(0,name.Length-4),out materialGuid))
                            name=name.Substring(0,name.Length-4);
                    }
                    if (materialGuid != null) materialsByGuid.TryGetValue(materialGuid,out data);
                    if (data == null)
                    {
                        unsupported++;
                        if (Absent(materialGuid)) missingAssets.Add(new PackageDependency { Kind=DependencyKind.Material, Guid=materialGuid,
                            Name=slots==null ? name : null, UsedBy=renderer.name+" ["+(i+1)+"]"+(slots==null || name==null ? "" : " "+name) });
                        continue;
                    }
                    string usedBy = data.Name ?? name ?? renderer.name;
                    var shader = shaderLibrary.ResolveMaterial(data.ShaderGuid,data.ShaderFileId,null,data.Keywords);
                    var textureRequests = new List<(string property,PackageDependency dependency)>();
                    foreach (var property in data.Textures)
                        if (property.Value.FileId!=0 && Absent(property.Value.Guid) &&
                            (shader==null || TextureProperty(shader,property.Key)))
                        {
                            var request = new PackageDependency { Kind=DependencyKind.Texture, Guid=property.Value.Guid,
                                UsedBy=usedBy+" / "+property.Key };
                            textureRequests.Add((property.Key,request));
                            missingAssets.Add(request);
                        }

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
                                    using var loaded = new PreviewTextures(byGuid,owned,textureCache);
                                    var replacement = new Material(resolved) { name=data.Name ?? material.name };
                                    try
                                    {
                                        ApplyProperties(replacement,data,loaded);
                                        var slotsNow=renderer.sharedMaterials;
                                        slotsNow[slot]=replacement;
                                        renderer.sharedMaterials=slotsNow;
                                        owned.Add(replacement);
                                        foreach (var request in textureRequests)
                                            if (!TextureProperty(resolved,request.property)) missingAssets.Remove(request.dependency);
                                    }
                                    catch { Destroy(replacement); throw; }
                                }
                            });
                        }
                    }
                    if (!string.IsNullOrEmpty(data.Name)) material.name = data.Name;
                    ApplyProperties(material, data, textures);
                }
                renderer.sharedMaterials = materials;
            }
            materialReport = "shader適用 " + restored + " / 未対応・材質不明 " + unsupported;
            Debug.Log("AVA_MATERIAL " + materialReport + " / textures=" + textures.Count);
            return textures.Count;
        }

        private static bool TextureProperty(Shader shader, string name)
        {
            int index = shader.FindPropertyIndex(name);
            return index >= 0 && shader.GetPropertyType(index) == ShaderPropertyType.Texture;
        }

        private void ApplyProperties(Material material, UnityMaterialData data, PreviewTextures textures)
        {
            ShaderLibrary.RememberKeywords(material,data.Keywords);
            material.shaderKeywords = Array.Empty<string>();
            foreach (var name in data.Keywords)
                if (material.shader.keywordSpace.FindKeyword(name).isValid) material.EnableKeyword(name);
            foreach (var item in data.Floats)
                if (material.HasProperty(item.Key)) material.SetFloat(item.Key, item.Value);
            foreach (var item in data.Ints)
                if (material.HasInteger(item.Key)) material.SetInteger(item.Key, item.Value);
                else if (material.HasProperty(item.Key)) material.SetInt(item.Key, item.Value);
            foreach (var item in data.Colors)
                if (material.HasProperty(item.Key))
                {
                    var v = item.Value;
                    if (material.shader.GetPropertyType(material.shader.FindPropertyIndex(item.Key)) == ShaderPropertyType.Vector)
                        material.SetVector(item.Key, new Vector4(v.R,v.G,v.B,v.A));
                    else material.SetColor(item.Key, new Color(v.R,v.G,v.B,v.A));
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
                    var image = textures.Get(value.guid,false);
                    if (image != null) material.SetTexture(value.property,image);
                }
            }
            foreach (var item in data.Textures)
            {
                if (!TextureProperty(material.shader,item.Key)) continue;
                material.SetTextureScale(item.Key, new Vector2(item.Value.Scale.X, item.Value.Scale.Y));
                material.SetTextureOffset(item.Key, new Vector2(item.Value.Offset.X, item.Value.Offset.Y));
                if (item.Value.Guid == null || item.Value.FileId == 0 || defaults != null && defaults.Any(t => t.locked && t.property == item.Key)) continue;
                bool linear = item.Key.IndexOf("Bump", StringComparison.OrdinalIgnoreCase) >= 0 ||
                              item.Key.IndexOf("Mask", StringComparison.OrdinalIgnoreCase) >= 0;
                var texture = textures.Get(item.Value.Guid, linear);
                if (texture == null) continue;
                material.SetTexture(item.Key, texture);
            }
        }

        private sealed class PreviewTextures : IDisposable
        {
            private readonly Dictionary<string,UnityPackageReader.PackageAsset> assets;
            private readonly List<UnityEngine.Object> owned;
            private readonly Dictionary<(string guid, bool linear), Texture2D> cache;
            private readonly PackageTextureSettings.Cache settingsCache = new();
            private Texture2D linearScratch, colorScratch;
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
                return w >= 1 && h >= 1 && w <= 4096 && h <= 4096;
            }

            internal static bool TryDimensions(UnityPackageReader.PackageAsset asset,out int w,out int h)
            {
                w = h = 0;
                byte[] bytes = asset.Data;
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

            private static Texture2D DecodeExr(byte[] bytes,int w,int h,int width,int height,bool mipmaps)
            {
                if (TinyEXR.Exr.LoadEXRFromMemory(bytes,out var rgba,out int actualWidth,out int actualHeight) != TinyEXR.ResultCode.Success ||
                    actualWidth != w || actualHeight != h) throw new InvalidDataException("EXR texture decode failed.");
                var full = new Texture2D(w,h,TextureFormat.RGBAFloat,mipmaps,true);
                RenderTexture target = null;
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
                    var resized = new Texture2D(width,height,TextureFormat.RGBAFloat,mipmaps,true);
                    resized.ReadPixels(new Rect(0,0,width,height),0,0,false);
                    resized.Apply(mipmaps,true);
                    return resized;
                }
                finally
                {
                    RenderTexture.active=previous;
                    if (target != null) RenderTexture.ReleaseTemporary(target);
                    if (full != null) Destroy(full);
                }
            }

            internal Texture2D Get(string guid, bool linear)
            {
                if (!assets.TryGetValue(guid, out var entry) || !entry.HasAsset) return null;
                var settings = settingsCache.Read(entry, linear);
                linear = settings.Linear;
                if (cache.TryGetValue((guid, linear), out var texture)) return texture;
                if (Count >= 128) { Debug.LogWarning("Texture count limit: " + entry.Path); return null; }
                byte[] bytes = entry.Data;
                if (!TryDimensions(entry,out int w,out int h)) return null;
                bool hdr = IsExr(bytes);
                int factor = hdr ? 4 : 1;
                int width = w, height = h;
                while (Math.Max(width, height) > settings.MaxSize || ByteSize(width,height,settings.Mipmaps) * factor > remaining)
                {
                    if (width == 1 && height == 1) { Debug.LogWarning("Texture memory limit: " + entry.Path); return null; }
                    width = Math.Max(1,width/2); height = Math.Max(1,height/2);
                }
                long size = ByteSize(width,height,settings.Mipmaps) * factor;

                if (hdr) texture = DecodeExr(bytes,w,h,width,height,settings.Mipmaps);
                else if (width == w && height == h && !settings.NormalMap && !settings.IgnoreAlpha)
                {
                    texture = new Texture2D(2, 2, TextureFormat.RGBA32, settings.Mipmaps, linear);
                    if (!ImageConversion.LoadImage(texture, bytes, true)) { Destroy(texture); return null; }
                }
                else
                {
                    ref var scratch = ref (linear ? ref linearScratch : ref colorScratch);
                    if (scratch == null) scratch = new Texture2D(2, 2, TextureFormat.RGBA32, true, linear) { filterMode = FilterMode.Trilinear };
                    if (!ImageConversion.LoadImage(scratch, bytes, false)) return null;
                    texture = Downsample(scratch, width, height, settings);
                }
                texture.name = Path.GetFileNameWithoutExtension(entry.Path);
                texture.filterMode = (FilterMode)settings.Filter;
                texture.wrapModeU = (TextureWrapMode)settings.WrapU;
                texture.wrapModeV = (TextureWrapMode)settings.WrapV;
                texture.anisoLevel = settings.Aniso;
                texture.mipMapBias = settings.MipBias;
                remaining -= size;
                cache.Add((guid, linear), texture);
                owned.Add(texture);
                return texture;
            }

            private static int PngDimension(byte[] bytes, int offset) =>
                (bytes[offset]<<24) | (bytes[offset+1]<<16) | (bytes[offset+2]<<8) | bytes[offset+3];

            private static Texture2D Downsample(Texture2D full, int width, int height, PackageTextureSettings settings)
            {
                var previous = RenderTexture.active;
                bool linear = settings.Linear, previousWrite = GL.sRGBWrite;
                var target = RenderTexture.GetTemporary(width, height, 0, RenderTextureFormat.ARGB32,
                    linear ? RenderTextureReadWrite.Linear : RenderTextureReadWrite.sRGB);
                try
                {
                    GL.sRGBWrite = !linear && QualitySettings.activeColorSpace == ColorSpace.Linear;
                    Graphics.Blit(full, target);
                    RenderTexture.active = target;
                    var preview = new Texture2D(width, height, TextureFormat.RGBA32, settings.Mipmaps, linear);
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
