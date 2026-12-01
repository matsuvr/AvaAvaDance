using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using AvaAvaDance.Bindings;

namespace AvaAvaDance
{
    public sealed partial class DanceApp
    {
        readonly Dictionary<Command, Button> menuButtons = new Dictionary<Command, Button>();
        readonly Dictionary<Command, Binding> commands = new Dictionary<Command, Binding>();
        WorkspaceNode menuLayer;
        WorkspaceNode subList;
        MmdMenu.Entry menuGroup, submenu, highlight, focusedHeading;
        bool englishMenus;

        sealed class Binding
        {
            internal Action Run;
            internal Func<bool> Available, Checked;
        }

        void Bind(Command id, Action run, Func<bool> available = null, Func<bool> check = null)
        {
            commands.Add(id, new Binding { Run = run, Available = available, Checked = check });
        }

        bool Available(Command id) => commands.TryGetValue(id, out var b) && (b.Available == null || b.Available());

        string CommandRequirement(Command id)
        {
            string Hint(string ja, string en) => englishMenus ? en : ja;
            switch (id)
            {
                case Command.EdgeWidth: case Command.EdgeColor:
                    return Hint("輪郭線に対応した材質が必要です。", "Requires a material with outline support.");
                case Command.VrmConstraints:
                    return Hint("ノードまたはスプリングの制約を持つVRMを選択してください。", "Select a VRM with node or spring constraints.");
                case Command.EditPhysics: case Command.DynamicBone:
                    return id == Command.EditPhysics
                        ? Hint("物理設定を持つモデルを選択してください。", "Select a model with physics settings.")
                        : Hint("物理設定を持つボーンを選択してください。", "Select a bone with physics settings.");
                case Command.RegisterMorphs: case Command.ResetMorphs:
                    return Hint("表情を持つモデルを選択してください。", "Select a model with expressions.");
                case Command.Blink: return Hint("まばたきの表情が必要です。", "Requires a blink expression.");
                case Command.LipSync: return Hint("口の表情が必要です。", "Requires mouth expressions.");
                case Command.ToonTexture: return Hint("メッシュを持つモデルを選択してください。", "Select a model with a mesh.");
                case Command.ShowImage: return Hint("背景画像を読み込んでください。", "Load a background image.");
                case Command.ShowVideo: return Hint("背景動画を読み込んでください。", "Load a background video.");
                default: return null;
            }
        }

        string MenuKeyHint(MmdMenu.Entry entry)
        {
            char access = char.ToUpperInvariant(entry.Access(englishMenus));
            string hint = access == '\0' ? "" : englishMenus ? $"Press {access} while this menu is open." : $"このメニューを開いて {access} キーを押します。";
            string shortcut = entry.Id switch {
                Command.New => "Ctrl+N", Command.Open => "Ctrl+O",
                Command.Save => Replacement("project.save", "全体") ?? "Ctrl+S",
                Command.SaveAs => Replacement("project.saveAs", "全体") ?? "Ctrl+Shift+S",
                _ => null
            };
            if (shortcut != null) hint += (englishMenus ? "  Shortcut: " : "　ショートカット　") + shortcut;
            return hint.Trim();
        }

        void UpdateMenuHeading(MmdMenu.Entry group)
        {
            var button = menuButtons[group.Id];
            button.text = group.Label(englishMenus);
            char access = group.Access(englishMenus);
            if (access != '\0') button.tooltip = $"Alt+{char.ToUpperInvariant(access)}";
        }

        bool Execute(Command id)
        {
            if (!Available(id) || modal != null || importDialog != null || exporting || importing) return false;
            try { commands[id].Run(); }
            catch (Exception ex) { ReportActionError("操作を完了できませんでした　", ex); Debug.LogWarning(ex.Message); }
            return true;
        }

