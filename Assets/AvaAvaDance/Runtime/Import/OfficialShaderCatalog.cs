using System;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Ava.Extensions;

namespace AvaAvaDance.Import
{
    public sealed class OfficialShaderDownload
    {
        public readonly string FileName, Url, Sha256;
        public OfficialShaderDownload(string fileName, string url, string sha256)
        { FileName = fileName; Url = url; Sha256 = sha256; }
    }

    public sealed class OfficialShaderRelease
    {
        public readonly string Id, Title, Version, Page;
        public readonly OfficialShaderDownload[] Downloads;
        public OfficialShaderRelease(string id, string title, string version, string page, params OfficialShaderDownload[] downloads)
        { Id = id; Title = title; Version = version; Page = page; Downloads = downloads; }
    }

    public static class OfficialShaderCatalog
    {
        public static readonly OfficialShaderRelease Vrm = new OfficialShaderRelease("vrm", "VRM (MToon / MToon10)", "0.131.4",
            "https://github.com/vrm-c/UniVRM/releases/tag/v0.131.4",
            new OfficialShaderDownload("UniVRM-0.131.4_efd2.unitypackage", "https://github.com/vrm-c/UniVRM/releases/download/v0.131.4/UniVRM-0.131.4_efd2.unitypackage",
                "3f0e7349f22914232c0621ce1a0f48b549c2553bc5d3308896cd4612730c445a"),
            new OfficialShaderDownload("VRM-0.131.4_efd2.unitypackage", "https://github.com/vrm-c/UniVRM/releases/download/v0.131.4/VRM-0.131.4_efd2.unitypackage",
                "8f91761bfe9cb498f29f7d66b5750e64909078569ffbb397ecbcfa1edd881f27"));
        public static readonly OfficialShaderRelease[] All = { Vrm };
        const int MaxDownload = 32 * 1024 * 1024;
        static readonly TimeSpan RequestTimeout = TimeSpan.FromMinutes(3);

        public static string Hash(byte[] bytes)
        {
            using var sha = SHA256.Create();
            return Hex(sha.ComputeHash(bytes));
        }

        internal static string Hash(Stream input)
        {
            using var sha = SHA256.Create();
            return Hex(sha.ComputeHash(input));
        }

        static string Hex(byte[] digest) => BitConverter.ToString(digest).Replace("-", "").ToLowerInvariant();

        public static bool Matches(string path, string sha256, long limit = MaxDownload)
        {
            var info = new FileInfo(path);
            if (!info.Exists || info.Length < 1 || info.Length > limit) return false;
            using var input = File.OpenRead(path);
            return string.Equals(Hash(input), sha256, StringComparison.OrdinalIgnoreCase);
        }

        public static async Task Download(OfficialShaderRelease release, string directory, IProgress<string> progress, CancellationToken cancellation)
        {
            Directory.CreateDirectory(directory);
            using var client = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
            client.DefaultRequestHeaders.UserAgent.ParseAdd("AvaAvaDance/1.0");
            var missing = release.Downloads.Where(d => !Matches(Path.Combine(directory, d.FileName), d.Sha256)).ToArray();
            foreach (var download in missing)
            {
                cancellation.ThrowIfCancellationRequested();
                progress?.Report(release.Title + " をダウンロード中… " + download.FileName);
                var data = await Get(client, download.Url, MaxDownload, RequestTimeout, cancellation).ConfigureAwait(false);
                if (Hash(data) != download.Sha256) throw new InvalidDataException("ダウンロードしたファイルの SHA-256 が公式配布物と一致しません。");
                AtomicFile.Write(Path.Combine(directory, download.FileName), temporary =>
                {
                    File.WriteAllBytes(temporary, data);
                    cancellation.ThrowIfCancellationRequested();
                });
            }
            cancellation.ThrowIfCancellationRequested();
        }

        internal static async Task<byte[]> Get(HttpClient client, string url, int limit, TimeSpan timeout, CancellationToken cancellation)
        {
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
            deadline.CancelAfter(timeout);
            var token = deadline.Token;
            try
            {
                using var response = await client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
                response.EnsureSuccessStatusCode();
                if (response.Content.Headers.ContentLength > limit) throw new InvalidDataException("ダウンロードのサイズ上限を超えました。");
                using var abortRead = token.Register(response.Dispose);
                using var input = await response.Content.ReadAsStreamAsync().ConfigureAwait(false);
                using var output = new MemoryStream();
                var buffer = new byte[64 * 1024];
                int count;
                while ((count = await input.ReadAsync(buffer, 0, buffer.Length, token).ConfigureAwait(false)) > 0)
                {
                    if (output.Length + count > limit) throw new InvalidDataException("ダウンロードのサイズ上限を超えました。");
                    output.Write(buffer, 0, count);
                }
                token.ThrowIfCancellationRequested();
                return output.ToArray();
            }
            catch (Exception ex) when (deadline.IsCancellationRequested)
            {
                cancellation.ThrowIfCancellationRequested();
                throw new TimeoutException("ダウンロードが制限時間内に完了しませんでした。", ex);
            }
        }
    }
}
