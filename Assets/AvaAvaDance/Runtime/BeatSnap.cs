using System;
using System.Collections.Generic;
using System.Globalization;
using AvaAvaDance.Bindings;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace AvaAvaDance
{
    public sealed partial class DanceApp
    {
        static readonly List<string> BeatSubdivisionLabels = new() { "1拍", "1/2拍", "1/4拍", "1/3拍" };
        bool beatSnapEnabled;
        float beatBpm;
        double beatOffsetSeconds;
        int beatSubdivision = 1;
        Button beatSnapButton, beatSettingsButton;
        DropdownField beatSubdivisionChoice;

        int BeatOriginFrame => WaveMix().clip?.start ?? audioStartFrame;
        AudioClip BeatSourceClip => WaveMix().source?.clip ?? soundtrack?.clip;
        BeatGrid CurrentBeatGrid => new BeatGrid(beatSnapEnabled, beatBpm, BeatOriginFrame, beatOffsetSeconds, beatSubdivision);

        static int BeatSubdivisionIndex(int subdivision)
        {
            int index = Array.IndexOf(BeatGrid.Subdivisions, BeatGrid.NormalizeSubdivision(subdivision));
            return index >= 0 ? index : 0;
        }

        static string BeatSubdivisionLabel(int subdivision) => BeatSubdivisionLabels[BeatSubdivisionIndex(subdivision)];

        int SnapTimeAt(float x, TimeWindow window) => CurrentBeatGrid.SnapPosition(
            (window?.First ?? firstFrame) + (x - NameWidth) / (double)(window?.Spacing ?? FrameWidth), MaxFrame, TimelineFps);

        int SnapWaveAt(float x, int first, float spacing, float gutter) =>
            CurrentBeatGrid.SnapPosition(first + (x - gutter) / (double)spacing, MaxFrame, TimelineFps);

        void StepTimeline(int direction, bool withDraft = false)
        {
            int target = CurrentBeatGrid.StepFrame(frame, direction, MaxFrame, TimelineFps);
            if (withDraft) SeekWithDraft(target);
            else SetFrame(target);
        }

        void BuildBeatControls(WorkspaceNode header)
        {
            beatSnapButton = Action(header, "フレーム", true, ToggleBeatSnap);
            beatSnapButton.name = "beat-snap-toggle";
            beatSnapButton.tooltip = "フレーム単位とBPM（拍）単位のスナップを切り替え";
            beatSnapButton.AddToClassList("advanced-tool");
            beatSubdivisionChoice = new DropdownField
            {
                name = "beat-subdivision",
                choices = BeatSubdivisionLabels,
                value = BeatSubdivisionLabels[0],
                tooltip = "BPMスナップの分割"
            };
            beatSubdivisionChoice.AddToClassList("advanced-tool");
            beatSubdivisionChoice.RegisterValueChangedCallback(_ =>
            {
                if (beatSubdivisionChoice.index < 0 || beatSubdivisionChoice.index >= BeatGrid.Subdivisions.Length) return;
                beatSubdivision = BeatGrid.Subdivisions[beatSubdivisionChoice.index];
                RefreshBeatGrid();
            });
            header.Add(beatSubdivisionChoice);
            beatSettingsButton = Action(header, "BPM設定", true, ShowBeatSettings);
            beatSettingsButton.name = "beat-settings";
            beatSettingsButton.tooltip = "BPMと拍グリッドの設定";
            beatSettingsButton.AddToClassList("advanced-tool");
            SyncBeatControls();
        }

        void SyncBeatControls()
        {
            if (beatSnapButton == null) return;
            bool active = CurrentBeatGrid.IsActive;
            beatSnapButton.text = active ? "BPMスナップ" : "フレーム";
            beatSnapButton.EnableInClassList("active-tool", active);
            beatSubdivisionChoice.EnableInClassList("hidden", !active);
            beatSubdivisionChoice.SetValueWithoutNotify(BeatSubdivisionLabel(beatSubdivision));
            bool hasBpm = BeatGrid.NormalizeBpm(beatBpm) >= BeatGrid.MinBpm;
            beatSettingsButton.authoredText = hasBpm;
            beatSettingsButton.text = hasBpm ? $"{beatBpm.ToString("0.#", CultureInfo.InvariantCulture)} BPM" : "BPM設定";
        }

        void RefreshBeatGrid()
        {
            SyncBeatControls();
            timelineRevision++;
            timeline?.MarkDirtyRepaint();
            waveform?.MarkDirtyRepaint();
            shotLane?.MarkDirtyRepaint();
            valueCanvas?.MarkDirtyRepaint();
        }

        void ResetBeatSettings()
        {
            beatSnapEnabled = false;
            beatBpm = 0;
            beatOffsetSeconds = 0;
            beatSubdivision = 1;
            SyncBeatControls();
        }

        void RestoreBeatSettings(bool snap, float bpm, double offset, int subdivision)
        {
            beatBpm = (float)BeatGrid.NormalizeBpm(bpm);
            beatOffsetSeconds = BeatGrid.NormalizeOffset(offset);
            beatSubdivision = BeatGrid.NormalizeSubdivision(subdivision);
            beatSnapEnabled = snap && beatBpm >= BeatGrid.MinBpm;
            SyncBeatControls();
        }

        void ToggleBeatSnap()
        {
            if (beatSnapEnabled)
            {
                beatSnapEnabled = false;
                RefreshBeatGrid();
                status.text = "タイムラインをフレーム制御に切り替えました";
                return;
            }
            if (BeatGrid.NormalizeBpm(beatBpm) < BeatGrid.MinBpm)
            {
                var estimate = EstimateClipTempo(BeatSourceClip);
                if (estimate.Detected)
                {
                    beatBpm = estimate.Bpm;
                    beatOffsetSeconds = estimate.OffsetSeconds;
                }
                else
                {
                    beatBpm = (float)BeatGrid.DefaultBpm;
                    beatOffsetSeconds = 0;
                }
            }
            beatSnapEnabled = true;
            RefreshBeatGrid();
            status.text = $"BPMスナップ　{beatBpm.ToString("0.#", CultureInfo.InvariantCulture)} BPM";
        }

        static BeatEstimate EstimateClipTempo(AudioClip clip)
        {
            if (clip == null || clip.samples < 1 || clip.channels < 1 || clip.frequency < 1) return default;
            return TempoEstimator.Estimate(clip.samples, clip.channels, clip.frequency,
                (offset, buffer, _) => offset < clip.samples && clip.GetData(buffer, offset));
        }

        void EstimateBeatFromAudio(bool enableSnap = false)
        {
            var clip = BeatSourceClip;
            if (clip == null)
            {
                status.text = "BPMを推測する音声がありません。";
                return;
            }
            var estimate = EstimateClipTempo(clip);
            if (!estimate.Detected)
            {
                status.text = "音声からBPMを推測できませんでした。";
                return;
            }
            beatBpm = estimate.Bpm;
            beatOffsetSeconds = estimate.OffsetSeconds;
            if (enableSnap) beatSnapEnabled = true;
            RefreshBeatGrid();
            status.text = $"推定 BPM　{estimate.Bpm.ToString("0.#", CultureInfo.InvariantCulture)}";
        }

        void ShowBeatSettings()
        {
            ShowDialog("BPM・拍スナップ設定", out var body);
            var snapToggle = new Toggle("タイムラインをBPMにスナップ") { name = "beat-dialog-snap", value = beatSnapEnabled };
            var bpmField = new FloatField("BPM") { name = "beat-dialog-bpm", value = beatBpm >= BeatGrid.MinBpm ? beatBpm : (float)BeatGrid.DefaultBpm };
            var offsetField = new FloatField("第1拍オフセット (秒)") { name = "beat-dialog-offset", value = (float)beatOffsetSeconds };
            var division = new DropdownField("拍分割", BeatSubdivisionLabels, BeatSubdivisionIndex(beatSubdivision)) { name = "beat-dialog-subdivision" };
            body.Add(snapToggle);
            body.Add(bpmField);
            body.Add(offsetField);
            body.Add(division);
            body.Add(new Label("BPM 20〜400。音声開始フレームを基準に拍グリッドを合わせます。"));
            var helpers = Box(body, "beat-dialog-helpers", "row");
            Action(helpers, "音声からBPMを推測", BeatSourceClip != null && !loadingWave, () =>
            {
                var estimate = EstimateClipTempo(BeatSourceClip);
                if (!estimate.Detected)
                {
                    status.text = "音声からBPMを推測できませんでした。";
                    return;
                }
                bpmField.value = estimate.Bpm;
                offsetField.value = (float)Math.Round(estimate.OffsetSeconds, 3);
                status.text = $"推定 BPM　{estimate.Bpm.ToString("0.#", CultureInfo.InvariantCulture)}";
            });
            Action(helpers, "×2", true, () =>
            {
                float doubled = bpmField.value * 2f;
                if (doubled <= BeatGrid.MaxBpm) bpmField.value = Mathf.Round(doubled * 10f) / 10f;
            });
            Action(helpers, "÷2", true, () =>
            {
                float halved = bpmField.value * 0.5f;
                if (halved >= BeatGrid.MinBpm) bpmField.value = Mathf.Round(halved * 10f) / 10f;
            });
            var buttons = Box(body, "beat-dialog-actions", "row");
            Action(buttons, "適用", true, () =>
            {
                double normalized = BeatGrid.NormalizeBpm(bpmField.value);
                if (normalized < BeatGrid.MinBpm)
                {
                    status.text = "BPMは20〜400で指定してください。";
                    return;
                }
                if (!float.IsFinite(offsetField.value))
                {
                    status.text = "第1拍オフセットには有効な数値を指定してください。";
                    return;
                }
                beatBpm = (float)(Math.Round(normalized * 10.0) / 10.0);
                beatOffsetSeconds = BeatGrid.NormalizeOffset(offsetField.value);
                beatSubdivision = BeatGrid.Subdivisions[Mathf.Clamp(division.index, 0, BeatGrid.Subdivisions.Length - 1)];
                beatSnapEnabled = snapToggle.value;
                RefreshBeatGrid();
                CloseDialog();
            });
            Action(buttons, "キャンセル", true, CloseDialog);
        }

        void AppendBeatGrid(JObject target, int first, int last, float spacing, bool includeLabels)
        {
            var grid = CurrentBeatGrid;
            if (!grid.IsActive || last < first) return;
            var markers = grid.VisibleMarkers(first, last, TimelineFps);
            var beats = new JArray();
            for (int i = 0; i < markers.Length; i++)
            {
                beats.Add(markers[i].Frame);
                beats.Add(markers[i].Level);
            }
            target["beats"] = beats;
            if (!includeLabels) return;
            double pixelsPerBeat = grid.FramesPerBeat(TimelineFps) * spacing;
            double pixelsPerBar = pixelsPerBeat * BeatGrid.BeatsPerBar;
            bool showEveryBeat = pixelsPerBeat >= 34.0;
            int barStep = 1;
            while (!showEveryBeat && pixelsPerBar * barStep < 34.0) barStep *= 2;
            var ticks = new JArray();
            for (int i = 0; i < markers.Length; i++)
            {
                var marker = markers[i];
                if (!marker.IsBeat) continue;
                if (!showEveryBeat)
                {
                    if (!marker.IsBar) continue;
                    int barOrdinal = marker.Bar > 0 ? marker.Bar - 1 : marker.Bar;
                    if (((barOrdinal % barStep) + barStep) % barStep != 0) continue;
                }
                string caption = showEveryBeat
                    ? $"{marker.Bar}.{marker.Beat}"
                    : $"{marker.Bar}.1";
                ticks.Add(new JArray(marker.Frame, caption));
            }
            target["beatTicks"] = ticks;
        }
    }
}
