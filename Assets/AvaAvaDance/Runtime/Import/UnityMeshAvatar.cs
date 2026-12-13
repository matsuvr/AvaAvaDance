using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using UniGLTF;
using UnityEngine;
using UnityEngine.Rendering;
using Asset = AvaAvaDance.Import.UnityPackageReader.PackageAsset;
using Fields = AvaAvaDance.Import.PrefabPhysBones.Fields;

namespace AvaAvaDance.Import
{
    internal static class UnityMeshAvatar
    {
        static readonly Regex Header = new Regex(@"(?m)^--- !u!(\d+) &(-?\d+)[^\n]*\n");
        static readonly Regex MeshRef = new Regex(@"(?m)^  m_Mesh: \{fileID: 4300000, guid: ([a-fA-F0-9]{32})");

        internal static IEnumerable<PackageAvatar> Choices(List<Asset> assets)
        {
            var meshes = assets.Where(a => a.HasFile(".asset") && IsMesh(a)).Select(a => a.Guid).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var asset in assets)
            {
                if (asset.HasFile(".vrm") || asset.HasFile(".glb"))
                    yield return new PackageAvatar { Model = asset };
                if (meshes.Count == 0 || !asset.HasFile(".prefab") || asset.Data.Length > 16 * 1024 * 1024) continue;
                string yaml = Encoding.UTF8.GetString(asset.Data);
                if (yaml.Contains("--- !u!95 ") && yaml.Contains("--- !u!137 ") &&
                    MeshRef.Matches(yaml).Cast<Match>().Any(m => meshes.Contains(m.Groups[1].Value)))
                    yield return new PackageAvatar { Model = asset, Prefab = asset };
            }
        }

        static bool IsMesh(Asset asset) =>
            Encoding.UTF8.GetString(asset.Data, 0, Math.Min(asset.Data.Length, 160)).Contains("--- !u!43 ");

        internal static async Task<GameObject> LoadAsync(Asset prefab, List<Asset> assets, IAwaitCaller caller)
        {
            if (prefab.Data.Length > 16 * 1024 * 1024) throw new InvalidDataException("Prefab が大きすぎます。");
            var root = new GameObject(Path.GetFileNameWithoutExtension(prefab.Path));
            root.AddComponent<FbxOwnedResources>();
            try
            {
                await AttachAsync(root, prefab, assets, caller);
                return root;
            }
            catch { UnityEngine.Object.Destroy(root); throw; }
        }

