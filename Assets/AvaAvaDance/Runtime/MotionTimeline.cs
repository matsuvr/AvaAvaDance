using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using UnityEngine;
using AvaAvaDance.Bindings;

namespace AvaAvaDance
{
    public sealed partial class DanceApp
    {
        const int MaxFrame = PlaybackRange.FrameLimit, RowHeight = 19;
        int NameWidth => graphDockTab && timeline != null ? Mathf.Clamp(Mathf.RoundToInt(timeline.contentRect.width), 94, 156) : ribbonProfile ? Mathf.Clamp(Mathf.FloorToInt(timeline.contentRect.width * .34f), 94, 156) : 96;
        float FrameWidth => ribbonProfile ? (!graphDockTab && !audioDockTab && dopeFitSpacing > 0
            ? dopeFitSpacing * Mathf.Max(1, timeline.contentRect.width - NameWidth) / dopeFitWidth : ribbonFrameWidth) : 12;
        readonly List<MotionTrack> sceneTracks = new List<MotionTrack>();

        readonly List<MotionTrack> compositionTracks = new();
        List<MotionTrack> MotionRows => modelMode ? actor.modelTracks : sceneTracks;
        IEnumerable<MotionTrack> VisibleTracks => MotionRows.Concat(compositionTracks);
        int TrackRowCount => MotionRows.Count + compositionTracks.Count;
        MotionTrack TrackAtRow(int index) => index < MotionRows.Count ? MotionRows[index] : compositionTracks[index - MotionRows.Count];
        int TrackRowIndex(MotionTrack track)
        {
            int index = compositionTracks.IndexOf(track);
            return index < 0 ? MotionRows.IndexOf(track) : MotionRows.Count + index;
        }

        bool OpenCompositionKey(MotionTrack track, int at)
        {
            if (!compositionTracks.Contains(track)) return false;
            StopPlayback();
            if (frame != at) SetFrame(at);
            SelectTrack(track);
            return EditFinishTimelineTrack(track, at) || EditLyricTimelineTrack(track, at);
        }
        static bool CanRemoveKey((MotionTrack track, int frame) key) => key.frame != 0 || !key.track.HasFixedOrigin;
        MotionTrack selectedTrack, sceneSelection;
        readonly HashSet<(MotionTrack track, int frame)> selectedKeys = new HashSet<(MotionTrack, int)>();
        readonly List<KeyChange> keyClipboard = new List<KeyChange>();
        bool rangeSelected;
        readonly HashSet<MotionTrack> selectedRows = new HashSet<MotionTrack>();
        IntegerField rangeStart, rangeEnd;
        DropdownField rangeScope;
        int firstFrame, firstRow;
        SliderInt horizontal;
        Button undoButton, redoButton, copyButton, pasteButton, deleteButton, playButton;
        Toggle repeat;
        TextField playFrom, playTo;
        bool playing;
        int playStart, playEnd;
        PlaybackRange playbackRange;
        double startedAt;

        struct KeyChange
        {
            public MotionTrack Track;
            public int Frame;
            public object Before, After;
            public Action<MotionTrack,bool> Replay;
            public Func<bool,Task> ReplayAsync;
            public Prop Placement;
            public bool IsDraft;
            public bool WasMaterialGuard, IsMaterialGuard;
            public Action<bool> MaterialEdit;
            public string Layer,Clip,SourceId;
            public int? DocumentFrame;
            public object PreviousDraft;
            public int[] PreserveChannels;
            public object AfterDraft;
        }

        readonly Stack<KeyChange[]> undo = new Stack<KeyChange[]>();
        readonly Stack<KeyChange[]> redo = new Stack<KeyChange[]>();

