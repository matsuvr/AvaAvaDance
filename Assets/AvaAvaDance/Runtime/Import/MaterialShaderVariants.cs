using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using UnityEngine;

namespace AvaAvaDance.Import
{
    public sealed partial class ShaderLibrary
    {
        readonly Dictionary<(Shader shader, string keys), (AssetBundle bundle, Shader variant)> variants = new();
        readonly Dictionary<Shader, Shader> variantBases = new();
        readonly Dictionary<string, ShaderLabCompiler> compilers = new(StringComparer.Ordinal);
        static readonly ConditionalWeakTable<Material, IReadOnlyList<string>> authoredKeys = new();

        internal static void RememberKeywords(Material material, IReadOnlyList<string> keys)
        {
            authoredKeys.Remove(material);
            authoredKeys.Add(material, keys);
        }

        internal static IReadOnlyList<string> KeywordsOf(Material material) =>
            authoredKeys.TryGetValue(material, out var keys) ? keys : material.shaderKeywords;

        internal Shader BaseOf(Shader shader) => variantBases.TryGetValue(shader, out var original) ? original : shader;

        Shader Specialize(Shader shader, ShaderPackEntry entry, IReadOnlyList<string> keywords)
        {
            if (keywords == null || keywords.Count == 0 || string.IsNullOrEmpty(entry.variantSource)) return shader;
            var selected = keywords.Where(k => shader.keywordSpace.FindKeyword(k).isValid)
                .Distinct(StringComparer.Ordinal).OrderBy(k => k, StringComparer.Ordinal).ToArray();
            if (selected.Length == 0) return shader;
            var key = (shader, string.Join(" ", selected));
            if (variants.TryGetValue(key, out var item)) return item.variant;
            if (!compilers.TryGetValue(entry.variantSource, out var compiler))
            {
                string cache = Path.Combine(WorkspacePreferences.VpmDirectory, "CompilerHeaders", "VariantSources");
                compiler = ShaderVariantSources.Open(cache, entry.variantSource);
                compilers.Add(entry.variantSource, compiler);
            }
            var bytes = compiler.Build(Resources.Load<TextAsset>("ShaderAssetSchema").bytes,
                CancellationToken.None, null, entry.guid, selected);
            var bundle = AssetBundle.LoadFromMemory(bytes);
            if (bundle == null) throw new InvalidDataException("Cannot load shader variant: " + entry.name);
            try
            {
                var variant = bundle.LoadAsset<Shader>(entry.assetPath);
                if (variant == null || !variant.isSupported || variant.name != entry.name)
                    throw new InvalidDataException("Unsupported shader variant: " + entry.name + " " + key.Item2);
                variants.Add(key, (bundle, variant));
                variantBases.Add(variant, shader);
                return variant;
            }
            catch { bundle.Unload(true); throw; }
        }

        void DiscardVariants(Shader shader, bool destroy)
        {
            foreach (var pair in variants.Where(p => p.Key.shader == shader).ToArray())
            {
                variantBases.Remove(pair.Value.variant);
                variants.Remove(pair.Key);
                if (!quitting) pair.Value.bundle.Unload(destroy);
            }
        }

        internal void ResolveTextures(IEnumerable<string> guids, Dictionary<string,UnityPackageReader.PackageAsset> assets)
        {
            EnsureRestored();
            var missing = new HashSet<string>(guids.Where(g => PackageDependency.External(g) &&
                (!assets.TryGetValue(g,out var entry) || !entry.HasAsset)),StringComparer.OrdinalIgnoreCase);
            if (missing.Count == 0) return;
            var sources = localSources.Values.Concat(new[]{this}).SelectMany(l => l.packs.Values)
                .Select(p => p.manifest.variantSource).Where(s => !string.IsNullOrEmpty(s)).Distinct();
            string cache = Path.Combine(WorkspacePreferences.VpmDirectory,"CompilerHeaders","VariantSources");
            foreach (string digest in sources)
                ShaderVariantSources.ReadTextures(cache,digest,missing,assets);
        }

        internal bool HasVariantSources => byName.Values.Any(item => !string.IsNullOrEmpty(item.entry.variantSource));
    }
}
