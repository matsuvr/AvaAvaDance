using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using AvaAvaDance.Bindings;

namespace AvaAvaDance
{
    public sealed partial class DanceApp
    {
        const string ShortcutPreference = "Workspace.Hotkeys";
        const string GlobalArea = "全体";
        static readonly string[] keyAreas = { GlobalArea, "タイムライン", "カット", "ビューポート", "アウトライナー", "操作パネル", "音声" };
        readonly Dictionary<string, string> keyOverrides = new();
        TextField captureShortcut;
        string mainKeyArea = GlobalArea;

        sealed class WorkspaceKey
        {
            internal readonly string Id, Caption, Chord;
            internal readonly bool Repeat;
            internal readonly Action<DanceApp, KeyDownEvent> Run;

            internal WorkspaceKey(Command command, string chord, bool repeat = false)
                : this("core." + command, null, chord, (app, _) => app.Execute(command), repeat) { }

            internal WorkspaceKey(string id, string caption, string chord, Action<DanceApp, KeyDownEvent> run, bool repeat = false)
            {
                Id = id;
                Caption = caption;
                Chord = chord;
                Run = run;
                Repeat = repeat;
            }
        }

        static readonly WorkspaceKey[] workspaceKeys = {
            new(Command.New, "Ctrl+N"),
            new(Command.Open, "Ctrl+O"),
            new(Command.Save, "Ctrl+S"),
            new(Command.SaveAs, "Ctrl+Shift+S"),
            new(Command.Quit, "Ctrl+Q"),
            new(Command.UndoKeys, "Ctrl+Z"),
            new(Command.RedoKeys, "Ctrl+Y"),
            new(Command.ParentProp, "P"),
            new(Command.UnparentProp, "Shift+P"),
            new(Command.CutKeys, "Ctrl+X"),
            new(Command.CopyKeys, "Ctrl+C"),
            new(Command.PasteKeys, "Ctrl+V"),
            new(Command.DeleteKeys, "Delete"),
            new(Command.RegisterKeys, "S"),
            new("keyframes.translate", "移動にキーを登録", "Shift+W", (a, _) => a.RegisterTransformChannels(0, 1, 2)),
            new("keyframes.rotate", "回転にキーを登録", "Shift+E", (a, _) => a.RegisterTransformChannels(3, 4, 5)),
            new("keyframes.scale", "スケールにキーを登録", "Shift+R", (a, _) => a.RegisterTransformChannels(ScaleChannel)),
            new(Command.PlayStop, "Alt+V"),
            new("timeline.seekStart", "再生範囲の先頭へ移動", "Alt+Shift+V", (a, _) => a.SeekPlaybackStart()),
            new("timeline.frame.previous", "前のフレーム", "Alt+Comma", (a, _) => a.SetFrame(a.frame - 1), true),
            new("timeline.frame.next", "次のフレーム", "Alt+Period", (a, _) => a.SetFrame(a.frame + 1), true),
            new("timeline.key.previous", "前のキー／カット", "Comma", (a, e) => a.StepKey(e, false), true),
            new("timeline.key.next", "次のキー／カット", "Period", (a, e) => a.StepKey(e, true), true),
            new("timeline.key.selectPrevious", "前のキーを選択", "Ctrl+Alt+Comma", (a, _) => a.JumpKey(false, true), true),
            new("timeline.key.selectNext", "次のキーを選択", "Ctrl+Alt+Period", (a, _) => a.JumpKey(true, true), true),
            new("timeline.shot.previous", "カット欄で前のカットへ", "Ctrl+LeftArrow", (a, e) => a.StepKey(e, false, true), true),
            new("timeline.shot.next", "カット欄で次のカットへ", "Ctrl+RightArrow", (a, e) => a.StepKey(e, true, true), true),
            new("navigation.up", "親／前の行を選択", "UpArrow", (a, e) => a.NavigateSelection(e, KeyCode.UpArrow), true),
            new("navigation.down", "子／次の行を選択", "DownArrow", (a, e) => a.NavigateSelection(e, KeyCode.DownArrow), true),
            new("navigation.left", "前の兄弟を選択", "LeftArrow", (a, e) => a.NavigateSelection(e, KeyCode.LeftArrow), true),
            new("navigation.right", "次の兄弟を選択", "RightArrow", (a, e) => a.NavigateSelection(e, KeyCode.RightArrow), true),
            new("viewport.tool.select", "選択ツール", "Q", (a, _) => a.SelectBoneTool(BoneTool.Select)),
            new("viewport.tool.move", "移動ツール", "W", (a, _) => a.SelectBoneTool(BoneTool.Move)),
            new("viewport.tool.rotate", "回転ツール", "E", (a, _) => a.SelectBoneTool(BoneTool.Rotate)),
            new("viewport.tool.scale", "スケールツール", "R", (a, _) => a.SelectBoneTool(BoneTool.Scale)),
            new("viewport.frameAll", "全体を表示", "A", (a, e) => a.FrameActivePanel(e, false)),
            new("viewport.focus", "選択対象を表示", "F", (a, e) => a.FrameActivePanel(e, true)),
            new("viewport.allViews", "全ビューに全体を表示", "Shift+A", (a, _) => a.FrameViewport(false)),
            new("viewport.focusAllViews", "全ビューに選択対象を表示", "Shift+F", (a, _) => a.FrameViewport(true)),
            new("viewport.wireframe", "ワイヤーフレーム表示", "Alpha4", (a, e) => a.SetViewportShading(e, true)),
            new("viewport.shaded", "シェーディング表示", "Alpha5", (a, e) => a.SetViewportShading(e, false)),
            new(Command.Wireframe, "Alt+Alpha5"),
            new("viewport.background", "作業背景色を切り替え", "Alt+B", (a, _) => a.CycleViewportBackground()),
            new("selection.hide", "選択対象を隠す", "Ctrl+H", (a, _) => a.SetSceneVisibility(a.SelectedRegistrationTracks(), false)),
            new("selection.show", "選択対象を表示する", "Shift+H", (a, _) => a.SetSceneVisibility(a.SelectedRegistrationTracks(), true)),
            new("inspector.toggle", "Channel Box とシーン属性を切り替え", "Ctrl+A", (a, _) =>
                a.SelectInspector(!a.inspectorCollapsed && a.inspectorTab == InspectorTab.Channels ? InspectorTab.Scene : InspectorTab.Channels)),
            new(Command.Fullscreen, "Ctrl+Space"),
            new("menu.toggle", "メニューバーの表示", "Ctrl+M", (a, _) => a.ToggleMenuBar()),
            new("menu.help", "ヘルプメニュー", "F1", (a, _) => a.OpenGroup(a.combinedMenus.First(g => g.Id == Command.Help))),
            new("menu.focus", "メニューバーへ移動", "Ctrl+Alt+F10", (a, _) => a.FocusHeading(a.combinedMenus[0])),
            new(Command.ShortcutPreferences, "Ctrl+Alt+F12"),

            new("selection.bonesAndKeys.selectAll", "ボーンとキーを全選択", "Ctrl+Alt+A", (a, _) => a.SelectBonesAndKeys()),
            new("selection.bones.selectAll", "ボーンを全選択", "Ctrl+Alt+Shift+A", (a, _) => { if (a.ModelBones()) a.SelectBoneSet(false); }),
            new(Command.SelectUnregistered, "Ctrl+Alt+U"),
            new(Command.SelectDynamic, "Ctrl+Alt+Shift+D"),
            new(Command.SelectPhysicsOn, "Ctrl+Alt+Shift+P"),
            new(Command.ToggleBookmark, "Ctrl+Alt+M"),
            new(Command.PreviousBookmark, "Ctrl+Shift+Comma", true),
            new(Command.NextBookmark, "Ctrl+Shift+Period", true),
            new(Command.ClearBookmarks, "Ctrl+Alt+Shift+Backspace"),
            new(Command.PlayBeginning, "Ctrl+Alt+Home"),
            new(Command.PlayBookmarks, "Ctrl+Alt+P"),
            new(Command.PasteMirroredKeys, "Ctrl+Alt+W"),
            new(Command.PasteAt, "Ctrl+Alt+F"),
            new(Command.ToggleMarkers, "Ctrl+Alt+C"),
            new(Command.ToggleHandles, "Ctrl+Alt+X"),
            new(Command.ToggleExtendedHandles, "Ctrl+Alt+Shift+X"),
            new(Command.CenterBias, "Ctrl+Alt+D"),
            new(Command.TransparentModel, "Ctrl+Alt+V"),
            new(Command.HideModel, "Ctrl+Alt+Shift+V"),
            new(Command.MirrorPose, "Ctrl+Alt+Shift+M"),
            new(Command.RegisterMorphs, "Ctrl+Alt+H"),
            new(Command.AdjustBones, "Ctrl+Alt+R"),
            new(Command.InsertTimelineColumn, "Ctrl+Alt+I"),
            new(Command.DeleteTimelineColumn, "Ctrl+Alt+K"),
            new(Command.InsertBone, "Ctrl+Alt+Shift+I"),
            new(Command.DeleteBoneColumn, "Ctrl+Alt+Shift+K"),
            new(Command.InsertMorph, "Ctrl+Alt+Shift+U"),
            new(Command.DeleteMorphColumn, "Ctrl+Alt+Shift+J"),
            new("keyframes.initialize", "ポーズを初期化", "Ctrl+Alt+Backspace", (a, _) => { if (a.ModelBones()) a.PreviewBone(BonePose.Rest); }),
            new("transform.space.toggle", "軸をGlobal／Localに切り替え", "Ctrl+Alt+G", (a, _) => a.ToggleCoordinateSpace()),
            new("camera.key.enabled.toggle", "カメラキーの有効化", "Ctrl+Alt+Z", (a, _) => a.ToggleCameraKeys()),
            new("editingTarget.cycleNext", "次の編集対象", "Ctrl+PageDown", (a, _) => a.CycleEditingTarget(false)),
            new("editingTarget.cyclePrevious", "前の編集対象", "Ctrl+PageUp", (a, _) => a.CycleEditingTarget(true)),
            new("selection.globalProperties.select", "全体プロパティを選択", "Ctrl+Alt+End", (a, _) => a.SelectSceneTracks(a.cameraTrack)),
            new("timeline.frame.previousWithPose", "ポーズを保って前のフレーム", "Alt+Shift+Comma", (a, _) => a.SeekWithDraft(a.frame - 1), true),
            new("timeline.frame.nextWithPose", "ポーズを保って次のフレーム", "Alt+Shift+Period", (a, _) => a.SeekWithDraft(a.frame + 1), true),
            new("timeline.animated", "アニメーションのある行だけ表示", "Ctrl+Alt+J", (a, _) => a.ToggleAnimatedRows()),
            new("timeline.seekToField", "移動先のフレームを表示", "Ctrl+Alt+Shift+G", (a, _) => a.SetFrame(a.bookmark.value)),
            new("timeline.autoCurve", "自動補間を切り替え", "Ctrl+Alt+RightBracket", (a, _) => a.autoCurve.value = !a.autoCurve.value),
            new("transform.rotate.x", "X軸回転", "Ctrl+Alt+Alpha1", (a, e) => a.BeginHeldTransform(e.keyCode, 0, true)),
            new("transform.rotate.y", "Y軸回転", "Ctrl+Alt+Alpha2", (a, e) => a.BeginHeldTransform(e.keyCode, 1, true)),
            new("transform.rotate.z", "Z軸回転", "Ctrl+Alt+Alpha3", (a, e) => a.BeginHeldTransform(e.keyCode, 2, true)),
            new("transform.translate.x", "X軸移動", "Ctrl+Alt+Alpha4", (a, e) => a.BeginHeldTransform(e.keyCode, 0, false)),
            new("transform.translate.y", "Y軸移動", "Ctrl+Alt+Alpha5", (a, e) => a.BeginHeldTransform(e.keyCode, 1, false)),
            new("transform.translate.z", "Z軸移動", "Ctrl+Alt+Alpha6", (a, e) => a.BeginHeldTransform(e.keyCode, 2, false)),
            new("viewport.view.right", "右視点", "Ctrl+Shift+F1", (a, _) => a.SetViewAngles(0, 90)),
            new("viewport.view.left", "左視点", "Ctrl+Shift+F2", (a, _) => a.SetViewAngles(0, -90)),
            new("viewport.view.top", "上視点", "Ctrl+Shift+F3", (a, _) => a.SetViewAngles(90, 0)),
            new("viewport.view.bottom", "下視点", "Ctrl+Shift+F4", (a, _) => a.SetViewAngles(-90, 0)),
            new("viewport.view.front", "正面視点", "Ctrl+Shift+F5", (a, _) => a.SetViewAngles(0, 0)),
            new("viewport.view.back", "背面視点", "Ctrl+Shift+F6", (a, _) => a.SetViewAngles(0, 180)),

            new(Command.SeparateWindow, "Ctrl+Shift+F7"),
            new(Command.Topmost, "Ctrl+Shift+F8"),
            new(Command.TimelineWindow, "Ctrl+Shift+F9"),
            new(Command.AudioWindow, "Ctrl+Shift+F11"),
            new(Command.OperationPanel, "Ctrl+Shift+F12"),
            new(Command.SaveRig, "Ctrl+Alt+S"),
            new(Command.PreviousFolder, "Ctrl+Alt+Shift+F"),
            new(Command.SpringBoneLimits, "Ctrl+Alt+Shift+S"),
            new(Command.ModelNames, "Ctrl+Alt+N"),
            new(Command.CalculationOrder, "Ctrl+Alt+Shift+C"),
            new(Command.DrawOrder, "Ctrl+Alt+O"),
            new(Command.TraceVideo, "Ctrl+Alt+T"),
            new(Command.Black, "Ctrl+Alt+Shift+Alpha0"),
            new(Command.Unlimited, "Ctrl+Alt+Alpha0"),
            new(Command.Limit30, "Ctrl+Alt+Alpha7"),
            new(Command.Limit60, "Ctrl+Alt+Alpha8"),
            new(Command.SavePower, "Ctrl+Alt+Alpha9"),
            new(Command.PerformanceSettings, "Ctrl+Alt+F11"),
            new(Command.LipSync, "Ctrl+Alt+L"),
            new(Command.WaveLip, "Ctrl+Alt+Shift+W"),
            new(Command.Blink, "Ctrl+Alt+B"),
            new(Command.VideoPose, "Ctrl+Alt+Shift+T"),
            new(Command.VmcCapture, "Ctrl+Alt+Shift+R"),
            new(Command.MotionSuggestion, "Ctrl+Alt+Space"),
            new(Command.Inbetween, "Ctrl+Alt+Return"),
            new(Command.AutoFootIK, "Ctrl+Alt+Shift+H"),
            new(Command.MotionCleanup, "Ctrl+Alt+Shift+N")
        };

