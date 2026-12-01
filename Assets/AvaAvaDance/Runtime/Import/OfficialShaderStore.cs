using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace AvaAvaDance.Import
{
    [Serializable] public sealed class OfficialShaderPayload
    {
        public string id, version, unity, packSha256;
        public string[] sourceSha256;
    }
    [Serializable] sealed class OfficialShaderConsent
    {
        public string id, version, acceptedUtc, packSha256;
        public string[] sourceSha256;
    }

    public static class OfficialShaderStore
    {
        internal sealed class PreloadedPack
        {
            internal byte[] Bytes;
            internal string Digest;
            internal object ParsedPasses;
            internal Exception Error;
        }

        static string preloadedCacheRoot, preloadedPayloadDir;
        static Task<Dictionary<string, PreloadedPack>> preloadTask;
        internal static string VerificationCacheRoot;
        public static string PayloadDirectory
        {
            get
            {
                if (Application.isEditor)
                    return Path.GetFullPath(Path.Combine(Application.dataPath, "../Builds/OfficialShaderPackages"));
                // On macOS dataPath is the bundle's Contents directory.
                if (Application.platform == RuntimePlatform.OSXPlayer)
                    return Path.Combine(Application.dataPath, "Resources", "ShaderPackages");
                return Path.GetFullPath(Path.Combine(Application.dataPath, "../ShaderPackages"));
            }
        }
        public static string CacheDirectory(OfficialShaderRelease release) => Path.Combine(VerificationCacheRoot ?? Path.Combine(Application.persistentDataPath, "ShaderPackages"), release.Id, release.Version);

        // Pre-verify consented shader packs and pre-parse their pass tables on a worker
        // thread while the splash screen is running. Verification conditions are unchanged.
        internal static void BeginPreload()
        {
            if (preloadTask != null) return;
            string payloadDir = PayloadDirectory;
            string cacheRoot = VerificationCacheRoot ?? Path.Combine(Application.persistentDataPath, "ShaderPackages");
            preloadedPayloadDir = payloadDir;
            preloadedCacheRoot = cacheRoot;
            preloadTask = Task.Run(() =>
            {
                // Warm Newtonsoft.Json (JObject, StringEnumConverter, serialization) and
                // socket/Winsock JIT off the main thread during the splash screen.
                var warmObj = JObject.Parse("{\"type\":\"warmup\",\"n\":1}");
                _ = warmObj.ToString(Formatting.None);
                var warmSerializer = JsonSerializer.Create(new JsonSerializerSettings {
                    Converters = { new Newtonsoft.Json.Converters.StringEnumConverter() },
                    MissingMemberHandling = MissingMemberHandling.Error
                });
                _ = JToken.FromObject(new { id = 1, name = "x", bounds = new[] { 0f, 0f, 1f, 1f } }, warmSerializer);
                try { using var s = new System.Net.Sockets.Socket(System.Net.Sockets.AddressFamily.InterNetwork, System.Net.Sockets.SocketType.Stream, System.Net.Sockets.ProtocolType.Tcp); }
                catch { }
                var results = new Dictionary<string, PreloadedPack>(StringComparer.Ordinal);
                foreach (var release in OfficialShaderCatalog.All)
                {
                    var item = new PreloadedPack();
                    try
                    {
                        var bytes = ReadConsentedPack(release, payloadDir, cacheRoot, out string digest, managedJson: true);
                        if (bytes != null)
                        {
                            item.Bytes = bytes;
                            item.Digest = digest;
                            item.ParsedPasses = ShaderLibrary.ParseCompiledPasses(bytes);
                        }
                    }
                    catch (Exception ex) { item.Error = ex; }
                    results[release.Id] = item;
                }
                return results;
            });
        }

        internal static bool PreloadCompleted => preloadTask == null || preloadTask.IsCompleted;

        internal static int CountPreloadedPacks(ISet<string> alreadyRestored)
        {
            string currentCache = VerificationCacheRoot ?? Path.Combine(Application.persistentDataPath, "ShaderPackages");
            if (preloadTask != null &&
                string.Equals(preloadedCacheRoot, currentCache, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(preloadedPayloadDir, PayloadDirectory, StringComparison.OrdinalIgnoreCase))
            {
                var results = preloadTask.GetAwaiter().GetResult();
                int count = 0;
                foreach (var release in OfficialShaderCatalog.All)
                    if (!alreadyRestored.Contains(release.Id) &&
                        results.TryGetValue(release.Id, out var pack) &&
                        pack.Error == null && pack.Bytes != null)
                        count++;
                return count;
            }
            return -1;
        }

        static OfficialShaderPayload ReadPayloadMetadata(OfficialShaderRelease release, string payloadDir, out string pack, bool managedJson = false)
        {
            string directory = Path.Combine(payloadDir, release.Id);
            string metadata = Path.Combine(directory, "install.json");
            pack = Path.Combine(directory, "shaders.avadshader");
            if (!File.Exists(metadata) || new FileInfo(metadata).Length > 8192)
                throw new FileNotFoundException("シェーダーの描画用データがありません。ShaderPackages フォルダーを含むアプリ一式を配置してください。");
            string text = File.ReadAllText(metadata);
            var payload = managedJson ? JsonConvert.DeserializeObject<OfficialShaderPayload>(text) : JsonUtility.FromJson<OfficialShaderPayload>(text);
            if (payload == null || payload.id != release.Id || payload.version != release.Version || payload.unity != ShaderLibrary.UnityVersion ||
                payload.sourceSha256 == null || !payload.sourceSha256.SequenceEqual(release.Downloads.Select(d => d.Sha256)) ||
                string.IsNullOrEmpty(payload.packSha256))
                throw new InvalidDataException("シェーダーの描画用データが公式配布バージョンと一致しません。");
            return payload;
        }

        static OfficialShaderPayload ReadPayloadMetadata(OfficialShaderRelease release, out string pack) =>
            ReadPayloadMetadata(release, PayloadDirectory, out pack);

        public static string ValidatePayload(OfficialShaderRelease release)
        {
            var payload = ReadPayloadMetadata(release, out string pack);
            if (!OfficialShaderCatalog.Matches(pack, payload.packSha256, ShaderLibrary.MaxBytes))
                throw new InvalidDataException("シェーダーの描画用データが公式配布バージョンと一致しません。");
            return pack;
        }

        // Invoked only by the explicit consent button, never while opening the menu or license.
        public static async Task<string> Prepare(OfficialShaderRelease release, IProgress<string> progress, CancellationToken cancellation)
        {
            string pack = ValidatePayload(release), directory = CacheDirectory(release);
            await OfficialShaderCatalog.Download(release, directory, progress, cancellation);
            cancellation.ThrowIfCancellationRequested();
            return pack;
        }

        public static void RememberConsent(OfficialShaderRelease release, string pack)
        {
            var receipt = new OfficialShaderConsent {
                id = release.Id, version = release.Version, acceptedUtc = DateTime.UtcNow.ToString("O"),
                packSha256 = OfficialShaderCatalog.Hash(File.ReadAllBytes(pack)), sourceSha256 = release.Downloads.Select(d => d.Sha256).ToArray()
            };
            File.WriteAllText(Path.Combine(CacheDirectory(release), "consent.json"), JsonUtility.ToJson(receipt, true));
        }

        public static bool HasConsent(OfficialShaderRelease release) => ReadConsentedPack(release, out _) != null;

        internal static void Restore(OfficialShaderRelease release, ShaderLibrary library)
        {
            string currentCache = VerificationCacheRoot ?? Path.Combine(Application.persistentDataPath, "ShaderPackages");
            if (preloadTask != null &&
                string.Equals(preloadedCacheRoot, currentCache, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(preloadedPayloadDir, PayloadDirectory, StringComparison.OrdinalIgnoreCase))
            {
                var results = preloadTask.GetAwaiter().GetResult();
                if (results.TryGetValue(release.Id, out var preloaded))
                {
                    results.Remove(release.Id);
                    if (preloaded.Error != null) throw preloaded.Error;
                    if (preloaded.Bytes != null) library.LoadVerifiedPack(preloaded.Bytes, preloaded.Digest, preloaded.ParsedPasses);
                    return;
                }
            }
            var bytes = ReadConsentedPack(release, out string digest);
            if (bytes != null) library.LoadVerifiedPack(bytes, digest);
        }

        static byte[] ReadConsentedPack(OfficialShaderRelease release, out string digest) =>
            ReadConsentedPack(release, PayloadDirectory, VerificationCacheRoot ?? Path.Combine(Application.persistentDataPath, "ShaderPackages"), out digest);

        static byte[] ReadConsentedPack(OfficialShaderRelease release, string payloadDir, string cacheRoot, out string digest, bool managedJson = false)
        {
            digest = null;
            string directory = Path.Combine(cacheRoot, release.Id, release.Version), receiptPath = Path.Combine(directory, "consent.json");
            if (!File.Exists(receiptPath) || new FileInfo(receiptPath).Length > 8192) return null;
            string text = File.ReadAllText(receiptPath);
            var receipt = managedJson ? JsonConvert.DeserializeObject<OfficialShaderConsent>(text) : JsonUtility.FromJson<OfficialShaderConsent>(text);
            if (receipt == null || receipt.id != release.Id || receipt.version != release.Version || string.IsNullOrEmpty(receipt.acceptedUtc) ||
                receipt.sourceSha256 == null || !receipt.sourceSha256.SequenceEqual(release.Downloads.Select(d => d.Sha256))) return null;
            var payload = ReadPayloadMetadata(release, payloadDir, out string path, managedJson);
            if (!string.Equals(receipt.packSha256, payload.packSha256, StringComparison.OrdinalIgnoreCase) ||
                !release.Downloads.All(d => OfficialShaderCatalog.Matches(Path.Combine(directory, d.FileName), d.Sha256))) return null;
            var bytes = ShaderLibrary.ReadPackBytes(path);
            digest = OfficialShaderCatalog.Hash(bytes);
            if (!string.Equals(digest, payload.packSha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("シェーダーの描画用データが公式配布バージョンと一致しません。");
            return bytes;
        }
    }
}
