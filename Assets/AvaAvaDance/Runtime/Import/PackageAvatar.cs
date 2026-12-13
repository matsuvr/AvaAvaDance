using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Asset = AvaAvaDance.Import.UnityPackageReader.PackageAsset;

namespace AvaAvaDance.Import
{
    internal sealed class PackageAvatar
    {
        internal Asset Model, Prefab;
        internal string Label => Prefab==null ? Model.Path+" （FBXのみ）" : Prefab.Path+"  →  "+Path.GetFileName(Model.Path);
        static readonly Regex ModelReference = new Regex(@"(?m)^  (?:m_Mesh|m_SourcePrefab): \{fileID: -?\d+, guid: ([0-9a-fA-F]{32})\b");
        static readonly Regex InstanceSource = new Regex(@"(?m)^  m_SourcePrefab: \{fileID: -?\d+, guid: ([0-9a-fA-F]{32})\b");
        static readonly Regex Parent = new Regex(@"(?m)^    m_TransformParent: \{fileID: (-?\d+)\}");
        static readonly Regex Documents = new Regex(@"(?m)^--- !u!");
        static readonly Regex DocumentId = new Regex(@"^(\d+) &(-?\d+)");
        static readonly Regex LocalId = new Regex(@"\{fileID: (-?\d+)\}");
        static readonly Regex LegacyMesh = new Regex(@"(?m)^    43\d{5}: ([^\r\n]+)");
        internal static readonly Regex Modification = new Regex(
            @"(?m)^    - target: \{fileID: (-?\d+), guid: ([0-9a-fA-F]{32}),\s+type: \d+\}\r?\n" +
            @"      propertyPath: (m_[^\r\n]+)\r?\n      value: *([^\r\n]*)\r?\n      objectReference: (\{[^}]+\})");

        int partCount;
        bool emptyMaterials;
        bool variant;

        static bool IsPrefab(Asset asset) => asset.HasFile(".prefab") && asset.Data.Length <= 16 * 1024 * 1024;

        static IEnumerable<string> ReferencedModels(Asset prefab)
        {
            foreach (Match match in ModelReference.Matches(Encoding.UTF8.GetString(prefab.Data)))
                yield return match.Groups[1].Value;
        }

        internal static List<PackageAvatar> Choices(IEnumerable<Asset> assets,IEnumerable<Asset> models)
        {
            var index = Index(assets);
            var available = new HashSet<Asset>(models);
            var choices = new List<PackageAvatar>();
            var components = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var paired = new HashSet<Asset>();
            foreach (var prefab in index.Values.Where(IsPrefab))
            {
                string source = Encoding.UTF8.GetString(prefab.Data);
                var full = Expand(index, prefab);
                var parts = Models(index, full);
                var candidates = parts.Where(available.Contains).ToList();
                if (candidates.Count == 0) continue;
                if (parts.Count > 1)
                    foreach (string doc in Documents.Split(source))
                        if (doc.StartsWith("1001 &", StringComparison.Ordinal) && Parent.Match(doc).Groups[1].Value != "0")
                            components.Add(InstanceSource.Match(doc).Groups[1].Value);
                paired.UnionWith(candidates);
                string root = RootSource(index, full);
                var primary = candidates.OrderByDescending(a => a.Guid == root).ThenByDescending(a => a.Data.Length).First();
                choices.Add(new PackageAvatar { Model = primary, Prefab = prefab, partCount = parts.Count,
                    variant = parts.Count > 1 && parts.Count(a => available.Contains(a)) == 1 &&
                        InstanceSource.Matches(source).Cast<Match>().Any(match => index.TryGetValue(match.Groups[1].Value, out var nested) &&
                            IsPrefab(nested) && RootSource(index, nested) == primary.Guid),
                    emptyMaterials = source.Contains("  m_Materials:") && !source.Contains("fileID: 2100000, guid:") });
            }
            choices.RemoveAll(choice => choice.partCount == 1 && components.Contains(choice.Prefab.Guid));
            choices.AddRange(available.Except(paired).Select(a=>new PackageAvatar {Model=a}));
            return choices.OrderByDescending(a=>a.Prefab!=null).ThenBy(a=>a.emptyMaterials).ThenBy(a=>a.variant).ThenByDescending(a=>a.partCount)
                .ThenByDescending(a=>a.Model.Data.Length)
                .ThenByDescending(a=>a.SameName).ThenBy(a=>a.Label,StringComparer.Ordinal).ToList();
        }

