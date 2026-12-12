using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Ava.Extensions;
using UnityEngine;
using UnityEngine.Rendering;

namespace AvaAvaDance
{
    public sealed partial class DanceApp
    {
        [Flags] enum LookProperty { None = 0, OutlineWidth = 1, OutlineColor = 2, Emission = 4, Shade = 8 }

        [Serializable] sealed class SlotLook
        {
            public string slot;
            public LookProperty changed;
            public float width, emission;
            public Color outline, shade;
            internal SlotLook Copy() => (SlotLook)MemberwiseClone();
            internal bool Has(LookProperty property) => (changed & property) != 0;
        }

        sealed class RenderLook
        {
            internal int Index;
            internal SlotLook Look;
            internal bool Avatar;
            internal Material Copy;
            internal Shader SourceShader, PreviewShader;
        }

        readonly Dictionary<string, SlotLook> slotLooks = new(StringComparer.Ordinal);
        readonly Dictionary<Renderer, List<RenderLook>> renderLooks = new();
        readonly Dictionary<Renderer, Material[]> sourceLookSlots = new();
        long boundLookRevision = -1;
        bool boundGlobalOutline;
        bool GlobalOutline => viewOptions.edgeWidth >= 0 || viewOptions.customEdgeColor;
        const int MaxSlotLooks = 16384;
        const int MaxLookIdLength = 4096;

        static void ValidateMaterialLooks(SlotLook[] looks)
        {
            if (looks == null) return;
            bool ColorOK(Color c) => float.IsFinite(c.r) && float.IsFinite(c.g) && float.IsFinite(c.b) && float.IsFinite(c.a) &&
                c.r >= 0 && c.r <= 1 && c.g >= 0 && c.g <= 1 && c.b >= 0 && c.b <= 1 && c.a >= 0 && c.a <= 1;
            var seen = new HashSet<string>(StringComparer.Ordinal);
            if (looks.Length > MaxSlotLooks || looks.Any(l => l == null || string.IsNullOrEmpty(l.slot) || l.slot.Length > MaxLookIdLength ||
                !l.slot.Contains('/') || !seen.Add(l.slot) || (int)l.changed < 1 || (int)l.changed > 15 ||
                l.Has(LookProperty.OutlineWidth) && !(l.width >= 0 && l.width <= 100) ||
                l.Has(LookProperty.Emission) && !(l.emission >= 0 && l.emission <= 100) ||
                l.Has(LookProperty.OutlineColor) && !ColorOK(l.outline) || l.Has(LookProperty.Shade) && !ColorOK(l.shade)))
                throw new InvalidDataException("材質の撮影設定が不正です。");
        }

        SlotLook[] CaptureMaterialLooks()
        {
            if (slotLooks.Count == 0) return Array.Empty<SlotLook>();
            var ids = drawOrder.Select(a => a.id).Concat(props.Select(p => p.Data.id)).ToHashSet();
            return slotLooks.Values.Where(s => ids.Contains(s.slot.Substring(0,s.slot.IndexOf('/'))))
                .OrderBy(s => s.slot,StringComparer.Ordinal).ToArray();
        }

        void RestoreMaterialLooks(SlotLook[] values)
        {
            ClearRenderLooks();
            slotLooks.Clear();
            if (values != null) foreach (var value in values) slotLooks.Add(value.slot, value);
            boundLookRevision = -1;
            materialInspectorRevision = -1;
        }

        void SetSlotLook(string id, SlotLook look)
        {
            if (look == null || look.changed == LookProperty.None) slotLooks.Remove(id);
            else slotLooks[id] = look;
            boundLookRevision = -1;
            materialInspectorRevision = -1;
        }

        void RemoveOwnerLooks(string owner)
        {
            if (slotLooks.Count == 0) return;
            string prefix = owner + "/";
            foreach (string id in slotLooks.Keys.Where(s => s.StartsWith(prefix, StringComparison.Ordinal)).ToArray())
                slotLooks.Remove(id);
        }

        static string ShaderLookProperty(Material m, LookProperty p)
        {
            if (m == null || m.shader == null) return null;
            if ((p == LookProperty.OutlineWidth || p == LookProperty.OutlineColor) &&
                m.HasProperty("_OutlineWidthMode") && m.GetInt("_OutlineWidthMode") == 0) return null;
            if (p == LookProperty.Shade && m.HasProperty("_UseShadow") && m.GetFloat("_UseShadow") == 0) return null;
            string key = p switch {
                LookProperty.OutlineWidth => "_OutlineWidth",
                LookProperty.OutlineColor => "_OutlineColor",
                LookProperty.Emission => "_EmissionColor",
                LookProperty.Shade => m.HasProperty("_ShadeColor") ? "_ShadeColor" : "_ShadowColor",
                _ => null
            };
            if (key == null) return null;
            int index = m.shader.FindPropertyIndex(key);
            if (index < 0) return null;
            var type = m.shader.GetPropertyType(index);
            if (p == LookProperty.OutlineWidth)
                return type == ShaderPropertyType.Float || type == ShaderPropertyType.Range ? key : null;
            return type == ShaderPropertyType.Color ? key : null;
        }

        static Vector2 WidthLimits(Material m, string key)
        {
            int index = m.shader.FindPropertyIndex(key);
            if (m.shader.GetPropertyType(index) != ShaderPropertyType.Range) return new Vector2(0, 100);
            var limits = m.shader.GetPropertyRangeLimits(index);
            return new Vector2(Mathf.Clamp(limits.x, 0, 100), Mathf.Clamp(limits.y, 0, 100));
        }

