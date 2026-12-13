using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace AvaAvaDance.Import
{
    internal sealed class AvatarMaterialBindings
    {
        internal sealed class Slots
        {
            internal bool Visible;
            internal int CastShadows;
            internal bool ReceiveShadows;
            internal string[] Materials;
            internal IEnumerable<(int Index, float Weight)> Weights;
        }

        internal readonly Dictionary<string, Slots> Renderers = new Dictionary<string, Slots>(StringComparer.Ordinal);
        internal readonly Dictionary<string, string> Remaps = new Dictionary<string, string>(StringComparer.Ordinal);
        readonly Dictionary<long, Dictionary<string, string>> overrides = new();
        internal bool ExplicitMeshes { get; private set; }
        static readonly Regex GuidField = new Regex(@"\bguid: ([a-fA-F0-9]{32})\b");
        static class PrefabPatterns
        {
            internal static readonly Regex Documents = new Regex(@"(?m)^--- !u!");
            internal static readonly Regex ObjectId = new Regex(@"^1 &(-?\d+)");
            internal static readonly Regex ObjectName = new Regex(@"(?m)^  m_Name: ([^\r\n]+)");
            internal static readonly Regex Inactive = new Regex(@"(?m)^  (?:m_IsActive: 0|m_TagString: EditorOnly)\r?$");
            internal static readonly Regex TransformId = new Regex(@"^4 &(-?\d+)");
            internal static readonly Regex Owner = new Regex(@"(?m)^  m_GameObject: \{fileID: (-?\d+)\}");
            internal static readonly Regex Parent = new Regex(@"(?m)^  m_Father: \{fileID: (-?\d+)\}");
            internal static readonly Regex MeshGuid = new Regex(@"(?m)^  m_Mesh: [^\r\n]*\bguid: ([a-fA-F0-9]{32})");
            internal static readonly Regex Materials = new Regex(@"(?m)^  m_Materials:(?: \[\]\r?$|\r?\n((?:  - [^\r\n]+\r?\n){1,256})(?!  - ))");
            internal static readonly Regex CastShadows = new Regex(@"(?m)^  m_CastShadows: ([0-3])\r?$");
            internal static readonly Regex ReceiveShadowsOff = new Regex(@"(?m)^  m_ReceiveShadows: 0\r?$");
            internal static readonly Regex Disabled = new Regex(@"(?m)^  m_Enabled: 0\r?$");
        }

        internal static AvatarMaterialBindings Read(UnityPackageReader.PackageAsset model,
            UnityPackageReader.PackageAsset prefab, IEnumerable<UnityPackageReader.PackageAsset> assets = null, long? instanceId = null)
        {
            var result = new AvatarMaterialBindings();
            result.ReadRemaps(model.Meta);
            if (prefab != null)
                result.ReadPrefab(assets == null ? prefab.Data : PackageAvatar.ExpandedPrefab(assets, prefab).Data, model.Guid, instanceId);
            return result;
        }

        internal Slots Resolve(string name, int slotCount, string path = null)
        {
            if (Renderers.TryGetValue(name, out var slots) || overrides.Count == 0) return slots;
            string parent = "//RootNode/root";
            path = path == "" ? parent : parent + "/" + (path ?? name);
            for (string cursor = path; cursor.Length >= parent.Length; cursor = cursor.Substring(0, cursor.LastIndexOf('/')))
            {
                if (overrides.TryGetValue(ModelFileId.Hash("Type:GameObject->" + cursor + "0"), out var obj) &&
                    (obj.TryGetValue("m_IsActive", out var active) && active == "0" ||
                    obj.TryGetValue("m_TagString", out var tag) && tag == "EditorOnly"))
                    return new Slots { Visible = false, Materials = Array.Empty<string>() };
            }
            if (!overrides.TryGetValue(ModelFileId.Hash("Type:SkinnedMeshRenderer->" + path + "/SkinnedMeshRenderer0"), out var values) &&
                !overrides.TryGetValue(ModelFileId.Hash("Type:MeshRenderer->" + path + "/MeshRenderer0"), out values))
                return path != parent + "/" + name ? Resolve(name, slotCount) : null;
            if (values.TryGetValue("m_Materials.Array.size", out var size) && int.TryParse(size, out var count) && count >= 0 && count <= 256)
                slotCount = count;
            var materials = Enumerable.Repeat("", slotCount).ToArray();
            for (int i = 0; i < slotCount; i++)
                if (values.TryGetValue("m_Materials.Array.data[" + i + "]", out var material)) materials[i] = material;
            return new Slots
            {
                Visible = !values.TryGetValue("m_Enabled", out var enabled) || enabled != "0",
                CastShadows = values.TryGetValue("m_CastShadows", out var cast) && int.TryParse(cast, out int mode) ? mode : 1,
                ReceiveShadows = !values.TryGetValue("m_ReceiveShadows", out var receive) || receive != "0",
                Weights = WeightOverrides(values), Materials = materials
            };
        }

        static float Weight(string value)
        {
            if (float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out float weight) && float.IsFinite(weight))
                return weight;
            throw new InvalidDataException("表情の初期値が不正です。");
        }

        internal static IEnumerable<(int Index, float Weight)> InitialWeights(string document)
        {
            var values = Regex.Match(document, @"(?m)^  m_BlendShapeWeights:\r?\n((?:  - [^\n]+\n?)*)").Groups[1].Value;
            return values.Split('\n', StringSplitOptions.RemoveEmptyEntries)
                .Select((line, index) => (index, Weight(line.Substring(4))));
        }

        static IEnumerable<(int Index, float Weight)> WeightOverrides(Dictionary<string, string> values)
        {
            foreach (var pair in values)
            {
                var match = Regex.Match(pair.Key, @"^m_BlendShapeWeights\.Array\.data\[(\d+)\]$");
                if (match.Success && int.TryParse(match.Groups[1].Value, out int index))
                    yield return (index, Weight(pair.Value));
            }
        }

        private void ReadRemaps(string meta)
        {
            if (meta == null || meta.Length > 4 * 1024 * 1024) return;
            using var reader = new StringReader(meta);
            bool section = false, material = false;
            string name = null, line;
            while ((line = reader.ReadLine()) != null)
            {
                if (!section) { section = line == "  externalObjects:"; continue; }
                if (line.StartsWith("  - first:", StringComparison.Ordinal)) { name = null; material = false; }
                else if (line == "      type: UnityEngine:Material") material = true;
                else if (line.StartsWith("      name: ", StringComparison.Ordinal))
                {
                    try { name = UnityMaterialData.Scalar(line.Substring(12).Trim()); }
                    catch (InvalidDataException) { name = null; }
                }
                else if (line.StartsWith("    second: ", StringComparison.Ordinal) && material && name != null)
                {
                    var guid = GuidField.Match(line);
                    if (guid.Success) Remaps[name] = Remaps.ContainsKey(name) ? null : guid.Groups[1].Value;
                }
                else if (!line.StartsWith("    ", StringComparison.Ordinal)) break;
            }
        }

        private void ReadPrefab(byte[] bytes, string modelGuid, long? instanceId)
        {
            var objects = new Dictionary<string, (string name, bool active)>();
            var transforms = new Dictionary<string, (string owner, string parent)>();
            var parents = new Dictionary<string, string>();
            var renderers = new List<(string owner, Slots slots)>();
            var meshFilters = new HashSet<string>();
            var staticRenderers = new List<(string owner, Slots slots)>();
            var docs = PrefabPatterns.Documents.Split(Encoding.UTF8.GetString(bytes));
            string instance = $"1001 &{instanceId}\n";
            string windowsInstance = $"1001 &{instanceId}\r\n";
            bool sourceInstance = false, otherMeshes = false;
            foreach (string doc in docs)
            {
                if (instanceId.GetValueOrDefault() != 0 && !doc.StartsWith(instance, StringComparison.Ordinal) &&
                    !doc.StartsWith(windowsInstance, StringComparison.Ordinal)) continue;
                if (doc.StartsWith("1001 &", StringComparison.Ordinal))
                {
                    if (instanceId == 0) continue;
                    var source = Regex.Match(doc, @"(?m)^  m_SourcePrefab: [^\r\n]*\bguid: ([a-fA-F0-9]{32})");
                    if (!string.Equals(source.Groups[1].Value, modelGuid, StringComparison.OrdinalIgnoreCase)) continue;
                    sourceInstance = true;
                    foreach (Match m in PackageAvatar.Modification.Matches(doc))
                    {
                        string path = m.Groups[3].Value;
                        if (!long.TryParse(m.Groups[1].Value, out var id) ||
                            !(path.StartsWith("m_Materials.Array.", StringComparison.Ordinal) ||
                            path.StartsWith("m_BlendShapeWeights.Array.data[", StringComparison.Ordinal) ||
                            path is "m_Enabled" or "m_IsActive" or "m_TagString" or "m_CastShadows" or "m_ReceiveShadows")) continue;
                        if (!overrides.TryGetValue(id, out var values)) overrides[id] = values = new Dictionary<string, string>();
                        values[path] = path.StartsWith("m_Materials.Array.data[", StringComparison.Ordinal)
                            ? m.Groups[5].Value == "{fileID: 0}" ? null : GuidField.Match(m.Groups[5].Value).Groups[1].Value
                            : m.Groups[4].Value;
                    }
                }
                else if (doc.StartsWith("1 &", StringComparison.Ordinal))
                {
                    var id = PrefabPatterns.ObjectId.Match(doc);
                    var name = PrefabPatterns.ObjectName.Match(doc);
                    if (id.Success && name.Success)
                    {
                        string value = name.Groups[1].Value;
                        if (value.StartsWith("\"", StringComparison.Ordinal)) value = UnityMaterialData.Scalar(value);
                        objects[id.Groups[1].Value] = (value, !PrefabPatterns.Inactive.IsMatch(doc));
                    }
                }
                else if (doc.StartsWith("4 &", StringComparison.Ordinal))
                {
                    var id = PrefabPatterns.TransformId.Match(doc);
                    var owner = PrefabPatterns.Owner.Match(doc);
                    var parent = PrefabPatterns.Parent.Match(doc);
                    if (id.Success && owner.Success && parent.Success)
                    {
                        transforms[id.Groups[1].Value] = (owner.Groups[1].Value, parent.Groups[1].Value);
                        parents[owner.Groups[1].Value] = parent.Groups[1].Value;
                    }
                }
                else if (doc.StartsWith("137 &", StringComparison.Ordinal) || doc.StartsWith("33 &", StringComparison.Ordinal) ||
                         doc.StartsWith("23 &", StringComparison.Ordinal))
                {
                    var owner = PrefabPatterns.Owner.Match(doc);
                    if (!owner.Success) continue;
                    bool meshRenderer = doc.StartsWith("23 &", StringComparison.Ordinal);
                    if (!meshRenderer)
                    {
                        var mesh = PrefabPatterns.MeshGuid.Match(doc);
                        if (!string.Equals(mesh.Groups[1].Value, modelGuid, StringComparison.OrdinalIgnoreCase))
                        {
                            otherMeshes |= mesh.Success;
                            continue;
                        }
                        if (doc.StartsWith("33 &", StringComparison.Ordinal)) { meshFilters.Add(owner.Groups[1].Value); continue; }
                    }
                    var list = PrefabPatterns.Materials.Match(doc);
                    if (!list.Success) continue;
                    var slots = list.Groups[1].Success ? list.Groups[1].Value.TrimEnd().Split('\n')
                        .Select(s => s.TrimEnd().EndsWith("{fileID: 0}", StringComparison.Ordinal) ? null : GuidField.Match(s).Groups[1].Value).ToArray()
                        : Array.Empty<string>();
                    var cast = PrefabPatterns.CastShadows.Match(doc);
                    (meshRenderer ? staticRenderers : renderers).Add((owner.Groups[1].Value, new Slots {
                        CastShadows = cast.Success ? cast.Groups[1].Value[0] - '0' : 1,
                        ReceiveShadows = !PrefabPatterns.ReceiveShadowsOff.IsMatch(doc),
                        Weights = InitialWeights(doc).ToArray(),
                        Visible = !PrefabPatterns.Disabled.IsMatch(doc), Materials = slots }));
                }
            }
            foreach (var item in renderers.Concat(staticRenderers.Where(r => meshFilters.Contains(r.owner))))
            {
                if (!objects.TryGetValue(item.owner, out var obj)) continue;
                item.slots.Visible &= obj.active;
                parents.TryGetValue(item.owner, out var parent);
                var seen = new HashSet<string>();
                while (item.slots.Visible && parent != null && transforms.TryGetValue(parent, out var ancestor))
                {
                    item.slots.Visible = seen.Add(parent) && seen.Count <= 256 &&
                        objects.TryGetValue(ancestor.owner, out var owner) && owner.active;
                    parent = ancestor.parent;
                }
                Renderers[obj.name] = Renderers.ContainsKey(obj.name) ? null : item.slots;
            }
            ExplicitMeshes = !sourceInstance && otherMeshes && Renderers.Count > 0;
        }
    }
}
