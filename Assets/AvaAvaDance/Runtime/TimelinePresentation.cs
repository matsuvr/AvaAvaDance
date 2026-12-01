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
        // Snapshots contain document frames, key state and row selection. The
        // desktop draws the same data in either the docked or floating sheet.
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

        JObject DopeSheetState(int first, int top, int columns, int rows, float spacing, TimeWindow window)
        {
            if (window == null && graphDockTab) return new JObject { ["kind"] = "tracks" };
            int end = Math.Min(MaxFrame, first + columns - 1);
            var tracks = new JArray();
            for (int i = top; i < Math.Min(TimelineRows, top + rows); i++)
            {
                var line = ribbonProfile ? ribbonRows[i] : null;
                var track = line == null ? VisibleTracks[i] : line.track;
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
                    // Bit 0 marks selected keys, bit 1 the current key, bit 2
                    // physics and bit 3 a disabled key. Runs retain draw order.
                    int flags = (selected ? 1 : 0) | (!rangeSelected && selectedTrackRow && frame == at ? 2 : 0) |
                        (dynamicTrack && track.KeyAt(at) is BonePose pose && !pose.PhysicsOff ? 4 : 0) |
                        (track != null && !track.EnabledKey(local) ? 8 : 0);
                    if (flags != state || at != last + 1) { Flush(); start = at; state = flags; }
                    last = at;
                }
                Flush();
                var row = new JObject { ["active"] = ribbonProfile && selectedTrackRow, ["keys"] = keys };
                if (min <= max) row["selectedSpan"] = new JArray(min, max);
                tracks.Add(row);
            }
            var result = new JObject { ["kind"] = "sheet", ["frame"] = frame, ["first"] = first,
                ["columns"] = columns, ["rows"] = rows, ["spacing"] = spacing,
                ["nameWidth"] = NameWidth, ["rowHeight"] = RowHeight, ["frameLimit"] = MaxFrame,
                ["availableRows"] = ribbonProfile ? Math.Max(0, TimelineRows - top) : -1,
                ["tracks"] = tracks, ["bookmarks"] = new JArray(bookmarks.GetViewBetween(first, first + columns)),
                ["move"] = TimeMovePreview(window) };
            if (timeDrag == TimeDrag.Select && dragWindow == window)
                result["selection"] = new JArray(timeOrigin.x, timeOrigin.y, timePoint.x, timePoint.y);
            return result;
        }
    }
}
