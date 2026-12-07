using System;
using System.Collections.Generic;
using System.Linq;
using AvaAvaDance.Bindings;
using Ava.Extensions;
using UnityEngine;

namespace AvaAvaDance
{
    public sealed partial class DanceApp
    {
        WorkspaceNode materialInspector, materialFields;
        DropdownField materialChoice;
        readonly List<(Renderer renderer, int index, MaterialSlot slot)> inspectorSlots = new();
        long materialInspectorDocument = -1, materialInspectorRevision = -1;
        string inspectorSlotId, materialOwnerId;
        int inspectorIndex = -1;
        (bool hidden, string shader) inspectorEffect;

        static List<string> MaterialChoices(IEnumerable<(Renderer renderer, int index, MaterialSlot slot)> entries)
        {
            var labels = new List<string>();
            var used = new HashSet<string>(StringComparer.Ordinal);
            foreach (var entry in entries) {
                string basis = $"{entry.slot.ActorName} / {entry.renderer.name} / {entry.slot.MaterialName} · {entry.slot.Subset+1}";
                string label = basis;
                for (int ordinal = 2; !used.Add(label); ordinal++) label = basis + " (" + ordinal + ")";
                labels.Add(label);
            }
            return labels;
        }

        (bool hidden, string shader) InspectorSurface()
        {
            if (inspectorIndex >= 0 && inspectorIndex < inspectorSlots.Count) {
                var slot = inspectorSlots[inspectorIndex].slot;
                foreach (var provider in surfaceProviders) {
                    if (!provider.HasBindings) continue;
                    var binding = provider.Resolve(slot);
                    if (binding == null) continue;
                    return (!binding.Visible, binding.Passes?.Length > 0 ? binding.ShaderName ?? provider.GetType().Name : null);
                }
            }
            return default;
        }

        void BuildMaterialInspector(WorkspaceNode page)
        {
            materialInspector = page;
            materialChoice = new DropdownField { name = "material-slot", label = "適用先", authoredChoiceStart = 0 };
            page.Add(materialChoice);
            materialFields = Box(page, "material-properties");
            materialChoice.RegisterValueChangedCallback(_ => {
                int index = materialChoice.index;
                if (index < 0 || index >= inspectorSlots.Count) return;
                inspectorIndex = index;
                inspectorSlotId = inspectorSlots[index].slot.Id;
                ShowMaterialFields();
            });
            page.schedule.Execute(SyncMaterialInspector).Every(250);
        }

        void SyncMaterialInspector()
        {
            if (materialInspector == null || inspectorCollapsed || inspectorTab != InspectorTab.Materials || importing || projectOperationActive) return;
            string ownerId = modelMode ? actor.id : props.Find(p => p.Track == selectedTrack)?.Data.id;
            if (materialInspectorDocument == documentGeneration && materialInspectorRevision == sourceRevision && materialOwnerId == ownerId) {
                if (InspectorSurface() != inspectorEffect) ShowMaterialFields();
                return;
            }
            bool ownerChanged = ownerId != null && materialOwnerId != ownerId;
            if (materialInspectorDocument != documentGeneration) inspectorSlotId = null;
            materialOwnerId = ownerId;
            materialInspectorDocument = documentGeneration;
            materialInspectorRevision = sourceRevision;
            inspectorSlots.Clear();
            inspectorSlots.AddRange(EnumerateMaterials());
            int index = ownerChanged ? -1 : inspectorSlots.FindIndex(e => e.slot.Id == inspectorSlotId);
            if (index < 0 && ownerId != null) index = inspectorSlots.FindIndex(e => e.slot.ActorId == ownerId);
            if (index < 0 && inspectorSlots.Count != 0) index = 0;
            materialChoice.choices = MaterialChoices(inspectorSlots);
            materialChoice.SetEnabled(index >= 0);
            materialChoice.SetValueWithoutNotify(index >= 0 ? materialChoice.choices[index] : null);
            inspectorIndex = index;
            inspectorSlotId = index >= 0 ? inspectorSlots[index].slot.Id : null;
            ShowMaterialFields();
        }

