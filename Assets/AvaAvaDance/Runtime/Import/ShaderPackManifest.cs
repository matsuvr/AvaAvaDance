using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace AvaAvaDance.Import
{
    [Serializable] public sealed class ShaderPackManifest
    {
        public int schema;
        public string target;
        public string unity;
        public string pipeline;
        public string graphicsApi;
        public string variantSource;
        public ShaderPackEntry[] shaders;
    }
    [Serializable] public sealed class ShaderPassProfile {public string name,lightMode,usePass;public bool grab;}
    [Serializable] public sealed class GrabProfile {public int beforePass;public string texture;}
    [Serializable] public sealed class ShaderTextureDefault { public string property, guid; public bool locked; }
    [Serializable] public sealed class ShaderPackEntry
    {
        public string guid;
        public string name;
        public string assetPath;
        public ShaderTextureDefault[] textureDefaults;
        [NonSerialized] internal string variantSource;
        public GrabProfile[] grabPasses;
        public ShaderPassProfile[] passes;
    }

    public sealed partial class ShaderLibrary
    {
        public const string ManifestAsset = "avadance-shader-manifest";
        public const string UnityVersion = "2022.3.22f1";
        public const string Target = "StandaloneWindows64";
        public const string Pipeline = "BuiltIn";
        public const string GraphicsApi = "Direct3D11";
        public const long MaxBytes = 256L * 1024 * 1024;
        const int MaxShaders = 256;
        static readonly Regex GuidPattern = new Regex(@"\A[a-fA-F0-9]{32}\z", RegexOptions.CultureInvariant);

        public static void ValidateManifest(ShaderPackManifest manifest)
        {
            if (manifest == null || manifest.schema != 1 || manifest.target != Target || manifest.unity != UnityVersion || manifest.pipeline != Pipeline || manifest.graphicsApi != GraphicsApi)
                throw new InvalidDataException("Shader pack schema, target, Unity version, pipeline, or graphics API mismatch.");
            if (manifest.shaders == null || manifest.shaders.Length == 0 || manifest.shaders.Length > MaxShaders)
                throw new InvalidDataException("Shader pack must declare 1 to " + MaxShaders + " shaders.");
            if (!string.IsNullOrEmpty(manifest.variantSource) && !Regex.IsMatch(manifest.variantSource, @"\A[0-9a-f]{64}\z"))
                throw new InvalidDataException("Invalid shader variant source digest.");
            var guids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var names = new HashSet<string>(StringComparer.Ordinal);
            var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in manifest.shaders)
            {
                if (entry == null || entry.guid == null || !GuidPattern.IsMatch(entry.guid) || string.IsNullOrWhiteSpace(entry.name) || entry.name.Length > 256 || string.IsNullOrWhiteSpace(entry.assetPath) || entry.assetPath.Length > 512)
                    throw new InvalidDataException("Invalid shader identity.");
                if (!entry.assetPath.StartsWith("Assets/", StringComparison.Ordinal) && !entry.assetPath.StartsWith("Packages/", StringComparison.Ordinal))
                    throw new InvalidDataException("Shader asset path must be project-relative.");
                if (entry.assetPath.Contains("\\") || entry.assetPath.Contains(":") || entry.assetPath.Split('/').Any(p => p == ".." || p == "." || p.Length == 0))
                    throw new InvalidDataException("Invalid shader asset path.");
                if (entry.textureDefaults != null && (entry.textureDefaults.Length > 256 || entry.textureDefaults.Any(t =>
                    t == null || !GuidPattern.IsMatch(t.guid ?? "") || !Regex.IsMatch(t.property ?? "",@"\A[A-Za-z_]\w{0,127}\z"))))
                    throw new InvalidDataException("Invalid shader texture default.");
                entry.variantSource = manifest.variantSource;
                if (!guids.Add(entry.guid) || !names.Add(entry.name) || !paths.Add(entry.assetPath))
                    throw new InvalidDataException("Duplicate shader identity in manifest.");
            }
        }
    }
}