        static Dictionary<string, Asset> Index(IEnumerable<Asset> assets) => assets
            .Where(a => IsPrefab(a) || a.HasFile(".fbx") || a.HasFile(".mesh"))
            .ToDictionary(a => a.Guid, StringComparer.OrdinalIgnoreCase);

        static string RootSource(Dictionary<string, Asset> index, Asset prefab)
        {
            var seen = new HashSet<Asset>();
            while (seen.Add(prefab))
            {
                string root = Documents.Split(Encoding.UTF8.GetString(prefab.Data))
                    .Where(doc => doc.StartsWith("1001 &", StringComparison.Ordinal) && Parent.Match(doc).Groups[1].Value == "0")
                    .Select(doc => InstanceSource.Match(doc).Groups[1].Value).FirstOrDefault();
                if (root == null || !index.TryGetValue(root, out prefab)) return null;
                if (!IsPrefab(prefab)) return root;
            }
            return null;
        }

        static List<Asset> Models(Dictionary<string, Asset> index, Asset prefab) => ReferencedModels(prefab)
            .Where(guid => index.TryGetValue(guid, out var asset) && asset.HasFile(".fbx"))
            .Select(guid => index[guid]).Distinct().ToList();

        internal sealed class Part
        {
            internal Asset Model;
            internal long InstanceId;
            internal bool Rigged;
            internal (string Parent, long ParentSource, float[] Position, float[] Rotation, float[] Scale)? Placement;
        }

        internal static (Asset Expanded, long PrimaryInstance, List<Part> Parts) ReadParts(List<Asset> assets, Asset model, Asset prefab)
        {
            var index = Index(assets);
            var expanded = Expand(index, prefab);
            var parts = new List<Part>();
            var docs = Documents.Split(Encoding.UTF8.GetString(expanded.Data).Replace("\r\n", "\n"));
            var instances = docs.Where(doc => doc.StartsWith("1001 &", StringComparison.Ordinal))
                .ToLookup(doc => InstanceSource.Match(doc).Groups[1].Value, StringComparer.OrdinalIgnoreCase);
            var primary = instances[model.Guid].FirstOrDefault(doc => Parent.Match(doc).Groups[1].Value == "0");
            if (primary == null && instances.Contains(model.Guid) && !docs.Any(doc =>
                (doc.StartsWith("137 &", StringComparison.Ordinal) || doc.StartsWith("33 &", StringComparison.Ordinal)) &&
                ModelReference.Match(doc).Groups[1].Value == model.Guid))
                primary = instances[model.Guid].First();
            long primaryInstance = primary == null ? 0 : Id(DocumentId.Match(primary).Groups[2].Value);
            var meshes = assets.Where(a => a.HasFile(".asset")).Select(a => a.Guid).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var roots = new HashSet<long>();
            var parents = new Dictionary<long,long>();
            var linked = new List<(string Guid, long Root)>();
            foreach (string doc in docs)
            {
                if (doc.StartsWith("4 &", StringComparison.Ordinal))
                {
                    long id = Id(DocumentId.Match(doc).Groups[2].Value);
                    parents[id] = Id(Regex.Match(doc, @"  m_Father: \{fileID: (-?\d+)\}").Groups[1].Value);
                }
                if (!doc.StartsWith("137 &", StringComparison.Ordinal)) continue;
                var mesh = ModelReference.Match(doc);
                long root = Id(Regex.Match(doc, @"  m_RootBone: \{fileID: (-?\d+)\}").Groups[1].Value);
                if (!mesh.Success || root == 0) continue;
                if (mesh.Groups[1].Value == model.Guid || model == prefab && meshes.Contains(mesh.Groups[1].Value)) roots.Add(root);
                else linked.Add((mesh.Groups[1].Value, root));
            }
            bool SharesRig(long transform)
            {
                for (int i = 0; i < 256 && transform != 0; i++)
                {
                    if (roots.Contains(transform)) return true;
                    if (!parents.TryGetValue(transform, out transform)) break;
                }
                return false;
            }
            long rootObject = ModelFileId.Hash("Type:GameObject->//RootNode/root0");
            foreach (var part in Models(index, expanded))
            {
                bool rigged = part.Meta == null || Regex.IsMatch(part.Meta, @"(?m)^  animationType: 3\r?$") ||
                    linked.Any(link => link.Guid == part.Guid && SharesRig(link.Root));
                foreach (string instance in instances[part.Guid].DefaultIfEmpty())
                {
                    if (part == model && instance == primary) continue;
                    if (instance != null && Modification.Matches(instance).Cast<Match>()
                        .LastOrDefault(m => Id(m.Groups[1].Value) == rootObject && m.Groups[3].Value == "m_IsActive")
                        ?.Groups[4].Value == "0") continue;
                    var placement = instance == null ? null : Placement(docs, instance, model);
                    if (!rigged && !placement.HasValue) continue;
                    if (parts.Count == 64) throw new InvalidDataException("Prefab 内のモデル数が上限を超えました。");
                    parts.Add(new Part {
                        Model = part,
                        Rigged = rigged,
                        InstanceId = instance == null ? 0 : Id(DocumentId.Match(instance).Groups[2].Value),
                        Placement = placement
                    });
                }
            }
            return (expanded, primaryInstance, parts);
        }

