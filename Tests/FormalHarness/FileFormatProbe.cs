using AvaAvaDance;
using AvaAvaDance.Import;
using Newtonsoft.Json.Linq;

static class FileFormatProbe
{
    internal static void EmbeddedMotion()
    {
        var root = AvaGlb.Root(AvaGlb.MotionExtension, new JObject { ["specVersion"] = "1.0" });
        using var motion = new MemoryStream();
        AvaGlb.WriteHeader(motion, root, 8192, 4);
        motion.Write(new byte[] { 1, 2, 3, 4 });
        byte[] valid = motion.ToArray();
        int binHeader = valid.Length - 12;

        void Check(byte[] nested, int limit, bool expected)
        {
            var writer = new ProjectResourceWriter();
            writer.Add("before", new byte[7]);
            writer.Add("motion", nested);
            writer.Add("next", new byte[] { 9, 8, 7, 6 });
            using var project = new MemoryStream();
            writer.WritePrefix(project, new JObject(), 8192, 0, CancellationToken.None);
            project.Position = 0;
            var reader = new ProjectResourceReader(project, 8192);
            bool opened;
            try
            {
                if (!JObject.DeepEquals(root, reader.ReadGlb("motion", limit)))
                    throw new Exception("Embedded motion returned the wrong JSON");
                opened = true;
            }
            catch (InvalidDataException) { opened = false; }
            if (opened != expected || !reader.Read("next", 4).SequenceEqual(new byte[] { 9, 8, 7, 6 }))
                throw new Exception("Embedded GLB crossed a resource boundary or returned the wrong JSON");
        }

        Check(valid, valid.Length, true);
        Check(valid, valid.Length - 1, false);
        Check(valid[..^1], valid.Length, false);
        foreach (int offset in new[] { 8, 12, binHeader })
        {
            byte[] oversized = (byte[])valid.Clone();
            BitConverter.GetBytes(offset == binHeader ? 8 : valid.Length + 4).CopyTo(oversized, offset);
            Check(oversized, 8192, false);
        }
    }

    internal static void SavedPrefab()
    {
        var model = new UnityPackageReader.PackageAsset(new string('a', 32), "Assets/Avatar.fbx", new byte[4], null);
        UnityPackageReader.PackageAsset Prefab(char id, string name, char reference) => new(
            new string(id, 32), "Assets/" + name + ".prefab",
            System.Text.Encoding.UTF8.GetBytes("  m_Mesh: {fileID: 1, guid: " + new string(reference, 32) + "}"), null);
        var named = Prefab('1', "Avatar", 'A');
        var other = Prefab('2', "Another", 'a');
        var unrelated = Prefab('3', "Unrelated", 'b');
        var assets = new[] { model, other, unrelated, named };
        if (PackageAvatar.ProjectPrefab(assets, model, other.Guid) != other ||
            PackageAvatar.ProjectPrefab(assets, model, null) != named ||
            PackageAvatar.ProjectPrefab(new[] { model, unrelated }, model, null) != null)
            throw new Exception("Saved or legacy prefab selection changed");
        foreach (var guid in new[] { unrelated.Guid, "missing" })
        {
            try { PackageAvatar.ProjectPrefab(assets, model, guid); }
            catch (InvalidOperationException) { continue; }
            throw new Exception("Invalid saved prefab reference accepted");
        }
    }