        void BuildTimeline(WorkspaceNode sidebar, WorkspaceNode tools, WorkspaceNode transportBar)
        {
            var history = Box(tools, "history", "row");
            undoButton = Action(history, "元に戻す", false, () => ApplyHistory(false));
            redoButton = Action(history, "やり直し", false, () => ApplyHistory(true));
            var heading = new Label("フレーム操作"){name="frame-heading"}; heading.AddToClassList("header"); tools.Add(heading);
            var row = Box(transportBar, "frame-row", "row", "frame-nav");
            var firstFrameButton = Action(row, "|<", true, () => SetFrame(0));
            firstFrameButton.tooltip = "先頭フレーム";
            firstFrameButton.AddToClassList("advanced-tool");
            var prevKeyButton = Action(row, ".<", true, () => JumpKey(false));
            prevKeyButton.tooltip = "前の登録キー";
            prevKeyButton.AddToClassList("advanced-tool");
            Action(row, "<", true, () => StepTimeline(-1)).tooltip = "前のフレーム";
            frameField = new IntegerField("現在フレーム") { name = "current-frame", isDelayed = true, tooltip = "表示中のフレーム。数値を確定するとその位置に移動します。" };
            row.Add(frameField);
            frameField.RegisterValueChangedCallback(e => SetFrame(e.newValue));
            Action(row, ">", true, () => StepTimeline(1)).tooltip = "次のフレーム";
            var nextKeyButton = Action(row, ">.", true, () => JumpKey(true));
            nextKeyButton.tooltip = "次の登録キー";
            nextKeyButton.AddToClassList("advanced-tool");
            var lastFrameButton = Action(row, ">|", true, () => SetFrame(LastFrame()));
            lastFrameButton.tooltip = "最終登録フレーム";
            lastFrameButton.AddToClassList("advanced-tool");

            BuildShotLane(sidebar);
            BuildWaveform(sidebar);
            BuildMotionSummary(sidebar);
            timeline = Box(sidebar, "timeline", "timeline");
            timeline.focusable = true;
            timelinePlots.Add(timeline, () => DopeSheetState(firstFrame, firstRow, VisibleColumns, VisibleRows, FrameWidth, null));
            timeline.RegisterCallback<GeometryChangedEvent>(_ => RefreshTimelineLabels());
            timeline.RegisterCallback<PointerMoveEvent>(RibbonTimelineMove);
            timeline.RegisterCallback<PointerUpEvent>(RibbonTimelineUp);
            timeline.RegisterCallback<PointerCaptureOutEvent>(_=>CancelTimelineDrag(null));
            timeline.RegisterCallback<PointerDownEvent>(e =>
            {
                if(ribbonProfile){RibbonTimelineDown(e);return;}
                if (e.button != 0) return;
                timeline.Focus();
                int index = firstRow + Mathf.FloorToInt(e.localPosition.y / RowHeight) - 1;
                var hit = index >= 0 && index < TrackRowCount && e.localPosition.y >= RowHeight ? TrackAtRow(index) : null;
                if (e.clickCount == 2 && OpenCompositionKey(hit, e.localPosition.x < NameWidth ? frame : TimeAt(e.localPosition.x, null))) {
                    e.StopPropagation(); return;
                }
                if (e.localPosition.x >= NameWidth) {
                    timeOrigin=timePoint=e.localPosition;
                    int at=TimeAt(timePoint.x,null);
                    int snapAt=SnapTimeAt(timePoint.x,null);
                    if(timePoint.y<RowHeight) {
                        SetFrame(snapAt);
                        timeDrag=TimeDrag.Seek;
                    } else {
                        var track=hit;
                        if(e.clickCount==2)SetFrame(snapAt);
                        bool keyed=HasClassicKey(track,at,out int local);
                        extendSelection=e.shiftKey || e.ctrlKey;
                        if(!extendSelection && !(keyed && selectedKeys.Contains((track,local))))selectedKeys.Clear();
                        rangeSelected=true;
                        if(keyed && e.ctrlKey && selectedKeys.Contains((track,local)))selectedKeys.Remove((track,local));
                        else if(keyed)selectedKeys.Add((track,local));
                        dragOriginFrame=at;
                        timeDrag=keyed && selectedKeys.Contains((track,local))?TimeDrag.Move:TimeDrag.Select;
                        RefreshKeyButtons();timeline.MarkDirtyRepaint();
                    }
                    dragWindow=null;timeline.CapturePointer(e.pointerId);e.StopPropagation();return;
                }
                if (hit != null) {
                    var row=hit;
                    if(e.shiftKey && e.localPosition.x<NameWidth) {
                        var group=new HashSet<MotionTrack>(selectedRows);
                        if(!group.Add(row) && group.Count>1)group.Remove(row);
                        SelectTrack(group.Contains(row)?row:group.First());
                        selectedRows.UnionWith(group);RefreshTimelineLabels();
                    }else SelectTrack(row);
                }
                e.StopPropagation();
            });
            timeline.RegisterCallback<WheelEvent>(ScrollTimeline);
            shotLane.RegisterCallback<WheelEvent>(ScrollTimeline);
            var scroll = Box(sidebar, "time-scroll", "row");
            Action(scroll, "現フレーム", true, () => SetFirstFrame(frame - VisibleColumns / 2));
            horizontal = new SliderInt(0, MaxFrame) { value = 0, tooltip = "タイムラインの先頭フレーム" };
            scroll.Add(horizontal);
            horizontal.RegisterValueChangedCallback(e => SetFirstFrame(e.newValue));
            var edit = Box(tools, "key-edit", "row");
            copyButton = Action(edit, "コピー", false, CopyKey);
            pasteButton = Action(edit, "ペースト", false, PasteKeys);
            Action(edit, "縦選択", true, () => SelectKeys(frame, frame, true));
            deleteButton = Action(edit, "削除", false, DeleteKeys);
            var range = Box(tools, "key-range", "row");
            rangeStart = new IntegerField { isDelayed = true, tooltip = "選択開始フレーム" };
            rangeEnd = new IntegerField { isDelayed = true, tooltip = "選択終了フレーム" };
            range.Add(rangeStart); range.Add(new Label("～")); range.Add(rangeEnd);
            var scope = Box(tools, "key-scope", "row");
            rangeScope = Choice(scope, new[] { "選択行", "全ての行" }, "範囲選択");
            Action(scope, "範囲選択", true, () => {
                SelectKeys(rangeStart.value, rangeEnd.value, rangeScope.index == 1);
                RememberTimeRange(rangeStart.value, rangeEnd.value);
            });
        }

