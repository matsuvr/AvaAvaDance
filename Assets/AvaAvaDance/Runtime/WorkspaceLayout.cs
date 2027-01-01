using Newtonsoft.Json.Linq;
using System;
using System.Linq;
using UnityEngine;
using AvaAvaDance.Bindings;

namespace AvaAvaDance
{
    public sealed partial class DanceApp
    {
        enum WorkspacePreset { Animation, Rigging, Compact, Easy }
        static readonly WorkspacePreset[] WorkspacePresetOrder = { WorkspacePreset.Easy, WorkspacePreset.Animation, WorkspacePreset.Rigging, WorkspacePreset.Compact };
        static readonly string[] WorkspacePresetLabels = { "Easy", "Animation", "Pose / IK", "Compact" };
        enum InspectorTab { Channels, Expressions, Scene, Curve, Materials, Post }
        const float CompactWorkspaceWidth = WindowPlacement.CompactWorkspaceWidth;
        const int DefaultInspectorWidth = 270;
        const int DefaultViewportPercent = 58;
        WorkspaceNode workspaceBody, workspaceStage, viewportPane, keyframeEditor, inspectorSplitter;
        WorkspaceNode rightDock, dockContent, inlineCurvePane, graphPane, layerEditor, layerList;
        WorkspaceNode channelDetails, sceneAttributes, sceneKeyActions, viewportOnboarding, easyPoseHud;
        WorkspaceNode[] inspectorPages;
        Button[] inspectorTabs;
        Button easyAnimatedRowsButton;
        DropdownField workspaceChoice;
        Label channelTarget, viewportOnboardingTitle, viewportSteps, easyPoseTarget, easyPoseHint;
        Label keyDestination, keyState, keyMode;
        WorkspaceNode orientationAxes;
        WorkspacePreset workspacePreset;
        InspectorTab inspectorTab;
        bool inspectorCollapsed;
        bool EasyWorkspace => workspacePreset == WorkspacePreset.Easy;
        float workspaceWidth = 1280;
        int inspectorWidth, viewportPercent;

