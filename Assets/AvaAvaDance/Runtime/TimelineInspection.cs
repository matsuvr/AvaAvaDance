using System;
using System.Collections.Generic;
using AvaAvaDance.Bindings;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace AvaAvaDance
{
    public sealed partial class DanceApp
    {
        WorkspaceNode shotLane, cutTools, valuePane, valueCanvas;
        DropdownField valueChannel;
        Label outputRate, valueReading;
        (MotionTrack track, long revision, int channel, int first, int last) valueRange;
        float[] valueSamples = Array.Empty<float>();
        static readonly List<string> BoneGraphChannels = new() {
            "X (m)", "Y (m)", "Z (m)", "RX (°)", "RY (°)", "RZ (°)" };
        static readonly List<string> CameraGraphChannels = new(BoneGraphChannels) { "Distance (m)", "FOV (°)" };
        static readonly List<string> PropGraphChannels = new(BoneGraphChannels) { "Scale" };
        static readonly List<string> MorphGraphChannels = new() { "Weight (%)" };
        static readonly List<string> EffectGraphChannels = new() { "Value" };
        static readonly List<string> NoGraphChannels = new();

        void BuildShotLane(WorkspaceNode parent)
        {
            cutTools = Box(parent, "cut-tools", "row", "cut-tools");
            cutTools.Add(new Label("Cuts"));
            cutSelection = new Label { name = "cut-selection" };
            cutTools.Add(cutSelection);
            addCut = Action(cutTools, "切替キーを追加", true, ShowShotCamera);
            addCut.name = "cut-add";
            splitCut = Action(cutTools, "再生位置で分割", false, SplitCut);
            splitCut.name = "cut-split";
            for (int i = 0; i < assignCut.Length; i++)
            {
                int index = i;
                string letter = "ABC"[i].ToString();
                var button = assignCut[i] = Action(cutTools, letter, false, () => SetCutCamera(selectedCut, index));
                button.name = "cut-camera-" + letter;
                button.tooltip = "カメラを変更";
            }
            deleteCut = Action(cutTools, "境界を削除", false, DeleteCut);
            deleteCut.name = "cut-delete";
            shotLane = Box(parent, "shot-lane", "shot-lane");
            shotLane.focusable = true;
            shotLane.tooltip = "Cuts";
            timelinePlots.Add(shotLane, () => ShotLaneState(firstFrame, VisibleColumns, FrameWidth));
            shotLane.RegisterCallback<PointerDownEvent>(BeginCutDrag);
            shotLane.RegisterCallback<PointerMoveEvent>(e => {
                if (movingCut < 0) return;
                UpdateCutDrag(e.localPosition.x);
                e.StopPropagation();
            });
            shotLane.RegisterCallback<PointerUpEvent>(e => {
                if (movingCut < 0 || e.button != 0) return;
                UpdateCutDrag(e.localPosition.x);
                int from = movingCut, to = proposedCut;
                CancelCutDrag();
                if (CanEditCuts && from != to)
                {
                    CommitKeys(new[] {
                        new KeyChange { Track = shotTrack, Frame = from, DocumentFrame = frame },
                        new KeyChange { Track = shotTrack, Frame = to, DocumentFrame = frame, After = shotTrack.KeyAt(from) }
                    });
                    selectedCut = to;
                    SelectCameraAttributes(CutAt(to).camera, true);
                }
                else if (CanEditCuts) SelectCut(from);
                e.StopPropagation();
            });
            shotLane.RegisterCallback<PointerCaptureOutEvent>(_ => CancelCutDrag());
        }

        void BeginCutDrag(PointerDownEvent e)
        {
            if (e.button != 0 || !CanEditCuts) return;
            float x = e.localPosition.x;
            shotLane.Focus();
            e.StopPropagation();
            if (x < NameWidth) { SelectCut(frame); return; }
            int at = TimeAt(x, null);
            int edge = firstFrame + Mathf.RoundToInt((x - NameWidth) / FrameWidth);
            if (edge <= 0 || shotTrack?.KeyAt(edge) == null ||
                Mathf.Abs(x - NameWidth - (edge - firstFrame) * FrameWidth) > Mathf.Min(5, FrameWidth * .34f))
            {
                SelectCut(at);
                return;
            }
            StopPlayback();
            minimumCut = CutAt(edge - 1).start + 1;
            int last = Math.Max(LastFrame(), AudioLastFrame);
            maximumCut = Math.Min(CutAt(edge).end - 1, last);
            if (edge == last) minimumCut = last;
            movingCut = proposedCut = edge;
            cutPointerStart = x;
            shotLane.CapturePointer(e.pointerId);
            RefreshCutTools();
        }

        void UpdateCutDrag(float x)
        {
            double exact = movingCut + (x - cutPointerStart) / (double)FrameWidth;
            int target = CurrentBeatGrid.IsActive
                ? CurrentBeatGrid.SnapPosition(exact, MaxFrame, TimelineFps)
                : Mathf.RoundToInt((float)exact);
            proposedCut = Mathf.Clamp(target, minimumCut, maximumCut);
            shotLane.MarkDirtyRepaint();
        }

        void CancelCutDrag()
        {
            if (movingCut < 0) return;
            movingCut = -1;
            shotLane.ReleasePointer(PointerId.mousePointerId);
            RefreshCutTools();
        }

        JObject ShotLaneState(int first, int columns, float spacing)
        {
            var segments = new JArray();
            int end = Math.Min(MaxFrame + 1, first + columns + 1);
            int at = movingCut >= 0 && first >= Math.Min(movingCut, proposedCut) && first < Math.Max(movingCut, proposedCut)
                ? movingCut - 1 : first;
            while (true)
            {
                var cut = CutAt(at);
                int start = cut.start == movingCut ? proposedCut : cut.start;
                int next = cut.end == movingCut ? proposedCut : cut.end;
                if (next > first && start < end)
                {
                    string id = "ABC"[cut.camera].ToString();
                    string caption = id + "   " + start + " F";
                    if (bookmarkMemos.TryGetValue(start, out var memo) && !string.IsNullOrWhiteSpace(memo)) caption += "   " + memo;
                    segments.Add(new JArray(Math.Max(first, start), Math.Min(end, next), id, caption, start,
                        cut.start == (movingCut >= 0 ? movingCut : selectedCut), start <= frame && frame < next));
                }
                if (next >= end) break;
                at = cut.end;
            }
            return new JObject { ["kind"] = "shots", ["first"] = first, ["frame"] = frame,
                ["nameWidth"] = NameWidth, ["spacing"] = spacing, ["segments"] = segments,
                ["output"] = ShotLetter(OutputCamera), ["drag"] = movingCut >= 0 ? proposedCut : -1 };
        }

        void RefreshTimeLanes()
        {
            bool hideCuts = graphDockTab || audioDockTab || EasyWorkspace && shotTrack == null;
            shotLane?.EnableInClassList("hidden", hideCuts);
            cutTools?.EnableInClassList("hidden", hideCuts);
            RefreshWaveSources();
            waveform?.EnableInClassList("hidden", graphDockTab || !audioDockTab && peaks.Length == 0 && mixTracks.Count == 0);
            soundVolume?.EnableInClassList("hidden", EasyWorkspace && peaks.Length == 0 && mixTracks.Count == 0);
            if (valueGraphTab) RefreshValueGraph();
        }

        void BuildValueGraph(WorkspaceNode parent)
        {
            valuePane = Box(parent, "value-graph", "value-graph");
            var header = Box(valuePane, "value-graph-header", "row");
            valueChannel = new DropdownField { name = "value-channel", label = "Value" };
            valueReading = new Label { name = "value-reading" };
            header.Add(valueChannel);
            header.Add(valueReading);
            valueCanvas = Box(valuePane, "value-plot", "value-plot");
            valuePane.style.flexGrow = valueCanvas.style.flexGrow = 1;
            valueCanvas.style.minHeight = 44;
            valueChannel.RegisterValueChangedCallback(_ => RefreshValueGraph());
            timelinePlots.Add(valueCanvas, ValueGraphState);
            valueCanvas.RegisterCallback<PointerDownEvent>(e => {
                if (e.button != 0 || exporting || importing || KeysCaptured()) return;
                SetFrame(SnapWaveAt(e.localPosition.x, firstFrame, FrameWidth, 0));
                e.StopPropagation();
            });
            valueCanvas.RegisterCallback<WheelEvent>(e => {
                int delta = Math.Sign(e.delta.y);
                if (e.altKey && ribbonProfile)
                {
                    int anchor = firstFrame + Mathf.FloorToInt(e.localMousePosition.x / FrameWidth);
                    ribbonFrameWidth = Mathf.Clamp(ribbonFrameWidth - delta * 2, 4, 48);
                    WorkspacePreferences.SetInt("Ribbon.FrameWidth", ribbonFrameWidth);
                    SetFirstFrame(anchor - Mathf.FloorToInt(e.localMousePosition.x / FrameWidth));
                }
                else SetFirstFrame(firstFrame + 5 * delta);
                e.StopPropagation();
            });
        }

        List<string> GraphChannels() => selectedTrack switch {
            MotionTrack<CameraPose> => CameraGraphChannels,
            MotionTrack<BonePose> => BoneGraphChannels,
            MotionTrack<AccessoryPose> => PropGraphChannels,
            MotionTrack<float> t when t != shotTrack => MorphGraphChannels,
            FinishTrack t when !IsFinishAA(t.Channel) => EffectGraphChannels,
            _ => NoGraphChannels
        };

        static float GraphValue(object pose, int axis) => pose switch {
            BonePose bone => axis < 3 ? bone.Position[axis] : SignedAngles(bone.Rotation)[axis-3],
            CameraPose camera => axis < 3 ? camera.Center[axis] * SceneUnit :
                axis < 6 ? camera.Angles[axis-3] : axis == 6 ? camera.Distance * SceneUnit : camera.ViewAngle,
            AccessoryPose prop => axis < 3 ? prop.Position[axis] * SceneUnit : axis < 6 ? prop.Rotation[axis-3] : prop.Scale,
            float weight => 100 * weight,
            FinishValue effect => effect.Number,
            _ => 0
        };

        void RefreshValueGraph()
        {
            if (valuePane == null) return;
            valuePane.EnableInClassList("hidden", !valueGraphTab);
            if (!valueGraphTab) { valueRange = default; valueSamples = Array.Empty<float>(); return; }
            var choices = GraphChannels();
            if (valueChannel.choices != choices)
            {
                valueChannel.choices = choices;
                int initial = choices == CameraGraphChannels ? 7 : choices == BoneGraphChannels ? 1 : 0;
                valueChannel.SetValueWithoutNotify(choices.Count == 0 ? null : choices[initial]);
            }
            bool supported = valueChannel.index >= 0;
            valueChannel.SetEnabled(supported);
            valueReading.authoredText = supported;
            valueReading.text = supported ? DisplayName(selectedTrack) + "  " +
                GraphValue(selectedTrack.SampleValue(frame), valueChannel.index).ToString("0.###") : "Select a numeric track";
            valueCanvas.MarkDirtyRepaint();
        }

        JObject ValueGraphState()
        {
            int first = firstFrame;
            int last = Math.Min(MaxFrame, first + VisibleColumns);
            int axis = valueChannel.index;
            var range = (selectedTrack, selectedTrack?.Revision ?? 0, axis, first, last);
            if (range != valueRange)
            {
                valueRange = range;
                valueSamples = selectedTrack == null || axis < 0 ? Array.Empty<float>() : new float[last-first+1];
                for (int i = 0; i < valueSamples.Length; ++i)
                    valueSamples[i] = GraphValue(selectedTrack.SampleValue(first+i), axis);
            }
            return new JObject { ["kind"] = "values", ["first"] = first, ["spacing"] = FrameWidth,
                ["frame"] = frame, ["values"] = new JArray(valueSamples) };
        }
    }
}