        void ShowMaterialFields()
        {
            materialFields.Clear();
            inspectorEffect = InspectorSurface();
            void LabelLine(string text, bool authored = false)
            {
                var label = new Label(text) { authoredText = authored };
                label.style.whiteSpace = WhiteSpace.Normal;
                materialFields.Add(label);
            }
            int index = inspectorIndex;
            if (index < 0) { LabelLine("モデルまたは小物を読み込んでください。"); return; }
            var entry = inspectorSlots[index];
            if (entry.renderer == null) return;
            var slots = entry.renderer.sharedMaterials;
            if (entry.index >= slots.Length || slots[entry.index] == null) return;
            var mat = slots[entry.index];
            var owner = drawOrder.Find(a => a.id == entry.slot.ActorId);
            MotionTrack track = (MotionTrack)owner?.modelSwitch ?? props.Find(p => p.Data.id == entry.slot.ActorId)?.Track;
            if (track == null) return;
            var original = owner != null && owner.originals.TryGetValue(entry.renderer, out var originals) &&
                entry.index < originals.Length ? originals[entry.index] : mat;
            string requested = owner?.missingShaders.FirstOrDefault(s => s.Material == original)?.Label;
            LabelLine(entry.renderer.name+" ["+(entry.index+1)+"]", true);
            if (inspectorEffect.hidden) { LabelLine("材質エフェクトで非表示"); return; }
            if (inspectorEffect.shader != null) {
                LabelLine("材質エフェクトで描画中");
                LabelLine(inspectorEffect.shader, true);
                return;
            }
            LabelLine(mat.shader.name, true);
            if (requested != null || mat.shader.name == "AvaAvaDance/Preview") {
                LabelLine("代替材質で表示中");
                if (!string.IsNullOrEmpty(requested)) LabelLine(requested, true);
            }
            if (owner != null && Dependencies(owner).Any())
                Action(materialFields, "不足の詳細", true, ShowMissingShaderMaterials);
            var id = entry.slot.Id;
            slotLooks.TryGetValue(id, out var current);
            var doc = documentGeneration;
            void Edit(LookProperty property, Action<SlotLook> set)
            {
                if (documentGeneration != doc || inspectorSlotId != id || exporting || importing ||
                    !sceneTracks.Contains(track) && !drawOrder.Any(a => a.modelSwitch == track)) return;
                slotLooks.TryGetValue(id, out var before);
                if (before == null && (slotLooks.Count >= MaxSlotLooks || id.Length > MaxLookIdLength)) {
                    status.text = "材質の撮影設定の上限に達しました。";
                    ShowMaterialFields();
                    return;
                }
                var after = before?.Copy() ?? new SlotLook { slot = id };
                if (set == null) after.changed &= ~property;
                else { after.changed |= property; set(after); }
                StopPlayback();
                SetSlotLook(id, after);
                PushOperation(track, (_,forward) => SetSlotLook(id, forward ? after : before));
                SyncMaterialInspector();
            }
            bool Has(LookProperty p) => current != null && current.Has(p);
            void Reset(LookProperty property)
            {
                var reset = Action(materialFields, "素材の値に戻す", true, () => Edit(property,null));
                reset.name = "material-reset-"+property;
                reset.SetEnabled(Has(property));
            }
            bool supported = false;
            void Number(LookProperty property, string label, float originalValue, float edited, Vector2 limits, Action<SlotLook,float> write)
            {
                supported = true;
                var field = new FloatField(label) { name = "material-"+property, isDelayed = true, formatString = "0.####" };
                field.tooltip = limits.x.ToString("0.####") + " – " + limits.y.ToString("0.####");
                float value = Has(property) ? edited : originalValue;
                field.SetValueWithoutNotify(value);
                materialFields.Add(field);
                field.RegisterValueChangedCallback(e => {
                    if (!(e.newValue >= limits.x && e.newValue <= limits.y)) { field.SetValueWithoutNotify(value); return; }
                    Edit(property, l => write(l, e.newValue));
                });
                Reset(property);
            }
            void ColorValue(LookProperty property, string label, Color originalColor, Color edited, Action<SlotLook,Color> write)
            {
                supported = true;
                var rgb = Has(property) ? edited : originalColor;
                string hex = "#"+ColorUtility.ToHtmlStringRGBA(rgb);
                var row = Box(materialFields, "", "row");
                var chip = new Label { tooltip = hex };
                chip.style.width = 14; chip.style.minWidth = 14;
                chip.style.BackgroundColor = "#"+ColorUtility.ToHtmlStringRGB(rgb);
                row.Add(chip);
                var field = new TextField(label) { name = "material-"+property, isDelayed = true, maxLength = 9, tooltip = "#RRGGBB / #RRGGBBAA" };
                field.SetValueWithoutNotify(hex);
                field.style.flexGrow = 1;
                row.Add(field);
                field.RegisterValueChangedCallback(e => {
                    string text = e.newValue.Trim();
                    if ((text.Length == 7 || text.Length == 9) && text[0] == '#' && ColorUtility.TryParseHtmlString(text,out var color)) {
                        if (text.Length == 7) color.a = Mathf.Clamp01(rgb.a);
                        Edit(property, l => write(l,color));
                    } else field.SetValueWithoutNotify(hex);
                });
                Reset(property);
            }
            if (ShaderLookProperty(mat,LookProperty.OutlineWidth) is string width)
                Number(LookProperty.OutlineWidth,"輪郭幅",mat.GetFloat(width),current?.width ?? 0,WidthLimits(mat,width),(l,v) => l.width = v);
            if (ShaderLookProperty(mat,LookProperty.OutlineColor) is string outline)
                ColorValue(LookProperty.OutlineColor,"輪郭色",mat.GetColor(outline),current?.outline ?? default,(l,v) => l.outline = v);
            if (ShaderLookProperty(mat,LookProperty.Emission) is string emission)
                Number(LookProperty.Emission,"材質の発光",mat.GetColor(emission).maxColorComponent,current?.emission ?? 0,new Vector2(0,100),(l,v) => l.emission = v);
            if (ShaderLookProperty(mat,LookProperty.Shade) is string shade)
                ColorValue(LookProperty.Shade,"トゥーンの影色",mat.GetColor(shade),current?.shade ?? default,(l,v) => l.shade = v);
            if (!supported) LabelLine("この材質で調整できる撮影項目はありません。");
        }
    }
}