        void BuildAnimationWorkspace(WorkspaceNode workspace)
        {
            var menu = Box(workspace, "menu", "row", "menu");
            LoadExtensions();
            BuildMmdMenus(menu);
            var statusLine = BuildStatusLine(workspace);
            BuildRibbon(workspace);

            workspaceBody = Box(workspace, "body", "workspace-body");
            workspaceStage = Box(workspaceBody, "stage", "workspace-stage");
            var toolbox = Box(workspaceStage, "toolbox", "toolbox");
            BuildOutliner(workspaceStage);
            var center = Box(workspaceStage, "center-column", "center-column");
            viewportPane = Box(center, "viewport-pane", "viewport-pane");
            BuildViewportChrome(viewportPane);
            viewport = Box(viewportPane, "viewport", "viewport");
            BuildCameraGuides();
            viewportTitle = new Label(); viewportTitle.AddToClassList("viewport-title"); viewport.Add(viewportTitle);
            viewportOnboarding = Box(viewport, "viewport-onboarding", "viewport-onboarding");
            viewportOnboardingTitle = new Label(ViewportOnboardingHeading()) { name = "viewport-onboarding-title" };
            viewportOnboarding.Add(viewportOnboardingTitle);
            Action(viewportOnboarding, "モデルを読み込む", true, PickPackage).name = "viewport-import-model";
            viewportNote = new Label(ViewportImportHint());
            viewportNote.AddToClassList("viewport-note"); viewportOnboarding.Add(viewportNote);
            viewportSteps = new Label(ViewportOnboardingSteps()) { name = "viewport-steps" };
            viewportOnboarding.Add(viewportSteps);
            easyPoseHud = Box(viewport, "easy-pose-hud", "row", "easy-pose-hud", "hidden");
            easyPoseHud.pickingMode = PickingMode.Ignore;
            easyPoseTarget = new Label { name = "easy-pose-target", authoredText = true, pickingMode = PickingMode.Ignore };
            easyPoseHint = new Label { name = "easy-pose-hint", pickingMode = PickingMode.Ignore };
            easyPoseHud.Add(easyPoseTarget);
            easyPoseHud.Add(easyPoseHint);
            orientationAxes = Box(viewport, "orientation", "orientation");
            orientationAxes.pickingMode = PickingMode.Ignore;
            plotData.Add(orientationAxes, ViewOrientation);
            var vertical = Box(center, "viewport-splitter", "workspace-splitter", "horizontal-splitter");

            keyframeEditor = Box(center, "keyframe-editor", "keyframe-editor");
            var editorHeader = Box(keyframeEditor, "keyframe-header", "row", "keyframe-header");
            var editorTools = Box(keyframeEditor, "keyframe-tools", "keyframe-tools", "hidden");
            var keyframeBody = Box(keyframeEditor, "keyframe-body", "row", "keyframe-body");
            var dopeSheet = Box(keyframeBody, "dopesheet-pane", "dopesheet-pane");
            graphPane = Box(keyframeBody, "graph-pane", "graph-pane");
            inlineCurvePane = Box(keyframeBody, "inline-curve-pane", "inline-curve-pane");
            var transportArea = Box(keyframeEditor, "time-slider-bar", "time-slider-bar");
            BuildTransport(transportArea);
            BuildTimeline(dopeSheet, editorTools, transport);
            BuildFrameBookmark(transport);
            BuildInterpolation(inlineCurvePane, graphPane);
            BuildRibbonTimelineTabs(editorHeader, dopeSheet, editorTools);
            timelineFilter = AddPoseFilter(editorHeader, "timeline-pose-filter");
            easyAnimatedRowsButton = Action(editorHeader, "キーありのみ", true, ToggleAnimatedRows);
            easyAnimatedRowsButton.name = "animated-rows-toggle";
            easyAnimatedRowsButton.tooltip = "キーが登録された行だけ表示します。";
            var range = Box(keyframeEditor, "range-slider-bar", "row", "range-slider-bar");
            BuildPlayback(range);
            BuildWaveControls(range);
            ProfileAction(editorTools, "登録", RegisterSelection, () => selectedTrack != null);
            ProfileAction(editorTools, "切り取り", CutKeys, () => EditKeys().Any(CanRemoveKey));
            ProfileAction(editorTools, "列挿入", () => ShiftRibbonColumn(true));
            ProfileAction(editorTools, "列削除", () => ShiftRibbonColumn(false));
            ProfileAction(editorTools, "時間伸縮", () => Execute(Command.ScaleKeyframes));
            ProfileAction(editorTools, "ブックマーク", ToggleBookmark);
            ProfileAction(editorTools, "前のブックマーク", () => JumpBookmark(false));
            ProfileAction(editorTools, "次のブックマーク", () => JumpBookmark(true));
            ProfileAction(editorTools, "独立タイムライン", () => ToggleTimeWindow(false));

            inspectorSplitter = Box(workspaceBody, "inspector-splitter", "workspace-splitter", "vertical-splitter");
            BuildInspector(workspaceBody);
            BuildToolbox(toolbox);
            autoCurve.RemoveFromHierarchy();
            statusLine.rig.Add(autoCurve);
            modeSwitch = Action(statusLine.mode, "モデル編", false, () => ChangeMode(!modelMode));
            modeField = Choice(statusLine.mode, new[] { SceneModeName }, "モデルを選択");
            modeField.authoredChoiceStart = 1;
            modeField.name = "active-model";
            modeField.RegisterValueChangedCallback(e => ChooseMode(e.newValue));

            var settings = WindowPlacement.WorkspaceDefaults(
                WorkspacePreferences.GetInt("Workspace.Preset", (int)WorkspacePreset.Easy),
                WorkspacePreferences.GetInt("Workspace.ViewportPercent", DefaultViewportPercent),
                WorkspacePreferences.GetInt("Workspace.InspectorWidth", DefaultInspectorWidth));
            workspacePreset = (WorkspacePreset)settings.preset;
            viewportPercent = settings.viewport;
            inspectorWidth = settings.dock;
            showHandles = WorkspacePreferences.GetInt("Ribbon.Handles", EasyWorkspace ? 1 : 0) != 0;
            SyncRigToggles();
            workspaceChoice = new DropdownField(WorkspacePresetLabels.ToList(), Array.IndexOf(WorkspacePresetOrder, workspacePreset))
            {
                name = "workspace-preset",
                tooltip = "Workspace"
            };
            workspaceChoice.RegisterValueChangedCallback(_ => ChooseWorkspace(WorkspacePresetOrder[workspaceChoice.index]));
            AttachWorkspaceChoice(menu);
            Action(statusLine.tools, "Dock", true, () => SelectInspector(inspectorTab, true));
            outlinerButton = Action(statusLine.tools, "Outliner", true, ShowOutliner);

            BindSplitter(vertical, true, () => viewportPane.layout.height, pixels => {
                viewportPercent = WindowPlacement.WorkspaceDefaults(0, Mathf.RoundToInt(100 * pixels / Mathf.Max(1, center.layout.height)), inspectorWidth).viewport;
                ApplyWorkspaceSizing();
            }, () => WorkspacePreferences.SetInt("Workspace.ViewportPercent", viewportPercent));
            BindSplitter(inspectorSplitter, false, () => inspectorWidth, pixels => {
                inspectorWidth = WindowPlacement.WorkspaceDefaults(0, viewportPercent, Mathf.RoundToInt(pixels)).dock;
                ApplyWorkspaceSizing();
            }, () => WorkspacePreferences.SetInt("Workspace.InspectorWidth", inspectorWidth));
            SelectInspector(InspectorTab.Channels);
            if (EasyWorkspace) SelectInspector(InspectorTab.Channels, true);
            ApplyWorkspaceSizing();
            SyncViewportOnboarding();
        }

