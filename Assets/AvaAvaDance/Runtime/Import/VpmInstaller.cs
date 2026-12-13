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
using Newtonsoft.Json.Linq;

namespace AvaAvaDance.Import
{
    public static class VpmInstaller
    {
        public const string LilToon = "jp.lilxyzw.liltoon";
        public const string OfficialRepository = "https://lilxyzw.github.io/vpm-repos/vpm.json";
        public const string ConfigPath = "Assets/com.anatawa12.vpm-package-auto-installer/config.json";
        const int IndexLimit = 4 * 1024 * 1024;
        const int ArchiveLimit = 32 * 1024 * 1024;
        const int ExpandedLimit = 256 * 1024 * 1024;
        static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);

        static JObject Json(byte[] data, int limit)
        {
            if (data == null || data.Length == 0 || data.Length > limit)
                throw new InvalidDataException("VPM の JSON サイズが不正です。");
            return JObject.Parse(Utf8.GetString(data).TrimStart('\uFEFF'),
                new JsonLoadSettings { DuplicatePropertyNameHandling = DuplicatePropertyNameHandling.Error });
        }

        static Version UnityVersion(string text)
        {
            var match = Regex.Match(text ?? "", @"^\d+\.\d+(?:\.\d+)?");
            if (!Version.TryParse(match.Value, out var version))
                throw new InvalidDataException("Unity バージョンを確認できません。");
            return new Version(version.Major, version.Minor, Math.Max(0, version.Build));
        }

        public static async Task<string> Install(byte[] config, string engine, string root, CancellationToken token, Func<string,Task> prepare = null,
            Func<string,string,Task<bool>> confirm = null, string cache = null)
        {
            using var client = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
            client.DefaultRequestHeaders.UserAgent.ParseAdd("AvaAvaDance/1.0");
            return await Install(config, engine, root, (url, limit, cancellation) =>
                OfficialShaderCatalog.Get(client, url, limit, TimeSpan.FromMinutes(3), cancellation), token, prepare, confirm, cache).ConfigureAwait(false);
        }

