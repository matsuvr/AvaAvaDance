using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using AvaAvaDance.Bindings;

namespace AvaAvaDance
{
    public sealed partial class DanceApp
    {
        string AnimationLabel(string ja, string en) => englishMenus ? en : ja;

        sealed class TimeHitMap
        {
            internal (Vector2 origin, Vector2 size, float spacing, float gutter, int first, int top, bool namesOnly) geometry;
            internal (long layout, int rows, MotionTrack track, long revision, string layer, string clip,
                int axis, int curveKey, AudioClip audio, KeyChange[] history) targets;
            internal long version, selection;
        }

        readonly System.Runtime.CompilerServices.ConditionalWeakTable<WorkspaceNode, TimeHitMap> timeHitMaps = new();
        long nextTimeHitMap, timeSelectionVersion;
        readonly HashSet<(MotionTrack track, int frame)> displayedTimeKeys = new();
        readonly HashSet<MotionTrack> displayedTimeRows = new();
        bool displayedRangeSelection;

        void UpdateTimeSelectionMap()
        {
            if (displayedRangeSelection == rangeSelected && displayedTimeKeys.SetEquals(selectedKeys) &&
                displayedTimeRows.SetEquals(selectedRows)) return;
            displayedRangeSelection = rangeSelected;
            displayedTimeKeys.Clear(); displayedTimeKeys.UnionWith(selectedKeys);
            displayedTimeRows.Clear(); displayedTimeRows.UnionWith(selectedRows);
            ++timeSelectionVersion;
        }

        bool AcceptTimeHitMap(WorkspaceNode element, Vector2 inputOffset, long? displayed)
        {
            UpdateTimeSelectionMap();
            return TimeHitMapVersion(element, inputOffset) == displayed;
        }

        long? TimeHitMapVersion(WorkspaceNode element, Vector2 inputOffset)
        {
            var timeWindow = floatingTime;
            var waveWindow = floatingWave;
            WorkspaceNode surface = element;
            bool board = false, ruler = false, wave = false, curve = false, segment = false, shots = false, values = false;
            while (surface != null)
            {
                board = surface == timeline || surface == timeWindow?.Board;
                ruler = surface == ribbonSeek || surface.name == "time-ruler" || surface == playheadRuler;
                wave = surface == waveform || surface == waveWindow?.Board;
                segment = surface.name == "segment" && surface.parent?.name == "curve-lane";
                curve = surface == curveGraph || segment;
                shots = surface == shotLane;
                values = surface == valueCanvas;
                if (board || ruler || wave || curve || shots || values) break;
                surface = surface.parent;
            }
            if (surface == null) return null;

            var owner = surface == timeWindow?.Board || segment && timeWindow?.CurveBox?.Contains(surface) == true
                ? timeWindow : surface == waveWindow?.Board ? waveWindow : null;
            if (ruler) surface = playheadRuler;
            int first = ruler ? 0 : owner?.First ?? firstFrame;
            float spacing = ruler ? ribbonSeek.highValue : owner?.Spacing ?? FrameWidth;
            bool floating = owner != null;
            float gutter = board || shots || wave && !floating && !(ribbonProfile && audioDockTab) ? NameWidth : 0;
            var displayedMix = wave ? WaveMix() : default;
            int top = board ? owner?.Top ?? firstRow : wave ? displayedMix.clip?.start ?? audioStartFrame : 0;
            if (segment && selectedTrack?.Target?.clips.Count > 0 && selectedTrack.LocalTime(frame, out int source))
                first += source - frame;
            var track = wave ? null : shots ? shotTrack : selectedTrack;
            int curveKey = surface == curveGraph && !playing ? CurveFrame : -1;
            var geometry = (element.ChangeCoordinatesTo(surface, inputOffset), surface.contentRect.size,
                spacing, gutter, first, top, board && !floating && graphDockTab);
            var targets = (desktopDelivery?.Layout ?? 0L, board || ruler ? timelineRevision : 0,
                track, track?.Revision ?? 0L, track?.ActiveLayer, track?.ActiveClip,
                curve ? curveChannel.index : values ? valueChannel.index : 0, curveKey, wave ? displayedMix.source?.clip ?? soundtrack.clip : null,
                !wave && undo.Count > 0 ? undo.Peek() : null);
            var map = timeHitMaps.GetOrCreateValue(element);
            long selection = wave ? 0 : timeSelectionVersion;
            if (map.version == 0 || map.selection != selection || !map.geometry.Equals(geometry) || !map.targets.Equals(targets))
            {
                map.selection = selection;
                map.geometry = geometry;
                map.targets = targets;
                map.version = ++nextTimeHitMap;
            }
            return map.version;
        }

