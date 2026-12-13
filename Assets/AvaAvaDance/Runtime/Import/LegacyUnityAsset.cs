using System;
using System.Buffers.Binary;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using AssetsTools.NET;
using AssetsTools.NET.Extra;
using Field = AssetsTools.NET.AssetTypeValueField;

namespace AvaAvaDance.Import
{
    /// <summary>Projects editor binary prefab and material type trees onto the same inert fields as the text importers.</summary>
    internal static class LegacyUnityAsset
    {
        internal static byte[] Decode(string path, byte[] data)
        {
            if (data == null || data.Length < 20 || data[0] != 0 ||
                !(path.EndsWith(".mat", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".prefab", StringComparison.OrdinalIgnoreCase)))
                return data;
            int version = BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(8));
            if (version < 13 || version > 22) return data;
            if (data.Length > 16 * 1024 * 1024 || (version == 22
                ? data.Length < 48 || BinaryPrimitives.ReadInt64BigEndian(data.AsSpan(24)) != data.Length
                : BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(4)) != data.Length))
                throw new InvalidDataException("Unity バイナリアセットのサイズが不正です。 " + path);
            var manager = new AssetsManager();
            try
            {
                using var input = new MemoryStream(data, false);
                var file = manager.LoadAssetsFile(input, "package.asset", false, null);
                if (!file.file.Metadata.TypeTreeEnabled || file.file.AssetInfos.Count > 65536)
                    throw new InvalidDataException("Unity バイナリアセットの型情報を読み取れません。 " + path);
                string Reference(Field pointer)
                {
                    int index = pointer["m_FileID"].AsInt;
                    long id = pointer["m_PathID"].AsLong;
                    if (index == 0) return $"{{fileID: {id}}}";
                    var externals = file.file.Metadata.Externals;
                    if (index < 1 || index > externals.Count) throw new InvalidDataException("Invalid Unity external reference.");
                    return $"{{fileID: {id}, guid: {externals[index - 1].Guid}, type: 3}}";
                }
                var text = new StringBuilder("%YAML 1.1\n%TAG !u! tag:unity3d.com,2011:\n");
                foreach (var info in file.file.AssetInfos)
                {
                    if (info.TypeId is not (1 or 4 or 21 or 23 or 33 or 137)) continue;
                    var obj = manager.GetBaseField(file, info);
                    text.AppendLine($"--- !u!{info.TypeId} &{info.PathId}");
                    text.AppendLine(obj.TypeName + ":");
                    if (!obj["m_Name"].IsDummy) text.AppendLine("  m_Name: " + Quote(obj["m_Name"].AsString));
                    foreach (string key in new[] { "m_GameObject", "m_Father", "m_Mesh", "m_RootBone", "m_Shader" })
                        if (!obj[key].IsDummy) text.AppendLine($"  {key}: {Reference(obj[key])}");
                    foreach (string key in new[] { "m_IsActive", "m_Enabled", "m_ReceiveShadows", "m_CastShadows", "m_CustomRenderQueue" })
                        if (!obj[key].IsDummy) text.AppendLine($"  {key}: {obj[key].AsInt}");
                    foreach (string key in new[] { "m_LocalPosition", "m_LocalRotation", "m_LocalScale" })
                        if (!obj[key].IsDummy) text.AppendLine($"  {key}: {Vector(obj[key])}");
                    foreach (string key in new[] { "m_Materials", "m_Bones", "m_Children" })
                    {
                        if (obj[key].IsDummy) continue;
                        var entries = obj[key]["Array"].Children;
                        text.AppendLine($"  {key}:" + (entries.Count == 0 ? " []" : ""));
                        foreach (var entry in entries) text.AppendLine("  - " + Reference(entry));
                    }
                    if (info.TypeId == 21) WriteMaterial(text, obj, Reference);
                    if (text.Length > 16 * 1024 * 1024) throw new InvalidDataException("Legacy Unity asset is too large.");
                }
                return Encoding.UTF8.GetBytes(text.ToString());
            }
            finally { manager.UnloadAll(); }
        }

        private static string Quote(string value)
        {
            if (value.Any(char.IsControl)) throw new InvalidDataException("Invalid Unity name.");
            return "\"" + value.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
        }

        private static string Number(Field value) => value.AsFloat.ToString("R", CultureInfo.InvariantCulture);

        private static string Vector(Field value) =>
            "{" + string.Join(", ", value.Children.Select(v => v.FieldName + ": " + Number(v))) + "}";

        private static void WriteMaterial(StringBuilder text, Field obj, Func<Field, string> reference)
        {
            if (!obj["m_ShaderKeywords"].IsDummy)
                text.AppendLine("  m_ShaderKeywords: " + Quote(obj["m_ShaderKeywords"].AsString));
            foreach (string key in new[] { "m_ValidKeywords", "disabledShaderPasses" })
            {
                if (obj[key].IsDummy) continue;
                text.AppendLine($"  {key}:");
                foreach (var item in obj[key]["Array"].Children) text.AppendLine("  - " + Quote(item.AsString));
            }
            if (!obj["stringTagMap"].IsDummy)
            {
                text.AppendLine("  stringTagMap:");
                foreach (var tag in obj["stringTagMap"]["Array"].Children)
                    text.AppendLine($"    {Quote(tag["first"].AsString)}: {Quote(tag["second"].AsString)}");
            }
            text.AppendLine("  m_SavedProperties:");
            var properties = obj["m_SavedProperties"];
            foreach (string key in new[] { "m_TexEnvs", "m_Colors", "m_Floats", "m_Ints" })
            {
                if (properties[key].IsDummy) continue;
                text.AppendLine($"    {key}:");
                foreach (var pair in properties[key]["Array"].Children)
                {
                    text.Append("    - " + Quote(pair["first"].AsString) + ":");
                    var value = pair["second"];
                    switch (key)
                    {
                        case "m_TexEnvs":
                            text.AppendLine();
                            text.AppendLine("        m_Texture: " + reference(value["m_Texture"]));
                            text.AppendLine("        m_Scale: " + Vector(value["m_Scale"]));
                            text.AppendLine("        m_Offset: " + Vector(value["m_Offset"]));
                            break;
                        case "m_Floats": text.AppendLine(" " + Number(value)); break;
                        case "m_Ints": text.AppendLine(" " + value.AsInt); break;
                        case "m_Colors": text.AppendLine(" " + Vector(value)); break;
                    }
                }
            }
        }
    }
}