        static readonly Dictionary<string, WorkspaceKey> keysById = workspaceKeys.ToDictionary(k => k.Id);
        static readonly Dictionary<string, WorkspaceKey> keysByChord = workspaceKeys.ToDictionary(k => k.Chord, StringComparer.OrdinalIgnoreCase);
        static readonly HashSet<string> reservedKeys = new((
            "Escape Return KeypadEnter Tab Shift+Tab Space Insert LeftAlt RightAlt Shift+F10 " +
            "B C D G H I J K L M N O T U V X Y Z Backslash LeftBracket RightBracket Semicolon Quote Slash " +
            "F2 F3 F4 F5 F6 F8 F9 F10 F11 F12 Alpha0 Alpha1 Alpha2 Alpha3 Alpha6 Alpha7 PageUp PageDown " +
            "Ctrl+Alpha1 Ctrl+D Ctrl+G Ctrl+I Ctrl+P Ctrl+R Ctrl+T Ctrl+W Alt+A Alt+C Alt+F Alt+H Alt+I Alt+J Alt+M Alt+R Alt+T Alt+Shift+T " +
            "Shift+B Shift+D Shift+G Shift+J Shift+M Shift+S Ctrl+Shift+D Ctrl+Shift+E Ctrl+Shift+H Ctrl+Shift+M Ctrl+Shift+Q Ctrl+Shift+R Ctrl+Shift+W Ctrl+Shift+X"
            ).Split(' '), StringComparer.OrdinalIgnoreCase);