        void AddAnimationContext(DesktopContext ctx)
        {
            if (timeDrag != TimeDrag.None || draggedTrack != null || dragging) return;
            for (var hit = ctx.element; hit != null; hit = hit.parent)
            {
                Vector2 Position(WorkspaceNode surface) => ctx.element.ChangeCoordinatesTo(surface, ctx.local);
                var window = floatingTime;
                if (hit == shotLane)
                {
                    AddCutContext(ctx, Position(hit).x);
                    return;
                }
                if (hit.name == "material-summary-row" && hit.userData is Actor summaryOwner && drawOrder.Contains(summaryOwner))
                {
                    ChooseMode(summaryOwner.label);
                    AddVrmConstraintsContext(ctx, summaryOwner);
                    int at = TimeAt(Position(hit).x, null);
                    var range = FootPlantRange(at);
                    ctx.Item(AnimationLabel("選択区間の動きを整える…", "Clean up motion in range…"),
                        () => ShowMotionCleanup(range), CanCleanMotion());
                    AddMotionWorkflowContext(ctx, at);
                    GuardAnimationContext(ctx);
                    return;
                }
                if (hit == timeline || hit == window?.Board)
                {
                    if (playing) StopPlayback();
                    AddDopeSheetContext(ctx, Position(hit), hit == timeline ? null : window);
                    return;
                }
                if (hit.name == "time-ruler")
                {
                    if (playing) StopPlayback();
                    AddVrmConstraintsContext(ctx, modelMode ? actor : null);
                    float width = Mathf.Max(1, playheadRuler.contentRect.width - 12);
                    int at = Mathf.RoundToInt(ribbonSeek.highValue * Mathf.Clamp01((Position(playheadRuler).x - 6) / width));
                    AddTimeCellContext(ctx, at, CurrentTimelineRows(), true);
                    GuardAnimationContext(ctx);
                    return;
                }
                if (hit == curveGraph || hit.name == "segment" && hit.parent?.name == "curve-lane")
                {
                    if (playing) StopPlayback();
                    bool segment = hit != curveGraph;
                    int key = CurveFrame;
                    if (segment)
                    {
                        var owner = window?.CurveBox != null && window.CurveBox.Contains(hit) ? window : null;
                        float x = Position(hit).x;
                        key = CurveSegments(hit, owner).Where(s => x >= s.bounds.xMin && x <= s.bounds.xMax)
                            .Select(s => s.end).DefaultIfEmpty(-1).First();
                        if (key >= 0) SelectContextKeys(new[] { (selectedTrack, key) });
                    }
                    AddCurveContext(ctx, key);
                    GuardAnimationContext(ctx);
                    return;
                }
                if (hit.ClassListContains("animation-layer") || hit == layerList)
                {
                    if (selectedTrack?.SupportsLayers != true) return;
                    if (playing) StopPlayback();
                    var layer = hit == layerList ? selectedTrack.Target : hit.userData as MotionLayer;
                    AddLayerContext(ctx, selectedTrack, layer);
                    GuardAnimationContext(ctx);
                    return;
                }
            }
        }

        MotionTrack[] CurrentTimelineRows() => selectedRows.Count > 0 ? selectedRows.ToArray() :
            selectedTrack == null ? Array.Empty<MotionTrack>() : new[] { selectedTrack };

