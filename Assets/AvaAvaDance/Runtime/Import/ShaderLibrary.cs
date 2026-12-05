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
            return byName.TryGetValue(shaderName, out var registered) ? registered.entry : null;
        }
        internal IEnumerable<byte[]> ProjectPacks
        {
            get { EnsureRestored(); return packs.Values.Select(pack => pack.bytes); }
        }
        bool disposed, quitting;
        public ShaderLibrary() { Application.quitting += OnQuitting; }
        void OnQuitting() { quitting = true; }
        public int Count { get { EnsureRestored(); return byGuid.Count; } }
        VpmPackageIdentity loadedLilToon;
        public VpmPackageIdentity LoadedLilToon { get { EnsureRestored(); return loadedLilToon; } private set { loadedLilToon = value; } }

        public int Load(string path) => LoadSelectedPack(ReadPackBytes(path));

        internal int LoadSelectedPack(byte[] bytes)
        {
            EnsureRestored();
            return LoadPackAsync(bytes, OfficialShaderCatalog.Hash(bytes), rememberSelection: true, asynchronous: false,
                approveSelection: true).GetAwaiter().GetResult();
        }

        static string ApprovalPath(string digest) => Path.Combine(OfficialShaderStore.VerificationCacheRoot ??
            Path.Combine(Application.persistentDataPath, "ShaderPackages"), "ApprovedPacks", digest);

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
                await LoadPackAsync(bytes[i], keys[i], false, asynchronous);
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
            bool approveSelection = false, OfficialShaderRelease verifiedRelease = null)
        {
            ThrowIfDisposed();
            if(bytes==null || bytes.Length==0 || bytes.LongLength>MaxBytes) throw new InvalidDataException("Invalid shader pack size.");
            bool markLilToon = (verifiedRelease ?? (official.TryGetValue(key, out var knownRelease) ? knownRelease : null)) == OfficialShaderCatalog.LilToon;
            void CheckIdentity(ShaderPackManifest manifest)
            {
                if (markLilToon && (manifest.vpmPackage?.name != VpmInstaller.LilToon || manifest.vpmPackage.repo != VpmInstaller.OfficialRepository ||
                    manifest.vpmPackage.version != OfficialShaderCatalog.LilToon.Version))
                    throw new InvalidDataException("Invalid official lilToon VPM identity.");
            }
            void Remember(ShaderPackManifest manifest)
            {
                if (rememberSelection) selected[key] = (manifest, bytes);
                if (verifiedRelease != null) official[key] = verifiedRelease;
                if (markLilToon) LoadedLilToon = manifest.vpmPackage;
            }
            if (packs.TryGetValue(key, out var existing))
            {
                CheckIdentity(existing.manifest);
                if (markLilToon && loadedLilToon == null && existing.manifest.shaders.Any(entry =>
                    existing.bundle.LoadAsset<Shader>(entry.assetPath) != byGuid[entry.guid]))
                    throw new InvalidDataException("Existing shader conflicts with the official lilToon pack.");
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
                CheckIdentity(manifest);
                if (preParsedPasses != null) ApplyCompiledPasses(manifest, preParsedPasses);
                else if (asynchronous) await Task.Run(() => ReadCompiledPasses(manifest, bytes));
                else ReadCompiledPasses(manifest, bytes);
                var added = new List<(Shader shader, ShaderPackEntry entry)>();
                foreach (var entry in manifest.shaders)
                {
                    if (byGuid.TryGetValue(entry.guid,out var existingShader) && existingShader.name==entry.name && !markLilToon)
                        continue;
                    if (existingShader!=null || byName.ContainsKey(entry.name))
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
                    added.Add((shader, entry));
                }
                if (approveSelection) ApproveSelection(key);
                foreach (var item in added) {
                    byGuid.Add(item.entry.guid, item.shader);
                    byName.Add(item.entry.name, item);
                }
                packs.Add(key, (bundle, manifest, bytes));
                bundle = null;
                Remember(manifest);
                return added.Count;
            }
            finally { if (bundle != null) bundle.Unload(true); }
        }

        public Shader Resolve(string guid, string exactName = null)
        {
            ThrowIfDisposed();
            EnsureRestored();
            if (!string.IsNullOrEmpty(guid) && byGuid.TryGetValue(guid, out var shader)) return shader;
            return !string.IsNullOrEmpty(exactName) && byName.TryGetValue(exactName, out var registered) ? registered.shader : null;
        }
        BundledShaderCatalog bundled;
        BundledShaderCatalog Bundled => bundled ??= Resources.Load<BundledShaderCatalog>("BundledShaderCatalog");
        internal bool IsAvailableMaterialShader(Shader shader)
        {
            EnsureRestored();
            return byGuid.ContainsValue(shader) ||
                (Bundled!=null && Bundled.entries.Any(entry=>entry.shader==shader));
        }
        internal Shader ResolveMaterial(string guid, long fileId, string exactName)
        {
            EnsureRestored();
            Shader shader = exactName == null
                ? (fileId == 4800000 ? Resolve(guid) : null) ?? Bundled?.Find(guid,fileId)
                : Resolve(null,exactName) ?? Shader.Find(exactName);
            return shader != null && shader.isSupported ? shader : null;
        }
        void ThrowIfDisposed() { if (disposed) throw new ObjectDisposedException(nameof(ShaderLibrary)); }
        /// <summary>Destroy all materials using these shaders before disposing the library.</summary>
        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            pendingRestore = null;
            Application.quitting -= OnQuitting;
            selected.Clear();
            ClearPacks();
        }

        private void ClearPacks()
        {
            byGuid.Clear();
            byName.Clear();
            loadedLilToon = null;
            foreach (var pack in packs.Values) if (!quitting) pack.bundle.Unload(true);
            packs.Clear();
        }
    }
}