        void BuildInspector(WorkspaceNode parent)
        {
            rightDock = Box(parent, "right-dock", "right-dock");
            dockContent = Box(rightDock, "dock-content", "dock-content");
            var scroll = new ScrollView(ScrollViewMode.Vertical);
            scroll.name = "inspector-scroll";
            scroll.AddToClassList("inspector-scroll");
            dockContent.Add(scroll);
            var rail = Box(rightDock, "dock-tabs-rail", "dock-tabs-rail");
            string[] labels = { "Channel Box", "Expressions", "Scene / Render", "Interpolation Curves", "材質", "Post  ·  撮影の仕上げ" };
            string[] ids = { "channel", "expressions", "scene", "curve", "materials", "post" };
            inspectorPages = new WorkspaceNode[labels.Length];
            inspectorTabs = new Button[labels.Length];
            for (int i = 0; i < labels.Length; i++)
            {
                var tab = (InspectorTab)i;
                inspectorPages[i] = Box(scroll, "tab-" + ids[i], "inspector-page");
                var button = Action(rail, InspectorTabName(i), true, () => SelectInspector(tab, true));
                button.name = "dock-tab-" + ids[i];
                button.tooltip = labels[i];
                inspectorTabs[i] = button;
                inspectorPages[i].Add(new Label(labels[i]) { name = "inspector-title" });
            }

            sharedBottom = inspectorPages[0];
            channelTarget = new Label(); channelTarget.AddToClassList("channel-target"); sharedBottom.Add(channelTarget);
            BuildVrmConstraintToggles(sharedBottom);
            keyDestination = new Label { name = "layer-destination" };
            sharedBottom.Add(keyDestination);
            var registration = Box(sharedBottom, "registration-state", "row");
            keyState = new Label { name = "key-state" }; registration.Add(keyState);
            keyMode = new Label { name = "auto-key-state" }; registration.Add(keyMode);
            BuildTransformBar(sharedBottom);
            BuildModelScale(sharedBottom);
            BuildBoneControls(sharedBottom);
            sceneKeyActions = Box(sharedBottom, "scene-key-actions", "row");
            ProfileAction(sceneKeyActions, "登録", RegisterSelection, () => selectedTrack != null);
            ProfileAction(sceneKeyActions, "回転をリセット", () => Execute(Command.ZeroAngles));
            channelDetails = Box(sharedBottom, "channel-details");
            var sceneAttrButton = Action(sceneKeyActions, "シーン属性", true, () => SelectInspector(InspectorTab.Scene));
            sceneAttrButton.AddToClassList("advanced-tool");
            layerEditor = Box(sharedBottom, "layer-editor", "layer-editor");
            layerEditor.Add(new Label("Layer Editor") { name = "layer-editor-title" });
            var layerTabs = Box(layerEditor, "layer-tabs", "row");
            layerList = Box(layerEditor, "animation-layers", "layer-list");
            var model = Panel(layerEditor, "model", "Models / IK");
            Button anim = null, models = null;
            anim = Action(layerTabs, "モーション", true, () => ChooseLayerTab(false));
            models = Action(layerTabs, "Models / IK", true, () => ChooseLayerTab(true));
            void ChooseLayerTab(bool showModels)
            {
                layerList.EnableInClassList("hidden", showModels);
                model.EnableInClassList("hidden", !showModels);
                anim.EnableInClassList("active-tool", !showModels);
                models.EnableInClassList("active-tool", showModels);
            }
            ChooseLayerTab(false);
            Buttons(model, "読込", "削除");
            visibilityToggle = new Toggle("表示"); model.Add(visibilityToggle);
            visibilityToggle.RegisterValueChangedCallback(e => {
                if (actor.modelSwitch == null) return;
                StopPlayback();
                var state = actor.modelSwitch.Current;
                state.Hidden = !e.newValue;
                actor.modelSwitch.Preview(state);
                RedrawOverlay();
            });
            modelSelfToggle = new Toggle("セルフ影") { value = true }; model.Add(modelSelfToggle);
            modelSelfToggle.RegisterValueChangedCallback(e => { actor.modelSelfShadow = e.newValue; ApplyShadow(shadowTrack.Current); });
            BuildRigControls(model);

            BuildMorphControls(inspectorPages[1]);
            var morphActions = Box(inspectorPages[1], "expression-actions", "row", "expression-actions");
            Action(morphActions, "全表情登録", true, () => Execute(Command.RegisterMorphs));
            Action(morphActions, "リセット", true, () => Execute(Command.ResetMorphs));
            Action(morphActions, "リップシンク", true, () => Execute(Command.LipSync));
            Action(morphActions, "まばたき", true, () => Execute(Command.Blink));
            sceneAttributes = Box(inspectorPages[2], "scene-attributes");
            BuildSceneControls(sceneAttributes);
            BuildShadowPanel(sceneAttributes);
            BuildAccessories(sceneAttributes);
            foreach (var panel in new[] { cameraPanel, lightPanel, shadowPanel, accessory })
                MakeCollapsible(panel, panel != accessory);
            var view = Panel(inspectorPages[2], "view-options", "View");
            BuildViewControls(view);
            MakeCollapsible(view, false);
            BuildMaterialInspector(inspectorPages[(int)InspectorTab.Materials]);
        }