        static string Chord(KeyDownEvent e) => (e.ctrlKey ? "Ctrl+" : "") + (e.altKey ? "Alt+" : "") +
            (e.shiftKey ? "Shift+" : "") + e.keyCode;

        static string DisplayChord(string chord) => string.IsNullOrEmpty(chord) ? "" : chord.Replace("Alpha", "")
            .Replace("Comma", ",").Replace("Period", ".").Replace("Return", "Enter").Replace("RightBracket", "]")
            .Replace("LeftArrow", "←").Replace("RightArrow", "→").Replace("UpArrow", "↑").Replace("DownArrow", "↓");

        static string KeyArea(WorkspaceNode target)
        {
            for (var node = target; node != null; node = node.parent)
            {
                switch (node.name)
                {
                    case "floating-wave": case "waveform": return "音声";
                    case "shot-lane": return "カット";
                    case "timeline": case "floating-timeline": case "keyframe-editor": return "タイムライン";
                    case "viewport": case "viewport-pane": return "ビューポート";
                    case "outliner": return "アウトライナー";
                    case "right-dock": return "操作パネル";
                }
                if (node.ClassListContains("floating-editor")) return "操作パネル";
            }
            return null;
        }

        string CurrentKeyArea(WorkspaceNode target) => KeyArea(target) ?? mainKeyArea;