        internal static async Task AttachAsync(GameObject root, Asset prefab, List<Asset> assets, IAwaitCaller caller,
            Asset model = null, Dictionary<string, Transform> primary = null, Func<long, Transform> sourceBone = null)
        {
            var owned = root.GetComponent<FbxOwnedResources>();
            var objects = new Dictionary<long, Fields>();
            var transforms = new Dictionary<long, Fields>();
            var skins = new List<(Fields Skin, Asset Mesh, (int Index, float Weight)[] Weights)>();
            await caller.Run(() =>
            {
                var meshes = assets.Where(a => a.HasFile(".asset") && IsMesh(a))
                    .ToDictionary(a => a.Guid, StringComparer.OrdinalIgnoreCase);
                if (meshes.Count == 0) return;
                var yaml = Encoding.UTF8.GetString(prefab.Data);
                if (!MeshRef.Matches(yaml).Cast<Match>().Any(m => meshes.ContainsKey(m.Groups[1].Value))) return;
                var headers = Header.Matches(yaml);
                if (headers.Count > 50000) throw new InvalidDataException("Prefab の要素数が上限を超えました。");
                for (int i = 0; i < headers.Count; i++)
                {
                    var h = headers[i];
                    string type = h.Groups[1].Value;
                    if (type != "1" && type != "4" && type != "137") continue;
                    long id = long.Parse(h.Groups[2].Value, CultureInfo.InvariantCulture);
                    int start = h.Index + h.Length;
                    int end = i + 1 == headers.Count ? yaml.Length : headers[i+1].Index;
                    string document = yaml.Substring(start, end - start);
                    var fields = new Fields(document);
                    if (type == "1") objects.Add(id, fields);
                    else if (type == "4") transforms.Add(id, fields);
                    else if (meshes.TryGetValue(MeshRef.Match(document).Groups[1].Value, out var mesh))
                    {
                        skins.Add((fields, mesh, AvatarMaterialBindings.InitialWeights(document).ToArray()));
                    }
                }
            });
            if (skins.Count == 0) return;
            var nodes = new Dictionary<long, Transform>();
            var owners = new Dictionary<long, Transform>();
            var skinned = skins.Select(s => s.Skin.Ref("m_GameObject")).ToHashSet();
            Transform Build(long id, int depth)
            {
                if (id == 0) return root.transform;
                if (nodes.TryGetValue(id, out var node)) return node;
                if (depth > 256 || !transforms.TryGetValue(id, out var fields))
                    throw new InvalidDataException("Prefab のボーン階層が不正です。");
                long owner = fields.Ref("m_GameObject");
                if (owner == 0 && model != null)
                {
                    var source = Regex.Match(fields.Get("m_CorrespondingSourceObject"), @"fileID: (-?\d+), guid: (\w+)");
                    if (source.Groups[2].Value == model.Guid && long.TryParse(source.Groups[1].Value, out long fileId))
                    {
                        node = sourceBone(fileId);
                        if (node != null) return nodes[id] = node;
                    }
                }
                if (!objects.TryGetValue(owner, out var obj))
                    throw new InvalidDataException("Prefab のボーン参照が不正です。");
                string name = UnityMaterialData.Scalar(obj.Get("m_Name"));
                if (primary != null && !skinned.Contains(owner) && primary.TryGetValue(name, out node)) return nodes[id] = node;
                var parent = Build(fields.Ref("m_Father"), depth + 1);
                node = new GameObject(name).transform;
                node.SetParent(parent, false);
                nodes.Add(id, node);
                owners.Add(owner, node);
                node.localPosition = fields.Vector("m_LocalPosition");
                node.localRotation = fields.Rotation("m_LocalRotation");
                node.localScale = fields.Vector("m_LocalScale", Vector3.one);
                return node;
            }
            foreach (var pair in transforms)
            {
                long owner = pair.Value.Ref("m_GameObject");
                if (owner != 0 && (primary == null || skinned.Contains(owner))) Build(pair.Key, 0);
                if ((nodes.Count & 255) == 0) await caller.NextFrameIfTimedOut();
            }
            var loaded = new Dictionary<Asset, Mesh>();
            foreach (var (skin, asset, weights) in skins)
            {
                await caller.NextFrameIfTimedOut();
                var node = owners[skin.Ref("m_GameObject")];
                if (!loaded.TryGetValue(asset, out var mesh))
                {
                    var upload = await caller.Run(() => ReadMesh(asset.Data));
                    mesh = new Mesh { name = node.name };
                    owned.Own(mesh);
                    await upload(mesh, caller);
                    loaded.Add(asset, mesh);
                }
                var bones = skin.Refs("m_Bones").Select(id => id == 0 ? null : Build(id, 0)).ToArray();
                if (bones.Length != mesh.bindposeCount)
                    throw new InvalidDataException(node.name + " のボーン数が一致しません。");
                var renderer = node.gameObject.AddComponent<SkinnedMeshRenderer>();
                renderer.sharedMesh = mesh;
                renderer.bones = bones;
                renderer.rootBone = Build(skin.Ref("m_RootBone"), 0);
                renderer.updateWhenOffscreen = true;
                renderer.localBounds = mesh.bounds;
                foreach (var (index, weight) in weights)
                    if (index < mesh.blendShapeCount) renderer.SetBlendShapeWeight(index, weight);
                var materials = new Material[mesh.subMeshCount];
                for (int i = 0; i < materials.Length; i++)
                {
                    materials[i] = new Material(Shader.Find("AvaAvaDance/Preview")) { name = node.name };
                    owned.Own(materials[i]);
                }
                renderer.sharedMaterials = materials;
                owned.ModelGuids.Add(renderer, asset.Guid);
            }
        }