        static void MakeCollapsible(WorkspaceNode panel, bool open)
        {
            var heading = (Label)panel[0];
            var children = panel.Children().Skip(1).ToArray();
            panel.Clear();
            var foldout = new Foldout { text = heading.text, value = open };
            foldout.AddToClassList("inspector-foldout");
            panel.Add(foldout);
            foreach (var child in children) foldout.Add(child);
        }

        void RefreshInspector()
        {
            if (channelTarget == null) return;
            channelTarget.text = selectedTrack is MotionTrack<CameraPose> or FinishTrack { Channel: < 2 }
                ? "撮影カメラ " + ShotLetter(EditingCamera) : selectedTrack?.Name ?? "選択対象なし";
            channelTarget.authoredText = selectedTrack != null && IsAuthoredTrackName(selectedTrack);
            PresentChannelTarget();
            layerList.Clear();
            var track = selectedTrack;
            if (track?.SupportsLayers != true) return;
            var activeClip = track.Target?.clips.Find(clip => clip.id == track.ActiveClip);
            if (activeClip != null)
            {
                string weight = activeClip.weight.ToString("P0");
                layerList.Add(new Label($"クリップ重み　{weight}" + (activeClip.muted ? "  •  ミュート" : "")) { name = "clip-weight" });
            }
            void Row(string name, MotionLayer layer)
            {
                var row = Box(layerList, "", "row", "animation-layer");
                row.userData = layer;
                var button = Action(row, name, true, () => {
                    track.ActiveLayer = layer?.id;
                    if (layer == null || !layer.clips.Any(clip => clip.id == track.ActiveClip))
                        track.ActiveClip = layer?.clips.FirstOrDefault()?.id;
                    ChangeLayerContext();
                });
                button.authoredText = layer != null;
                button.AddToClassList("layer-name");
                button.EnableInClassList("active-tool", track.Target == layer);
                if (layer == null) return;
                var mute = Action(row, layer.muted ? "M" : "●", true, () => ToggleLayerMute(track, layer));
                mute.tooltip = layer.muted ? "レイヤーのミュートを解除" : "レイヤーをミュート";
            }
            Row("Base Animation", null);
            for (int i = 0; i < track.Layers.Count; i++) Row($"{i + 1}. {track.Layers[i].name}", track.Layers[i]);
            var actions = Box(layerList, "layer-actions", "row");
            Action(actions, "+ Layer", true, () => EditLayer(true));
            Action(actions, "設定", track.Target != null, () => EditLayer(false));
            Action(actions, "Clip…", track.Target != null, EditClip).tooltip = track.Target == null
                ? "「+ Layer」でレイヤーを追加し、登録先に選ぶとクリップを作成できます。" : "選択中のレイヤーのクリップを編集します。";
            if (track.Target == null) layerList.Add(new Label("クリップは追加したレイヤーに配置できます。") {style={whiteSpace=WhiteSpace.Normal}});
        }

