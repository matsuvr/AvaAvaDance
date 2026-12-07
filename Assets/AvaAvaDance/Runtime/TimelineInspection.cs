using System;
using System.Collections.Generic;
using AvaAvaDance.Bindings;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace AvaAvaDance
{
    public sealed partial class DanceApp
    {
        WorkspaceNode shotLane, valuePane, valueCanvas;
        DropdownField valueChannel;
        Label outputRate, valueReading;
        (MotionTrack track, long revision, int channel, int first, int last) valueRange;
        float[] valueSamples = Array.Empty<float>();
        static readonly List<string> BoneGraphChannels = new() {
            "X (m)", "Y (m)", "Z (m)", "RX (°)", "RY (°)", "RZ (°)" };
        static readonly List<string> CameraGraphChannels = new(BoneGraphChannels) { "Distance (m)", "FOV (°)" };
        static readonly List<string> PropGraphChannels = new(BoneGraphChannels) { "Scale" };
        static readonly List<string> MorphGraphChannels = new() { "Weight (%)" };
        static readonly List<string> NoGraphChannels = new();

        void BuildShotLane(WorkspaceNode parent)
        {
            shotLane = Box(parent, "shot-lane", "shot-lane");
            var label = new Label("Cuts") { pickingMode = PickingMode.Ignore };
            shotLane.Add(label);
            timelinePlots.Add(shotLane, () => ShotLaneState(firstFrame, VisibleColumns, FrameWidth));
            shotLane.RegisterCallback<PointerDownEvent>(e => {
                if (e.button != 0 || e.localPosition.x < NameWidth || exporting || importing || KeysCaptured()) return;
                SetFrame(TimeAt(e.localPosition.x, null));
                e.StopPropagation();
            });
        }

        JObject ShotLaneState(int first, int columns, float spacing)
        {
            var segments = new JArray();
            if (shotTrack != null)
            {
                var keys = new KeyFrames(shotTrack.Frames);
                int end = Math.Min(MaxFrame+1, first + columns + 1);
                int index = Math.Max(0, keys.LowerBound(first + 1) - 1);
                while (index < keys.Count && keys[index] < end)
                {
                    int at = keys[index++];
                    int next = index < keys.Count ? Math.Min(end, keys[index]) : end;
                    var camera = CameraForShot((float)shotTrack.KeyAt(at));
                    string id = ShotLetter(camera);
                    string caption = bookmarkMemos.TryGetValue(at, out var memo) && !string.IsNullOrWhiteSpace(memo)
                        ? id + "  " + memo : id;
                    segments.Add(new JArray(Math.Max(first, at), next, id, caption));
                }
            }
            return new JObject { ["kind"] = "shots", ["first"] = first, ["frame"] = frame,
                ["nameWidth"] = NameWidth, ["spacing"] = spacing, ["segments"] = segments };
        }

        void RefreshTimeLanes()
        {
            shotLane?.EnableInClassList("hidden", shotTrack == null || graphDockTab || audioDockTab);
            if (shotLane != null && shotTrack != null) shotLane[0].style.width = NameWidth;
            RefreshWaveSources();
            waveform?.EnableInClassList("hidden", graphDockTab || !audioDockTab && peaks.Length == 0 && mixTracks.Count == 0);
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
                SetFrame(firstFrame + Mathf.FloorToInt(e.localPosition.x / FrameWidth));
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
            _ => NoGraphChannels
        };

        static float GraphValue(object pose, int axis) => pose switch {
            BonePose bone => axis < 3 ? bone.Position[axis] : SignedAngles(bone.Rotation)[axis-3],
            CameraPose camera => axis < 3 ? camera.Center[axis] * SceneUnit :
                axis < 6 ? camera.Angles[axis-3] : axis == 6 ? camera.Distance * SceneUnit : camera.ViewAngle,
            AccessoryPose prop => axis < 3 ? prop.Position[axis] * SceneUnit : axis < 6 ? prop.Rotation[axis-3] : prop.Scale,
            float weight => 100 * weight,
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