        internal static Asset ExpandedPrefab(IEnumerable<Asset> assets, Asset prefab) =>
            prefab == null ? null : Expand(Index(assets), prefab);

        static (string Parent, long ParentSource, float[] Position, float[] Rotation, float[] Scale)? Placement(
            string[] docs, string instance, Asset primary)
        {
            string transform = Parent.Match(instance).Groups[1].Value;
            if (transform == "0" || transform == "") return null;
            string Document(string type, string id) =>
                docs.FirstOrDefault(doc => doc.StartsWith(type + " &" + id + "\n", StringComparison.Ordinal)) ?? "";
            string transformDoc = docs.FirstOrDefault(doc => doc.StartsWith("4 &" + transform + "\n", StringComparison.Ordinal) ||
                doc.StartsWith("4 &" + transform + " stripped", StringComparison.Ordinal)) ?? "";
            string owner = Regex.Match(transformDoc, @"  m_GameObject: \{fileID: (-?\d+)\}").Groups[1].Value;
            string name = Regex.Match(Document("1", owner), @"  m_Name: ([^\r\n]+)").Groups[1].Value;
            if (name.StartsWith("\"", StringComparison.Ordinal)) name = UnityMaterialData.Scalar(name);
            var source = Regex.Match(transformDoc, @"  m_CorrespondingSourceObject: \{fileID: (-?\d+), guid: (\w+)");
            long parentSource = source.Groups[2].Value == primary.Guid ? Id(source.Groups[1].Value) : 0;
            if (name.Length == 0 && parentSource == 0) return null;
            var position = new float[3];
            var rotation = new[] { 0f, 0f, 0f, 1f };
            var scale = new[] { 1f, 1f, 1f };
            long root = ModelFileId.Hash("Type:Transform->//RootNode/root/Transform0");
            foreach (Match change in Modification.Matches(instance))
            {
                if (Id(change.Groups[1].Value) != root) continue;
                var key = change.Groups[3].Value.Split('.');
                if (key.Length != 2 || key[1].Length != 1) continue;
                var vector = key[0] switch
                {
                    "m_LocalPosition" => position, "m_LocalRotation" => rotation, "m_LocalScale" => scale, _ => null
                };
                int component = "xyzw".IndexOf(key[1][0]);
                if (vector != null && component >= 0 && component < vector.Length &&
                    float.TryParse(change.Groups[4].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out float value) &&
                    !float.IsNaN(value) && !float.IsInfinity(value)) vector[component] = value;
            }
            return (name, parentSource, position, rotation, scale);
        }

        internal static Dictionary<long, string> BoneNames(string meta)
        {
            var names = new Dictionary<long, string>();
            var paths = new Dictionary<string,string>();
            foreach (Match bone in Regex.Matches(meta ?? "", @"(?m)^    - name: ([^\r\n]+)\r?\n      parentName: *([^\r\n]*)"))
            {
                string name = bone.Groups[1].Value, parent = bone.Groups[2].Value;
                string path = paths.TryGetValue(parent, out var root) ? root + "/" + name : "//RootNode/root";
                if (path.Length > 16384) break;
                paths[name] = path;
                names.TryAdd(ModelFileId.Hash("Type:Transform->" + path + "/Transform0"), name);
            }
            return names;
        }