        int VisibleColumns
        {
            get
            {
                float width = valueGraphTab && valueCanvas != null
                    ? valueCanvas.contentRect.width
                    : graphDockTab && graphCanvas != null
                    ? graphCanvas.contentRect.width
                    : timeline.contentRect.width - NameWidth;
                return Mathf.Clamp(Mathf.FloorToInt(width / FrameWidth), 1, MaxFrame + 1);
            }
        }
        int VisibleRows => Mathf.Max(1, Mathf.FloorToInt(timeline.contentRect.height / RowHeight) - 1);
        int MaxFirstRow() => Mathf.Max(0, TimelineRows - VisibleRows);

        void ScrollTimeline(WheelEvent e)
        {
            if (movingCut >= 0) { e.StopPropagation(); return; }
            int delta = Math.Sign(e.delta.y);
            if (ribbonProfile && e.altKey)
            {
                int column = Mathf.FloorToInt((e.localMousePosition.x - NameWidth) / FrameWidth);
                int anchor = firstFrame + column;
                if (dopeFitSpacing > 0 && !graphDockTab && !audioDockTab)
                {
                    dopeFitSpacing = Mathf.Clamp(dopeFitSpacing * Mathf.Pow(1.35f, -delta), .000001f, 48);
                    SetFirstFrame(anchor - Mathf.FloorToInt((e.localMousePosition.x - NameWidth) / FrameWidth));
                    e.StopPropagation(); return;
                }
                ribbonFrameWidth = Mathf.Clamp(ribbonFrameWidth - delta * 2, 4, 48);
                WorkspacePreferences.SetInt("Ribbon.FrameWidth", ribbonFrameWidth);
                SetFirstFrame(anchor - Mathf.FloorToInt((e.localMousePosition.x - NameWidth) / FrameWidth));
            }
            else if (e.shiftKey || e.currentTarget == shotLane) SetFirstFrame(firstFrame + 5 * delta);
            else { firstRow = Mathf.Clamp(firstRow + delta * 3, 0, MaxFirstRow()); RefreshTimelineLabels(); }
            e.StopPropagation();
        }

        void SetFirstFrame(int value)
        {
            firstFrame = Mathf.Clamp(value, 0, Mathf.Max(0, MaxFrame - VisibleColumns + 1));
            horizontal?.SetValueWithoutNotify(firstFrame);
            RefreshTimelineLabels();
        }

        void SetFrame(int value)
        {
            StopPlayback();
            if(ribbonProfile){selectedKeys.Clear();rangeSelected=false;}
            Seek(value);
            if (scrubSound) PlayAudioAt(frame, true);
        }

        void Seek(int value)
        {
            int next = Mathf.Clamp(value, 0, MaxFrame);
            if (next != frame) gestureBefore = null;
            frame = next;
            frameField.SetValueWithoutNotify(frame);SyncRibbonSeek();
            UpdateViewInfo();
            EvaluateAnimation(frame, playing);
            if (frame < firstFrame || frame >= firstFrame + VisibleColumns)
                SetFirstFrame(frame / VisibleColumns * VisibleColumns);
            SyncControls();
            RefreshKeyButtons();
            timeline.MarkDirtyRepaint();
            RedrawOverlay();
        }