        void LoadKeyOverrides()
        {
            keyOverrides.Clear();
            foreach (string entry in WorkspacePreferences.GetString(ShortcutPreference).Split('\n'))
            {
                int split = entry.IndexOf('=');
                if (split > 0) keyOverrides[entry.Substring(0, split)] = entry.Substring(split + 1);
            }
        }

        string DefaultChord(string id)
        {
            if (keysById.TryGetValue(id, out var binding)) return binding.Chord;
            foreach (var plugin in extensions)
                foreach (var pair in plugin.shortcuts)
                    if (pair.Value == id) return pair.Key;
            return "";
        }

        string EffectiveChord(string id, string area)
        {
            if (keyOverrides.TryGetValue(area + "|" + id, out var local)) return local;
            return keyOverrides.TryGetValue(GlobalArea + "|" + id, out var global) ? global : DefaultChord(id);
        }

        string ActiveShortcut(string id, string area)
        {
            string chord = EffectiveChord(id, area);
            if (area != GlobalArea && keyOverrides.Count > 0 && ResolveShortcut(chord, area) != id) return "";
            return DisplayChord(chord);
        }

        string WithShortcut(string label, string id, string area)
        {
            string shortcut = ActiveShortcut(id, area);
            return shortcut.Length == 0 ? label : label + " (" + shortcut + ")";
        }

