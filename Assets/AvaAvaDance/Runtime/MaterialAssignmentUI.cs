using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AvaAvaDance.Bindings;
using UnityEngine;

namespace AvaAvaDance
{
    public sealed partial class DanceApp
    {
        List<(string id, string label, Material material)> MaterialSources()
        {
            var result = new List<(string id, string label, Material material)>();
            foreach (var item in sceneMaterials.Values.OrderBy(m => m.data.name, StringComparer.Ordinal))
                result.Add((item.data.id, item.data.name, item.material));
            var slots = EnumerateMaterials().ToList();
            var labels = MaterialChoices(slots);
            for (int i = 0; i < slots.Count; i++)
                result.Add((slots[i].slot.Id, labels[i], OriginalMaterial(slots[i].renderer, slots[i].index)));
            var used = new HashSet<string>(StringComparer.Ordinal) { SceneLabel("元のマテリアル", "Original material") };
            for (int i = 0; i < result.Count; i++)
            {
                var item = result[i];
                result[i] = (item.id, UniqueMaterialLabel(used, item.label), item.material);
            }
            return result;
        }

        void FocusMaterial(string id)
        {
            SelectInspector(InspectorTab.Materials);
            int index = inspectorSlots.FindIndex(item => item.slot.Id == id);
            if (index >= 0) materialChoice.index = index;
        }

        void AddMaterialContext(DesktopContext menu, Renderer renderer, int index)
        {
            var hit = EnumerateMaterials(includeEmpty: true).FirstOrDefault(item => item.renderer == renderer && item.index == index);
            if (hit.slot == null) return;
            var track = MaterialTrack(hit.slot.ActorId);
            if (track == null) return;
            AddAssignmentMenu(menu, track, new[] { hit.slot.Id });
            menu.Item(SceneLabel("マテリアルの属性…", "Material Attributes…"), () => FocusMaterial(hit.slot.Id));
            menu.Separator();
        }

        void AddObjectMaterialContext(DesktopContext menu, MotionTrack track)
        {
            string owner = drawOrder.Find(a => a.modelSwitch == track)?.id ?? props.Find(p => p.Track == track)?.Data.id;
            if (owner == null) return;
            var ids = EnumerateMaterials(includeEmpty: true).Where(item => item.slot.ActorId == owner).Select(item => item.slot.Id).ToArray();
            if (ids.Length > 0)
                menu.Group(SceneLabel("全スロットのマテリアル", "All material slots"), () => AddAssignmentMenu(menu, track, ids));
        }

        void AddAssignmentMenu(DesktopContext menu, MotionTrack track, string[] ids)
        {
            var sources = MaterialSources();
            menu.Item(SceneLabel("新規マテリアルの割り当て…", "Assign New Material…"), () => EditSceneMaterial(track, ids));
            if (ids.Length == 1) sources.RemoveAll(item => item.id == ids[0]);
            if (sources.Count > 0) menu.Group(SceneLabel("既存のマテリアルの割り当て", "Assign Existing Material"), () =>
            {
                foreach (var item in sources)
                {
                    menu.Item(item.label, () => AssignFromUI(track, ids, item.id), true,
                        ids.All(id => slotLooks.TryGetValue(id, out var look) && look.assignment == item.id));
                }
            });
            menu.Item(SceneLabel("元のマテリアルに戻す", "Restore Original Material"), () => AssignFromUI(track, ids, null),
                ids.Any(id => slotLooks.TryGetValue(id, out var look) && look.Has(LookProperty.Assignment | LookProperty.ShaderOverride | LookProperty.BaseColor)));
        }

        void AssignFromUI(MotionTrack track, string[] targets, string source)
        {
            try
            {
                ChangeAssignment(track, targets, source);
                FocusMaterial(targets[0]);
            }
            catch (Exception ex) { ReportActionError("マテリアルの変更失敗: ", ex); }
        }