        void GuardAnimationContext(DesktopContext ctx)
        {
            var track = selectedTrack;
            var rows = selectedRows.ToArray();
            var keys = selectedKeys.ToArray();
            var clipboard = keyClipboard.ToArray();
            var targets = rows.Concat(keys.Select(k => k.track)).Concat(clipboard.Select(k => OriginalTarget(k.Track)))
                .Append(track).Where(t => t != null).Distinct()
                .Select(t => (track: t, t.Revision, t.ActiveLayer, t.ActiveClip)).ToArray();
            int current = frame, axis = curveChannel.index;
            bool ranged = rangeSelected, mode = modelMode, ribbon = ribbonProfile;
            var owner = actor;
            ctx.Guard(() => !playing && !dragging && timeDrag == TimeDrag.None && draggedTrack == null &&
                selectedTrack == track && frame == current && actor == owner && modelMode == mode && ribbonProfile == ribbon &&
                curveChannel.index == axis && rangeSelected == ranged && selectedRows.SetEquals(rows) && selectedKeys.SetEquals(keys) &&
                keyClipboard.SequenceEqual(clipboard) && targets.All(t => t.track.Revision == t.Revision &&
                    t.track.ActiveLayer == t.ActiveLayer && t.track.ActiveClip == t.ActiveClip));
        }

        void AddDopeSheetContext(DesktopContext ctx, Vector2 point, TimeWindow window)
        {
            int at = TimeAt(point.x, window);
            int index = RowAt(point.y, window);
            bool name = point.x < NameWidth || graphDockTab && window == null;
            bool ruler = point.y < RowHeight;
            bool hasRow = !ruler && index >= 0 && index < TimelineRows;
            var row = hasRow && ribbonProfile ? ribbonRows[index] : null;
            var track = row?.track ?? (hasRow && !ribbonProfile ? TrackAtRow(index) : null);
            var rows = row?.members ?? (track != null ? new[] { track } : CurrentTimelineRows());
            AddVrmConstraintsContext(ctx, modelMode && (!hasRow || rows.Any(actor.modelTracks.Contains)) ? actor : null);
            if (hasRow)
            {
                var prior = selectedKeys.ToArray();
                bool changedLayer = false;
                foreach (var item in rows)
                {
                    var layer = ribbonProfile ? (row.members != null && row.layerGroup ? item.GroupedLayer : row.layer) :
                        string.IsNullOrEmpty(item.Target?.group) ? null : item.Target;
                    changedLayer |= SetRibbonLayer(item, layer, name, at);
                }
                if (changedLayer) ChangeLayerContext();
                bool keepRows = row?.members == null && !changedLayer && selectedRows.Contains(track);
                var sameRows = keepRows ? selectedRows.ToArray() : rows;
                var lead = track ?? rows.FirstOrDefault();
                if (lead != null && (selectedTrack != lead || !selectedRows.SetEquals(sameRows)))
                {
                    SelectTrack(lead);
                    selectedRows.UnionWith(sameRows);
                    if (modelMode) boneSelection.AddRange(actor.bones.Where(b => selectedRows.Contains(b.Track)));
                    if (!changedLayer && !name && InSelectedKeySpan(prior, rows, at))
                    {
                        selectedKeys.UnionWith(prior);
                        rangeSelected = true;
                    }
                    RefreshTimelineLabels(); RedrawOverlay();
                }
                if (compositionTracks.Contains(track))
                {
                    int editFrame = name ? frame : at;
                    ctx.Item(AnimationLabel($"{editFrame} F の値を編集…", $"Edit value at frame {editFrame}…"), () => OpenCompositionKey(track, editFrame));
                }
                if (name)
                {
                    if (row?.members != null)
                    {
                        string preference = RibbonGroupPreference(row.group);
                        bool expanded = WorkspacePreferences.GetInt(preference) != 0;
                        ctx.Item(expanded ? AnimationLabel("グループを折りたたむ", "Collapse group") : AnimationLabel("グループを展開", "Expand group"), () => {
                            WorkspacePreferences.SetInt(preference, expanded ? 0 : 1);
                            RefreshTimelineLabels();
                        });
                    }
                    ctx.Item(AnimationLabel("選択行にキーを登録", "Key selected tracks"), RegisterSelection, selectedTrack != null);
                    ctx.Item(AnimationLabel("選択行のキーをすべて選択", "Select all keys on selected tracks"), () => SelectAllRowKeys(sameRows));
                    if (track?.SupportsLayers == true)
                        ctx.Group(AnimationLabel("アニメーションレイヤー", "Animation layers"), () => AddLayerContext(ctx, track, track.Target));
                }
            }
            if (name && !hasRow)
                ctx.Item(AnimationLabel("全トラックのキーを選択", "Select keys on all tracks"), () => SelectAllRowKeys(VisibleTracks));
            if (!name && (hasRow || ruler)) AddTimeCellContext(ctx, at, rows, ruler);
            if (!name && !hasRow && !ruler)
            {
                ctx.Item(AnimationLabel($"{at} F に移動", $"Go to frame {at}"), () => SetFrame(at));
                AddTimePositionContext(ctx, at);
            }
            if (window != null || ribbonProfile && !graphDockTab)
            {
                ctx.Group(AnimationLabel("表示", "View"), () => {
                    ctx.Item(WithShortcut(AnimationLabel("アニメーションのある行だけ表示", "Show animated rows only"), "timeline.animated", "タイムライン"), ToggleAnimatedRows, true, animatedRowsOnly);
                    ctx.Item(WithShortcut(AnimationLabel("全キーを表示", "Frame all keys"), "viewport.frameAll", "タイムライン"), () => FrameDopeSheet(false, window));
                    ctx.Item(WithShortcut(AnimationLabel("選択キーを表示", "Frame selected keys"), "viewport.focus", "タイムライン"), () => FrameDopeSheet(true, window), EditKeys().Any());
                });
            }
            GuardAnimationContext(ctx);
        }