        void BuildMmdMenus(WorkspaceNode bar)
        {
            BindFileCommands(); BindEditCommands(); BindViewCommands(); BindOtherCommands(); BindPropCommands(); BindModelCommands(); BindWorkspaceCommands();
            englishMenus = WorkspacePreferences.GetInt("EnglishMenus") == 1;
            PresentMenus(bar);
        }

        void BindWorkspaceCommands()
        {
            Bind(Command.ImportModel, PickPackage);
            Bind(Command.ImportProp, () => FileAction("アクセサリ読込", "x", false, ImportAccessoryFile));
            Bind(Command.SaveRig, () => FileAction("リグ保存", "avarig", true, path => WriteFile(path,
                System.Text.Encoding.UTF8.GetBytes(JsonUtility.ToJson(actor.rigProfile, true)))), () => actor.rigProfile != null);
            Bind(Command.AddLight, AddSceneLight, () => additionalLights.Count < MaximumAdditionalLights);
            Bind(Command.AddLayer, () => EditLayer(true), () => selectedTrack?.SupportsLayers == true);
            Bind(Command.CutKeys, CutKeys, () => EditKeys().Any(k => k.frame > 0));
            Bind(Command.CopyKeys, CopyKey, () => EditKeys().Any());
            Bind(Command.PasteKeys, () => PasteOriginalKeys(false), CanPasteOriginal);
            Bind(Command.PasteMirroredKeys, () => PasteOriginalKeys(true), CanPasteOriginal);
            Bind(Command.DeleteKeys, DeleteKeys, () => EditKeys().Any(k => k.frame > 0));
            Bind(Command.InsertTimelineColumn, () => ShiftRibbonColumn(true));
            Bind(Command.DeleteTimelineColumn, () => ShiftRibbonColumn(false));
            Bind(Command.UndoKeys, () => ApplyHistory(false), () => undo.Count > 0);
            Bind(Command.RedoKeys, () => ApplyHistory(true), () => redo.Count > 0);
            Bind(Command.ToggleBookmark, ToggleBookmark);
            Bind(Command.PreviousBookmark, () => JumpBookmark(false), () => bookmarks.Any(f => f < frame));
            Bind(Command.NextBookmark, () => JumpBookmark(true), () => bookmarks.Any(f => f > frame));
            Bind(Command.SelectUnregistered, () => SelectBoneSet(true), ModelBones);
            Bind(Command.SelectColumn, () => SelectKeys(frame, frame, true));
            Bind(Command.SelectTimelineRange, () => SelectKeys(firstFrame, firstFrame + VisibleColumns - 1, true));
            Bind(Command.MirrorPose, MirrorDraft, ModelBones);
            Bind(Command.HandPose, HandPoseDialog, ModelBones);
            Bind(Command.ExternalParent, ParentDialog, ModelBones);
            Bind(Command.RegisterKeys, RegisterSelection, () => selectedTrack != null);
            Bind(Command.CurvePreferences, EditCurvePalette);
            Bind(Command.PlayStop, TogglePlayback, check: () => playing);
            Bind(Command.PlayBeginning, PlayFromBeginning);
            Bind(Command.PlayBookmarks, PlayBetweenBookmarks);
            Bind(Command.ToggleMarkers, ToggleMarkers, check: () => showMarkers);
            Bind(Command.ToggleHandles, ToggleHandles, check: () => showHandles);
            Bind(Command.ToggleExtendedHandles, ToggleExtendedHandles, check: () => extendedHandles);
            Bind(Command.ChannelInspector, () => SelectInspector(InspectorTab.Channels, true));
            Bind(Command.ExpressionInspector, () => SelectInspector(InspectorTab.Expressions, true));
            Bind(Command.SceneInspector, () => SelectInspector(InspectorTab.Scene, true));
            Bind(Command.CurveInspector, () => SelectInspector(InspectorTab.Curve, true));
            Bind(Command.Outliner, ShowOutliner);
            Bind(Command.TimelineWindow, () => ToggleTimeWindow(false), () => NativeDesktopActive);
            Bind(Command.AudioWindow, () => ToggleTimeWindow(true), () => NativeDesktopActive);
            Bind(Command.OperationPanel, ToggleDock, () => NativeDesktopActive);
            Bind(Command.ConfigureToolbar, ConfigureTransport);
            Bind(Command.ShortcutPreferences, EditShortcuts);
            Bind(Command.ResetWorkspace, ResetRibbonLayout);
            Bind(Command.BoneUnit, () => {
                ShowDialog("ボーンの位置単位", out var body);
                var unit = Choice(body, new[] { "0.1 m", "1 m" });
                unit.index = BonePositionUnit == 1 ? 1 : 0;
                Action(body, "適用", true, () => {
                    WorkspacePreferences.SetInt("Workspace.BoneUnit", unit.index);
                    SyncControls(); CloseDialog();
                });
                Action(body, "キャンセル", true, CloseDialog);
            });
        }