        string ResolveShortcut(string chord, string area)
        {
            if (string.IsNullOrEmpty(chord)) return null;
            string Assigned(string scope)
            {
                string prefix = scope + "|";
                foreach (var pair in keyOverrides)
                    if (pair.Value == chord && pair.Key.StartsWith(prefix, StringComparison.Ordinal))
                        return pair.Key.Substring(prefix.Length);
                return null;
            }

            string id = Assigned(area);
            if (id == null && area != GlobalArea) id = Assigned(GlobalArea);
            if (id == null)
            {
                if (keysByChord.TryGetValue(chord, out var binding)) id = binding.Id;
                else foreach (var plugin in extensions)
                    if (plugin.shortcuts.TryGetValue(chord, out id)) break;
            }
            return id != null && string.Equals(EffectiveChord(id, area), chord, StringComparison.OrdinalIgnoreCase) ? id : null;
        }

        bool RouteWorkspaceKey(KeyDownEvent e, bool repeated)
        {
            if (e.keyCode == KeyCode.None || importing || exporting || projectOperationActive) return false;
            if (movingCut >= 0)
            {
                if (e.keyCode == KeyCode.Escape) CancelCutDrag();
                return true;
            }
            string id = ResolveShortcut(Chord(e), CurrentKeyArea(e.target));
            if (id == "core.DeleteKeys" && CurrentKeyArea(e.target) == "カット" && !EditingField(e.target, e.keyCode))
            {
                if (!repeated) DeleteCut();
                return true;
            }
            if (id == "core.DeleteKeys" && !repeated && DeletePanelSelection(e.target)) return true;
            if (EditingField(e.target, e.modifiers == 0 ? e.keyCode : KeyCode.None)) return false;
            if (e.keyCode == KeyCode.Escape)
            {
                if (repeated) return true;
                if (transformKey != KeyCode.None) FinishHeldTransform();
                else if (playing) StopPlayback();
                else if (fullPreview) Execute(Command.Fullscreen);
                else return false;
                return true;
            }
            if (transformKey != KeyCode.None || id == null) return false;
            if (keysById.TryGetValue(id, out var binding))
            {
                if (!repeated || binding.Repeat) binding.Run(this, e);
            }
            else if (!repeated && FindCommand(id, out var command)) Execute(command);
            return true;
        }

        void FrameActivePanel(KeyDownEvent e, bool selection)
        {
            string area = CurrentKeyArea(e.target);
            if (area == "タイムライン" || area == "カット")
            {
                var window = floatingTime?.Root != null && e.target.panel == floatingTime.Root.panel ? floatingTime : null;
                FrameDopeSheet(selection, window);
            }
            else if (area != "音声") FrameViewport(selection);
        }

        void SetViewportShading(KeyDownEvent e, bool wireframe)
        {
            if (CurrentKeyArea(e.target) == "ビューポート") viewOptions.wireframe = wireframe;
        }