        void PresentChannelTarget()
        {
            WorkspaceNode details = selectedTrack switch {
                MotionTrack<CameraPose> or FinishTrack { Channel: < 2 } => cameraPanel,
                MotionTrack<LightPose> => lightPanel,
                MotionTrack<AccessoryPose> => accessory,
                _ => null
            };
            bool showInChannel = !inspectorCollapsed && inspectorTab == InspectorTab.Channels;
            foreach (var section in new[] { cameraPanel, lightPanel, shadowPanel, accessory })
            {
                var parent = showInChannel && section == details ? channelDetails : sceneAttributes;
                if (section.parent != parent)
                {
                    section.RemoveFromHierarchy();
                    if (parent == sceneAttributes)
                    {
                        var order = new[] { cameraPanel, lightPanel, shadowPanel, accessory };
                        int index = sceneAttributes.Children().Count(item => Array.IndexOf(order, item) < Array.IndexOf(order, section));
                        parent.Insert(index, section);
                    }
                    else parent.Add(section);
                }
            }
            MenuRoot.Q("camera-transform").EnableInClassList("hidden", selectedTrack is not MotionTrack<CameraPose>);
            bool showTransform = HasNumericChannels(selectedTrack);
            MenuRoot.Q("transform-bar").EnableInClassList("hidden", !showTransform);
            SyncVrmConstraintToggles();
            modelScaleField.EnableInClassList("hidden", !modelMode || selectedTrack != actor.modelSwitch);
            if (modelMode) modelScaleField.SetValueWithoutNotify(actor.placementScale);
            sceneKeyActions.EnableInClassList("hidden", modelMode || selectedTrack == null);
            channelDetails.EnableInClassList("hidden", details == null);
        }

        void SelectInspector(InspectorTab tab, bool toggle = false)
        {
            if (KeysCaptured()) return;
            if (tab == InspectorTab.Post && (tab != inspectorTab || inspectorCollapsed))
            {
                compareDocument = documentGeneration;
                compareBaseline = CurrentCameraLook?.Copy();
                compareLook.SetValueWithoutNotify(false);
            }
            inspectorCollapsed = toggle && inspectorTab == tab && !inspectorCollapsed;
            inspectorTab = tab;
            if (cameraTrack != null) SyncFinishInspector();
            SyncMaterialInspector();
            for (int i = 0; i < inspectorPages.Length; i++)
            {
                inspectorPages[i].EnableInClassList("hidden", i != (int)tab);
                inspectorTabs[i].EnableInClassList("active-tool", !inspectorCollapsed && i == (int)tab);
            }
            MoveCurveControls();
            PresentChannelTarget();
            dockContent.EnableInClassList("hidden", inspectorCollapsed);
            rightDock.EnableInClassList("dock-collapsed", inspectorCollapsed);
            ApplyWorkspaceSizing();
        }

        void ShowModelProperties()
        {
            if (!ribbonProfile || KeysCaptured()) return;
            SelectInspector(InspectorTab.Channels);
            rightDock.Q<ScrollView>("inspector-scroll").scrollOffset = Vector2.zero;
        }

        void MoveCurveControls()
        {
            var row = MenuRoot.Q("interpolation");
            var parent = !inspectorCollapsed && inspectorTab == InspectorTab.Curve ? inspectorPages[3] : inlineCurvePane;
            if (row.parent != parent) { row.RemoveFromHierarchy(); parent.Add(row); }
            inlineCurvePane.EnableInClassList("hidden", EasyWorkspace || !showRibbonCurve || audioDockTab || graphDockTab || parent != inlineCurvePane);
        }

        void AttachWorkspaceChoice(WorkspaceNode bar)
        {
            if (bar == null || workspaceChoice == null) return;
            bar.Q("menu-space")?.RemoveFromHierarchy();
            var space = Box(bar, "menu-space", "menu-space");
            space.pickingMode = PickingMode.Ignore;
            workspaceChoice.RemoveFromHierarchy();
            bar.Add(workspaceChoice);
        }

