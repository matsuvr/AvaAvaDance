using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Ava.Extensions;
using Newtonsoft.Json.Linq;
using UniGLTF;
using UniJSON;
using UnityEngine;

namespace AvaAvaDance.Import
{
    internal static class GltfAvatar
    {
        const int Limit = (int)UnityPackageReader.MaxFileBytes;

        internal static bool Supports(string path) =>
            Path.GetExtension(path).ToLowerInvariant() is ".vrm" or ".glb" or ".gltf";

        internal static string BoneName(HumanBodyBones role)
        {
            string name = role.ToString().Replace("ThumbProximal", "ThumbMetacarpal").Replace("ThumbIntermediate", "ThumbProximal");
            return char.ToLowerInvariant(name[0]) + name.Substring(1);
        }

        internal static bool ResolveHumanoid(glTF model, string path)
        {
            if (path.EndsWith(".vrm", StringComparison.OrdinalIgnoreCase)) return false;
            var extensions = new JObject();
            if (model.extensions != null)
            {
                var formatter = new JsonFormatter();
                model.extensions.Serialize(formatter);
                extensions = AvaGlb.ParseJson(formatter.ToString());
            }
            if (extensions["VRMC_vrm"] != null || extensions["VRM"] != null) return false;

            var human = new JObject();
            var names = model.nodes.Select(n => n.name ?? "").Select(name =>
                name.StartsWith("mixamorig", StringComparison.OrdinalIgnoreCase) ? name.Substring("mixamorig".Length) : name).ToArray();
            var roles = (JObject)extensions["KHR_character_skeleton_mapping"]?["skeletalRigMappings"]?["vrm1_humanoid"];
            if (roles != null)
            {
                var assigned = new HashSet<int>();
                foreach (var role in roles.Properties())
                {
                    var index = role.Value["node"];
                    if (index?.Type != JTokenType.Integer || (uint)(int)index >= names.Length || !assigned.Add((int)index))
                        throw new InvalidDataException("glTF の Humanoid ボーン割り当てが不正です。 " + role.Name);
                    human[role.Name] = new JObject { ["node"] = (int)index };
                    names[(int)index] = "";
                }
            }
            foreach (var (role, index) in HumanoidSkeletonMotion.Map(names, null))
            {
                string name = BoneName(role);
                if (human[name] == null) human[name] = new JObject { ["node"] = index };
            }
            extensions["VRMC_vrm"] = new JObject
            {
                ["specVersion"] = "1.0",
                ["humanoid"] = new JObject { ["humanBones"] = human }
            };
            model.extensions = new glTFExtensionImport(JsonParser.Parse(extensions.ToString(Newtonsoft.Json.Formatting.None)));
            return true;
        }

        static byte[] Resource(string folder, string uri, int limit)
        {
            if (uri.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
            {
                int comma = uri.IndexOf(',');
                if (comma < 0 || !uri.Substring(0, comma).EndsWith(";base64", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("glTF の埋め込みデータには Base64 が必要です。");
                return Convert.FromBase64String(uri.Substring(comma + 1));
            }
            string file = BoundedFile.ResolveRelative(folder, folder, Uri.UnescapeDataString(uri));
            return BoundedFile.Read(BoundedFile.LocalFile(file), limit);
        }

        internal static byte[] Read(string path)
        {
            var bytes = BoundedFile.Read(path, Limit);
            if (path.EndsWith(".vrm", StringComparison.OrdinalIgnoreCase)) return bytes;
            var folder = Path.GetDirectoryName(Path.GetFullPath(path));
            JObject root;
            long start = 0, length = 0;
            if (path.EndsWith(".glb", StringComparison.OrdinalIgnoreCase))
            {
                using var stream = new MemoryStream(bytes, false);
                root = AvaGlb.Read(stream, Limit, out start, out length);
            }
            else
            {
                root = AvaGlb.ParseJson(new UTF8Encoding(false, true).GetString(bytes).TrimStart('\uFEFF'));
            }
            if ((string)root["asset"]?["version"] != "2.0" || !(root["buffers"] is JArray buffers) ||
                buffers.Count == 0 || !(root["bufferViews"] is JArray views))
                throw new InvalidDataException("メッシュを含む glTF 2.0 モデルを選択してください。");
            bool embedded = length > 0 && buffers.Count == 1 && buffers[0]["uri"] == null &&
                (root["images"] == null || root["images"].All(i => i["uri"] == null));

            using var binary = new MemoryStream();
            int Append(byte[] data, int offset, int size)
            {
                int position = (int)AvaGlb.Align4(binary.Length);
                if (size <= 0 || size > Limit - position) throw new InvalidDataException("glTF のデータサイズが範囲外です。");
                binary.Position = position;
                binary.Write(data, offset, size);
                return position;
            }

            var offsets = new int[buffers.Count];
            for (int i = 0; i < buffers.Count; i++)
            {
                var buffer = buffers[i];
                int size = (int)buffer["byteLength"];
                if (buffer["uri"] == null)
                {
                    if (i != 0 || length < size || length - size > 3) throw new InvalidDataException("GLB のバッファ長が不正です。");
                    if (!embedded) offsets[i] = Append(bytes, (int)start, size);
                }
                else
                {
                    var data = Resource(folder, (string)buffer["uri"], Limit - (int)binary.Length);
                    if (data.Length != size) throw new InvalidDataException("glTF のバッファ長が一致しません。");
                    offsets[i] = Append(data, 0, size);
                }
            }
            foreach (var view in views)
            {
                int index = (int)view["buffer"], offset = (int?)view["byteOffset"] ?? 0, size = (int)view["byteLength"];
                if ((uint)index >= buffers.Count || offset < 0 || size <= 0 || offset + (long)size > (int)buffers[index]["byteLength"])
                    throw new InvalidDataException("glTF のバッファ参照が範囲外です。");
                if (embedded) continue;
                view["buffer"] = 0;
                view["byteOffset"] = offsets[index] + offset;
            }
            if (embedded) return bytes;
            if (root["images"] is JArray images)
                foreach (JObject image in images)
                {
                    if (image["uri"] == null) continue;
                    var data = Resource(folder, (string)image["uri"], Limit - (int)binary.Length);
                    int offset = Append(data, 0, data.Length);
                    image.Remove("uri");
                    image["mimeType"] = data.AsSpan().StartsWith(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }) ? "image/png" :
                        data.AsSpan().StartsWith(new byte[] { 0xff, 0xd8, 0xff }) ? "image/jpeg" :
                        throw new InvalidDataException("glTF の画像には PNG または JPEG を使用してください。");
                    image["bufferView"] = views.Count;
                    views.Add(new JObject { ["buffer"] = 0, ["byteOffset"] = offset, ["byteLength"] = data.Length });
                }
            root["buffers"] = new JArray(new JObject { ["byteLength"] = binary.Length });
            using var output = new MemoryStream();
            AvaGlb.WriteHeader(output, root, Limit, binary.Length);
            if (output.Length + AvaGlb.Align4(binary.Length) > Limit) throw new InvalidDataException("glTF の合計サイズが上限を超えています。");
            binary.WriteTo(output);
            output.SetLength(AvaGlb.Align4(output.Length));
            return output.ToArray();
        }
    }
}
