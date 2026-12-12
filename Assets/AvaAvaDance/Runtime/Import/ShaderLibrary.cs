using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Ava.Extensions;
using UnityEngine;

namespace AvaAvaDance.Import
{
    /// <summary>Loads precompiled Unity shader assets from runtime shader packs.</summary>
    public sealed partial class ShaderLibrary : IDisposable
    {
        readonly Dictionary<string, Shader> byGuid = new Dictionary<string, Shader>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, (Shader shader, ShaderPackEntry entry)> byName = new(StringComparer.Ordinal);
        readonly Dictionary<string, (AssetBundle bundle, ShaderPackManifest manifest, byte[] bytes)> packs = new();
        readonly Dictionary<string, (ShaderPackManifest manifest, byte[] bytes)> selected = new();
        readonly Dictionary<string, OfficialShaderRelease> official = new();
        readonly Dictionary<string, ShaderLibrary> localSources = new(StringComparer.OrdinalIgnoreCase);
        internal ShaderLibrary LocalSource(string key) => localSources.TryGetValue(key,out var existing) ? existing : null;
        internal ShaderLibrary ReplaceLocalSource(string key, ShaderLibrary next)
        {
            localSources.TryGetValue(key, out var previous);
            localSources[key] = next;
            return previous;
        }
        internal void LoadLocalBytes(byte[] bytes) =>
            LoadPackAsync(bytes, OfficialShaderCatalog.Hash(bytes), false, false).GetAwaiter().GetResult();
        partial void ReadCompiledPasses(ShaderPackManifest manifest,byte[] data);
        Action pendingRestore;
        Func<int> pendingPackCount;
        internal void SetDeferredRestore(Action restore, Func<int> expectedPendingCount = null)
        {
            pendingRestore = restore;
            pendingPackCount = restore != null ? expectedPendingCount : null;
        }
        internal void EnsureRestored()
        {
            var restore = pendingRestore;
            if (restore == null) return;
            pendingRestore = null;
            pendingPackCount = null;
            restore();
        }
        internal int ProjectPackCount
        {
            get
            {
                if (pendingRestore != null && pendingPackCount != null)
                {
                    int pending = pendingPackCount();
                    if (pending >= 0) return packs.Count + pending;
                }
                EnsureRestored();
                return packs.Count;
            }
        }
        internal ShaderPackEntry GetEntry(string shaderName)
        {
            EnsureRestored();
            foreach(var local in localSources.Values)
                if(local.byName.TryGetValue(shaderName,out var entry))return entry.entry;
            return byName.TryGetValue(shaderName,out var registered)?registered.entry:null;
        }
        internal IEnumerable<byte[]> ProjectPacks
        {
            get { EnsureRestored(); return packs.Values.Select(pack => pack.bytes); }
        }
        bool disposed, quitting;
        public ShaderLibrary() { Application.quitting += OnQuitting; }
        void OnQuitting() { quitting = true; }
        public int Count { get { EnsureRestored(); return byGuid.Count + localSources.Values.Sum(local => local.Count); } }

        public int Load(string path) => LoadSelectedPack(ReadPackBytes(path));

        internal int LoadSelectedPack(byte[] bytes)
        {
            EnsureRestored();
            return LoadPackAsync(bytes, OfficialShaderCatalog.Hash(bytes), rememberSelection: true, asynchronous: false,
                approveSelection: true).GetAwaiter().GetResult();
        }

        internal int LoadCompiledPackage(byte[] bytes, Dictionary<Material, Shader> replacements, Material[] active, MissingMaterialShader[] pending)
        {
            EnsureRestored();
            return LoadPackAsync(bytes, OfficialShaderCatalog.Hash(bytes), true, false,
                approveSelection:true, replacements:replacements, active:active, pending:pending).GetAwaiter().GetResult();
        }