        void ChooseWorkspace(WorkspacePreset preset)
        {
            if (KeysCaptured())
            {
                workspaceChoice.SetValueWithoutNotify(WorkspacePresetLabels[Array.IndexOf(WorkspacePresetOrder, workspacePreset)]);
                return;
            }
            workspacePreset = preset;
            workspaceChoice.SetValueWithoutNotify(WorkspacePresetLabels[Array.IndexOf(WorkspacePresetOrder, preset)]);
            WorkspacePreferences.SetInt("Workspace.Preset", (int)preset);
            if (outlinerPreference < 0) outlinerOpen = !EasyWorkspace && workspaceWidth >= 1200;
            if (EasyWorkspace && WorkspacePreferences.GetInt("Ribbon.Handles", -1) < 0)
            {
                showHandles = true;
                SyncRigToggles();
            }
            SelectInspector(InspectorTab.Channels);
            if (EasyWorkspace) SelectInspector(InspectorTab.Channels, true);
            SyncLayerSelector();
            RefreshTimeLanes();
            RefreshTimelineLabels();
            SyncRegistrationSummary();
            ApplyWorkspaceSizing();
            RedrawOverlay();
        }

        bool KeysCaptured() => movingCut >= 0 || transformKey != KeyCode.None || dragging || draggedTrack != null || draftSlider != null;

        void ResetAnimationLayout()
        {
            foreach (var key in new[] { "Workspace.Preset", "Workspace.ViewportPercent", "Workspace.InspectorWidth", "Workspace.InlineCurve", "Workspace.Outliner" })
                WorkspacePreferences.DeleteKey(key);
            outlinerPreference = -1;
            viewportPercent = DefaultViewportPercent;
            inspectorWidth = DefaultInspectorWidth;
            ChooseWorkspace(WorkspacePreset.Easy);
        }

        void ResizeAnimationWorkspace(WorkspaceNode workspace, float width, float height)
        {
            if (workspaceStage == null || !float.IsFinite(width) || !float.IsFinite(height)) return;
            workspaceWidth = width;
            if (outlinerPreference < 0) outlinerOpen = !EasyWorkspace && width >= 1200;
            statusControls.style.minWidth = Mathf.Max(0, width - 2);
            workspace.EnableInClassList("compact-workspace", width < CompactWorkspaceWidth);
            workspace.style.minHeight = Mathf.Max(0, height);
            ApplyWorkspaceSizing();
        }

        void ApplyWorkspaceSizing()
        {
            if (rightDock == null) return;
            MenuRoot?.Q("workspace")?.EnableInClassList("easy-workspace", EasyWorkspace);
            bool stacked = WindowPlacement.StackWorkspace((int)workspacePreset, workspaceWidth);
            workspaceBody.EnableInClassList("stacked-workspace", stacked);
            outliner.EnableInClassList("hidden", !outlinerOpen);
            outliner.style.width = stacked ? Mathf.Clamp(workspaceWidth * .26f, 100, 180) : 216;
            outlinerButton?.EnableInClassList("active-tool", outlinerOpen);
            easyAnimatedRowsButton?.EnableInClassList("active-tool", animatedRowsOnly);
            RefreshOutliner();
            rightDock.style.width = stacked ? new StyleLength(StyleKeyword.Auto) : new StyleLength(inspectorCollapsed ? 48 : inspectorWidth);
            inspectorSplitter.EnableInClassList("hidden", stacked || inspectorCollapsed);
            float ratio = WindowPlacement.ViewportShare((int)workspacePreset, viewportPercent) / 100f;
            viewportPane.style.flexGrow = ratio;
            keyframeEditor.style.flexGrow = 1 - ratio;
        }

        static void BindSplitter(WorkspaceNode splitter, bool horizontal, Func<float> initial, Action<float> resize, Action save)
        {
            Vector2 origin = default;
            float size = 0;
            splitter.focusable = true;
            splitter.RegisterCallback<KeyDownEvent>(e => {
                if (e.modifiers != 0 || splitter.HasPointerCapture(PointerId.mousePointerId)) return;
                int step = horizontal
                    ? e.keyCode == KeyCode.UpArrow ? -1 : e.keyCode == KeyCode.DownArrow ? 1 : 0
                    : e.keyCode == KeyCode.LeftArrow ? 1 : e.keyCode == KeyCode.RightArrow ? -1 : 0;
                if (step == 0) return;
                resize(initial() + step * 16);
                save();
                e.StopPropagation();
            });
            splitter.RegisterCallback<PointerDownEvent>(e => {
                if (e.button != 0) return;
                origin = e.position; size = initial();
                splitter.CapturePointer(e.pointerId);
                e.StopPropagation();
            });
            splitter.RegisterCallback<PointerMoveEvent>(e => {
                if (splitter.HasPointerCapture(e.pointerId))
                    resize(size + (horizontal ? e.position.y - origin.y : origin.x - e.position.x));
            });
            splitter.RegisterCallback<PointerUpEvent>(e => {
                if (splitter.HasPointerCapture(e.pointerId)) splitter.ReleasePointer(e.pointerId);
            });
            splitter.RegisterCallback<PointerCaptureOutEvent>(_ => save());
        }