        Material BuildAssignmentFields(MotionTrack track, string id, Material original)
        {
            var sources = MaterialSources();
            sources.RemoveAll(item => item.id == id);
            sources.Insert(0, (null, SceneLabel("元のマテリアル", "Original material"), original));
            slotLooks.TryGetValue(id, out var current);
            int selected = Math.Max(0, sources.FindIndex(item => item.id == current?.assignment));
            var field = new DropdownField(SceneLabel("割り当て", "Assignment"), sources.Select(item => item.label).ToList(), selected)
                { name = "material-assignment", authoredChoiceStart = 0 };
            materialFields.Add(field);
            var doc = documentGeneration;
            var targets = new[] { id };
            field.RegisterValueChangedCallback(_ => {
                if (doc == documentGeneration && inspectorSlotId == id && field.index >= 0)
                    AssignFromUI(track, targets, sources[field.index].id);
            });
            Action(materialFields, SceneLabel("新規マテリアルの割り当て…", "Assign New Material…"), true,
                () => EditSceneMaterial(track, targets)).name = "material-new";
            if (selected > 0 && sceneMaterials.TryGetValue(sources[selected].id, out var shared))
                Action(materialFields, SceneLabel("マテリアルを編集…", "Edit Material…"), true,
                    () => EditSceneMaterial(track, targets, shared.data)).name = "material-edit";
            if (selected > 0 || current?.Has(LookProperty.BaseColor | LookProperty.ShaderOverride) == true)
            {
                Action(materialFields, SceneLabel("元のマテリアルに戻す", "Restore Original Material"), true,
                    () => AssignFromUI(track, targets, null)).name = "material-restore";
            }
            return sources[selected].material;
        }

        DropdownField ShaderChoice(string name, string guid, string original, Action<string> changed)
        {
            var options = new List<(string id, string label)> { (null, original) };
            var labels = new HashSet<string>(StringComparer.Ordinal) { original };
            foreach (var entry in shaderLibrary.MaterialShaders())
            {
                string label = entry.name;
                if (!labels.Add(label)) label += " · " + entry.guid;
                options.Add((entry.guid, label));
            }
            int index = string.IsNullOrEmpty(guid) ? 0 : options.FindIndex(o => string.Equals(o.id, guid, StringComparison.OrdinalIgnoreCase));
            if (index < 0)
            {
                index = options.Count;
                options.Add((guid, SceneLabel("未導入", "Unavailable") + " · " + guid));
            }
            var choice = new DropdownField(SceneLabel("シェーダー", "Shader"), options.Select(o => o.label).ToList(), index)
                { name = name, authoredChoiceStart = 0 };
            choice.SetEnabled(options.Count > 1);
            choice.RegisterValueChangedCallback(_ => {
                if (choice.index >= 0) changed(options[choice.index].id);
            });
            return choice;
        }