        static string ApprovalPath(string digest) => Path.Combine(OfficialShaderStore.VerificationCacheRoot ??
            Path.Combine(WorkspacePreferences.ExtensionRoot, "ShaderPackages"), "ApprovedPacks", digest);

        static void ApproveSelection(string key)
        {
            string path = ApprovalPath(key);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            using var approval = new FileStream(path, FileMode.OpenOrCreate, FileAccess.Write, FileShare.ReadWrite);
        }

        internal static byte[] ReadPackBytes(string path)
        {
            if(!Path.GetExtension(path).Equals(".avadshader",StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Invalid shader pack path or size.");
            return BoundedFile.Read(path, (int)MaxBytes);
        }

        internal int LoadVerifiedPack(OfficialShaderRelease release, byte[] bytes, string digest, object preParsedPasses = null) =>
            LoadPackAsync(bytes, digest, true, false, preParsedPasses, verifiedRelease: release).GetAwaiter().GetResult();

        internal void RestoreProjectPacks(IEnumerable<byte[]> saved) =>
            RestoreProjectPacksAsync(saved, false).GetAwaiter().GetResult();

        internal async Task<string[]> CheckProjectPacksAsync(IEnumerable<byte[]> bytes, bool asynchronous)
        {
            EnsureRestored();
            string[] Digests() => bytes.Select(OfficialShaderCatalog.Hash).ToArray();
            var keys = asynchronous && bytes.Any() ? await Task.Run(Digests) : Digests();
            if (keys.Any(key => !selected.ContainsKey(key) && !File.Exists(ApprovalPath(key))))
                throw new InvalidDataException("作品に未承認のシェーダーパックが含まれています。信頼できる元のパックをシェーダー追加から読み込んでください。");
            return keys;
        }

        internal async Task RestoreProjectPacksAsync(IEnumerable<byte[]> saved, bool asynchronous, string[] keys = null)
        {
            var bytes = saved.ToArray();
            keys ??= await CheckProjectPacksAsync(bytes, asynchronous);
            bool Needed(string key, ShaderPackManifest manifest) => !packs.ContainsKey(key) &&
                (official.ContainsKey(key) || manifest.shaders.Any(entry => Resolve(entry.guid) == null));
            if (packs.Keys.SequenceEqual(keys) && !selected.Any(pair => Needed(pair.Key, pair.Value.manifest))) return;

            ClearPacks();
            for (int i = 0; i < bytes.Length; i++)
                await LoadPackAsync(bytes[i], keys[i], false, asynchronous, restoreSourceOverrides:true);
            foreach (var pair in selected)
                if (Needed(pair.Key, pair.Value.manifest))
                    await LoadPackAsync(pair.Value.bytes, pair.Key, false, asynchronous);
        }

        static Task WaitForCompletion(AsyncOperation request)
        {
            if (request.isDone) return Task.CompletedTask;
            var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            request.completed += _ => completion.TrySetResult(true);
            return completion.Task;
        }

        async Task<int> LoadPackAsync(byte[] bytes, string key, bool rememberSelection, bool asynchronous, object preParsedPasses = null,
            bool approveSelection = false, OfficialShaderRelease verifiedRelease = null, Dictionary<Material,Shader> replacements = null, Material[] active = null, MissingMaterialShader[] pending = null, bool restoreSourceOverrides = false)
        {
            ThrowIfDisposed();
            if(bytes==null || bytes.Length==0 || bytes.LongLength>MaxBytes) throw new InvalidDataException("Invalid shader pack size.");
            void Remember(ShaderPackManifest manifest)
            {
                if (rememberSelection) selected[key] = (manifest, bytes);
                if (verifiedRelease != null) official[key] = verifiedRelease;
            }
            if (packs.TryGetValue(key, out var existing))
            {
                if (approveSelection) ApproveSelection(key);
                Remember(existing.manifest);
                return 0;
            }
            if (Application.platform != RuntimePlatform.WindowsPlayer && Application.platform != RuntimePlatform.WindowsEditor)
                throw new PlatformNotSupportedException("Shader packs currently target Windows x64 only.");
            if (!string.Equals(Application.unityVersion, UnityVersion, StringComparison.Ordinal))
                throw new InvalidDataException("Shader pack loader requires Unity " + UnityVersion);
            if (UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline != null || UnityEngine.SystemInfo.graphicsDeviceType != UnityEngine.Rendering.GraphicsDeviceType.Direct3D11)
                throw new PlatformNotSupportedException("Shader packs require the Built-in Render Pipeline with Direct3D11.");
            AssetBundle bundle = null;
            var staged = new List<(Shader shader, ShaderPackEntry entry)>();
            try
            {
                if (asynchronous)
                {
                    var request = AssetBundle.LoadFromMemoryAsync(bytes);
                    await WaitForCompletion(request);
                    bundle = request.assetBundle;
                }
                else bundle = AssetBundle.LoadFromMemory(bytes);
                if (bundle == null) throw new InvalidDataException("The file is not a supported shader AssetBundle.");
                var text = bundle.LoadAsset<TextAsset>(ManifestAsset);
                if (text == null || text.bytes.Length > 128 * 1024)
                    throw new InvalidDataException("Shader pack manifest is missing or too large.");
                var manifest = JsonUtility.FromJson<ShaderPackManifest>(text.text);
                ValidateManifest(manifest);
                if (preParsedPasses != null) ApplyCompiledPasses(manifest, preParsedPasses);
                else if (asynchronous) await Task.Run(() => ReadCompiledPasses(manifest, bytes));
                else ReadCompiledPasses(manifest, bytes);
                var superseded = Array.Empty<string>();
                bool replace = replacements != null || restoreSourceOverrides && !string.IsNullOrEmpty(manifest.variantSource);
                if (replacements != null)
                {
                    var ids = new HashSet<string>(manifest.shaders.Select(s => s.guid),StringComparer.OrdinalIgnoreCase);
                    superseded = packs.Where(p => !string.IsNullOrEmpty(p.Value.manifest.variantSource) &&
                        !official.ContainsKey(p.Key) && p.Value.manifest.shaders.All(s => ids.Contains(s.guid)))
                        .Select(p => p.Key).ToArray();
                }
                foreach (var entry in manifest.shaders)
                {
                    if (byGuid.TryGetValue(entry.guid,out var existingShader) && existingShader.name==entry.name && !replace)
                        continue;
                    if (existingShader!=null && !replace || byName.TryGetValue(entry.name,out var matchingName) && matchingName.shader!=existingShader)
                        throw new InvalidDataException("Conflicting shader GUID or name: " + entry.name);
                    Shader shader;
                    if (asynchronous)
                    {
                        var request = bundle.LoadAssetAsync<Shader>(entry.assetPath);
                        await WaitForCompletion(request);
                        shader = (Shader)request.asset;
                    }
                    else shader = bundle.LoadAsset<Shader>(entry.assetPath);
                    if (shader == null || !string.Equals(shader.name, entry.name, StringComparison.Ordinal) || !shader.isSupported)
                        throw new InvalidDataException("Shader missing, name mismatch, or unsupported graphics backend: " + entry.name);
                    staged.Add((shader, entry));
                    if (active != null && existingShader != null)
                        foreach (var material in active.Where(m => BaseOf(m.shader) == existingShader))
                            replacements[material] = Specialize(shader, entry, KeywordsOf(material));
                    if (pending != null)
                        foreach (var request in pending.Where(m => m.Guid == entry.guid || m.ExactName == entry.name))
                            Specialize(shader, entry, request.Keywords);
                }
                if (approveSelection) ApproveSelection(key);
                foreach (var item in staged) {
                    if(byGuid.TryGetValue(item.entry.guid,out var old)){
                        DiscardVariants(old,false);
                        byName.Remove(old.name);
                    }
                    byGuid[item.entry.guid]=item.shader;
                    byName[item.entry.name]=item;
                }
                foreach(var previous in superseded){
                    packs[previous].bundle.Unload(false);
                    packs.Remove(previous);
                    selected.Remove(previous);
                }
                foreach (var stale in compilers.Keys.Where(k => !byName.Values.Any(item => item.entry.variantSource == k)).ToArray())
                    compilers.Remove(stale);
                packs.Add(key, (bundle, manifest, bytes));
                bundle = null;
                Remember(manifest);
                return staged.Count;
            }
            finally
            {
                if (bundle != null)
                {
                    foreach (var item in staged) DiscardVariants(item.shader, true);
                    bundle.Unload(true);
                }
            }
        }

        public Shader Resolve(string guid, string exactName = null)
        {
            ThrowIfDisposed();
            EnsureRestored();
            foreach (var local in localSources.Values)
            {
                var found = local.Resolve(guid,exactName);
                if (found != null) return found;
            }
            if (!string.IsNullOrEmpty(guid) && byGuid.TryGetValue(guid, out var shader)) return shader;
            return !string.IsNullOrEmpty(exactName) && byName.TryGetValue(exactName, out var registered) ? registered.shader : null;
        }
        BundledShaderCatalog bundled;
        BundledShaderCatalog Bundled => bundled ??= Resources.Load<BundledShaderCatalog>("BundledShaderCatalog");
        internal bool IsAvailableMaterialShader(Shader shader)
        {
            EnsureRestored();
            return byGuid.ContainsValue(BaseOf(shader)) || localSources.Values.Any(l => l.byGuid.ContainsValue(l.BaseOf(shader))) ||
                (Bundled!=null && Bundled.entries.Any(entry=>entry.shader==shader));
        }
        internal Shader ResolveMaterial(string guid, long fileId, string exactName, IReadOnlyList<string> keywords = null)
        {
            EnsureRestored();
            Shader shader = exactName == null
                ? (fileId == 4800000 ? Resolve(guid) : null) ?? Bundled?.Find(guid,fileId)
                : Resolve(null,exactName) ?? Shader.Find(exactName);
            if (shader == null || !shader.isSupported) return null;
            return keywords == null || keywords.Count == 0 ? shader : ForKeywords(shader,keywords);
        }

        internal Shader ForKeywords(Shader shader, IReadOnlyList<string> keywords)
        {
            foreach (var local in localSources.Values)
                if (local.byName.TryGetValue(shader.name, out var source) && source.shader == local.BaseOf(shader))
                    return local.Specialize(source.shader, source.entry, keywords);
            return byName.TryGetValue(shader.name, out var item) && item.shader == BaseOf(shader)
                ? Specialize(item.shader, item.entry, keywords) : shader;
        }
        void ThrowIfDisposed() { if (disposed) throw new ObjectDisposedException(nameof(ShaderLibrary)); }
        /// <summary>Destroy all materials using these shaders before disposing the library.</summary>
        public void Dispose() => Release(true);

        internal void Retire() => Release(false);
        void Release(bool destroyLoadedAssets)
        {
            if (disposed) return;
            disposed = true;
            pendingRestore = null;
            Application.quitting -= OnQuitting;
            selected.Clear();
            foreach (var local in localSources.Values) local.Dispose();
            localSources.Clear();
            ClearPacks(destroyLoadedAssets);
        }

        private void ClearPacks(bool destroyLoadedAssets = true)
        {
            foreach (var shader in variants.Keys.Select(k => k.shader).Distinct().ToArray()) DiscardVariants(shader,destroyLoadedAssets);
            compilers.Clear();
            byGuid.Clear();
            byName.Clear();
            foreach (var pack in packs.Values) if (!quitting) pack.bundle.Unload(destroyLoadedAssets);
            packs.Clear();
        }
    }
}