        void SelectAllRowKeys(IEnumerable<MotionTrack> rows)
        {
            selectedKeys.Clear();
            foreach (var track in rows)
                foreach (int local in track.EditFrames) selectedKeys.Add((track, local));
            rangeSelected = true;
            RefreshKeyButtons(); SyncCurve(); timeline.MarkDirtyRepaint();
        }

        static bool InSelectedKeySpan(IEnumerable<(MotionTrack track, int frame)> keys, MotionTrack[] rows, int at)
        {
            foreach (var group in keys.GroupBy(key => key.track))
                if (rows.Contains(group.Key) && group.Key.LocalTime(at, out int local) &&
                    local >= group.Min(key => key.frame) && local <= group.Max(key => key.frame)) return true;
            return false;
        }

        void SelectContextKeys((MotionTrack track, int frame)[] hits, bool insideSpan = false)
        {
            if (!rangeSelected || !insideSpan && (hits.Length == 0 || !hits.All(selectedKeys.Contains)))
            {
                selectedKeys.Clear();
                selectedKeys.UnionWith(hits);
            }
            rangeSelected = true;
            RefreshKeyButtons(); SyncCurve(); timeline.MarkDirtyRepaint();
            floatingTime?.Board?.MarkDirtyRepaint();
        }

        void AddTimeCellContext(DesktopContext ctx, int at, MotionTrack[] rows, bool ruler)
        {
            var keys = new List<(MotionTrack track, int frame)>();
            foreach (var t in rows)
                if (t.LocalTime(at, out int local) && DocumentKeys(t, t.Target, at, at).Any())
                    keys.Add((t, local));
            bool insideSpan = keys.Count == 0 && selectedKeys.Count > 1 && InSelectedKeySpan(selectedKeys, rows, at);
            bool canPlant = CanPlantFeet();
            bool canClean = CanCleanMotion();
            var motionRange = canPlant || canClean ? FootPlantRange(at) : (at, at);
            SelectContextKeys(keys.ToArray(), insideSpan);
            bool canRemove = selectedKeys.Any(CanRemoveKey);
            bool canRegister = rows.Any(t => t.Target?.muted != true && t.LocalTime(at, out _));
            void AtClick(Action action) { if (frame != at) SetFrame(at); action(); }
            AddMotionWorkflowContext(ctx, at);
            ctx.Item(AnimationLabel($"{at} F に移動", $"Go to frame {at}"), () => SetFrame(at));
            ctx.Item(AnimationLabel($"{at} F にキーを登録", $"Set key at frame {at}"), () => AtClick(() => CommitKeys(rows.SelectMany(RegistrationEdits))), canRegister);
            ctx.Item(AnimationLabel("キーを切り取り", "Cut keys"), CutKeys, canRemove);
            ctx.Item(AnimationLabel("キーをコピー", "Copy keys"), CopyKey, selectedKeys.Count > 0);
            bool oneSource = keyClipboard.Count > 0 && keyClipboard.All(k => k.Track == keyClipboard[0].Track);
            bool oneRow = oneSource && !ruler && rows.Length == 1;
            ctx.Item(AnimationLabel("キーを貼り付け", "Paste keys"), () => AtClick(() => {
                if (oneRow) PasteKeys(); else PasteOriginalKeys(false);
            }), oneRow ? CanPaste(at) : PreparePaste(false, destination: at));
            ctx.Item(AnimationLabel("キーを削除", "Delete keys"), DeleteKeys, canRemove);
            ctx.Item(AnimationLabel("選択区間の動きを整える…", "Clean up motion in range…"), () => ShowMotionCleanup(motionRange), canClean);
            ctx.Item(AnimationLabel("選択区間の足IKを自動設定…", "Set foot IK for a range…"), () => ShowFootPlant(motionRange), canPlant);
            ctx.Group(AnimationLabel("キーの編集", "Edit keys"), () => {
                if (oneRow) ctx.Item(AnimationLabel("元の行に貼り付け", "Paste to original tracks"), () => AtClick(() => PasteOriginalKeys(false)), PreparePaste(false, destination: at));
                ctx.Item(AnimationLabel("左右反転して貼り付け", "Paste mirrored keys"), () => AtClick(() => PasteOriginalKeys(true)),
                    keyClipboard.Any(k => k.Track is MotionTrack<BonePose>) && PreparePaste(true, destination: at));
                ctx.Item(AnimationLabel("選択キーの時間伸縮…", "Scale selected keys…"), ShowTimeScaleDialog, selectedKeys.Count > 0 && CanScaleKeyframes());
                ctx.Item(AnimationLabel("選択行のキーをすべて選択", "Select all keys on selected tracks"), () => SelectAllRowKeys(rows), rows.Length > 0);
                ctx.Item(AnimationLabel("この位置に1列挿入", "Insert frame here"), () => AtClick(() => ShiftColumn(false, true, rows)), rows.Length > 0);
                ctx.Item(AnimationLabel("この位置の1列を削除", "Delete frame here"), () => AtClick(() => ShiftColumn(false, false, rows)),
                    rows.Length > 0 && (at > 0 || rows.All(t => !t.HasFixedOrigin)));
            });
            if (keys.Count > 0 && SupportsCurve(selectedTrack))
            {
                var hit = keys.Where(k => k.track == selectedTrack).Select(k => k.frame).DefaultIfEmpty(-1).First();
                if (hit >= 0) ctx.Group(AnimationLabel("補間曲線", "Interpolation"), () => AddCurveContext(ctx, hit));
            }
            ctx.Group(AnimationLabel("時間とブックマーク", "Time and bookmarks"), () => AddTimePositionContext(ctx, at));
        }