        void BuildToolbox(WorkspaceNode parent)
        {
            var tools = bone.Q("bone-tools");
            tools.RemoveFromHierarchy(); parent.Add(tools);
            string[] labels = { "Q", "W", "E", "R" };
            for (int i = 0; i < toolButtons.Length; i++)
            {
                toolButtons[i].tooltip = $"{toolButtons[i].text} ({labels[i]})";
                toolButtons[i].text = labels[i];
            }
            Action(parent, "L/G", true, ToggleCoordinateSpace).tooltip = "ローカル / ワールド";
            Action(parent, "Flip", true, MirrorDraft).tooltip = "ポーズ反転";
            Action(parent, "Rest", true, () => { if (ModelBones()) PreviewBone(BonePose.Rest); }).tooltip = "姿勢を初期化";
            var views = Action(parent, "View", true);
            views.clicked += () => ShowViewportMenu(views, ViewChoices());
            void AdvancedTool(string label, Action run, string tip)
            {
                var button = Action(parent, label, true, run);
                button.tooltip = tip;
                button.AddToClassList("advanced-tool");
            }
            AdvancedTool("Grid", () => Execute(Command.Grid), "座標軸 / 床グリッド");
            AdvancedTool("Pop", () => Execute(Command.SeparateWindow), "別窓プレビュー");
            AdvancedTool("Keys", () => ToggleTimeWindow(false), "独立タイムライン");
            AdvancedTool("WAV", () => ToggleTimeWindow(true), "独立オーディオ");
            AdvancedTool("Ops", ToggleDock, "独立操作パネル");
        }

        void FocusSelectedTarget() => FrameViewport(true);

        void ToggleCoordinateSpace() { localAxes = !localAxes; SyncAxes(); }

        string InspectorTabName(int tab) => (englishMenus ? new[]{"Ch.","Expr.","Scene","Curve","Mat.","Post"} : new[]{"数値","表情","シーン","補間","材質","Post"})[tab];
        (string, Action)[] ViewChoices() => new (string, Action)[] {
            (englishMenus?"Front":"正面", () => SetViewAngles(0, 0)), (englishMenus?"Back":"背面", () => SetViewAngles(0, 180)),
            (englishMenus?"Top":"上面", () => SetViewAngles(90, 0)), (englishMenus?"Bottom":"下面", () => SetViewAngles(-90, 0)),
            (englishMenus?"Left":"左面", () => SetViewAngles(0, -90)), (englishMenus?"Right":"右面", () => SetViewAngles(0, 90)),
            (englishMenus?"Animation camera":"アニメーションカメラ", ShowAnimatedCamera),
            (WithShortcut(englishMenus ? "Frame all" : "全体を表示", "viewport.frameAll", "ビューポート"), () => FrameViewport(false)),
            (WithShortcut(englishMenus ? "Frame selection" : "選択対象を表示", "viewport.focus", "ビューポート"), FocusSelectedTarget),
            (englishMenus?"Follow target":"視点追従", () => Execute(Command.ViewTargetFollow)),
            (englishMenus?"Fullscreen":"全画面", () => Execute(Command.Fullscreen))
        };

        string ViewportImportHint() => englishMenus
            ? "Open Create → Import model, or drop a model file here."
            : "「作成」メニューからモデルを読み込むか、ファイルをここへドロップしてください。";

        string ViewportOnboardingHeading() => englishMenus
            ? "Load a model to start animating"
            : "モデルを読み込んでアニメーションを始めましょう";

        string ViewportOnboardingSteps() => englishMenus
            ? "1. Pose (W Move / E Rotate / IK)  →  2. Set key (S)  →  3. Move time  →  4. Play (Alt+V)"
            : "1. ポーズ作成（W 移動 / E 回転 / IK） → 2. キー登録（S） → 3. 時間を進める → 4. 再生（Alt+V）";

