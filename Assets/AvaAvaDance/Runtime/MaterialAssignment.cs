using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;

namespace AvaAvaDance
{
    public sealed partial class DanceApp
    {
        [Serializable]
        sealed class SceneMaterial
        {
            public string id, name, shaderGuid, imageName, imageHash;
            public Color color = Color.white;
            public float metallic, smoothness = .5f;
            [NonSerialized] public byte[] image;

            internal SceneMaterial Copy() => (SceneMaterial)MemberwiseClone();
        }

        const int MaxSceneMaterials = 512;
        const int MaterialImageLimit = 32 * 1024 * 1024;
        readonly Dictionary<string, (SceneMaterial data, Material material, Texture2D texture)> sceneMaterials = new();

        MotionTrack MaterialTrack(string owner) =>
            (MotionTrack)drawOrder.Find(a => a.id == owner)?.modelSwitch ?? props.Find(p => p.Data.id == owner)?.Track;

        IEnumerable<string> AssignedShaderGuids() => sceneMaterials.Values.Select(m => m.data.shaderGuid)
            .Concat(slotLooks.Values.Select(look => look.shaderGuid)).Where(id => !string.IsNullOrEmpty(id));

        static string ImageHash(byte[] bytes)
        {
            using var hash = System.Security.Cryptography.SHA256.Create();
            return Convert.ToBase64String(hash.ComputeHash(bytes));
        }

        static void CheckMaterialImage(string file, byte[] bytes)
        {
            string ext = Path.GetExtension(file)?.ToLowerInvariant();
            if (ext is not (".png" or ".jpg" or ".jpeg") || bytes.Length < 12 ||
                !(PreviewTextures.SupportedPng(bytes) || bytes[0] == 255 && bytes[1] == 216) ||
                !PreviewTextures.TryDimensions(new Import.UnityPackageReader.PackageAsset("", file, bytes, null), out _, out _))
                throw new InvalidDataException("PNG または JPEG 画像を選択してください。PNG は8192²、JPEG は4096²までです。");
        }

        static void ReadSceneMaterials(Project project, ProjectResourceReader resources)
        {
            var ids = new HashSet<string>();
            var names = new HashSet<string>(StringComparer.Ordinal);
            if (project.materials == null || project.materials.Length > MaxSceneMaterials)
                throw new InvalidDataException("マテリアル一覧が不正です。");
            foreach (var item in project.materials)
            {
                if (item == null || !Guid.TryParseExact(item.id, "N", out _) || !ids.Add(item.id) ||
                    !string.IsNullOrEmpty(item.shaderGuid) && !Guid.TryParseExact(item.shaderGuid, "N", out _) ||
                    string.IsNullOrWhiteSpace(item.name) || item.name.Length > 80 || !names.Add(item.name) ||
                    !(item.metallic >= 0 && item.metallic <= 1 && item.smoothness >= 0 && item.smoothness <= 1) ||
                    !(item.color.r >= 0 && item.color.r <= 1 && item.color.g >= 0 && item.color.g <= 1 &&
                      item.color.b >= 0 && item.color.b <= 1 && item.color.a == 1))
                    throw new InvalidDataException("マテリアルの設定が不正です。");
                if (string.IsNullOrEmpty(item.imageHash)) continue;
                item.image = resources.Read("material/" + item.id, MaterialImageLimit);
                CheckMaterialImage(item.imageName, item.image);
                if (ImageHash(item.image) != item.imageHash) throw new InvalidDataException("マテリアル画像が破損しています。");
            }
        }

        readonly struct MaterialProperties
        {
            internal readonly string Color, Map, Metallic, Smoothness;

            internal MaterialProperties(Shader shader)
            {
                string Main(ShaderPropertyType type, ShaderPropertyFlags flag, params string[] names)
                {
                    string fallback = null;
                    int priority = names.Length;
                    for (int i = 0; i < shader.GetPropertyCount(); i++)
                    {
                        if (shader.GetPropertyType(i) != type || type == ShaderPropertyType.Texture &&
                            shader.GetPropertyTextureDimension(i) != TextureDimension.Tex2D) continue;
                        string key = shader.GetPropertyName(i);
                        if ((shader.GetPropertyFlags(i) & flag) != 0) return key;
                        int rank = Array.IndexOf(names, key);
                        if (rank < 0 || rank >= priority) continue;
                        fallback = key;
                        priority = rank;
                    }
                    return fallback;
                }
                string Scalar(string name)
                {
                    int index = shader.FindPropertyIndex(name);
                    return index >= 0 && shader.GetPropertyType(index) is ShaderPropertyType.Float or ShaderPropertyType.Range ? name : null;
                }
                Color = Main(ShaderPropertyType.Color, ShaderPropertyFlags.MainColor, "_Color", "_BaseColor", "_ColorFactor");
                Map = Main(ShaderPropertyType.Texture, ShaderPropertyFlags.MainTexture, "_MainTex", "_BaseMap", "_BaseColorTexture");
                Metallic = Scalar("_Metallic");
                Smoothness = Scalar("_Glossiness") ?? Scalar("_Smoothness");
            }

            internal void Transfer(Material source, Material target, MaterialProperties from)
            {
                target.CopyMatchingPropertiesFromMaterial(source);
                if (Color != null && from.Color != null && Color != from.Color)
                    target.SetColor(Color, source.GetColor(from.Color));
                if (Map != null && from.Map != null && Map != from.Map)
                {
                    target.SetTexture(Map, source.GetTexture(from.Map));
                    target.SetTextureScale(Map, source.GetTextureScale(from.Map));
                    target.SetTextureOffset(Map, source.GetTextureOffset(from.Map));
                }
                if (Smoothness != null && from.Smoothness != null && Smoothness != from.Smoothness)
                    target.SetFloat(Smoothness, source.GetFloat(from.Smoothness));
            }
        }

