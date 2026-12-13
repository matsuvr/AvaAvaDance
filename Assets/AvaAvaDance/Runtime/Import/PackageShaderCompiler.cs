using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Ava.Extensions;

namespace AvaAvaDance.Import
{
    internal sealed class PackageShaderCompiler
    {
        const string HeaderUrl = "https://download.unity3d.com/download_unity/887be4894c44/builtin_shaders-2022.3.22f1.zip";
        const string HeaderHash = "01cc1fd2c2e41b753f6c10c5e3ac47c5ffa699a607c07a1a2ee35cd7c7a33f12";
        const int HeaderLimit = 2 * 1024 * 1024;
        const int TextureLimit = 32 * 1024 * 1024;
        internal const string OutputFile = "AvaAvaDance.compiled";
        internal const string SettingsPath = "Assets/lilToonSetting/lil_setting.hlsl";
        static readonly HashSet<string> s_sourceExtensions = new(StringComparer.OrdinalIgnoreCase) { ".shader", ".hlsl", ".cginc", ".hlslinc", ".inc" };
        static readonly Regex s_metaGuid = new(@"(?m)^guid:\s*([0-9a-fA-F]{32})");
        readonly Dictionary<string, byte[]> _files = new(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, string> _shaders = new(StringComparer.OrdinalIgnoreCase);
        readonly List<UnityPackageReader.PackageAsset> _textures = new();
        readonly byte[] _schema;
        readonly string _cache;
        string _variantDirectory;

        internal IReadOnlyList<string> UnsupportedSurfaceShaders { get; private set; } = Array.Empty<string>();
        internal bool Reused { get; private set; }
        internal string SourceDigest { get; private set; }
        internal IEnumerable<string> ShaderGuids => _shaders.Values;
        public PackageShaderCompiler(byte[] schema, string cache = null)
        {
            _schema = schema;
            _cache = cache;
        }

        public async Task PrepareHeaders(string cache, CancellationToken token)
        {
            _variantDirectory = Path.Combine(cache, "VariantSources");
            Directory.CreateDirectory(cache);
            string path = Path.Combine(cache, HeaderHash + ".zip");
            byte[] headers = File.Exists(path) ? BoundedFile.Read(path, HeaderLimit) : null;
            if (headers == null || OfficialShaderCatalog.Hash(headers) != HeaderHash)
            {
                using var client = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
                headers = await OfficialShaderCatalog.Get(client, HeaderUrl, HeaderLimit, TimeSpan.FromMinutes(2), token).ConfigureAwait(false);
                if (OfficialShaderCatalog.Hash(headers) != HeaderHash)
                    throw new InvalidDataException("Unity シェーダーヘッダーの SHA-256 が一致しません。");
                try { AtomicFile.Write(path, temp => File.WriteAllBytes(temp, headers)); }
                catch (IOException) when (OfficialShaderCatalog.Matches(path, HeaderHash, HeaderLimit)) { }
            }
            using var zip = new ZipArchive(new MemoryStream(headers));
            using var input = zip.GetEntry("build/BuiltinShaders/builtin_shaders.zip").Open();
            using var stream = new MemoryStream();
            input.CopyTo(stream);
            stream.Position = 0;
            using var inner = new ZipArchive(stream);
            foreach (var entry in inner.Entries.Where(e => e.FullName.StartsWith("CGIncludes/", StringComparison.Ordinal) && e.Name.Length != 0))
            {
                using var body = entry.Open();
                using var bytes = new MemoryStream();
                body.CopyTo(bytes);
                _files.Add(entry.FullName, bytes.ToArray());
            }
        }

        internal void Add(string path, string guid, byte[] bytes, string meta = null)
        {
            if (!s_sourceExtensions.Contains(Path.GetExtension(path)) && !path.EndsWith("/package.json", StringComparison.Ordinal)) return;
            if (path.Contains("\\") || path.Split('/').Any(part => part is "" or ".." or "." || part.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) ||
                !(path.StartsWith("Assets/", StringComparison.Ordinal) || path.StartsWith("Packages/", StringComparison.Ordinal)))
                throw new InvalidDataException("Invalid ShaderLab source path: " + path);
            if (path.IndexOf("/Editor/", StringComparison.OrdinalIgnoreCase) >= 0) return;
            _files.Add(path, bytes);
            if (!path.EndsWith(".shader", StringComparison.OrdinalIgnoreCase)) return;
            if (!Regex.IsMatch(guid ?? "", @"\A[0-9a-fA-F]{32}\z")) throw new InvalidDataException("Shader GUID: " + path);
            _shaders.Add(path, guid);
            if (meta != null && meta.Contains("Textures:") && meta.Contains("fileID: 2800000"))
                _files.Add(path + ".meta", System.Text.Encoding.UTF8.GetBytes(meta));
        }

        internal static string PackageHash(IEnumerable<UnityPackageReader.PackageAsset> assets)
        {
            var input = new StringBuilder();
            foreach (var asset in assets.Where(a => a.HasAsset))
            {
                input.Append(asset.Guid).Append('\0').Append(asset.Path).Append('\0');
                input.Append(OfficialShaderCatalog.Hash(Encoding.UTF8.GetBytes(asset.Meta ?? "")));
                input.Append(OfficialShaderCatalog.Hash(asset.Data));
            }
            return OfficialShaderCatalog.Hash(Encoding.UTF8.GetBytes(input.ToString()));
        }

        public byte[] Build(IEnumerable<UnityPackageReader.PackageAsset> assets, CancellationToken token, ISet<string> targetGuids = null)
        {
            foreach (var asset in assets)
            {
                if (!asset.HasAsset) continue;
                Add(asset.Path, asset.Guid, asset.Data, asset.Meta);
                if (targetGuids == null && asset.Data.Length <= TextureLimit && ShaderVariantSources.IsTexture(asset.Path))
                    _textures.Add(asset);
            }
            if (!_files.ContainsKey(SettingsPath) && _files.TryGetValue("Assets/lilToon/package.json", out var manifest)
                && VpmInstaller.LocalVersion(manifest) == "1.2.12")
            {
                string[] features = { "SHADOW", "EMISSION_1ST", "NORMAL_1ST", "MATCAP", "RIMLIGHT", "TEX_SHADOW_STRENGTH",
                    "TEX_MATCAP_MASK", "TEX_RIMLIGHT_COLOR", "TEX_OUTLINE_COLOR", "TEX_OUTLINE_WIDTH" };
                string defaults = "#ifndef LIL_SETTING_INCLUDED\n#define LIL_SETTING_INCLUDED\n" +
                    string.Concat(features.Select(name => "#define LIL_FEATURE_" + name + "\n")) + "#endif\n";
                _files.Add(SettingsPath, Encoding.UTF8.GetBytes(defaults));
            }
            return BuildCollected(token, targetGuids);
        }

        byte[] BuildCollected(CancellationToken token, ISet<string> targetGuids = null)
        {
            var source = ShaderVariantSources.Pack(_files, _shaders, _textures);
            var digest = OfficialShaderCatalog.Hash(source);
            SourceDigest = digest;
            var compiler = new ShaderLabCompiler(_files, _shaders);
            UnsupportedSurfaceShaders = compiler.UnsupportedSurfaceShaders(targetGuids);
            string targets = targetGuids == null ? "*" : string.Join(",", targetGuids.OrderBy(id => id, StringComparer.Ordinal));
            string key = OfficialShaderCatalog.Hash(Encoding.UTF8.GetBytes(
                typeof(PackageShaderCompiler).Module.ModuleVersionId + ":" + OfficialShaderCatalog.Hash(_schema) + ":" + digest + ":" + targets));
            token.ThrowIfCancellationRequested();
            var compiled = ReadCache(key);
            Reused = compiled != null;
            compiled ??= compiler.Build(_schema, token, digest, targetGuids: targetGuids);
            token.ThrowIfCancellationRequested();
            ShaderVariantSources.Publish(_variantDirectory, source, digest);
            if (!Reused && _cache != null)
            {
                try
                {
                    Directory.CreateDirectory(_cache);
                    AtomicFile.Write(Path.Combine(_cache, key + ".compiled"), temp =>
                    {
                        using var output = new BinaryWriter(File.Create(temp));
                        output.Write(Encoding.ASCII.GetBytes(key + OfficialShaderCatalog.Hash(compiled)));
                        output.Write(compiled);
                    });
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
            return compiled;
        }

        byte[] ReadCache(string key)
        {
            if (_cache == null) return null;
            try
            {
                string path = Path.Combine(_cache, key + ".compiled");
                if (!File.Exists(path)) return null;
                using var reader = new BinaryReader(File.OpenRead(path));
                long size = reader.BaseStream.Length - 128;
                if (size <= 0 || size > 256 * 1024 * 1024) return null;
                string header = Encoding.ASCII.GetString(reader.ReadBytes(128));
                byte[] bytes = reader.ReadBytes((int)size);
                return header == key + OfficialShaderCatalog.Hash(bytes) ? bytes : null;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
        }

        public byte[] Build(string directory, string packageName, CancellationToken token)
        {
            foreach (string path in Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories).OrderBy(p => p, StringComparer.Ordinal))
            {
                token.ThrowIfCancellationRequested();
                string assetPath = "Packages/" + packageName + "/" + path.Substring(directory.Length + 1).Replace('\\', '/');
                string metaPath = path + ".meta";
                if (ShaderVariantSources.IsTexture(path) && File.Exists(metaPath) && new FileInfo(path).Length <= TextureLimit)
                {
                    string metadata = File.ReadAllText(metaPath);
                    var match = s_metaGuid.Match(metadata);
                    if (match.Success) _textures.Add(new UnityPackageReader.PackageAsset(match.Groups[1].Value, assetPath, File.ReadAllBytes(path), metadata));
                }
                else if (s_sourceExtensions.Contains(Path.GetExtension(path)) || path == Path.Combine(directory, "package.json"))
                {
                    string metadata = path.EndsWith(".shader", StringComparison.OrdinalIgnoreCase) ? File.ReadAllText(metaPath) : null;
                    string guid = metadata == null ? null : s_metaGuid.Match(metadata).Groups[1].Value;
                    Add(assetPath, guid, File.ReadAllBytes(path), metadata);
                }
            }
            return BuildCollected(token);
        }
    }
}