        internal static async Task<string> Install(byte[] config, string engine, string root,
            Func<string, int, CancellationToken, Task<byte[]>> get, CancellationToken token, Func<string,Task> prepare = null,
            Func<string,string,Task<bool>> confirm = null, string cache = null)
        {
            var request = Json(config, 64 * 1024);
            var dependencies = request["vpmDependencies"] as JObject;
            var repos = request["vpmRepositories"] as JArray;
            if (dependencies?.Count != 1 || dependencies[LilToon]?.Type != JTokenType.String ||
                repos?.Count != 1 || (repos[0] is JObject repo ? (string)repo["url"] : (string)repos[0]) != OfficialRepository)
                throw new InvalidDataException("公式 lilToon VPM インストーラーの設定を確認してください。");
            string range = (string)dependencies[LilToon];
            var pattern = Regex.Match(range, @"^(\d+|[xX*])(?:\.(\d+|[xX*]))?(?:\.(\d+|[xX*]))?$");
            if (!pattern.Success) throw new InvalidDataException("未対応の VPM バージョン指定 " + range);
            var components = pattern.Groups.Cast<Group>().Skip(1).Select(g => g.Value).ToArray();
            int fixedCount = components.TakeWhile(s => s.Length > 0 && char.IsDigit(s[0])).Count();
            if (components.Skip(fixedCount).Any(s => s.Length > 0 && char.IsDigit(s[0])))
                throw new InvalidDataException("不正な VPM バージョン指定 " + range);
            var unity = UnityVersion(engine);
            if (request["minimumUnity"] != null && UnityVersion((string)request["minimumUnity"]) > unity)
                throw new InvalidDataException("このインストーラーには新しい Unity バージョンが必要です。");
            token.ThrowIfCancellationRequested();
            using var install = new PendingInstall(root);
            var index = Json(await get(OfficialRepository, IndexLimit, token).ConfigureAwait(false), IndexLimit);
            var versions = index["packages"]?[LilToon]?["versions"] as JObject;
            JObject latest = null;
            Version newest = null;
            foreach (var item in versions?.Properties() ?? Enumerable.Empty<JProperty>())
            {
                if (!Regex.IsMatch(item.Name, @"^(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)$") ||
                    !Version.TryParse(item.Name, out var version) || newest != null && newest >= version ||
                    !item.Name.Split('.').Take(fixedCount).SequenceEqual(components.Take(fixedCount))) continue;
                if (!(item.Value is JObject release) || (string)release["name"] != LilToon ||
                    (string)release["version"] != item.Name || (string)release["repo"] != OfficialRepository)
                    throw new InvalidDataException("公式 VPM のパッケージ識別情報が不正です。");
                if (release["unity"] != null && UnityVersion((string)release["unity"]) > unity) continue;
                latest = release;
                newest = version;
            }
            if (latest == null) throw new InvalidDataException("公式 VPM に対応する lilToon がありません。要求 " + range);
            if (latest["vpmDependencies"] is JObject required && required.Count > 0)
                throw new InvalidDataException("この版の lilToon は追加の VPM 依存パッケージを必要とします。");
            string url = (string)latest["url"], checksum = (string)latest["zipSHA256"];
            if (!Uri.TryCreate(url, UriKind.Absolute, out var address) || address.Scheme != Uri.UriSchemeHttps ||
                !Regex.IsMatch(checksum ?? "", @"\A[0-9a-fA-F]{64}\z"))
                throw new InvalidDataException("公式 VPM の配布 URL または SHA-256 が不正です。");
            string selected = newest.ToString();
            if (!await Approved(root, selected, checksum, confirm).ConfigureAwait(false)) return null;
            token.ThrowIfCancellationRequested();
            string path = cache == null ? null : Path.Combine(cache, LilToon + "-" + selected + "-" + checksum + ".zip");
            bool cached = path != null && OfficialShaderCatalog.Matches(path, checksum, ArchiveLimit);
            var bytes = cached ? BoundedFile.Read(path, ArchiveLimit) : await get(url, ArchiveLimit, token).ConfigureAwait(false);
            if (bytes.Length > ArchiveLimit || !string.Equals(OfficialShaderCatalog.Hash(bytes), checksum, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("公式 VPM の SHA-256 とダウンロードした ZIP が一致しません。");
            await Task.Run(async () =>
            {
                string stage = install.CreateStage();
                Extract(bytes, selected, stage, token);
                File.WriteAllText(Path.Combine(stage, "AvaAvaDance.sha256"), checksum);
                if (prepare != null) await prepare(stage).ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                install.Commit();
            }, token).ConfigureAwait(false);
            if (path != null && !cached)
            {
                try
                {
                    Directory.CreateDirectory(cache);
                    AtomicFile.Write(path, temp => File.WriteAllBytes(temp, bytes));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
            return selected;
        }

        static FileStream Lock(string root)
        {
            Directory.CreateDirectory(root);
            return new FileStream(Path.Combine(root, LilToon + ".lock"), FileMode.OpenOrCreate,
                FileAccess.Write, FileShare.None, 4096, FileOptions.DeleteOnClose);
        }

        internal static string InstalledVersion(string root)
        {
            string manifest = Path.Combine(root, LilToon, "package.json");
            return File.Exists(manifest) ? LocalVersion(BoundedFile.Read(manifest, 65536)) : null;
        }

        static Task<bool> Approved(string root, string version, string checksum, Func<string,string,Task<bool>> confirm)
        {
            string previous = InstalledVersion(root);
            if (confirm == null || previous == null) return Task.FromResult(true);
            string receipt = Path.Combine(root, LilToon, "AvaAvaDance.sha256");
            string priorHash = File.Exists(receipt) ? Utf8.GetString(BoundedFile.Read(receipt, 64)) : null;
            return previous == version && string.Equals(checksum, priorHash, StringComparison.OrdinalIgnoreCase)
                ? Task.FromResult(true) : confirm(previous, version);
        }

        internal static string LocalVersion(byte[] manifest)
        {
            var identity = Json(manifest, 65536);
            string version = (string)identity["version"];
            if ((string)identity["name"] != LilToon || !Regex.IsMatch(version ?? "", @"\A\d+\.\d+\.\d+\z"))
                throw new InvalidDataException("lilToon の package.json を確認してください。");
            return version;
        }

        internal static async Task<PendingInstall> PrepareLocal(byte[] manifest, string checksum, string root, CancellationToken token,
            Func<string,Task> prepare, Func<string,string,Task<bool>> confirm)
        {
            string version = LocalVersion(manifest);
            var install = new PendingInstall(root);
            try
            {
                if (!await Approved(root, version, checksum, confirm).ConfigureAwait(false))
                {
                    install.Dispose();
                    return null;
                }
                await Task.Run(() =>
                {
                    string stage = install.CreateStage();
                    File.WriteAllBytes(Path.Combine(stage, "package.json"), manifest);
                    File.WriteAllText(Path.Combine(stage, "AvaAvaDance.sha256"), checksum);
                    return prepare(stage);
                }, token).ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                return install;
            }
            catch { install.Dispose(); throw; }
        }

        internal sealed class PendingInstall : IDisposable
        {
            readonly FileStream installLock;
            readonly string destination, stage, previous;
            internal PendingInstall(string root)
            {
                destination = Path.Combine(root, LilToon);
                stage = destination + ".installing";
                previous = destination + ".previous";
                installLock = Lock(root);
            }

            internal string CreateStage()
            {
                if (Directory.Exists(previous))
                {
                    if (Directory.Exists(destination)) Directory.Delete(previous, true);
                    else Directory.Move(previous, destination);
                }
                if (Directory.Exists(stage)) Directory.Delete(stage, true);
                Directory.CreateDirectory(stage);
                return stage;
            }

            internal void Commit()
            {
                if (Directory.Exists(destination)) Directory.Move(destination, previous);
                try { Directory.Move(stage, destination); }
                catch
                {
                    if (Directory.Exists(previous)) Directory.Move(previous, destination);
                    throw;
                }
                try { if (Directory.Exists(previous)) Directory.Delete(previous, true); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }

            public void Dispose()
            {
                try { if (Directory.Exists(stage)) Directory.Delete(stage, true); }
                finally { installLock.Dispose(); }
            }
        }

        static void Extract(byte[] bytes, string version, string stage, CancellationToken token)
        {
            using var zip = new ZipArchive(new MemoryStream(bytes, false), ZipArchiveMode.Read);
            if (zip.Entries.Count > 8192) throw new InvalidDataException("VPM ZIP の項目数が多すぎます。");
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            long remaining = ExpandedLimit;
            var buffer = new byte[65536];
            foreach (var entry in zip.Entries)
            {
                token.ThrowIfCancellationRequested();
                bool directory = entry.FullName.EndsWith("/", StringComparison.Ordinal);
                string relative = directory ? entry.FullName.Substring(0, entry.FullName.Length - 1) : entry.FullName;
                if (relative.Contains("\\") || relative.Split('/').Any(s => s == "" || s == "." || s == ".." || s.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) ||
                    !names.Add(relative) || ((entry.ExternalAttributes >> 16) & 0xf000) == 0xa000)
                    throw new InvalidDataException("VPM ZIP に不正なパスがあります。");
                string path = BoundedFile.ResolveRelative(stage, stage, relative);
                if (directory) { Directory.CreateDirectory(path); continue; }
                if (entry.Length > remaining) throw new InvalidDataException("VPM ZIP の展開サイズが上限を超えました。");
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                using var input = entry.Open();
                using var output = new FileStream(path, FileMode.CreateNew);
                int count;
                while ((count = input.Read(buffer, 0, buffer.Length)) != 0)
                {
                    token.ThrowIfCancellationRequested();
                    if ((remaining -= count) < 0 || output.Length + count > entry.Length)
                        throw new InvalidDataException("VPM ZIP の展開サイズが不正です。");
                    output.Write(buffer, 0, count);
                }
                if (output.Length != entry.Length) throw new InvalidDataException("VPM ZIP が途中で終了しました。");
            }
            var identity = Json(BoundedFile.Read(Path.Combine(stage, "package.json"), 64 * 1024), 64 * 1024);
            if ((string)identity["name"] != LilToon || (string)identity["version"] != version ||
                (string)identity["repo"] != OfficialRepository)
                throw new InvalidDataException("ZIP の package.json が公式 VPM の配布情報と一致しません。");
            token.ThrowIfCancellationRequested();
        }
    }
}