        static IEnumerable<MmdMenu.Entry> MenuDescendants(MmdMenu.Entry menu) =>
            menu.Children.SelectMany(child => new[] { child }.Concat(MenuDescendants(child)));

        string MenuEntryName(Command id) => combinedMenus.SelectMany(MenuDescendants)
            .FirstOrDefault(entry => entry.Id == id)?.Label(englishMenus) ?? id.ToString();

        void PresentMenus(WorkspaceNode bar)
        {
            CloseMenu();FocusHeading(null);bar.Clear();menuButtons.Clear();
            ComposeExtensionMenus();
            if (viewportNote != null) viewportNote.text = ViewportImportHint();
            foreach (var group in combinedMenus)
            {
                var button=Action(bar,group.Label(englishMenus),true,()=>OpenGroup(group));menuButtons.Add(group.Id,button);
                UpdateMenuHeading(group);
                button.RegisterCallback<BlurEvent>(_=>{if(focusedHeading==group)FocusHeading(null);});
            }
        }

        void FocusHeading(MmdMenu.Entry group)
        {
            if(focusedHeading!=null)menuButtons[focusedHeading.Id].RemoveFromClassList("open-menu");
            focusedHeading=group;
            if(group!=null){menuButtons[group.Id].Focus();menuButtons[group.Id].AddToClassList("open-menu");}
        }

        void SwitchLanguage()
        {
            englishMenus = !englishMenus;
            foreach (var group in combinedMenus) UpdateMenuHeading(group);
            if (inspectorTabs != null)
                for (int i = 0; i < inspectorTabs.Length; i++) inspectorTabs[i].text = InspectorTabName(i);
            if (viewportNote != null) viewportNote.text = ViewportImportHint();
            WorkspacePreferences.SetInt("EnglishMenus", englishMenus ? 1 : 0); RefreshTimelineLabels();
        }

        WorkspaceNode MenuRoot => mainPanel.visualTree;
        void CloseMenu()
        {
            if (menuLayer == null) return;
            menuButtons[menuGroup.Id].RemoveFromClassList("open-menu");
            menuLayer.RemoveFromHierarchy(); menuLayer = null; subList = null;
            menuGroup = submenu = highlight = null;
            MenuRoot.Q("workspace").Focus();
        }

        void OpenGroup(MmdMenu.Entry group)
        {
            CloseMenu();
            FocusHeading(null);
            menuGroup = group;
            menuButtons[group.Id].AddToClassList("open-menu");
            menuLayer = new WorkspaceNode { name = "mmd-menu-overlay", focusable = true };
            MenuRoot.Add(menuLayer);
            BindMenuCommands(group);
            menuLayer.Focus();
        }