    internal static void Manifest(int[] row)
    {
        int envelope = row[0], count = row[1], identity = row[2];
        var entries = Enumerable.Range(1, count).Select(i => new ShaderPackEntry {
            guid = i.ToString("x32"), name = "Toon" + i, assetPath = $"Assets/S{i}.shader"
        }).ToArray();
        if (count > 0)
        {
            entries[0].guid = new string('a', 32);
            var last = entries[^1];
            var texture = new ShaderTextureDefault { property="_Map",guid=new string('c',32) };
            switch (identity)
            {
                case 1: last.guid = entries[0].guid.ToUpperInvariant(); break;
                case 2: last.name = entries[0].name; break;
                case 3: last.assetPath = "Assets/s1.shader"; break;
                case 4: last.name = entries[0].name.ToLowerInvariant(); break;
                case 5: last.assetPath = "Packages/example/shader.shader"; break;
                case 6: last.guid += "\n"; break;
                case 7: last.guid = new string('x', 32); break;
                case 8: last.name = " "; break;
                case 9: last.name = new string('a', 257); break;
                case 10: last.assetPath = "relative.shader"; break;
                case 11: last.assetPath = "Assets/../s.shader"; break;
                case 12: last.assetPath = "Assets/./s.shader"; break;
                case 13: last.assetPath = "Assets//s.shader"; break;
                case 14: last.assetPath = @"Assets/f\s.shader"; break;
                case 15: last.assetPath = "Assets/C:s.shader"; break;
                case 16: last.assetPath = "Assets/" + new string('s', 506); break;
                case 17: last.guid = null; break;
                case 18: entries[^1] = null; break;
                case 19: last.textureDefaults = new[]{texture}; break;
                case 20: texture.guid = "invalid"; last.textureDefaults = new[]{texture}; break;
                case 21: texture.property = "invalid property"; last.textureDefaults = new[]{texture}; break;
                case 22: last.textureDefaults = new ShaderTextureDefault[]{null}; break;
                case 23: last.textureDefaults = Enumerable.Repeat(texture,257).ToArray(); break;
            }
        }
        var manifest = new ShaderPackManifest {
            schema = envelope == 1 ? 0 : 1, target = envelope == 2 ? "Android" : "StandaloneWindows64",
            unity = envelope == 3 ? "other" : "2022.3.22f1", pipeline = envelope == 4 ? "URP" : "BuiltIn",
            graphicsApi = envelope == 5 ? "Vulkan" : "Direct3D11", shaders = entries,
            variantSource = identity == 24 ? "bad" : identity == 25 ? new string('c',64) : null
        };
        try { ShaderLibrary.ValidateManifest(manifest); }
        catch (InvalidDataException) when (row[3] == 0) { return; }
        if (row[3] != 1) throw new Exception("Invalid shader manifest accepted");
    }

    internal static void Archive(int[] row)
    {
        string[] names = { "scene/motion", "models/0/assets/model", "shader/0" };
        var writer = new ProjectResourceWriter();
        var bytes = new byte[names.Length][];
        for (int i = 0; i < names.Length; i++)
        {
            bytes[i] = Enumerable.Range(0, row[i]).Select(n => (byte)(10 * (i + 1) + n)).ToArray();
            writer.Add(names[i], bytes[i]);
        }
        using var file = new MemoryStream();
        writer.WritePrefix(file, new JObject { ["frame"] = 13 }, 8192, 0, CancellationToken.None);
        file.Position = 0;
        int fault = row[3];
        if (fault == 1) file.SetLength(file.Length - 1);
        if (fault == 2) file.WriteByte(0);
        if (fault >= 3)
        {
            var root = AvaGlb.Read(file, 8192, out long start, out long length);
            var payload = (JObject)root["extensions"][AvaGlb.ProjectExtension];
            var refs = (JObject)payload["resources"];
            switch (fault)
            {
                case 3: root["extensionsUsed"] = new JArray(AvaGlb.MotionExtension); break;
                case 4: payload["specVersion"] = "2.0"; break;
                case 5: refs.Remove("shader/0"); break;
                case 6: refs["shader/0"] = 123; break;
                case 7: root["buffers"] = new JArray(new JObject { ["byteLength"] = length, ["uri"] = "file.bin" }); break;
                case 8:
                    var views = (JArray)(root["bufferViews"] ??= new JArray());
                    refs["shader/0"] = views.Count;
                    views.Add(new JObject { ["buffer"] = 0, ["byteOffset"] = 1, ["byteLength"] = 1 });
                    break;
            }
            var original = file.ToArray();
            file.SetLength(0);
            AvaGlb.WriteHeader(file, root, 8192, length);
            file.Write(original, (int)start, (int)length);
        }
        file.Position = 0;
        try
        {
            var reader = new ProjectResourceReader(file, 8192);
            if ((int)reader.State["frame"] != 13) throw new Exception("Wrong project metadata");
            for (int i = names.Length - 1; i >= 0; i--)
                if (!reader.Read(names[i], i == 2 ? row[4] : 5).SequenceEqual(bytes[i]))
                    throw new Exception("Wrong resource bytes for " + names[i]);
        }
        catch (InvalidDataException) when (row[5] == 0) { return; }
        if (row[5] != 1) throw new Exception("Invalid project resource opened");
    }
}