        Shader ImportedShader(string guid)
        {
            if (string.IsNullOrEmpty(guid)) return null;
            var shader = shaderLibrary.Resolve(guid);
            return shader != null && shader.isSupported ? shader : null;
        }

        void SetSceneMaterial(string id, SceneMaterial data)
        {
            Material next = null;
            Texture2D texture = null;
            if (data != null)
            {
                var shader = ImportedShader(data.shaderGuid) ?? Shader.Find("Standard");
                if (shader == null) throw new InvalidOperationException("Standard シェーダーが見つかりません。");
                next = new Material(shader) { name = data.name };
                try
                {
                    var fields = new MaterialProperties(shader);
                    if (fields.Color != null) next.SetColor(fields.Color, data.color);
                    if (fields.Metallic != null) next.SetFloat(fields.Metallic, data.metallic);
                    if (fields.Smoothness != null) next.SetFloat(fields.Smoothness, data.smoothness);
                    if (fields.Map != null && data.image != null)
                    {
                        texture = AccessoryTexture(data.imageName, data.image);
                        next.SetTexture(fields.Map, texture);
                    }
                }
                catch { Destroy(texture); Destroy(next); throw; }
            }
            if (sceneMaterials.Remove(id, out var previous))
            {
                if (previous.texture != null) Destroy(previous.texture);
                Destroy(previous.material);
            }
            if (next != null) sceneMaterials.Add(id, (data, next, texture));
            boundLookRevision = materialInspectorRevision = -1;
        }

        void ClearSceneMaterials()
        {
            foreach (var id in sceneMaterials.Keys.ToArray()) SetSceneMaterial(id, null);
        }

        Material OriginalMaterial(Renderer renderer, int index)
        {
            foreach (var owner in drawOrder)
                if (owner.originals.TryGetValue(renderer, out var originals)) return originals[index];
            return renderer.sharedMaterials[index];
        }

        void ApplyAssignedOpacity(RenderLook slot, Material copy)
        {
            string key = slot.Properties.Color;
            if (key == null) return;
            var color = copy.GetColor(key);
            if (slot.Source != null)
            {
                int index = Array.IndexOf(slot.Source.Materials, slot.Assigned);
                if (index >= 0) color.a = slot.Source.Colors[index].a;
            }
            color.a *= slot.Avatar ? viewOptions.translucent ? .5f : 1f : slot.Target.Track.Current.Opacity;
            copy.SetColor(key, color);
            if (!copy.HasProperty("_SrcBlend") || !copy.HasProperty("_DstBlend") || !copy.HasProperty("_ZWrite")) return;
            bool fade = color.a < .999f;
            if (!fade && slot.Source == null) return;
            copy.SetInt("_SrcBlend", (int)(fade ? BlendMode.SrcAlpha : BlendMode.One));
            copy.SetInt("_DstBlend", (int)(fade ? BlendMode.OneMinusSrcAlpha : BlendMode.Zero));
            copy.SetInt("_ZWrite", fade ? 0 : 1);
            if (fade) copy.EnableKeyword("_ALPHABLEND_ON");
            else copy.DisableKeyword("_ALPHABLEND_ON");
            copy.renderQueue = (int)(fade ? RenderQueue.Transparent : RenderQueue.Geometry);
        }

        static SlotLook Assign(SlotLook previous, string id, string source)
        {
            var next = previous?.Copy() ?? new SlotLook { slot = id };
            if (source != null && source == next.assignment) return next;
            next.changed &= ~(LookProperty.ShaderOverride | LookProperty.BaseColor);
            next.shaderGuid = null;
            next.assignment = source == id ? null : source;
            if (string.IsNullOrEmpty(next.assignment)) next.changed &= ~LookProperty.Assignment;
            else next.changed |= LookProperty.Assignment;
            return next;
        }

        void ChangeAssignment(MotionTrack track, string[] targets, string source, SceneMaterial create = null)
        {
            if (targets.Length == 0 || exporting || importing) return;
            var before = targets.Select(id => slotLooks.GetValueOrDefault(id)).ToArray();
            var after = targets.Select((id, i) => Assign(before[i], id, source)).ToArray();
            if (create == null && after.Select((look, i) => look.assignment == before[i]?.assignment &&
                look.changed == (before[i]?.changed ?? LookProperty.None)).All(same => same)) return;
            int count = slotLooks.Count - before.Count(item => item != null) + after.Count(item => item.changed != LookProperty.None);
            if (count > MaxSlotLooks ||
                targets.Any(id => id.Length > MaxLookIdLength) || source?.Length > MaxLookIdLength)
                throw new InvalidDataException("マテリアル割り当ての上限を超えています。");
            void Apply(MotionTrack _, bool forward)
            {
                if (create != null) SetSceneMaterial(source, forward ? create : null);
                for (int i = 0; i < targets.Length; i++)
                    SetSlotLook(targets[i], forward ? after[i] : before[i]);
            }
            StopPlayback();
            Apply(track, true);
            PushOperation(track, Apply);
            SyncMaterialInspector();
        }
    }
}