        // Automation and shortcuts address the same commands as the native menu.
        // WPF owns the popup, placement, highlighting and scrolling.
        WorkspaceNode BindMenuCommands(MmdMenu.Entry group)
        {
            var list = new WorkspaceNode();
            menuLayer.Add(list);
            foreach (var entry in group.Children)
            {
                if (entry.Id == Command.Separator) continue;
                var row = new Button { name = entry.Id.ToString(), text = entry.Label(englishMenus) };
                row.AddToClassList("mmd-menu-row");
                row.SetEnabled(entry.Children.Length > 0 || Available(entry.Id));
                row.tooltip = row.enabledSelf ? MenuKeyHint(entry) : CommandRequirement(entry.Id);
                row.clicked += () => Activate(entry);
                list.Add(row);
            }
            return list;
        }

        void CloseSubmenu()
        {
            subList?.RemoveFromHierarchy(); subList = null; submenu = null;
        }

        void OpenSubmenu(MmdMenu.Entry entry)
        {
            CloseSubmenu(); submenu = entry;
            subList = BindMenuCommands(entry);
            highlight = null;
        }

        void Highlight(MmdMenu.Entry entry) => highlight = entry;

        void Activate(MmdMenu.Entry entry)
        {
            if (entry.Children.Length > 0) { OpenSubmenu(entry); return; }
            if (!Available(entry.Id)) return;
            CloseMenu(); Execute(entry.Id);
        }

        void MenuNavigation(KeyCode key)
        {
            var parent = submenu ?? menuGroup;
            var choices = parent.Children.Where(e => e.Children.Length > 0 || Available(e.Id)).ToArray();
            int i = Array.IndexOf(choices, highlight);
            if (key == KeyCode.Escape || key == KeyCode.LeftArrow && submenu != null)
            {
                if (submenu == null) CloseMenu();
                else { var old = submenu; CloseSubmenu(); Highlight(old); }
            }
            else if (key == KeyCode.UpArrow || key == KeyCode.DownArrow)
            {
                if (choices.Length > 0) Highlight(choices[(i < 0 ? (key == KeyCode.DownArrow ? 0 : choices.Length - 1) :
                    i + choices.Length + (key == KeyCode.DownArrow ? 1 : -1)) % choices.Length]);
            }
            else if (key == KeyCode.RightArrow && highlight?.Children.Length > 0)
                OpenSubmenu(highlight);
            else if (key == KeyCode.RightArrow || key == KeyCode.LeftArrow)
            {
                int n = combinedMenus.Length;
                OpenGroup(combinedMenus[(Array.IndexOf(combinedMenus, menuGroup) + n + (key == KeyCode.RightArrow ? 1 : -1)) % n]);
            }
            else
            {
                var item = key == KeyCode.Return || key == KeyCode.KeypadEnter ? highlight :
                    choices.FirstOrDefault(c => c.Access(englishMenus) != '\0' && c.Access(englishMenus) == (char)key);
                if (item != null) Activate(item);
            }
        }

        static bool EditingField(WorkspaceNode target, KeyCode key)
        {
            bool IsInput(WorkspaceNode element)
            {
            for (var v = element; v != null; v = v.parent)
            {
                if (v is TextField || v is FloatField || v is IntegerField || v is DropdownField || v is Slider || v is SliderInt) return true;
                if ((v is Button || v is Toggle) && (key == KeyCode.Return || key == KeyCode.KeypadEnter || key == KeyCode.Space)) return true;
            }
            return false;
            }
            return IsInput(target) || IsInput(target?.focusController?.focusedElement as WorkspaceNode);
        }

        bool DeletePanelSelection(WorkspaceNode element)
        {
            for(var v=element;v!=null;v=v.parent){
                if(v is TextField || v is IntegerField || v is FloatField)return false;
                if(v==waveform || v.name=="floating-wave"){DeleteAudio();return true;}
                if(v==modeField){if(modelMode)RemoveCurrentAvatar();return true;}
                if(v==propList){if(activeProp!=null)RemoveProp(activeProp);return true;}
            }
            return false;
        }