        static float Number(string value)
        {
            if (float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var result) && float.IsFinite(result)) return result;
            throw new InvalidDataException("メッシュの数値が不正です。");
        }

        static byte[] Hex(string yaml, string key)
        {
            int start = yaml.IndexOf(key, StringComparison.Ordinal);
            if (start < 0) throw new InvalidDataException("Mesh に " + key + " がありません。");
            start += key.Length;
            int end = yaml.IndexOf('\n', start);
            if (end < start || (end - start) % 2 != 0) throw new InvalidDataException(key);
            var bytes = new byte[(end - start) / 2];
            int Digit(char c) => c >= '0' && c <= '9' ? c - '0' :
                c >= 'a' && c <= 'f' ? c - 'a' + 10 : c >= 'A' && c <= 'F' ? c - 'A' + 10 : throw new InvalidDataException(key);
            for (int i = 0; i < bytes.Length; i++)
                bytes[i] = (byte)((Digit(yaml[start + 2*i]) << 4) | Digit(yaml[start + 2*i + 1]));
            return bytes;
        }

        static int Int(Match m, int index) => int.Parse(m.Groups[index].Value, CultureInfo.InvariantCulture);

        static Func<Mesh, IAwaitCaller, Task> ReadMesh(byte[] data)
        {
            if (data.Length > 128 * 1024 * 1024) throw new InvalidDataException("Mesh のサイズが上限を超えました。");
            string yaml = Encoding.UTF8.GetString(data).Replace("\r\n", "\n");
            var bytes = Hex(yaml, "    _typelessdata: ");
            int count = Int(Regex.Match(yaml, @"\n    m_VertexCount: (\d+)"), 1);
            var channels = Regex.Matches(yaml, @"    - stream: (\d+)\n      offset: (\d+)\n      format: (\d+)\n      dimension: (\d+)");
            if (count < 1 || count > 2000000 || channels.Count != 14) throw new InvalidDataException("未対応の Mesh 頂点数またはチャンネルです。");
            var stride = new int[4];
            var start = new int[4];
            foreach (Match c in channels)
            {
                int format = Int(c,3), width = Int(c,4), stream = Int(c,1);
                if (width == 0) continue;
                if (width > 4 || stream >= stride.Length || format > 11) throw new InvalidDataException("不正な頂点形式です。");
                int unit = format == 0 || format >= 10 ? 4 : format == 1 || format == 4 || format == 5 || format == 8 || format == 9 ? 2 : 1;
                stride[stream] = Math.Max(stride[stream], checked(Int(c,2) + width * unit));
            }
            int end = 0;
            for (int s = 0; s < stride.Length; s++)
            {
                if (stride[s] == 0) continue;
                start[s] = (end + 15) & ~15;
                end = checked(start[s] + count * stride[s]);
                if (end > bytes.Length) throw new InvalidDataException("頂点データが途中で終了しました。");
            }
            int Offset(int channel, int width)
            {
                var c = channels[channel];
                if (Int(c,4) != width || (channel == 13 ? Int(c,3) < 10 : Int(c,3) != 0))
                    throw new InvalidDataException("未対応の頂点フォーマットです。");
                return start[Int(c,1)] + Int(c,2);
            }
            var positions = new Vector3[count];
            var normals = new Vector3[count];
            var uvs = new Vector2[count];
            var weights = new BoneWeight[count];
            int p = Offset(0,3), n = Offset(1,3), uv = Offset(4,2), w = Offset(12,4), b = Offset(13,4);
            float Float(int offset)
            {
                float value = BitConverter.ToSingle(bytes, offset);
                return float.IsFinite(value) ? value : throw new InvalidDataException("Mesh の頂点データが不正です。");
            }
            Vector3 Vector(int offset) => new Vector3(Float(offset), Float(offset+4), Float(offset+8));
            var binds = new List<Matrix4x4>();
            var matrix = new Matrix4x4();
            foreach (Match entry in Regex.Matches(yaml, @"(?m)^  (?:- |  )e([0-3])([0-3]): ([^\n]+)"))
            {
                matrix[Int(entry,1),Int(entry,2)] = Number(entry.Groups[3].Value);
                if (entry.Groups[1].Value == "3" && entry.Groups[2].Value == "3") binds.Add(matrix);
            }
            int Bone(int index)
            {
                int value = BitConverter.ToInt32(bytes,index);
                if ((uint)value >= binds.Count) throw new InvalidDataException("Mesh のボーン番号が範囲外です。");
                return value;
            }
            int Step(int channel) => stride[Int(channels[channel],1)];
            int dp = Step(0), dn = Step(1), du = Step(4), dw = Step(12), db = Step(13);
            for (int i = 0; i < count; i++, p+=dp, n+=dn, uv+=du, w+=dw, b+=db)
            {
                positions[i] = Vector(p);
                normals[i] = Vector(n);
                uvs[i] = new Vector2(Float(uv), Float(uv+4));
                weights[i] = new BoneWeight {
                    boneIndex0=Bone(b), boneIndex1=Bone(b+4), boneIndex2=Bone(b+8), boneIndex3=Bone(b+12),
                    weight0=Float(w), weight1=Float(w+4), weight2=Float(w+8), weight3=Float(w+12) };
            }
            var indices = Hex(yaml, "  m_IndexBuffer: ");
            int size = yaml.Contains("\n  m_IndexFormat: 1\n") ? 4 : 2;
            var submeshes = Regex.Matches(yaml, @"    firstByte: (\d+)\n    indexCount: (\d+)\n    topology: 0\n    baseVertex: (\d+)");
            if (submeshes.Count < 1 || submeshes.Count > 512) throw new InvalidDataException("未対応の Mesh トポロジーです。");
            var trianglesBySubmesh = new int[submeshes.Count][];
            long remaining = 12000000;
            for (int s = 0; s < submeshes.Count; s++)
            {
                var sub = submeshes[s];
                int offset = Int(sub,1), length = Int(sub,2), first = Int(sub,3);
                if ((remaining -= length) < 0 || length % 3 != 0 || offset + (long)length * size > indices.Length)
                    throw new InvalidDataException("三角形の頂点数が不正です。");
                var triangles = new int[length];
                for (int i = 0; i < length; i++, offset += size)
                {
                    int index = first + (size == 4 ? BitConverter.ToInt32(indices,offset) : BitConverter.ToUInt16(indices,offset));
                    if ((uint)index >= count) throw new InvalidDataException("Mesh の頂点番号が範囲外です。");
                    triangles[i] = index;
                }
                trianglesBySubmesh[s] = triangles;
            }
            var offsets = new List<(int index, Vector3 delta)>();
            var shapes = ReadShapes(yaml, count, offsets);
            return async (mesh, caller) =>
            {
                mesh.indexFormat = IndexFormat.UInt32;
                mesh.vertices = positions;
                mesh.normals = normals;
                mesh.uv = uvs;
                mesh.bindposes = binds.ToArray();
                mesh.boneWeights = weights;
                mesh.subMeshCount = trianglesBySubmesh.Length;
                for (int s = 0; s < trianglesBySubmesh.Length; s++) mesh.SetTriangles(trianglesBySubmesh[s], s, false);
                mesh.RecalculateBounds();
                mesh.RecalculateTangents();
                if (shapes.Count == 0) return;
                var delta = new Vector3[count];
                foreach (var shape in shapes)
                {
                    await caller.NextFrameIfTimedOut();
                    Array.Clear(delta, 0, delta.Length);
                    for (int j = shape.Start; j < shape.End; j++) delta[offsets[j].index] = offsets[j].delta;
                    mesh.AddBlendShapeFrame(shape.Name, shape.Weight, delta, null, null);
                }
            };
        }

        static List<(string Name, float Weight, int Start, int End)> ReadShapes(string yaml, int count,
            List<(int index, Vector3 delta)> offsets)
        {
            var shapes = new List<(string, float, int, int)>();
            var frames = Regex.Matches(yaml, @"    - firstVertex: (\d+)\n      vertexCount: (\d+)");
            if (frames.Count == 0) return shapes;
            if ((long)frames.Count * count > 64000000) throw new InvalidDataException("表情データが上限を超えました。");
            var pattern = new Regex(@"    - vertex: \{x: ([^,\n]+), y: ([^,\n]+), z: ([^}\n]+)\}\n(?:      (?:normal|tangent): [^\n]*\n)*      index: (\d+)");
            for (Match v = pattern.Match(yaml); v.Success; v = v.NextMatch())
            {
                int index = Int(v, 4);
                if ((uint)index >= count) throw new InvalidDataException("表情頂点の範囲が不正です。");
                offsets.Add((index, new Vector3(Number(v.Groups[1].Value), Number(v.Groups[2].Value), Number(v.Groups[3].Value))));
            }
            var weights = Regex.Matches(Regex.Match(yaml, @"    fullWeights:\n(?:    - [^\n]+\n)+").Value, @"    - ([^\n]+)");
            long remaining = 64000000;
            foreach (Match channel in Regex.Matches(yaml, @"    - name: ([^\n]+)\n      nameHash: \d+\n      frameIndex: (\d+)\n      frameCount: (\d+)"))
            {
                string name = UnityMaterialData.Scalar(channel.Groups[1].Value);
                for (int i = 0; i < Int(channel,3); i++)
                {
                    int frame = Int(channel,2) + i;
                    if ((remaining -= count) < 0 || (uint)frame >= frames.Count || frame >= weights.Count)
                        throw new InvalidDataException("表情フレームの範囲が不正です。");
                    int start = Int(frames[frame],1), length = Int(frames[frame],2);
                    if (start + (long)length > offsets.Count) throw new InvalidDataException("表情頂点の範囲が不正です。");
                    shapes.Add((name, Number(weights[frame].Groups[1].Value), start, start + length));
                }
            }
            return shapes;
        }
    }
}