        void SelectTrack(MotionTrack track)
        {
            selectedRibbonGroup = null;
            selectedKeys.Clear(); rangeSelected = false;
            boneSelection.Clear(); selectedRows.Clear();if(track!=null)selectedRows.Add(track); selectedTrack = track;
            if (track is MotionTrack<AccessoryPose>)
            {
                activeProp = props.Find(p => p.Track == track);
                propParent.GetFirstAncestorOfType<Foldout>()?.SetValueWithoutNotify(true);
            }
            if (modelMode && !compositionTracks.Contains(track)) actor.modelSelection = track;
            if (modelMode)
                actor.selectedBone = track is MotionTrack<BonePose> ? actor.bones.Find(b => b.Track == track) : null;
            if (!modelMode) { if (!compositionTracks.Contains(track)) sceneSelection = track; if (shotTrack != null) ApplyView(); }
            int index = ribbonProfile ? ribbonRows.FindIndex(row=>track!=null && row.track==track && row.layer==track.Target) : TrackRowIndex(track);
            if (index >= 0 && (index < firstRow || index >= firstRow + VisibleRows))
                firstRow = Mathf.Clamp(index, 0, MaxFirstRow());
            RefreshViewportTitle();
            SyncControls();
            RefreshKeyButtons();
            SyncLayerSelector();
            RefreshTimelineLabels();
            RedrawOverlay();
        }

        void RefreshViewportTitle()
        {
            if (viewportTitle == null || cameraTrack == null) return;
            string view = WorkCameraVisible ? "作業視点" : !playing && EditingShotView ? "編集中 " + ShotLetter(EditingCamera) :
                !playing && ViewCamera != OutputCamera ? "表示中 " + ShotLetter(ViewCamera) : "";
            string output = "出力カメラ " + ShotLetter(OutputCamera);
            bool showingOutput = !WorkCameraVisible && (playing || previewOutput);
            outputViewButton?.EnableInClassList("active-tool", showingOutput);
            cameraViewButton?.EnableInClassList("active-tool", !showingOutput);
            RefreshCutTools();
            string target = modelMode ? actor.label + (selectedTrack == null ? "" : " · " + selectedTrack.Name) :
                selectedTrack is MotionTrack<CameraPose> || selectedTrack == shotTrack ? "" : selectedTrack?.Name ?? "";
            string size = movie.width + " × " + movie.height + " (" + MovieOutputView.Ratio(movie.width, movie.height) + ")";
            viewportTitle.text = (view.Length > 0 ? view + "　｜　" : "") + output + "　｜　" + size +
                (target.Length > 0 ? "　｜　" + target : "") + (CompareLookInView ? "　｜　変更前を表示中" : "");
        }

        int LastFrame()
        {
            int last = 0;
            foreach (var track in sceneTracks) last = Mathf.Max(last, track.LastFrame);
            foreach (var track in compositionTracks) last = Mathf.Max(last, track.LastFrame);
            foreach (var item in drawOrder) foreach(var track in item.modelTracks) last=Mathf.Max(last,track.LastFrame);
            return last;
        }

        void SeekPlaybackStart()
        {
            if (PlaybackRange.TryTransport(transportStart, transportEnd, frame, PlaybackLastFrame, out var range))
                SetFrame(range.RepeatFirst);
        }

        void StepKey(KeyDownEvent e, bool forward, bool shotsOnly = false)
        {
            if (CurrentKeyArea(e.target) == "カット" && shotTrack != null && !graphDockTab && !audioDockTab)
            {
                var shots = new KeyFrames(shotTrack.Frames);
                int index = forward ? shots.LowerBound(frame + 1) : shots.LowerBound(frame) - 1;
                if (index >= 0 && index < shots.Count) SetFrame(shots[index]);
            }
            else if (!shotsOnly) JumpKey(forward);
        }

        void JumpKey(bool forward, bool select = false)
        {
            var keys = TransportKeyFrames();
            int index = Array.BinarySearch(keys, frame);
            index = index < 0 ? ~index - (forward ? 0 : 1) : index + (forward ? 1 : -1);
            if (index < 0 || index >= keys.Length) return;
            SetFrame(keys[index]);
            if (!select) return;
            var hits = new List<(MotionTrack, int)>();
            foreach (var track in selectedRows)
                if (track.LocalTime(frame, out int local) && track.EditKey(local) != null &&
                    (track.Target != null || track.EnabledKey(local))) hits.Add((track, local));
            SelectContextKeys(hits.ToArray());
        }

        void SelectKeys(int start, int end, bool allTracks)
        {
            StopPlayback();
            selectedKeys.Clear(); rangeSelected = true;
            foreach (var track in allTracks && ribbonProfile ? DisplayedKeyTracks() : VisibleTracks)
            {
                if (!allTracks && track != selectedTrack) continue;
                SelectDocumentKeys(track, start, end);
            }
            RefreshKeyButtons(); timeline.MarkDirtyRepaint();
            status.text = selectedKeys.Count + " 個のキーを選択";
        }