        void MainMenuKey(KeyDownEvent e)
        {
            if (importDialog != null) return;
            var key = e.keyCode;
            bool repeatKey=symbol.Present?!pressedSymbols.Add(symbol.vk):key!=KeyCode.None && !pressedKeys.Add(key);
            if (suppressedKeys.Contains(key)) { e.StopImmediatePropagation(); e.PreventDefault(); return; }
            if (key == KeyCode.None && menuLayer != null && char.IsLetter(e.character)) key = (KeyCode)char.ToLowerInvariant(e.character);
            if (modal != null)
            {
                if (key != KeyCode.Escape) return;
                if (exporting) cancelExport = true;
                else if (shaderDownloadCancellation != null) shaderDownloadCancellation.Cancel();
                else if (modal.userData is Action cancelDialog) cancelDialog();
                else CloseDialog();
            }
            else if(ribbonProfile && key==KeyCode.Delete && !repeatKey && !e.ctrlKey && !e.shiftKey && !e.altKey &&
                menuLayer==null && !importing && !exporting && DeletePanelSelection(e.target as WorkspaceNode)) { }
            else if(menuLayer==null && focusedHeading==null && RouteNamedKey(e,repeated:repeatKey)) { }
            else if ((key == KeyCode.LeftAlt || key == KeyCode.RightAlt) &&
                CurrentKeyArea(e.target as WorkspaceNode) == "ビューポート") return;
            else if (key==KeyCode.F10 || key==KeyCode.LeftAlt || key==KeyCode.RightAlt)
            {
                if(menuLayer!=null)CloseMenu();
                else if(focusedHeading!=null){FocusHeading(null);MenuRoot.Q("workspace").Focus();}
                else FocusHeading(combinedMenus[0]);
            }
            else if (e.altKey && !e.ctrlKey && !e.shiftKey)
            {
                if (key == KeyCode.B)
                {
                    var display = combinedMenus.First(g => g.Id == Command.View);
                    OpenGroup(display);
                    var background = display.Children.First(g => g.Id == Command.Background);
                    OpenSubmenu(background);
                    e.StopImmediatePropagation();
                    return;
                }
                var group = combinedMenus.FirstOrDefault(g => g.Access(englishMenus) == (char)key);
                if (group != null) OpenGroup(group);
                else if (key == KeyCode.Return || key == KeyCode.KeypadEnter) { CloseMenu(); Execute(Command.Fullscreen); }
                else return;
            }
            else if (menuLayer != null) { if (!e.ctrlKey) MenuNavigation(key); }
            else if(focusedHeading!=null){
                if(key==KeyCode.Escape){FocusHeading(null);MenuRoot.Q("workspace").Focus();}
                else if(key==KeyCode.DownArrow || key==KeyCode.Return)OpenGroup(focusedHeading);
                else if(key==KeyCode.RightArrow || key==KeyCode.LeftArrow){
                    int n=combinedMenus.Length;
                    FocusHeading(combinedMenus[(Array.IndexOf(combinedMenus,focusedHeading)+n+(key==KeyCode.RightArrow?1:-1))%n]);
                }else{
                    var group=combinedMenus.FirstOrDefault(g=>g.Access(englishMenus)==(char)key);
                    if(group==null)return;OpenGroup(group);
                }
            }
            else if (ribbonProfile)
            {
                if (importing || exporting || EditingField(e.target as WorkspaceNode, key)) return;
                var resolved = symbol.Present && !e.ctrlKey ? symbol.Transform : key;
                if (!RouteWorkspaceKey(resolved, e, repeatKey)) return;
            }
            else
            {
                if (importing || exporting) return;
                if (EditingField(e.target as WorkspaceNode, key)) return;
                if (!Shortcut(key, e.ctrlKey, e.shiftKey, e.altKey) && !RouteNamedKey(e,true)) return;
            }
            e.PreventDefault(); e.StopImmediatePropagation();
        }
    }
}