        void AddTimePositionContext(DesktopContext ctx, int at)
        {
            bool marked = bookmarks.Contains(at);
            ctx.Guard(() => bookmarks.Contains(at) == marked);
            ctx.Item(AnimationLabel("ここを再生開始に設定", "Set playback start here"), () => {
                playFrom.value = at.ToString();
                if (!PlaybackRange.TryLimit(transportEnd, PlaybackLastFrame, out int end) || end < at) playTo.value = at.ToString();
            });
            ctx.Item(AnimationLabel("ここを再生終了に設定", "Set playback end here"), () => {
                playTo.value = at.ToString();
                if (!PlaybackRange.TryLimit(transportStart, 0, out int first) || first > at) playFrom.value = at.ToString();
            });
            ctx.Item(AnimationLabel("ループ再生", "Loop playback"), () => repeat.value = !repeat.value, true, repeat.value);
            ctx.Separator();
            ctx.Item(marked ? AnimationLabel("ブックマークを削除", "Remove bookmark") : AnimationLabel("ブックマークを追加", "Add bookmark"),
                () => ChangeBookmark(at, marked ? (int?)null : at, null));
            if (marked) ctx.Item(AnimationLabel("ブックマークを編集…", "Edit bookmark…"), () => EditBookmark(at));
            ctx.Item(AnimationLabel("すべてのブックマークを削除…", "Clear all bookmarks…"), ConfirmClearBookmarks, bookmarks.Count > 0);
        }

