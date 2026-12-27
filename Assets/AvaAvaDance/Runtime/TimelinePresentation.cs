using System;
using System.Linq;
using System.Runtime.CompilerServices;
using AvaAvaDance.Bindings;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace AvaAvaDance
{
    public sealed partial class DanceApp
    {
        readonly ConditionalWeakTable<WorkspaceNode, Func<JObject>> timelinePlots = new();

        JObject TransportRulerState()
        {
            var runs = new JArray();
            if (selectedTrack != null)
            {
                int start = -1, last = -1;
                foreach (int at in TransportKeyFrames())
                {
                    if (at != last + 1 && start >= 0) { runs.Add(start); runs.Add(last); start = -1; }
                    if (start < 0) start = at;
                    last = at;
                }
                if (start >= 0) { runs.Add(start); runs.Add(last); }
            }
            return new JObject { ["kind"] = "transport", ["end"] = Math.Max(1, ribbonSeek.highValue),
                ["frame"] = frame, ["keyRuns"] = runs };
        }

        static JArray LyricCaptions(LyricMotionTrack track, int first, int end, float spacing)
        {
            var spans = new JArray();
            var frames = new KeyFrames(track.Frames);
            for (int i = Math.Max(0, frames.LowerBound(first + 1) - 1); i < frames.Count && frames[i] <= end; ++i)
            {
                int at = frames[i], next = i + 1 < frames.Count ? Math.Min(frames[i + 1], end + 1) : end + 1;
                if ((next - Math.Max(at, first)) * spacing < 20) continue;
                string text = track.CaptionAt(at);
                if (string.IsNullOrEmpty(text)) continue;
                int length = Math.Min(96, text.Length);
                if (char.IsHighSurrogate(text[length - 1])) length--;
                string caption = text.Substring(0, length).Replace('\r', ' ').Replace('\n', ' ');
                spans.Add(new JArray(at, next, caption));
            }
            return spans;
        }

        JObject DopeSheetState(int first, int top, int columns, int rows, float spacing, TimeWindow window)
        {
            if (window == null && graphDockTab) return new JObject { ["kind"] = "tracks" };
            int end = Math.Min(MaxFrame, first + columns - 1);
            var tracks = new JArray();
            for (int i = top; i < Math.Min(TimelineRows, top + rows); i++)
            {
                var line = ribbonProfile ? ribbonRows[i] : null;
                var track = line == null ? TrackAtRow(i) : line.track;
                bool activeLayer = track != null && (line == null || line.layer == track.Target);
                bool selectedTrackRow = track != null && track == selectedTrack;
                var keys = new JArray();
                int min = int.MaxValue, max = int.MinValue;
                bool clippedLayer = line?.layer?.clips.Count > 0;
                if (activeLayer && !clippedLayer)
                    foreach (var key in selectedKeys.Where(key => key.track == track))
                    { min = Math.Min(min, key.frame); max = Math.Max(max, key.frame); }
                int start = -1, last = -1, state = -1;
                void Flush()
                {
                    if (start >= 0) { keys.Add(start); keys.Add(last); keys.Add(state); }
                }
                bool dynamicTrack = track != null && actor.dynamicLinks.Any(link => link.Bone.Track == track);
                foreach (int at in TimelineRowKeys(line, track, first, end))
                {
                    int local = line?.layer == null ? at : activeLayer && track.LocalTime(at, out var mapped) ? mapped : -1;
                    bool selected = activeLayer && selectedKeys.Contains((track, local));
                    if (clippedLayer && selected) { min = Math.Min(min, at); max = Math.Max(max, at); }
                    int flags = (selected ? 1 : 0) | (!rangeSelected && selectedTrackRow && frame == at ? 2 : 0) |
                        (dynamicTrack && track.KeyAt(at) is BonePose pose && !pose.PhysicsOff ? 4 : 0) |
                        (track != null && !track.EnabledKey(local) ? 8 : 0);
                    if (flags != state || at != last + 1) { Flush(); start = at; state = flags; }
                    last = at;
                }
                Flush();
                var row = new JObject { ["active"] = ribbonProfile && selectedTrackRow, ["keys"] = keys };
                if (track is LyricMotionTrack lyric) row["lyrics"] = LyricCaptions(lyric, first, end, spacing);
                if (min <= max) row["selectedSpan"] = new JArray(min, max);
                tracks.Add(row);
            }
            var result = new JObject { ["kind"] = "sheet", ["frame"] = frame, ["first"] = first,
                ["columns"] = columns, ["rows"] = rows, ["spacing"] = spacing,
                ["nameWidth"] = NameWidth, ["rowHeight"] = RowHeight, ["frameLimit"] = MaxFrame,
                ["availableRows"] = ribbonProfile ? Math.Max(0, TimelineRows - top) : -1,
                ["track"] = selectedTrack == null ? "" : DisplayName(selectedTrack),
                ["selectedKeys"] = selectedKeys.Count,
                ["tracks"] = tracks, ["bookmarks"] = new JArray(bookmarks.GetViewBetween(first, first + columns)),
                ["move"] = TimeMovePreview(window) };
            if (playing)
                result["playRange"] = new JArray(playStart, playEnd);
            else if (PlaybackRange.TryTransport(transportStart, transportEnd, frame, PlaybackLastFrame, out var range))
                result["playRange"] = new JArray(range.First, range.Last);
            if (timeDrag == TimeDrag.Select && dragWindow == window)
                result["selection"] = new JArray(timeOrigin.x, timeOrigin.y, timePoint.x, timePoint.y);
            AppendBeatGrid(result, first, end, spacing, true);
            return result;
        }
    }
}