        void EditSceneMaterial(MotionTrack track, string[] targets, SceneMaterial previous = null)
        {
            bool creating = previous == null;
            var item = previous?.Copy() ?? new SceneMaterial { id = Guid.NewGuid().ToString("N") };
            if (creating)
            {
                int n = 1;
                do item.name = "Material" + n++;
                while (sceneMaterials.Values.Any(m => m.data.name == item.name));
            }
            ShowDialog(creating ? SceneLabel("新規マテリアルの割り当て", "Assign New Material") :
                SceneLabel("マテリアルを編集", "Edit Material"), out var body);
            int count = creating ? targets.Length : slotLooks.Values.Count(look => look.assignment == item.id);
            body.Add(new Label(SceneLabel($"{count} スロットに適用", $"Applies to {count} slots")));
            var name = new TextField(SceneLabel("名前", "Name")) { name = "material-name", maxLength = 80, value = item.name };
            body.Add(name);
            var shader = ShaderChoice("material-new-shader", item.shaderGuid, "Standard", id => item.shaderGuid = id);
            body.Add(shader);
            var hint = new Label();
            hint.style.whiteSpace = WhiteSpace.Normal;
            body.Add(hint);
            var color = new TextField(SceneLabel("基本色", "Base color")) { name = "material-color", maxLength = 7, value = "#" + ColorUtility.ToHtmlStringRGB(item.color), tooltip = "#RRGGBB" };
            var row = Box(body, "", "row");
            var chip = new Label();
            chip.style.width = 24; chip.style.minWidth = 24;
            chip.style.BackgroundColor = color.value;
            color.style.flexGrow = 1;
            color.RegisterValueChangedCallback(e => {
                if (ColorUtility.TryParseHtmlString(e.newValue, out var rgb)) chip.style.BackgroundColor = "#" + ColorUtility.ToHtmlStringRGB(rgb);
            });
            row.Add(chip); row.Add(color);
            var metallic = new Slider(SceneLabel("金属感", "Metallic"), 0, 1) { name = "material-metallic", value = item.metallic, showInputField = true };
            var gloss = new Slider(SceneLabel("滑らかさ", "Smoothness"), 0, 1) { name = "material-smoothness", value = item.smoothness, showInputField = true };
            body.Add(metallic); body.Add(gloss);
            var image = new Label { authoredText = true };
            body.Add(image);
            var message = new Label();
            message.style.whiteSpace = WhiteSpace.Normal;
            var buttons = Box(body, "", "row");
            Button remove = null;
            var choose = Action(buttons, SceneLabel("画像を選択…", "Choose image…"), true, () => {
                try
                {
                    var path = Import.PackageFileDialog.Open(SceneLabel("ベースカラー画像", "Base color image"), "png;jpg;jpeg");
                    if (string.IsNullOrEmpty(path)) return;
                    var bytes = Ava.Extensions.BoundedFile.Read(path, MaterialImageLimit);
                    CheckMaterialImage(path, bytes);
                    item.imageName = Path.GetFileName(path);
                    item.image = bytes;
                    item.imageHash = ImageHash(bytes);
                    RefreshImage();
                }
                catch (Exception ex) { message.text = ex.Message; }
            });
            choose.name = "material-image";
            remove = Action(buttons, SceneLabel("画像を外す", "Remove image"), true, () => {
                item.imageName = item.imageHash = null;
                item.image = null;
                RefreshImage();
            });
            void RefreshImage()
            {
                image.text = item.image == null ? SceneLabel("画像なし", "No image") : item.imageName;
                remove.SetEnabled(item.image != null);
                message.text = "";
            }
            void RefreshFields()
            {
                var selected = ImportedShader(item.shaderGuid);
                var properties = new MaterialProperties(selected ?? Shader.Find("Standard"));
                color.SetEnabled(properties.Color != null);
                metallic.SetEnabled(properties.Metallic != null);
                gloss.SetEnabled(properties.Smoothness != null);
                choose.SetEnabled(properties.Map != null);
                hint.text = !shader.enabledSelf ? SceneLabel("シェーダーを取り込むと、ここで選べます。", "Import shaders to select them here.") :
                    selected == null && !string.IsNullOrEmpty(item.shaderGuid)
                        ? SceneLabel("未導入のため Standard で表示します。", "Shader unavailable. Using Standard.")
                        : SceneLabel("シェーダーが対応する項目を編集できます。", "Only supported properties are editable.");
                RefreshImage();
            }
            shader.RegisterValueChangedCallback(_ => RefreshFields());
            RefreshFields();
            body.Add(message);
            var actions = Box(body, "", "row");
            Action(actions, creating ? SceneLabel("割り当て", "Assign") : SceneLabel("適用", "Apply"), true, () => {
                item.name = name.value.Trim();
                if (creating && sceneMaterials.Count >= MaxSceneMaterials) { message.text = "マテリアル数の上限です。"; return; }
                if (item.name.Length == 0 || sceneMaterials.Values.Any(m => m.data.id != item.id && m.data.name == item.name))
                { message.text = SceneLabel("重複しない名前を入力してください。", "Enter a unique name."); return; }
                if (color.enabledSelf && (color.value.Length != 7 || color.value[0] != '#' || !ColorUtility.TryParseHtmlString(color.value, out item.color)))
                { message.text = SceneLabel("基本色を #RRGGBB で入力してください。", "Enter the base color as #RRGGBB."); return; }
                item.metallic = metallic.value; item.smoothness = gloss.value;
                try
                {
                    if (creating) ChangeAssignment(track, targets, item.id, item);
                    else
                    {
                        SetSceneMaterial(item.id, item);
                        PushOperation(cameraTrack, (_, forward) => SetSceneMaterial(item.id, forward ? item : previous));
                    }
                    CloseDialog();
                    FocusMaterial(targets[0]);
                }
                catch (Exception ex) { message.text = ex.Message; }
            }).name = "material-apply";
            Action(actions, SceneLabel("キャンセル", "Cancel"), true, CloseDialog);
        }
    }
}
