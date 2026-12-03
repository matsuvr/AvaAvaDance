using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using AssetsTools.NET;
using AssetsTools.NET.Extra;
using AvaAvaDance.Import;

static class Program
{
    static readonly JsonSerializerOptions Json = new() { IncludeFields = true };

    static string[] ShaderNames(byte[] bytes)
    {
        var manager = new AssetsManager();
        try {
            using var stream = new MemoryStream(bytes, false);
            var bundle = manager.LoadBundleFile(stream, "shader-profile-test", false);
            return bundle.file.GetAllFileNames()
                .Where(name => !name.EndsWith(".resS", StringComparison.OrdinalIgnoreCase) && !name.EndsWith(".resource", StringComparison.OrdinalIgnoreCase))
                .Select(name => manager.LoadAssetsFileFromBundle(bundle, name, false))
                .Where(assets => assets.file.Metadata.TypeTreeEnabled)
                .SelectMany(assets => assets.file.GetAssetsOfType(AssetClassID.Shader)
                    .Select(shader => manager.GetBaseField(assets, shader)["m_ParsedForm"]["m_Name"].AsString))
                .Distinct().ToArray();
        }
        finally { manager.UnloadAll(); }
    }

    static (string json, double ms, long allocation) Read(byte[] bytes, string[] names, bool reference)
    {
        var manifest = new ShaderPackManifest { shaders = names.Select(name => new ShaderPackEntry { name = name }).ToArray() };
        long before = GC.GetAllocatedBytesForCurrentThread();
        var watch = Stopwatch.StartNew();
        if (reference) new ReferenceShaderLibrary().Read(manifest, bytes);
        else new ShaderLibrary().Read(manifest, bytes);
        watch.Stop();
        long allocation = GC.GetAllocatedBytesForCurrentThread() - before;
        return (JsonSerializer.Serialize(manifest, Json), watch.Elapsed.TotalMilliseconds, allocation);
    }

    static int Main(string[] args)
    {
        if (args.Length == 0) throw new ArgumentException("Pass one or more .avadshader fixture paths.");
        foreach (string path in args) {
            byte[] bytes = File.ReadAllBytes(path);
            string[] names = ShaderNames(bytes);
            if (names.Length == 0) throw new Exception("Fixture has no shaders: " + path);
            Read(bytes, names, true); Read(bytes, names, false);
            for (int run = 0; run < 3; run++) {
                var old = Read(bytes, names, true);
                var current = Read(bytes, names, false);
                if (old.json != current.json) throw new Exception("Shader pass profiles differ: " + path);
                Console.WriteLine($"PASS {Path.GetFileName(Path.GetDirectoryName(path))}/{Path.GetFileName(path)} {names.Length} shaders, identical profiles; " +
                    $"old={old.ms:F3}ms/{old.allocation}B new={current.ms:F3}ms/{current.allocation}B");
            }
        }
        foreach (bool reference in new[] { true, false }) {
            int warnings = 0;
            UnityEngine.Debug.Warning = _ => warnings++;
            Read(new byte[] { 0, 1, 2, 3 }, new[] { "unchanged" }, reference);
            if (warnings != 1) throw new Exception("Malformed bundle must warn once.");
        }
        Console.WriteLine("PASS malformed bundle warning fallback");
        return 0;
    }
}