        static Asset Expand(Dictionary<string, Asset> index, Asset prefab)
        {
            var budget = 32 * 1024 * 1024;
            string source = Encoding.UTF8.GetString(prefab.Data);
            var references = ModelReference.Matches(source).Cast<Match>()
                .Select(m => index.TryGetValue(m.Groups[1].Value, out var asset) ? asset : null);
            if (!references.Any(a => a != null && !a.HasFile(".fbx"))) return prefab;
            var documents = Flatten(index, source, 0, ref budget);
            string text = string.Concat(documents.Select(d => "--- !u!" + d.Value.TrimEnd() + "\n"));
            return new Asset(prefab.Guid, prefab.Path, Encoding.UTF8.GetBytes(text), prefab.Meta);
        }

        static long Id(string id) => long.TryParse(id, out long value) ? value : 0;

        static Dictionary<long, string> Flatten(Dictionary<string, Asset> index, string source, int depth, ref int budget)
        {
            budget -= source.Length;
            if (depth > 32 || budget < 0) throw new InvalidDataException("Prefab の入れ子が深すぎるか、展開サイズが大きすぎます。");
            var docs = new Dictionary<long, string>();
            var instances = new List<(long id, string doc, Asset child)>();
            foreach (string doc in Documents.Split(source.Replace("\r\n", "\n")).Skip(1))
            {
                long id = Id(DocumentId.Match(doc).Groups[2].Value);
                if (doc.StartsWith("1001 &", StringComparison.Ordinal) &&
                    index.TryGetValue(InstanceSource.Match(doc).Groups[1].Value, out var child) && IsPrefab(child))
                    instances.Add((id, doc, child));
                else docs[id] = doc;
            }
            foreach (var instance in instances)
            {
                var children = Flatten(index, Encoding.UTF8.GetString(instance.child.Data), depth + 1, ref budget);
                long parent = Id(Parent.Match(instance.doc).Groups[1].Value);
                long Remap(long id) => id == 0 ? 0 : (id ^ instance.id) & long.MaxValue;
                var modifications = Modification.Matches(instance.doc).Cast<Match>().ToLookup(m => Id(m.Groups[1].Value));
                foreach (var changes in modifications)
                {
                    if (children.TryGetValue(changes.Key, out string doc))
                        children[changes.Key] = Apply(doc, changes);
                }
                foreach (var pair in children)
                {
                    long id = Remap(pair.Key);
                    string doc = pair.Value;
                    if (doc.StartsWith("1001 &", StringComparison.Ordinal) &&
                        index.TryGetValue(InstanceSource.Match(doc).Groups[1].Value, out var model) && model.HasFile(".fbx"))
                        doc = ApplyModelOverrides(index, doc, model, pair.Key, modifications);
                    doc = DocumentId.Replace(doc, m => m.Groups[1].Value + " &" + id);
                    doc = LocalId.Replace(doc, m => "{fileID: " + Remap(Id(m.Groups[1].Value)) + "}");
                    if (parent != 0)
                    {
                        doc = doc.Replace("  m_Father: {fileID: 0}", "  m_Father: {fileID: " + parent + "}")
                            .Replace("    m_TransformParent: {fileID: 0}", "    m_TransformParent: {fileID: " + parent + "}");
                    }
                    docs[id] = doc;
                }
            }
            foreach (var pair in docs.ToArray())
            {
                if (!pair.Value.Contains("  m_Mesh: ")) continue;
                string guid = ModelReference.Match(pair.Value).Groups[1].Value;
                if (!index.TryGetValue(guid, out var mesh) || !mesh.HasFile(".mesh")) continue;
                string name = Path.GetFileNameWithoutExtension(mesh.Path);
                var matches = index.Values.Where(a => a.HasFile(".fbx") && a.Meta != null &&
                    LegacyMesh.Matches(a.Meta).Cast<Match>().Any(m => name == m.Groups[1].Value ||
                        name.StartsWith(m.Groups[1].Value + "_", StringComparison.Ordinal))).Take(2).ToArray();
                if (matches.Length == 1) docs[pair.Key] = pair.Value.Replace(guid, matches[0].Guid);
            }
            return docs;
        }