        void AddCurveContext(DesktopContext ctx, int local)
        {
            bool editable = local >= 0 && SupportsCurve(selectedTrack) && selectedTrack.EditKey(local) != null;
            var keys = rangeSelected && selectedKeys.Count > 0 ? selectedKeys.ToArray() : new[] { (selectedTrack, local) };
            void Apply(EaseCurve curve, bool all = false) => WriteCurveToKeys(curve, all, keys);
            ctx.Item(AnimationLabel("線形補間", "Linear"), () => Apply(default), editable);
            ctx.Item(AnimationLabel("イーズイン", "Ease in"), () => Apply(Controls(64, 0, 127, 64)), editable);
            ctx.Item(AnimationLabel("イーズアウト", "Ease out"), () => Apply(Controls(0, 64, 64, 127)), editable);
            ctx.Item(AnimationLabel("イーズイン・アウト", "Ease in and out"), () => Apply(Controls(64, 0, 64, 127)), editable);
            ctx.Separator();
            ctx.Item(AnimationLabel("補間曲線をコピー", "Copy interpolation"), () => { copiedCurve = CurveAtFrame(local); SyncCurve(); }, editable);
            var copied = copiedCurve;
            ctx.Item(AnimationLabel("補間曲線を貼り付け", "Paste interpolation"), () => Apply(copied.Value), editable && copied.HasValue);
            ctx.Item(AnimationLabel("移動XYZと回転に適用", "Apply to translation and rotation"), () => Apply(CurveAtFrame(local), true), editable && HasTransformCurves(selectedTrack));
            ctx.Group(AnimationLabel("補間パレット", "Interpolation presets"), () => {
                for (int slot = 1; slot < curveSlots.Length; slot++)
                {
                    var curve = curveSlots[slot];
                    ctx.Item(AnimationLabel($"プリセット {slot}", $"Preset {slot}"), () => Apply(curve), editable);
                }
                ctx.Item(AnimationLabel("パレットを編集…", "Edit presets…"), EditCurvePalette);
            });
        }

        void AddLayerContext(DesktopContext ctx, MotionTrack track, MotionLayer layer)
        {
            void Activate()
            {
                if (SetRibbonLayer(track, layer, true, frame)) ChangeLayerContext();
            }
            ctx.Item(AnimationLabel("編集対象にする", "Set active layer"), Activate, track.Target != layer);
            ctx.Item(AnimationLabel("レイヤーを追加…", "Add layer…"), () => EditLayer(true));
            if (layer == null) return;
            ctx.Item(AnimationLabel("レイヤー名と順序を編集…", "Rename or reorder layer…"), () => { Activate(); EditLayer(false); });
            ctx.Item(AnimationLabel("ミュート", "Mute layer"), () => ToggleLayerMute(track, layer), true, layer.muted);
            ctx.Item(AnimationLabel("クリップを編集…", "Edit clip…"), () => { Activate(); EditClip(); });
            ctx.Item(AnimationLabel("レイヤーを削除", "Delete layer"), () => {
                var remaining = track.Layers.Where(item => item != layer).ToList();
                bool active = track.Target == layer;
                ApplyLayerEdit(track, remaining, active ? null : track.ActiveLayer, active ? null : track.ActiveClip);
            });
        }
    }
}