        void SelectDocumentKeys(MotionTrack track, int start, int end)
        {
            foreach (int at in DocumentKeys(track, track.Target, start, end))
                if (track.LocalTime(at, out int local)) selectedKeys.Add((track, local));
        }

        IEnumerable<(MotionTrack track, int frame)> EditKeys()
        {
            if (rangeSelected) return selectedKeys;
            return selectedTrack!=null && selectedTrack.LocalTime(frame,out int local) && selectedTrack.EditKey(local)!=null ? new[] { (selectedTrack, local) } :
                Array.Empty<(MotionTrack, int)>();
        }

        void CopyKey()
        {
            keyClipboard.Clear();
            foreach (var group in EditKeys().GroupBy(k => k.track, k => k.frame))
            {
                var track = group.Key;
                var times = new Dictionary<int, int>();
                if (track.Target?.clips.Count > 0)
                {
                    var selected = group.ToHashSet();
                    foreach (int at in DocumentKeys(track, track.Target, 0, Math.Max(frame, track.LastFrame)))
                        if (track.LocalTime(at, out int local) && selected.Contains(local) &&
                            (!times.TryGetValue(local, out int previous) || Math.Abs(at - frame) < Math.Abs(previous - frame)))
                            times[local] = at;
                }
                foreach (int local in group)
                    keyClipboard.Add(new KeyChange { Track = track, Frame = times.TryGetValue(local, out int at) ? at : local,
                        After = track.EditKey(local) });
            }
            keyClipboard.Sort((a, b) => a.Frame.CompareTo(b.Frame));
            RefreshKeyButtons();
        }

        bool SingleClipboardTrack => keyClipboard.Count > 0 && keyClipboard.All(k => k.Track == keyClipboard[0].Track);

        bool CanPaste(int? destination = null) => PreparePaste(false, destination: destination, toSelection: SingleClipboardTrack);

        void PasteKeys() => PasteClipboard(false, SingleClipboardTrack);

        void ReportPaste(IReadOnlyList<KeyChange> changes, IReadOnlyList<string> missing = null) =>
            status.text = PasteFeedback.Message<MotionTrack>(
                changes.Select(key => (key.Track, key.Layer, key.SourceId, key.Frame)), missing);

        void DeleteKeys()
        {
            CommitKeys(EditKeys().Where(CanRemoveKey).Select(k => new KeyChange { Track = k.track, Layer=k.track.ActiveLayer, Frame = k.frame, DocumentFrame=frame }));
        }

        IReadOnlyList<KeyChange> CommitKeys(IEnumerable<KeyChange> edits, IEnumerable<KeyChange> draftEdits = null,
            Func<MotionTrack, int, int?> move = null, MaterialSpan? placement = null, int? draftFrame = null)
        {
            var changes = new List<KeyChange>();
            var captured = (draftFrame ?? placement?.first) == frame ? new HashSet<MotionTrack>() : null;
            foreach (var edit in edits)
            {
                var change = edit;
                var layer=change.Layer==null?null:change.Track.Layers.Find(l=>l.id==change.Layer);
                if (layer == null && change.After is AccessoryPose prop && !ValidPose(prop))
                {
                    status.text = "アクセサリの登録値が範囲外です。画面座標の Z は 0 より大きい値を指定してください。";
                    return Array.Empty<KeyChange>();
                }
                if(layer!=null){
                    change.Clip=change.Track.ActiveClip;change.SourceId=layer.SourceFor(change.Clip).id;
                }
                change.Before=layer==null?change.Track.SnapshotKey(change.Frame):
                    layer.Source(change.SourceId).At(change.Frame)?.Into(change.Track.CurrentValue,true);
                change.WasMaterialGuard = layer == null && change.Track.MaterialGuards.Contains(change.Frame);
                if (!Equals(change.Before, change.After) || placement.HasValue && change.WasMaterialGuard != change.IsMaterialGuard)
                {
                    if (captured != null && captured.Add(change.Track) && change.Track.HasDraft(frame))
                        change.PreviousDraft = change.Track.CurrentValue;
                    changes.Add(change);
                }
            }
            if (draftEdits != null) changes.AddRange(draftEdits);
            if (changes.Count == 0) return changes;
            StopPlayback();
            var first = changes[0];
            first.MaterialEdit = placement is { } span
                ? PlanMaterialSpans(span.first, span.last - span.first + 1, changes.Select(c => c.Track), shift: false)
                : PlanMaterialEdit(changes, move);
            changes[0] = first;
            ApplyTimelineKeyChanges(changes, true);
            first.MaterialEdit?.Invoke(true);
            selectedKeys.Clear(); rangeSelected = false;
            var affected=InvalidateChangedActors(changes);
            foreach (var track in changes.Where(c => !c.IsDraft).Select(c => c.Track).Distinct()) track.Seek(frame);
            for (int i = 0; i < changes.Count; i++)
            {
                var change = changes[i];
                if (change.PreserveChannels == null) continue;
                var track = change.Track;
                change.AfterDraft = MergeChannels(change.PreviousDraft, track.CurrentValue, change.PreserveChannels);
                track.Restore(change.AfterDraft);
                changes[i] = change;
            }
            undo.Push(changes.ToArray()); redo.Clear();
            if (ribbonProfile && animatedRowsOnly) RefreshTimelineLabels();
            ForEachActor(affected,RefreshRigPreview); SyncControls(); SyncRibbonSeek(); RefreshKeyButtons(); timeline.MarkDirtyRepaint(); RedrawOverlay();
            return changes;
        }

