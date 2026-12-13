using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using Ava.Extensions;

namespace AvaAvaDance.Import
{
    internal static class ShaderVariantSources
    {
        const int Limit = 256 * 1024 * 1024;

        internal static bool IsTexture(string path)
        {
            string ext = Path.GetExtension(path).ToLowerInvariant();
            return ext is ".png" or ".jpg" or ".jpeg" or ".exr" or ".psd" or ".tga";
        }

        internal static byte[] Pack(Dictionary<string, byte[]> files, Dictionary<string, string> shaders,
            IEnumerable<UnityPackageReader.PackageAsset> textures)
        {
            long total = files.Sum(p => (long)p.Value.Length);
            if (total > Limit) throw new InvalidDataException("Shader sources exceed size limit.");
            using var buffer = new MemoryStream();
            using (var archive = new ZipArchive(buffer, ZipArchiveMode.Create, true))
            {
                foreach (var asset in textures.OrderBy(a => a.Guid, StringComparer.Ordinal))
                {
                    var meta = Encoding.UTF8.GetBytes(asset.Meta ?? "");
                    total += 4L + meta.Length + asset.Data.Length;
                    if (total > Limit || meta.Length > 1024 * 1024) throw new InvalidDataException("Shader resources exceed size limit.");
                    var entry = archive.CreateEntry("textures/" + asset.Guid + "/" + asset.Path, CompressionLevel.NoCompression);
                    entry.LastWriteTime = new DateTimeOffset(2000, 1, 1, 0, 0, 0, TimeSpan.Zero);
                    using var writer = new BinaryWriter(entry.Open());
                    writer.Write(meta.Length);
                    writer.Write(meta);
                    writer.Write(asset.Data);
                }
                foreach (var pair in files.OrderBy(p => p.Key, StringComparer.Ordinal))
                {
                    string id = shaders.TryGetValue(pair.Key, out var guid) ? guid : "-";
                    var entry = archive.CreateEntry(id + "/" + pair.Key);
                    entry.LastWriteTime = new DateTimeOffset(2000, 1, 1, 0, 0, 0, TimeSpan.Zero);
                    using var output = entry.Open();
                    output.Write(pair.Value, 0, pair.Value.Length);
                }
            }
            var bytes = buffer.ToArray();
            if (bytes.Length > Limit) throw new InvalidDataException("Shader sources exceed size limit.");
            return bytes;
        }

        internal static void Publish(string directory, byte[] bytes, string digest)
        {
            Directory.CreateDirectory(directory);
            string path = Path.Combine(directory, digest + ".zip");
            if (OfficialShaderCatalog.Matches(path, digest, Limit)) return;
            try
            {
                AtomicFile.Write(path, temp => File.WriteAllBytes(temp, bytes));
            }
            catch (IOException) when (OfficialShaderCatalog.Matches(path, digest, Limit)) { }
        }

        internal static bool MatchesShader(string directory, string digest, UnityPackageReader.PackageAsset shader)
        {
            if (string.IsNullOrEmpty(digest)) return false;
            string path = Path.Combine(directory, digest + ".zip");
            if (!OfficialShaderCatalog.Matches(path, digest, Limit)) return false;
            using var archive = ZipFile.OpenRead(path);
            var entry = archive.GetEntry(shader.Guid + "/" + shader.Path);
            if (entry == null || entry.Length != shader.Data.Length) return false;
            using var reader = new BinaryReader(entry.Open());
            return reader.ReadBytes(shader.Data.Length).SequenceEqual(shader.Data);
        }

        internal static void ReadTextures(string directory, string digest, HashSet<string> missing,
            IDictionary<string,UnityPackageReader.PackageAsset> assets)
        {
            string path = Path.Combine(directory, digest + ".zip");
            if (!File.Exists(path) || missing.Count == 0) return;
            using var source = File.OpenRead(path);
            if (source.Length > Limit) throw new InvalidDataException("Shader resources exceed size limit.");
            using var archive = new ZipArchive(source, ZipArchiveMode.Read, true);
            bool verified = false;
            foreach (var entry in archive.Entries)
            {
                if (!entry.FullName.StartsWith("textures/", StringComparison.Ordinal)) continue;
                var parts = entry.FullName.Split(new[]{'/'}, 3);
                if (parts.Length != 3 || !missing.Contains(parts[1])) continue;
                if (!verified)
                {
                    source.Position = 0;
                    if (OfficialShaderCatalog.Hash(source) != digest) throw new InvalidDataException("Shader resource checksum mismatch.");
                    verified = true;
                }
                if (entry.Length < 4 || entry.Length > 33L * 1024 * 1024 + 4) throw new InvalidDataException("Invalid shader texture size.");
                using var reader = new BinaryReader(entry.Open());
                int metaSize = reader.ReadInt32();
                if (metaSize < 0 || metaSize > 1024 * 1024 || metaSize > entry.Length - 4) throw new InvalidDataException("Invalid texture metadata.");
                var meta = Encoding.UTF8.GetString(reader.ReadBytes(metaSize));
                int length = checked((int)entry.Length - metaSize - 4);
                var data = reader.ReadBytes(length);
                if (data.Length != length) throw new EndOfStreamException(parts[2]);
                assets[parts[1]] = new UnityPackageReader.PackageAsset(parts[1],parts[2],data,meta);
                missing.Remove(parts[1]);
                if (missing.Count == 0) break;
            }
        }

        internal static ShaderLabCompiler Open(string directory, string digest)
        {
            var bytes = BoundedFile.Read(Path.Combine(directory, digest + ".zip"), Limit);
            if (OfficialShaderCatalog.Hash(bytes) != digest) throw new InvalidDataException("Shader source checksum mismatch.");
            using var archive = new ZipArchive(new MemoryStream(bytes));
            var files = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
            var shaders = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            long total = 0;
            foreach (var entry in archive.Entries)
            {
                total += entry.Length;
                if (total > Limit) throw new InvalidDataException("Shader sources exceed size limit.");
                if (entry.FullName.StartsWith("textures/", StringComparison.Ordinal)) continue;
                int slash = entry.FullName.IndexOf('/');
                string path = entry.FullName.Substring(slash + 1);
                using var stream = entry.Open();
                using var reader = new BinaryReader(stream);
                var data = reader.ReadBytes(checked((int)entry.Length));
                if (data.Length != entry.Length) throw new EndOfStreamException(path);
                files.Add(path, data);
                if (slash == 32) shaders.Add(path, entry.FullName.Substring(0, slash));
            }
            return new ShaderLabCompiler(files, shaders);
        }
    }
}