        static void ApplyLook(Material m, SlotLook look)
        {
            if (look == null) return;
            if (look.Has(LookProperty.OutlineWidth) && ShaderLookProperty(m, LookProperty.OutlineWidth) is string width) {
                var limits = WidthLimits(m, width);
                m.SetFloat(width, Mathf.Clamp(look.width, limits.x, limits.y));
            }
            if (look.Has(LookProperty.OutlineColor) && ShaderLookProperty(m, LookProperty.OutlineColor) is string outline)
                m.SetColor(outline, look.outline);
            if (look.Has(LookProperty.Shade) && ShaderLookProperty(m, LookProperty.Shade) is string shade)
                m.SetColor(shade, look.shade);
            if (look.Has(LookProperty.Emission) && ShaderLookProperty(m, LookProperty.Emission) is string emission) {
                var source = m.GetColor(emission);
                float highest = source.maxColorComponent;
                var color = (highest > 0 ? source / highest : Color.white) * look.emission;
                color.a = source.a;
                m.SetColor(emission, color);
                if (m.HasProperty("_UseEmission")) m.SetFloat("_UseEmission", look.emission > 0 ? 1 : 0);
                if (m.shader.keywordSpace.FindKeyword("_EMISSION").isValid) {
                    if (look.emission > 0) m.EnableKeyword("_EMISSION");
                    else m.DisableKeyword("_EMISSION");
                }
            }
        }

        void RestoreRenderLooks()
        {
            foreach (var entry in sourceLookSlots)
                if (entry.Key != null) entry.Key.sharedMaterials = entry.Value;
            sourceLookSlots.Clear();
        }

        void ClearRenderLooks()
        {
            RestoreRenderLooks();
            foreach (var group in renderLooks.Values)
                foreach (var entry in group)
                    if (entry.Copy != null) { accessoryMaterials.Remove(entry.Copy); Destroy(entry.Copy); }
            renderLooks.Clear();
        }

        void BindRenderLooks()
        {
            ClearRenderLooks();
            boundLookRevision = sourceRevision;
            boundGlobalOutline = GlobalOutline;
            if (!boundGlobalOutline && slotLooks.Count == 0) return;
            var actors = drawOrder.Select(a => a.id).ToHashSet();
            foreach (var slot in EnumerateMaterials()) {
                bool avatar = actors.Contains(slot.slot.ActorId);
                bool custom = slotLooks.TryGetValue(slot.slot.Id, out var look);
                var source = slot.renderer.sharedMaterials[slot.index];
                if (!custom && !(avatar && boundGlobalOutline &&
                    (source.HasProperty("_OutlineWidth") || source.HasProperty("_OutlineColor")))) continue;
                if (!renderLooks.TryGetValue(slot.renderer, out var group)) renderLooks.Add(slot.renderer, group = new());
                group.Add(new RenderLook { Index = slot.index, Look = look, Avatar = avatar });
            }
        }

        void PrepareRenderLooks()
        {
            if (boundLookRevision != sourceRevision || boundGlobalOutline != GlobalOutline) BindRenderLooks();
            foreach (var pair in renderLooks) {
                var renderer = pair.Key;
                if (renderer == null || !renderer.enabled || !renderer.gameObject.activeInHierarchy) continue;
                var sources = renderer.sharedMaterials;
                Material[] replacements = null;
                foreach (var slot in pair.Value) {
                    if (slot.Index >= sources.Length) continue;
                    var m = sources[slot.Index];
                    if (m == null) continue;
                    if (slot.Copy == null) slot.Copy = new Material(m) { hideFlags = HideFlags.DontSave };
                    var copy = slot.Copy;
                    if (slot.SourceShader != m.shader)
                    {
                        var preview = m.shader;
                        if (slot.Look?.Has(LookProperty.Emission) == true && ShaderLookProperty(m,LookProperty.Emission) != null &&
                            preview.keywordSpace.FindKeyword("_EMISSION").isValid)
                        {
                            var keys = new HashSet<string>(m.shaderKeywords,StringComparer.Ordinal);
                            if (slot.Look.emission > 0) keys.Add("_EMISSION");
                            else keys.Remove("_EMISSION");
                            preview = shaderLibrary.ForKeywords(m.shader,keys.ToArray());
                        }
                        slot.PreviewShader = preview;
                        slot.SourceShader = m.shader;
                    }
                    if (copy.shader != slot.PreviewShader) copy.shader = slot.PreviewShader;
                    copy.CopyPropertiesFromMaterial(m);
                    copy.name = m.name;
                    if (slot.Avatar && boundGlobalOutline) {
                        if (viewOptions.edgeWidth >= 0 && m.HasProperty("_OutlineWidth")) copy.SetFloat("_OutlineWidth", viewOptions.edgeWidth);
                        if (viewOptions.customEdgeColor && m.HasProperty("_OutlineColor")) copy.SetColor("_OutlineColor", viewOptions.edgeColor);
                    }
                    ApplyLook(copy, slot.Look);
                    if (accessoryMaterials.TryGetValue(m, out var surface)) {
                        if (slot.Look?.Has(LookProperty.Emission) == true && copy.HasProperty("_EmissionColor")) surface.emissive = copy.GetColor("_EmissionColor");
                        accessoryMaterials[copy] = surface;
                    }
                    replacements ??= (Material[])sources.Clone();
                    replacements[slot.Index] = copy;
                }
                if (replacements == null) continue;
                sourceLookSlots.Add(renderer, sources);
                renderer.sharedMaterials = replacements;
            }
        }
    }
}