        static void ApplyKeyChange(KeyChange c,object value)
        {
            if(c.Layer==null)c.Track.Write(c.Frame,value);
            else {c.Track.Revision++;c.Track.Layers.Find(l=>l.id==c.Layer).Source(c.SourceId).Write(c.Frame,value);}
        }

        void RegisterKey(MotionTrack track)
        {
            if (track == null) return;
            CommitKeys(RegistrationEdits(track)); SelectTrack(track);
        }

        void WriteKey(MotionTrack track, object value)
        {
            if (track == null || (value == null && frame == 0 && track.HasFixedOrigin)) return;
            if (!track.LocalTime(frame,out int local)) return;
            CommitKeys(new[] { new KeyChange { Track = track, Layer=track.ActiveLayer, Frame=local, DocumentFrame=frame, After=value } });
            SelectTrack(track);
        }

        async Task ReplayHistoryAsync(Func<bool, Task> replay, bool forward)
        {
            try
            {
                using var operation = BeginProjectOperation();
                await replay(forward);
                (forward ? undo : redo).Push((forward ? redo : undo).Pop());
                RefreshKeyButtons();
            }
            catch (Exception ex) { if (this != null) ReportActionError("", ex); }
        }

        void ApplyHistory(bool forward)
        {
            var source = forward ? redo : undo;
            if (source.Count == 0) return;
            var changes = source.Peek();
            if (changes[0].ReplayAsync != null)
            {
                RunProjectAction(ReplayHistoryAsync(changes[0].ReplayAsync, forward));
                return;
            }
            if (changes[0].Replay != null)
            {
                changes[0].Replay(changes[0].Track,forward);
                (forward ? undo : redo).Push(source.Pop());
                RefreshKeyButtons();
                return;
            }
            ApplyTimelineKeyChanges(changes, forward);
            changes[0].MaterialEdit?.Invoke(forward);
            (forward ? undo : redo).Push(source.Pop());
            InvalidateChangedActors(changes);
            var first = changes[0];
            int destination=first.DocumentFrame??first.Frame;
            var held = HoldOtherDrafts(destination, changes.Select(c => c.Track));
            var owner=drawOrder.Find(item=>item.modelTracks.Contains(first.Track));
            if(owner!=null && owner!=actor){actor=owner;RefreshActorUI();}
            if (!compositionTracks.Contains(first.Track)) ChangeMode(owner!=null);
            SelectTrack(first.Track);
            if(!first.IsDraft){first.Track.ActiveLayer=first.Layer;first.Track.ActiveClip=first.Clip;}
            SetFrame(destination);
            RestoreHeldDrafts(held);
            foreach (var change in changes)
            {
                if (change.IsDraft) change.Track.Restore(forward ? change.After : change.Before);
                else if (!forward && change.PreviousDraft != null) change.Track.Restore(change.PreviousDraft);
                else if (forward && change.AfterDraft != null) change.Track.Restore(change.AfterDraft);
            }
            ForEachActor(calculationOrder,RefreshRigPreview); SyncControls(); RedrawOverlay();
        }

        void RefreshKeyButtons()
        {
            RefreshCutTools();
            SyncRegistrationSummary();
            RefreshMotionStarter();
            copyButton.SetEnabled(EditKeys().Any());
            pasteButton.SetEnabled(CanPaste());
            deleteButton.SetEnabled(EditKeys().Any(CanRemoveKey));
            undoButton.SetEnabled(undo.Count != 0);
            redoButton.SetEnabled(redo.Count != 0);
        }