        static string ApplyModelOverrides(Dictionary<string, Asset> index, string doc, Asset model, long instance,
            ILookup<long, Match> changes)
        {
            var ids = new HashSet<long>(Modification.Matches(doc).Cast<Match>().Select(m => Id(m.Groups[1].Value)));
            var names = Regex.Matches(model.Meta ?? "", @"(?m)^    - name: ([^\r\n]+)").Cast<Match>()
                .Select(m => m.Groups[1].Value).Append(Path.GetFileNameWithoutExtension(model.Path));
            foreach (var name in names)
            {
                string path = "//RootNode/root/" + name;
                ids.Add(ModelFileId.Hash("Type:GameObject->" + path + "0"));
                ids.Add(ModelFileId.Hash("Type:SkinnedMeshRenderer->" + path + "/SkinnedMeshRenderer0"));
            }
            var edits = new StringBuilder();
            foreach (long id in ids)
            {
                foreach (var change in changes[(id ^ instance) & long.MaxValue])
                {
                    if (change.Groups[3].Value == "m_Mesh")
                    {
                        var guid = Regex.Match(change.Groups[5].Value, @"guid: (\w+)").Groups[1].Value;
                        if (index.TryGetValue(guid, out var replacement) && replacement.HasFile(".fbx"))
                        {
                            doc = doc.Replace(model.Guid, replacement.Guid);
                            model = replacement;
                        }
                    }
                    else edits.Append("    - target: {fileID: ").Append(id).Append(", guid: ").Append(model.Guid)
                        .Append(", type: 3}\n      propertyPath: ").Append(change.Groups[3].Value)
                        .Append("\n      value: ").Append(change.Groups[4].Value).Append("\n      objectReference: ")
                        .Append(change.Groups[5].Value).Append('\n');
                }
            }
            return edits.Length == 0 ? doc : doc + edits;
        }

        static readonly Regex Materials = new Regex(@"(?m)^  m_Materials:(?: \[\]\n|\n(?:  - [^\n]+\n)*)");
        static readonly Regex Slot = new Regex(@"^m_Materials\.Array\.data\[(\d+)\]$");

        static string Apply(string doc, IEnumerable<Match> changes)
        {
            List<string> slots = null;
            foreach (var change in changes)
            {
                string path = change.Groups[3].Value, value = change.Groups[4].Value;
                string reference = change.Groups[5].Value.Replace("\n        ", " ");
                if (path.StartsWith("m_Materials.Array.", StringComparison.Ordinal))
                {
                    slots ??= Materials.Match(doc).Value.Split('\n').Where(s => s.StartsWith("  - ", StringComparison.Ordinal)).ToList();
                    bool resize = path == "m_Materials.Array.size";
                    if (!int.TryParse(resize ? value : Slot.Match(path).Groups[1].Value, out int slot) || slot < 0 ||
                        slot > (resize ? 256 : 255)) throw new InvalidDataException("Prefab のマテリアル指定が不正です。");
                    if (resize && slot < slots.Count) slots.RemoveRange(slot, slots.Count - slot);
                    while (slots.Count < (resize ? slot : slot + 1)) slots.Add("  - {fileID: 0}");
                    if (!resize) slots[slot] = "  - " + reference;
                }
                else if (path is "m_Enabled" or "m_IsActive" or "m_ReceiveShadows" or "m_CastShadows" or "m_TagString" or "m_Mesh")
                    doc = Regex.Replace(doc, "(?m)^  " + path + ": [^\n]*", _ => "  " + path + ": " + (path == "m_Mesh" ? reference : value));
            }
            return slots == null ? doc : Materials.Replace(doc, _ => slots.Count == 0 ? "  m_Materials: []\n" :
                "  m_Materials:\n" + string.Join("\n", slots) + "\n");
        }

        bool SameName => Prefab!=null && string.Equals(Path.GetFileNameWithoutExtension(Prefab.Path),
            Path.GetFileNameWithoutExtension(Model.Path),StringComparison.OrdinalIgnoreCase);

        internal static Asset ProjectPrefab(IEnumerable<Asset> assets, Asset model, string prefabGuid)
        {
            if (string.IsNullOrEmpty(prefabGuid)) return null;
            var index = Index(assets);
            return index.Values.Single(asset => asset.Guid == prefabGuid && IsPrefab(asset) &&
                ReferencedModels(Expand(index, asset)).Contains(model.Guid, StringComparer.OrdinalIgnoreCase));
        }

    }
}
