using System;
using System.Collections.Generic;
using AvaAvaDance.Bindings;
using AvaAvaDance.Import;
using UnityEngine;

namespace AvaAvaDance
{
    public sealed partial class DanceApp
    {
        void ShowPreferences(string initial = "interface")
        {
            ShowDialog("プリファレンス", out var body, scrollBody: false);
            body.AddToClassList("preferences-dialog");
            var split = Box(body, "preferences-split");
            var categories = Box(split, "preferences-categories");
            categories.Add(new Label("カテゴリ") { name = "preferences-category-title" });
            var scroll = new ScrollView { name = "preferences-scroll" };
            split.Add(scroll);

            var drafts = new Dictionary<string, (WorkspaceNode Page, Action Save)>();
            var sections = new Dictionary<string, (Button Button, Func<WorkspaceNode, Action> Build)>();
            Func<OutputPreset[]> readOutput = null;
            string active = null;

            void Select(string id)
            {
                if (active == id) return;
                if (active != null)
                {
                    sections[active].Button.RemoveFromClassList("selected");
                    drafts[active].Page.style.display = DisplayStyle.None;
                }

                active = id;
                var section = sections[id];
                section.Button.AddToClassList("selected");
                if (!drafts.TryGetValue(id, out var draft))
                {
                    var page = Box(scroll, "preferences-page-" + id, "preferences-page");
                    draft = (page, section.Build(page));
                    drafts.Add(id, draft);
                }
                draft.Page.style.display = DisplayStyle.Flex;
                scroll.scrollOffset = Vector2.zero;
            }

            void AddCategory(string id, string title, Func<WorkspaceNode, Action> build)
            {
                var button = Action(categories, title, true, () => Select(id));
                button.name = "preferences-category-" + id;
                sections.Add(id, (button, build));
            }

            AddCategory("interface", "インターフェース", BuildTransportPreferences);
            AddCategory("units", "単位", BuildUnitPreferences);
            AddCategory("animation", "アニメーション", BuildCurvePreferences);
            AddCategory("files", "ファイル/プロジェクト", BuildFilePreferences);
            AddCategory("output", "出力", page =>
            {
                page.Add(new Label("出力プリセット") { name = "preferences-section-title" });
                readOutput = BuildOutputPresetPreferences(page, movie);
                return null;
            });
            if (NativeDesktopActive)
                AddCategory("integrations", "外部連携", BuildMcpPreferences);
            AddCategory("advanced", "詳細設定", BuildInferencePreferences);
            Select(initial);

            var footer = Box(body, "preferences-actions", "row");
            Action(footer, "OK", true, () =>
            {
                var output = readOutput?.Invoke();
                if (readOutput != null && output == null)
                {
                    Select("output");
                    return;
                }

                foreach (var draft in drafts.Values) draft.Save?.Invoke();
                if (output != null) SaveOutputPresets(output);
                CloseDialog();
            }).name = "preferences-save";
            Action(footer, "キャンセル", true, CloseDialog).name = "preferences-cancel";
        }

        const string InbetweenGpuPreference = "Inference.InbetweenGpu";
        const string SuggestionGpuPreference = "Inference.SuggestionGpu";
        static bool GpuEnabled(string key) => WorkspacePreferences.GetInt(key, 1) != 0;

        Action BuildInferencePreferences(WorkspaceNode body)
        {
            body.Add(new Label("GPU アクセラレーション") { name = "preferences-section-title" });
            var inbetween = new Toggle("AI中割りにGPUを使う") {
                name = "preferences-inbetween-gpu", value = GpuEnabled(InbetweenGpuPreference)
            };
            var suggestion = new Toggle("モーション提案にGPUを使う") {
                name = "preferences-suggestion-gpu", value = GpuEnabled(SuggestionGpuPreference)
            };
            body.Add(inbetween);
            if (NativeDesktopActive) body.Add(suggestion);
            return () =>
            {
                WorkspacePreferences.SetInt(InbetweenGpuPreference, inbetween.value ? 1 : 0);
                if (NativeDesktopActive) WorkspacePreferences.SetInt(SuggestionGpuPreference, suggestion.value ? 1 : 0);
            };
        }

        Action BuildUnitPreferences(WorkspaceNode body)
        {
            body.Add(new Label("ボーンの位置単位") { name = "preferences-section-title" });
            int saved = BonePositionUnit == 1 ? 1 : 0;
            var unit = new DropdownField(new List<string> { "0.1 m", "1 m" }, saved) { name = "preferences-bone-unit", tooltip = "ボーンの位置単位" };
            body.Add(unit);
            return () =>
            {
                if (unit.index == saved || unit.index < 0) return;
                WorkspacePreferences.SetInt("Workspace.BoneUnit", unit.index);
                SyncControls();
            };
        }

        static Action BuildFilePreferences(WorkspaceNode body)
        {
            bool saved = PackageFileDialog.RememberFolder;
            var remember = new Toggle("前回のフォルダーを記憶する") { name = "preferences-remember-folder", value = saved };
            body.Add(remember);
            return () =>
            {
                if (remember.value != saved) PackageFileDialog.RememberFolder = remember.value;
            };
        }

        Action BuildMcpPreferences(WorkspaceNode body)
        {
            var enabled = new Toggle("MCP 接続を許可する") { name = "preferences-mcp-enabled", value = McpEnabled };
            body.Add(enabled);
            return () => SetMcpEnabled(enabled.value);
        }

        void ShowPerformanceSettings()
        {
            ShowDialog("パフォーマンス設定", out var body);
            var limits = new[] { 30, 60, -1 };
            var limit = new DropdownField("プレビューのフレームレート上限", new List<string> { "30 fps", "60 fps", "上限なし" },
                Array.IndexOf(limits, fpsLimit)) { name = "preferences-preview-limit" };
            var background = new Toggle("非アクティブ時に省電力") { value = savePower };
            body.Add(limit);
            body.Add(background);
            Action(body, "適用", true, () =>
            {
                if (limit.index >= 0) fpsLimit = limits[limit.index];
                savePower = background.value;
                ApplyFrameLimit();
                CloseDialog();
            }).name = "performance-settings-apply";
            Action(body, "キャンセル", true, CloseDialog).name = "performance-settings-cancel";
        }
    }
}