        void RefreshTimelineLabels()
        {
            RefreshMotionSummary();
            RefreshTimeLanes();
            timelineRevision++;if(ribbonProfile)BuildRibbonRows();RefreshCurveViews();
            playheadRuler?.MarkDirtyRepaint(); RefreshOutliner();
            waveform?.MarkDirtyRepaint();
            if (!(timeline.contentRect.height > 0) || !(timeline.contentRect.width > 0)) return;
            firstRow = Mathf.Clamp(firstRow, 0, MaxFirstRow());
            LayoutTimeLabels(timeline, firstRow, VisibleRows);
        }
        int timelineRevision;
        void LayoutTimeLabels(WorkspaceNode board, int top, int rows)
        {
            if (board.childCount == 0)
            {
                var ruler = Box(board, "ruler", "ruler");
                ruler.pickingMode = PickingMode.Ignore;
                ruler.AddToClassList("dope-ruler");
            }
            int count = Mathf.Clamp(TimelineRows - top, 0, rows);
            while (board.childCount > count + 1)
                board[board.childCount - 1].RemoveFromHierarchy();
            for (int row = 0; row < count; ++row)
            {
                int index = top + row;
                var line = ribbonProfile ? ribbonRows[index] : null;
                var track = line == null ? TrackAtRow(index) : line.track;
                Label label;
                if (row + 1 < board.childCount) label = (Label)board[row + 1];
                else
                {
                    label = new Label { pickingMode = PickingMode.Ignore };
                    label.AddToClassList("track-name");
                    board.Add(label);
                }
                label.text = line?.label ?? DisplayName(track);
                label.tooltip = compositionTracks.Contains(track)
                    ? track.Name + "　" + AnimationLabel("ダブルクリックで値を編集", "Double-click to edit value")
                    : track?.Name ?? line?.label;
                label.authoredText = line?.layerGroup == true || line?.layer != null || IsAuthoredTrackName(track);
                label.EnableInClassList("layer-group", line?.layerGroup==true);
                label.style.width = NameWidth;
                label.EnableInClassList("selected-track", line?.group != null && line.group == selectedRibbonGroup ||
                    track!=null && selectedRows.Contains(track) && (line==null || line.layer==track.Target));
            }
            board.MarkDirtyRepaint();
        }

        static bool HasClassicKey(MotionTrack track,int at,out int local)
        {
            local=at;
            if(track==null)return false;
            if(string.IsNullOrEmpty(track.Target?.group))return track.KeyAt(at)!=null;
            return track.LocalTime(at,out local) && track.EditKey(local)!=null;
        }

        IEnumerable<MotionTrack> GroupTracks(bool secondary) => VisibleTracks.Where(t =>
            modelMode ? (secondary ? t is MotionTrack<float> : t is MotionTrack<BonePose>) :
                (secondary ? t==lightTrack : t==cameraTrack));

        void SelectGroup(bool secondary)
        {
            selectedKeys.Clear(); rangeSelected = true;
            foreach (var track in GroupTracks(secondary))
                foreach (int f in track.EditFrames) selectedKeys.Add((track, f));
            RefreshKeyButtons(); timeline.MarkDirtyRepaint();
            status.text = selectedKeys.Count + " 個のキーを選択";
        }

        void ShiftColumn(bool secondary, bool insert, IEnumerable<MotionTrack> targets = null)
        {
            targets ??= GroupTracks(secondary);
            if (frame == 0 && !insert && targets.Any(track => track.HasFixedOrigin)) { status.text = "先頭フレームは削除できません。"; return; }
            var edits = new List<KeyChange>();
            foreach (var track in targets)
            {
                if(!track.LocalTime(frame,out int local))continue;
                int start=Math.Max(track.HasFixedOrigin?1:0,local);
                var keys = track.EditFrames;
                if (insert && keys.Count > 0 && keys[keys.Count - 1] == MaxFrame) { status.text = "移動先がフレーム上限を超えます。"; return; }
                var result = new Dictionary<int, object>();
                foreach (int f in keys.Between(start, MaxFrame)) result[f] = null;
                foreach (int f in keys.Between(insert ? start : start + 1, MaxFrame))
                    result[f + (insert ? 1 : -1)] = track.EditKey(f);
                foreach (var entry in result)
                    edits.Add(new KeyChange { Track = track, Layer=track.ActiveLayer, Frame = entry.Key, DocumentFrame=frame, After = entry.Value});
            }
            CommitKeys(edits, move: (track, at) => at >= Math.Max(1, frame)
                ? insert ? at + 1 : at > frame ? at - 1 : -1
                : (int?)null);
        }

