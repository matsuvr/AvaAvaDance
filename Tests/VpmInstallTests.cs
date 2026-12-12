using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using AvaAvaDance.Import;
using Newtonsoft.Json.Linq;

static class VpmInstallTests
{
    public static void Run()
    {
        const string package = VpmInstaller.LilToon, repo = VpmInstaller.OfficialRepository;
        const string url = "https://example.invalid/official.zip";
        byte[] Json(JToken obj) => Encoding.UTF8.GetBytes(obj.ToString());
        var config = new JObject { ["vpmRepositories"] = new JArray(repo), ["vpmDependencies"] = new JObject { [package] = "2.x.x" } };
        byte[] Archive(string version, string path)
        {
            using var bytes = new MemoryStream();
            using (var zip = new ZipArchive(bytes, ZipArchiveMode.Create, true))
            {
                void Add(string name, byte[] data)
                {
                    using var stream = zip.CreateEntry(name).Open();
                    stream.Write(data, 0, data.Length);
                }
                Add("package.json", Json(new JObject { ["name"] = package, ["version"] = version, ["repo"] = repo }));
                Add(path, Encoding.UTF8.GetBytes(version));
            }
            return bytes.ToArray();
        }

        var versions = new JObject();
        var index = new JObject { ["packages"] = new JObject { [package] = new JObject { ["versions"] = versions } } };
        byte[] archive = null;
        void Release(string version, string unity = "2022.3", string archiveVersion = null, string path = "Shader/original.shader")
        {
            archive = Archive(archiveVersion ?? version, path);
            versions[version] = new JObject { ["name"] = package, ["version"] = version, ["repo"] = repo, ["unity"] = unity,
                ["url"] = url, ["zipSHA256"] = OfficialShaderCatalog.Hash(archive) };
        }
        string root = Path.Combine(Path.GetTempPath(), "AvaVpm-" + Guid.NewGuid().ToString("N"));
        var requests = new List<string>();
        Task<byte[]> Get(string address, int limit, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            requests.Add(address);
            return Task.FromResult(address == repo ? Encoding.UTF8.GetPreamble().Concat(Json(index)).ToArray() :
                address == url ? archive : throw new Exception("Unexpected URL " + address));
        }
        string Install() => VpmInstaller.Install(Json(config), "2022.3.22f1", root, Get, default).GetAwaiter().GetResult();
        string active = Path.Combine(root, package, "Shader", "original.shader");
        void Reject(string expected)
        {
            try { Install(); throw new Exception("Invalid package accepted"); }
            catch (InvalidDataException) { }
            if (File.ReadAllText(active) != expected || Directory.Exists(Path.Combine(root, package + ".installing")))
                throw new Exception("Failed install changed the previous release");
        }
        try
        {
            Release("2.3.1");
            if (Install() != "2.3.1" || File.ReadAllText(active) != "2.3.1") throw new Exception("First install failed");
            Release("3.0.0"); Release("2.99.0", "6000.1"); Release("2.9.9"); Release("2.10.0");
            if (Install() != "2.10.0" || Install() != "2.10.0" || File.ReadAllText(active) != "2.10.0" ||
                !requests.SequenceEqual(Enumerable.Repeat(new[] {repo, url}, 3).SelectMany(a => a)))
                throw new Exception("Repeated drop must recheck the index and select the newest compatible stable release");
            Release("2.11.0");
            try
            {
                VpmInstaller.Install(Json(config),"2022.3.22f1",root,Get,default,
                    stage=>throw new InvalidDataException("Shader compilation failed")).GetAwaiter().GetResult();
                throw new Exception("Failed compilation was published");
            }
            catch(InvalidDataException) { }
            if(File.ReadAllText(active)!="2.10.0")throw new Exception("Failed compilation replaced installed shaders");
            Release("2.11.0", archiveVersion: "2.10.0"); Reject("2.10.0");
            Release("2.11.0", path: "../outside"); Reject("2.10.0");
            Release("2.11.0"); archive[0] ^= 1; Reject("2.10.0");
            int before = requests.Count;
            config["vpmRepositories"] = new JArray("https://example.invalid/other");
            Reject("2.10.0");
            if (requests.Count != before) throw new Exception("Invalid installer made a network request");
            Console.WriteLine("PASS VPM installer source, range, update, repeat, identity, checksum, isolation and rollback");
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }
}
