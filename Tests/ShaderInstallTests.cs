using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using AvaAvaDance.Import;

static class ShaderInstallTests
{
    static async Task CheckStalledBody(bool cancelByUser)
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            using var client = new HttpClient(new HttpClientHandler { UseProxy = false }) { Timeout = Timeout.InfiniteTimeSpan };
            using var cancel = new CancellationTokenSource();
            string url = "http://127.0.0.1:" + ((IPEndPoint)listener.LocalEndpoint).Port + "/";
            var timeout = TimeSpan.FromSeconds(cancelByUser ? 30 : 2);
            var download = OfficialShaderCatalog.Get(client, url, 1024, timeout, cancel.Token);
            var accepting = listener.AcceptTcpClientAsync();
            if (await Task.WhenAny(accepting, download, Task.Delay(5000)) != accepting)
                throw new Exception("Shader request did not reach the loopback server");
            using var peer = await accepting;
            using var stream = peer.GetStream();
            using var request = new StreamReader(stream, Encoding.ASCII, false, 1024, true);
            while (!string.IsNullOrEmpty(await request.ReadLineAsync())) { }
            byte[] partial = Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Length: 2\r\n\r\na");
            await stream.WriteAsync(partial, 0, partial.Length);
            if (cancelByUser) cancel.CancelAfter(100);
            if (await Task.WhenAny(download, Task.Delay(5000)) != download)
                throw new Exception("Shader body read remained blocked");
            try { await download; throw new Exception("Incomplete shader download succeeded"); }
            catch (TimeoutException) when (!cancelByUser) { }
            catch (OperationCanceledException ex) when (cancelByUser && ex.CancellationToken == cancel.Token) { }
        }
        finally { listener.Stop(); }
    }

    public static void Run()
    {
        CheckStalledBody(false).GetAwaiter().GetResult();
        CheckStalledBody(true).GetAwaiter().GetResult();
        Console.WriteLine("PASS shader HTTP partial body: deadline and user cancellation");
        byte[] Bytes(string value) => Encoding.UTF8.GetBytes(value);
        string root = Path.Combine(Path.GetTempPath(), "AvaShaderTests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            byte[] data = Bytes("verified cached shader source");
            string checksum = OfficialShaderCatalog.Hash(data), cached = Path.Combine(root, "source.zip");
            File.WriteAllBytes(cached, data);
            if (!OfficialShaderCatalog.Matches(cached, checksum) || OfficialShaderCatalog.Matches(cached, new string('0', 64)) || OfficialShaderCatalog.Matches(cached, checksum, 1))
                throw new Exception("Download integrity checks failed");
            var release = new OfficialShaderRelease("test", "test", "1", "", new OfficialShaderDownload("source.zip", "https://example.invalid/never-download", checksum));
            OfficialShaderCatalog.Download(release, root, null, CancellationToken.None).GetAwaiter().GetResult();
            using var cancel = new CancellationTokenSource(); cancel.Cancel();
            try { OfficialShaderCatalog.Download(release, root, null, cancel.Token).GetAwaiter().GetResult(); throw new Exception("Cancellation ignored"); }
            catch (OperationCanceledException) { }
            var groups = new ShaderKeywordSet("#pragma multi_compile A B\n#pragma shader_feature_local_fragment GLOW\n" +
                "#pragma multi_compile_vertex _ MOVE\n// #pragma shader_feature UNUSED");
            var empty = new System.Collections.Generic.HashSet<string>(StringComparer.Ordinal);
            var enabled = new System.Collections.Generic.HashSet<string>(new[] {"B","GLOW","MOVE","UNDECLARED"},StringComparer.Ordinal);
            if (!groups.Select("fragment",empty,"DIRECTIONAL").SequenceEqual(new[]{"A"}) ||
                !groups.Select("vertex",enabled,"DIRECTIONAL").SequenceEqual(new[]{"B","MOVE"}) ||
                !groups.Select("fragment",enabled,"DIRECTIONAL").SequenceEqual(new[]{"B","GLOW"}) ||
                groups.Local["A"] || !groups.Local["GLOW"] || groups.Local.ContainsKey("UNUSED"))
                throw new Exception("Shader stage, keyword group, or local keyword selection failed.");
            string textureGuid=new string('b',32);
            var source=ShaderLabSource.Parse("Assets/Test.shader",new string('a',32),
                "Shader \"Test/Author\" { properties { _Map(\"map\",2D)=\"white\" {} } SubShader { Tags { \"RenderPipeline\"=\"UniversalPipeline\" } } SubShader { Pass { HLSLPROGRAM\nENDHLSL } } }");
            source.ReadTextureDefaults("ShaderImporter:\n  defaultTextures:\n  - _Map: {fileID: 2800000, guid: "+new string('c',32)+", type: 3}\n"+
                "  nonModifiableTextures:\n  - _Map: {fileID: 2800000, guid: "+textureGuid+", type: 3}\n");
            if (source.Passes.Count != 1 || source.Properties.Count != 1 || (string)source.DefaultTextures[0]["guid"] != textureGuid ||
                !(bool)source.DefaultTextures[0]["locked"]) throw new Exception("Shader pipeline fallback or importer texture defaults failed");
            var image=new UnityPackageReader.PackageAsset(textureGuid,"Assets/Lookup.exr",data,"TextureImporter:\n");
            var sources=ShaderVariantSources.Pack(new Dictionary<string,byte[]>(),new Dictionary<string,string>(),new[]{image});
            string digest=OfficialShaderCatalog.Hash(sources);
            ShaderVariantSources.Publish(root,sources,digest);
            string archivePath = Path.Combine(root, digest + ".zip");
            if (!OfficialShaderCatalog.Matches(archivePath, digest)) throw new Exception("Shader cache write failed.");
            File.WriteAllBytes(archivePath, data);
            ShaderVariantSources.Publish(root, sources, digest);
            var needed=new HashSet<string>{textureGuid};
            var restored=new Dictionary<string,UnityPackageReader.PackageAsset>();
            ShaderVariantSources.ReadTextures(root,digest,needed,restored);
            if (needed.Count != 0 || restored[textureGuid].Path != image.Path || restored[textureGuid].Meta != image.Meta ||
                !restored[textureGuid].Data.SequenceEqual(data)) throw new Exception("Installed shader texture round trip failed");
            var compiler=new PackageShaderCompiler(Array.Empty<byte>());
            compiler.Add("Assets/Editor/Untrusted.cs",null,Bytes("must never execute"));
            compiler.Add("Assets/plugin.dll",null,new byte[]{1,2,3});
            compiler.Add("Assets/Test.shader",new string('1',32),Bytes("Shader source"));
            try { compiler.Add("Assets/../Test.cginc",null,data); throw new Exception("Traversal accepted"); }
            catch(InvalidDataException) { }
            Console.WriteLine("PASS ShaderLab source filtering and shader download integrity");
        }
        finally { Directory.Delete(root, true); }
    }
}