        void BuildPlayback(WorkspaceNode parent)
        {
            var heading = new Label("再生"); heading.AddToClassList("header"); parent.Add(heading);
            var buttons = Box(parent, "play-actions", "row");
            playButton = transportPlayButton;
            repeat = new Toggle("くり返し"); buttons.Add(repeat);
            var range = Box(parent, "playback-range", "row");
            ribbonRepeat.RemoveFromHierarchy(); range.Add(ribbonRepeat);
            playFrom = new TextField { tooltip = "再生開始フレーム（両欄が空欄なら現在位置から再生）" };
            playTo = new TextField { tooltip = "終了フレーム（空欄は最後の登録キー）" };
            range.Add(new Label("Playback range")); range.Add(playFrom);
            playbackLimits = new MinMaxSlider(0, 1, 0, 1) { name = "range-slider", tooltip = "再生範囲をドラッグして指定" };
            range.Add(playbackLimits);
            range.Add(playTo);
            playbackLastLabel = new Label { name = "playback-interval" }; range.Add(playbackLastLabel);
            var centerFrameButton = Action(parent, "現フレーム", true, () => SetFirstFrame(frame - VisibleColumns / 2));
            centerFrameButton.AddToClassList("advanced-tool");
            var editRateCaption = new Label("Edit rate"); editRateCaption.AddToClassList("advanced-tool"); parent.Add(editRateCaption);
            var editRateValue = new Label($"{TimelineFps} fps"); editRateValue.AddToClassList("advanced-tool"); parent.Add(editRateValue);
            var outputRateCaption = new Label("Output rate"); outputRateCaption.AddToClassList("advanced-tool"); parent.Add(outputRateCaption);
            outputRate = new Label(); outputRate.AddToClassList("advanced-tool"); parent.Add(outputRate);
            outputRate.schedule.Execute(() => outputRate.text = movie.fps + " fps").Every(300);
            BindTransport();
        }

        void TogglePlayback()
        {
            if (playing) { StopPlayback(); return; }
            int last = PlaybackLastFrame;
            if (EasyWorkspace && string.IsNullOrWhiteSpace(transportStart) && string.IsNullOrWhiteSpace(transportEnd) && last > 0 && frame >= last)
            {
                StartPlayback(PlaybackRange.FromBeginning(last));
                return;
            }
            if (PlaybackRange.TryTransport(transportStart, transportEnd, frame, last, out var range))
                StartPlayback(range);
            else status.text = "再生範囲には開始 ≦ 終了のフレーム番号を入力してください。";
        }

        int PlaybackLastFrame
        {
            get
            {
                int last = Mathf.Max(LastFrame(), AudioLastFrame);
                foreach (var overlay in frameOverlays) last = Mathf.Max(last, Mathf.Clamp(overlay.LastFrame, 0, MaxFrame));
                return last;
            }
        }

        void PlayFromBeginning()
        {
            if (playing) { StopPlayback(); return; }
            StartPlayback(PlaybackRange.FromBeginning(PlaybackLastFrame));
        }

        void PlayBetweenBookmarks()
        {
            if (playing) { StopPlayback(); return; }
            StartPlayback(PlaybackRange.BetweenBookmarks(frame, PlaybackLastFrame, bookmarks));
        }

        void StartPlayback(PlaybackRange range)
        {
            playbackRange = range; playStart = range.First; playEnd = range.Last;
            playing = true; InvalidateDynamics();
            Seek(playStart);
            startedAt = Time.unscaledTimeAsDouble;
            playButton.text = "■ 停止";
            audioCycle = 0; PlayAudioAt(playStart);
            ApplyView();
            RedrawOverlay();
        }

        void Update()
        {
            mainPanel.Update();
            PumpMcp();
            PumpExtensions(); UpdateDock(); CompleteProfileSwitch();
            if (!physicsBaking)
            {
                if (playing) AdvancePlayback(Time.unscaledTimeAsDouble);
                else if (physicsMode == PhysicsMode.Always && modal == null && !exporting)
                {
                    ForEachActor(calculationOrder, IdleDynamics);
                }
            }
            if (viewOptions.information) UpdateViewInfo();
            if (viewOptions.showVideo || viewOptions.showImage) UpdateBackdrop();
        }

        void AdvancePlayback(double now)
        {
            long offset = (long)Math.Floor(Math.Max(0, now - startedAt) * TimelineFps);
            var step = playbackRange.At(offset, transportRepeat);
            if (step.Finished) { Seek(step.Frame); StopPlayback(); return; }
            if (step.Cycle != audioCycle) { audioCycle = step.Cycle; PlayAudioAt(step.Frame); }
            if (step.Frame != frame) Seek(step.Frame);
        }

        void StopPlayback()
        {
            if (!playing) return;
            playing = false;
            playButton.text = "▶ 再生";
            SyncPlaybackLimits();
            StopAllAudio();
            ApplyView();
            RedrawOverlay();
        }
    }
}
