using UnityEngine;
using AvaAvaDance.Bindings;

namespace AvaAvaDance
{
    public sealed partial class DanceApp
    {
        WorkspaceNode audioSettings, dopeSheetPane;
        Button timeTab, waveTab, graphTab, curveTab, valuesTab;
        int keyframeTab;
        bool audioDockTab => keyframeTab == 2;
        bool graphDockTab => keyframeTab == 1 || keyframeTab == 3;
        bool valueGraphTab => keyframeTab == 3;

        void BuildRibbonTimelineTabs(WorkspaceNode header, WorkspaceNode dopeSheet, WorkspaceNode editorTools)
        {
            dopeSheetPane = dopeSheet;
            audioSettings = Box(keyframeEditor, "audio-controls", "row", "audio-controls");
            audioSettings.RemoveFromHierarchy();
            keyframeEditor.Insert(keyframeEditor.IndexOf(header) + 1, audioSettings);
            waveSourceChoice = new DropdownField { name = "wave-source", label = "Waveform source" };
            audioSettings.Add(waveSourceChoice);
            waveSourceChoice.RegisterValueChangedCallback(_ => {
                int index = waveSourceChoice.index - (soundtrack?.clip != null ? 1 : 0);
                selectedWaveId = index >= 0 && index < mixTracks.Count ? mixTracks[index].clip.id : null;
                RefreshBeatGrid();
            });
            Action(audioSettings, "WAV読込", true, () => Execute(Command.LoadWave));
            Action(audioSettings, "開始フレーム", true, () => Execute(Command.AudioPlacement));
            Action(audioSettings, "BPM推測", true, () => Execute(Command.EstimateBpm));
            Action(audioSettings, "BPM設定", true, () => Execute(Command.BeatSettings));
            Action(audioSettings, "スクラブ", true, () => Execute(Command.ScrubWave));
            Action(audioSettings, "ミュート", true, () => Execute(Command.MuteWave));
            Action(audioSettings, "独立ウィンドウ", true, () => ToggleTimeWindow(true));
            timeTab = Action(header, "Dope Sheet", true, () => SetKeyframeTab(0)); timeTab.name = "keyframe-tab-dope";
            graphTab = Action(header, "Interpolation Curves", true, () => SetKeyframeTab(1)); graphTab.name = "keyframe-tab-graph";
            graphTab.AddToClassList("advanced-tool");
            valuesTab = Action(header, "Value Graph", true, () => SetKeyframeTab(3)); valuesTab.name = "keyframe-tab-values";
            valuesTab.AddToClassList("advanced-tool");
            BuildValueGraph(graphPane);
            waveTab = Action(header, "Audio", true, () => SetKeyframeTab(2)); waveTab.name = "keyframe-tab-audio";
            waveTab.AddToClassList("advanced-tool");
            Action(header, "Palette", true, () => SelectInspector(InspectorTab.Curve)).AddToClassList("advanced-tool");
            Action(header, "Tools", true, () => editorTools.ToggleInClassList("hidden")).AddToClassList("advanced-tool");
            showInlineCurve = WorkspacePreferences.GetInt("Ribbon.InlineCurve") != 0;
            curveTab = Action(header, "Curve", true, () => {
                showRibbonCurve = !showRibbonCurve;
                WorkspacePreferences.SetInt("Workspace.InlineCurve", showRibbonCurve ? 1 : 0);
                PresentTimelineTab(ribbonProfile);
            });
            curveTab.AddToClassList("advanced-tool");
            BuildBeatControls(header);
        }

        void SetKeyframeTab(int index)
        {
            if (KeysCaptured()) return;
            keyframeTab = index;
            PresentTimelineTab(ribbonProfile);
            if (!audioDockTab) RefreshTimelineLabels();
        }

        void PresentTimelineTab(bool moving)
        {
            audioSettings.EnableInClassList("hidden", !audioDockTab);
            RefreshMotionSummary();
            waveform.EnableInClassList("dock-audio", audioDockTab);
            timeline.EnableInClassList("hidden", audioDockTab);
            dopeSheetPane.Q("time-scroll").EnableInClassList("hidden", audioDockTab);
            graphPane.EnableInClassList("hidden", !graphDockTab);
            dopeSheetPane.EnableInClassList("graph-tracks", graphDockTab);
            timeTab.EnableInClassList("active-tool", !graphDockTab && !audioDockTab);
            graphTab.EnableInClassList("active-tool", keyframeTab == 1);
            valuesTab.EnableInClassList("active-tool", valueGraphTab);
            waveTab.EnableInClassList("active-tool", audioDockTab);
            curveTab.EnableInClassList("hidden", graphDockTab || audioDockTab);
            curveTab.EnableInClassList("active-tool", showRibbonCurve);
            RefreshTimeLanes();
            MoveCurveControls(); RefreshCurveViews(); waveform.MarkDirtyRepaint();
        }
    }
}