        void EditShortcuts()
        {
            ShowDialog("ホットキー エディタ", out var body);
            body.GetFirstAncestorOfType<ScrollView>().AddToClassList("hotkey-dialog");
            var names = commands.Keys.Where(c => (int)c < 10000).Select(c => "core." + c)
                .Concat(extensionCommands.Keys).Concat(workspaceKeys.Where(k => k.Caption != null).Select(k => k.Id)).ToList();
            var labels = new Dictionary<string, string>();
            void NameItems(MmdMenu.Entry group, string parent)
            {
                foreach (var entry in group.Children)
                {
                    if (entry.Id == Command.Separator) continue;
                    string label = parent + " → " + entry.Label(englishMenus);
                    if (entry.Children.Length > 0) NameItems(entry, label);
                    else labels[McpCommandId(entry.Id)] = label;
                }
            }
            foreach (var menu in combinedMenus) NameItems(menu, menu.Label(englishMenus));
            foreach (var binding in workspaceKeys)
                if (binding.Caption != null) labels[binding.Id] = binding.Caption;
            labels["core.PreviousFolder"] = "前回のフォルダーを記憶する";
            string Caption(string id) => labels.TryGetValue(id, out string label) ? label : id;
            var scope = new DropdownField("操作範囲", keyAreas.ToList(), 0) { name = "hotkey-scope" };
            var command = new DropdownField("操作", names, 0, Caption, id => WithShortcut(Caption(id), id, scope.value)) { name = "hotkey-command" };
            var keys = new TextField("キー") { name = "hotkey-binding", isReadOnly = true };
            body.Add(scope);
            body.Add(command);
            body.Add(keys);
            captureShortcut = keys;
            keys.RegisterCallback<DetachFromPanelEvent>(_ => { if (captureShortcut == keys) captureShortcut = null; });
            var detail = new Label();
            var error = new Label();
            var replace = new Toggle("この範囲の割当を置き換える") { name = "hotkey-replace" };
            body.Add(detail);
            body.Add(error);
            body.Add(replace);

            string selected = "";
            bool reset = false;
            string Inherited() => scope.index == 0 ? DefaultChord(command.value) : EffectiveChord(command.value, GlobalArea);
            void Choose(string chord, bool inherit = false)
            {
                selected = chord;
                reset = inherit;
                keys.SetValueWithoutNotify(DisplayChord(chord));
                replace.value = false;
                replace.style.display = DisplayStyle.None;
                error.text = "";
            }
            void Sync()
            {
                string inherited = Inherited();
                detail.text = (scope.index == 0 ? "既定のキー　" : "全体のキー　") +
                    (inherited.Length > 0 ? DisplayChord(inherited) : "割当なし");
                string current = EffectiveChord(command.value, scope.value);
                if (ResolveShortcut(current, scope.value) != command.value) current = "";
                Choose(current, !keyOverrides.ContainsKey(scope.value + "|" + command.value));
            }
            scope.RegisterValueChangedCallback(_ => Sync());
            command.RegisterValueChangedCallback(_ => Sync());
            Sync();
            keys.RegisterCallback<KeyDownEvent>(e => {
                if (e.keyCode == KeyCode.None || e.keyCode == KeyCode.LeftControl || e.keyCode == KeyCode.RightControl ||
                    e.keyCode == KeyCode.LeftShift || e.keyCode == KeyCode.RightShift || e.keyCode == KeyCode.LeftAlt ||
                    e.keyCode == KeyCode.RightAlt) return;
                Choose(Chord(e));
                e.StopImmediatePropagation();
                e.PreventDefault();
            }, TrickleDown.TrickleDown);
            var actions = Box(body, "hotkey-actions", "row");
            Action(actions, "割当を解除", true, () => Choose("")).name = "hotkey-clear";
            Action(actions, "既定に戻す", true, () => Choose(Inherited(), true)).name = "hotkey-reset";
            Box(actions, "hotkey-spacer").style.flexGrow = 1;
            Action(actions, "適用", true, () => {
                string previous = ResolveShortcut(selected, scope.value);
                string prefix = scope.value + "|";
                if (previous != null && previous != command.value)
                {
                    if (!replace.value)
                    {
                        error.text = scope.value + "で「" + Caption(previous) + "」に割当済みです。";
                        replace.style.display = DisplayStyle.Flex;
                        return;
                    }
                    keyOverrides[prefix + previous] = "";
                }
                if (reset) keyOverrides.Remove(prefix + command.value);
                else keyOverrides[prefix + command.value] = selected;
                WorkspacePreferences.SetString(ShortcutPreference, string.Join("\n", keyOverrides.Select(p => p.Key + "=" + p.Value)));
                CloseDialog();
            }).name = "hotkey-apply";
            Action(actions, "キャンセル", true, CloseDialog);
        }
    }
}