        void SyncViewportOnboarding()
        {
            bool empty = actor.avatar == null && drawOrder.Count == 0;
            viewportOnboarding?.EnableInClassList("hidden", !empty);
            viewportNote?.EnableInClassList("hidden", !empty);
            if (viewportOnboardingTitle != null) viewportOnboardingTitle.text = ViewportOnboardingHeading();
            if (viewportNote != null) viewportNote.text = ViewportImportHint();
            if (viewportSteps != null) viewportSteps.text = ViewportOnboardingSteps();
            SyncRegistrationSummary();
        }

        void BuildViewportChrome(WorkspaceNode parent)
        {
            var menus = Box(parent, "viewport-menu", "row", "viewport-menu");
            var toolbar = Box(parent, "viewport-toolbar", "row", "viewport-toolbar");
            void Menu(string title, Func<(string, Action)[]> items)
            {
                var button = Action(menus, title, true);
                button.clicked += () => ShowViewportMenu(button, items());
            }
            void Commands(string title, params Command[] ids)
            {
                var button = Action(menus, title, true);
                button.clicked += () => {
                    var menu = new CommandMenuBuilder();
                    foreach (var id in ids)
                    {
                        bool marked = commands.TryGetValue(id, out var binding) && binding.Checked?.Invoke() == true;
                        string label = MenuEntryName(id);
                        if (Available(id)) menu.AddItem(label, marked, () => Execute(id));
                        else menu.AddDisabledItem(label + (englishMenus ? " (unavailable) " : "（使用不可）") + CommandRequirement(id), marked);
                    }
                    menu.DropDown(button.worldBound, button, false);
                };
            }
            Menu("View", ViewChoices);
            Commands("Shading", Command.Wireframe, Command.TransparentModel, Command.EdgeWidth, Command.EdgeColor, Command.Antialias);
            Commands("Lighting", Command.SelfShadow, Command.GroundShadow, Command.ShadowColor);
            Commands("Show", Command.Grid, Command.HideModel, Command.ShowBodies, Command.ShowImage, Command.ShowVideo);
            Commands("Preview / Output", Command.OutputSize, Command.ExportMp4, Command.ExportAvi, Command.ExportImage,
                Command.PerformanceSettings);
            Commands("Panels", Command.FollowCamera, Command.SeparateWindow, Command.Topmost);
            void Tool(string label, Command command) => ProfileAction(toolbar, label, () => Execute(command), () => Available(command));
            Tool("Grid", Command.Grid); Tool("Wire", Command.Wireframe); Tool("Alpha", Command.TransparentModel);
            ProfileAction(toolbar, "Bones", ToggleMarkers);
            viewportIkButton = ProfileAction(toolbar, "IK", ToggleHandles);
            viewportIkButton.tooltip = "FK / IK 編集を切り替え (W で関節をドラッグ)";
            SyncRigToggles();
            Tool("Bodies", Command.ShowBodies); Tool("Shadow", Command.SelfShadow);
            Tool("Floor", Command.GroundShadow); Tool("Camera", Command.FollowCamera); Tool("Pop", Command.SeparateWindow);
            cameraViewButton = Action(toolbar, "編集ビュー", true, ShowAnimatedCamera);
            cameraViewButton.name = "show-edit-camera";
            outputViewButton = Action(toolbar, "撮影プレビュー", true, ShowOutputCamera);
            outputViewButton.name = "show-output-camera";
            Action(toolbar, "Post", true, ShowCameraLook).name = "show-camera-post";
            thumbnailToggle = new Toggle("出力小窓") { name = "toggle-shot-thumbnail" };
            toolbar.Add(thumbnailToggle);
            thumbnailToggle.RegisterValueChangedCallback(_ => RefreshShotThumbnail());
        }

        static void ShowViewportMenu(Button anchor, (string name, Action invoke)[] items)
        {
            var menu = new CommandMenuBuilder();
            foreach (var item in items) menu.AddItem(item.name, false, item.invoke);
            menu.DropDown(anchor.worldBound, anchor, false);
        }

        JObject ViewOrientation()
        {
            var directions = new JArray();
            if (previewCamera != null)
            {
                foreach (var axis in new[] { Vector3.right, Vector3.up, Vector3.forward })
                {
                    var direction = previewCamera.transform.InverseTransformDirection(axis);
                    directions.Add(new JArray(direction.x, -direction.y));
                }
            }
            return new JObject { ["type"] = "orientation", ["axes"] = directions };
        }
    }
}
