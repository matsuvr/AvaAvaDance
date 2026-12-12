using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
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
        static readonly HashSet<string> s_sourceExtensions = new(StringComparer.OrdinalIgnoreCase) { ".shader", ".hlsl", ".cginc", ".hlslinc", ".inc" };
        static readonly Regex s_metaGuid = new(@"(?m)^guid:\s*([0-9a-fA-F]{32})");
        readonly Dictionary<string, byte[]> _files = new(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, string> _shaders = new(StringComparer.OrdinalIgnoreCase);
        readonly List<UnityPackageReader.PackageAsset> _textures = new();
        readonly byte[] _schema;
        string _variantDirectory;

        internal IReadOnlyList<string> UnsupportedSurfaceShaders { get; private set; } = Array.Empty<string>();
        public PackageShaderCompiler(byte[] schema) => _schema = schema;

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
            if (!s_sourceExtensions.Contains(Path.GetExtension(path))) return;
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

        public byte[] Build(IEnumerable<UnityPackageReader.PackageAsset> assets, CancellationToken token, ISet<string> targetGuids = null)
        {
            foreach (var asset in assets)
            {
                if (!asset.HasAsset) continue;
                Add(asset.Path, asset.Guid, asset.Data, asset.Meta);
                if (targetGuids == null && asset.Data.Length <= TextureLimit && ShaderVariantSources.IsTexture(asset.Path))
                    _textures.Add(asset);
            }
            return BuildCollected(token, targetGuids);
        }

        byte[] BuildCollected(CancellationToken token, ISet<string> targetGuids = null)
        {
            var source = ShaderVariantSources.Pack(_files, _shaders, _textures);
            var digest = OfficialShaderCatalog.Hash(source);
            var compiler = new ShaderLabCompiler(_files, _shaders);
            UnsupportedSurfaceShaders = compiler.UnsupportedSurfaceShaders;
            var compiled = compiler.Build(_schema, token, digest, targetGuids: targetGuids);
            token.ThrowIfCancellationRequested();
            ShaderVariantSources.Publish(_variantDirectory, source, digest);
            return compiled;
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
                else if (s_sourceExtensions.Contains(Path.GetExtension(path)))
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
