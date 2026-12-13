using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using AvaAvaDance.Bindings;

namespace AvaAvaDance
{
    public sealed partial class DanceApp
    {
        sealed class OutlinerItem
        {
            public string Name;
            public MotionTrack Track;
            public int CameraSlot;
            public Actor Owner;
            public PoseTrackFilter Part = PoseTrackFilter.All;
            public readonly List<OutlinerItem> Children = new List<OutlinerItem>();
        }

        WorkspaceNode outliner;
        ScrollView outlinerScroll;
        TextField outlinerSearch;
        DropdownField outlinerFilter, timelineFilter;
        int outlinerPreference;
        Button outlinerButton;
        bool outlinerOpen;
        MotionTrack outlinerAnchor;
        long outlinerDocument = -1;
        readonly List<OutlinerItem> outlinerRoots = new List<OutlinerItem>();
        readonly List<(OutlinerItem item, Button name, Button visibility)> outlinerRows = new();
        readonly HashSet<OutlinerItem> outlinerExpanded = new();
        readonly HashSet<MotionTrack> hiddenBoneMarkers = new();
        MotionTrack[] outlinerTracks = Array.Empty<MotionTrack>();
        (Prop prop, BoneBinding parent, int camera)[] outlinerParents = Array.Empty<(Prop, BoneBinding, int)>();

        void BuildOutliner(WorkspaceNode stage)
        {
            outliner = Box(stage, "outliner", "outliner", "hidden");
            var header = Box(outliner, "", "row", "outliner-header");
            header.Add(new Label("Outliner"));
            var close = Action(header, "−", true, ShowOutliner);
            close.AddToClassList("outliner-disclosure");
            close.tooltip = "アウトライナーを折りたたむ";
            outlinerSearch = new TextField { name = "outliner-search", tooltip = "名前で検索" };
            outlinerSearch.label = "検索";
            outliner.Add(outlinerSearch);
            outlinerSearch.RegisterValueChangedCallback(_ => DrawOutlinerRows());
            outlinerFilter = AddPoseFilter(outliner, "pose-track-filter");
            outlinerScroll = new ScrollView { name = "outliner-tree" };
            outliner.Add(outlinerScroll);
            outlinerPreference = WorkspacePreferences.GetInt("Workspace.Outliner", -1);
            outlinerOpen = outlinerPreference != 0;
            outliner.schedule.Execute(RefreshOutliner).Every(200);
        }

        DropdownField AddPoseFilter(WorkspaceNode parent, string id)
        {
            var choice = new DropdownField(PoseFilterLabels.ToList(), (int)poseTrackFilter)
                { name = id, tooltip = "トラックの表示範囲" };
            parent.Add(choice);
            choice.RegisterValueChangedCallback(_ => SetPoseTrackFilter((PoseTrackFilter)choice.index));
            return choice;
        }

        void SetPoseTrackFilter(PoseTrackFilter filter, bool selectMatch = true)
        {
            if (filter == poseTrackFilter) return;
            poseTrackFilter = filter;
            outlinerFilter.SetValueWithoutNotify(PoseFilterLabels[(int)filter]);
            timelineFilter?.SetValueWithoutNotify(PoseFilterLabels[(int)filter]);
            var root = outlinerRoots.Find(item => item.Owner == actor && item.Track == actor.modelSwitch);
            if (root != null) outlinerExpanded.Add(root);
            firstRow = 0;
            DrawOutlinerRows();
            if (modelMode && selectMatch)
            {
                var parts = PoseTracks(actor);
                bool Included(MotionTrack t) => filter == PoseTrackFilter.All ||
                    parts.TryGetValue(t, out var info) && info.part == filter;
                if (selectedTrack == null || !Included(selectedTrack) || selectedRows.Any(t => !Included(t)))
                    SelectTrack(actor.modelTracks.FirstOrDefault(Included));
            }
            RefreshFilteredRows();
        }

        void ShowOutliner()
        {
            outlinerOpen = !outlinerOpen;
            if (!outlinerOpen)
            {
                outlinerTracks = Array.Empty<MotionTrack>(); outlinerParents = Array.Empty<(Prop, BoneBinding, int)>();
                outlinerRoots.Clear(); outlinerRows.Clear(); outlinerExpanded.Clear(); outlinerScroll.Clear();
                outlinerAnchor = null;
            }
            outlinerPreference = outlinerOpen ? 1 : 0;
            WorkspacePreferences.SetInt("Workspace.Outliner", outlinerPreference);
            ApplyWorkspaceSizing();
        }

        void RefreshOutliner() => RefreshOutliner(false);

        void RefreshOutliner(bool forNavigation)
        {
            if (outlinerDocument != documentGeneration)
            {
                outlinerAnchor = null; hiddenBoneMarkers.Clear();
                outlinerDocument = documentGeneration;
            }
            timelineFilter?.EnableInClassList("hidden", !modelMode || outlinerOpen);
            if ((!outlinerOpen && !forNavigation) || cameraTrack == null) return;
            outlinerFilter.EnableInClassList("hidden", !modelMode);
            var tracks = drawOrder.SelectMany(owner => owner.modelTracks).Concat(sceneTracks).ToArray();
            var parents = props.Select(prop => (prop, ResolvePropParent(prop.Track.Current), prop.Track.Current.CameraSlot)).ToArray();
            if (!tracks.SequenceEqual(outlinerTracks) ||
                !parents.SequenceEqual(outlinerParents))
            {
                outlinerTracks = tracks; outlinerParents = parents;
                hiddenBoneMarkers.IntersectWith(tracks);
                var expanded = outlinerExpanded.Select(item => item.Track).ToHashSet();
                outlinerExpanded.Clear(); outlinerRoots.Clear();
                var bones = new Dictionary<BoneBinding, OutlinerItem>();
                foreach (var owner in drawOrder)
                {
                    var parts = PoseTracks(owner);
                    var root = new OutlinerItem { Name = owner.label, Track = owner.modelSwitch, Owner = owner };
                    outlinerRoots.Add(root);
                    if (expanded.Contains(root.Track)) outlinerExpanded.Add(root);
                    var nodeByJoint = new Dictionary<Transform, OutlinerItem>();
                    foreach (var bone in owner.bones)
                    {
                        var node = new OutlinerItem { Name = bone.Track.Name, Track = bone.Track, Owner = owner };
                        if (parts.TryGetValue(bone.Track, out var part)) node.Part = part.part;
                        bones.Add(bone, node);
                        if (bone.Joint != null) nodeByJoint[bone.Joint] = node;
                        if (expanded.Contains(node.Track)) outlinerExpanded.Add(node);
                    }
                    foreach (var bone in owner.bones)
                    {
                        var parent = bone.Joint != null ? bone.Joint.parent : null;
                        while (parent != null && !nodeByJoint.ContainsKey(parent)) parent = parent.parent;
                        (parent == null ? root : nodeByJoint[parent]).Children.Add(bones[bone]);
                    }
                    foreach (var expression in owner.modelTracks.OfType<MotionTrack<float>>())
                        root.Children.Add(new OutlinerItem { Name = MorphName(expression), Track = expression,
                            Owner = owner, Part = PoseTrackFilter.Expressions });
                }
                var scene = new OutlinerItem { Name = "Scene" };
                outlinerRoots.Add(scene); outlinerExpanded.Add(scene);
                foreach (var track in sceneTracks.Where(t => !(t is MotionTrack<AccessoryPose>)))
                {
                    if (track == cameraB || track == cameraC || track == shotTrack) continue;
                    if (track == cameraTrack)
                    {
                        for (int slot = 1; slot < SceneParents.Length; slot++)
                        {
                            var camera = new OutlinerItem { Name = SceneParents[slot], CameraSlot = slot,
                                Track = slot == AccessoryPose.OutputSlot ? shotTrack : CameraAtIndex(slot - 1) };
                            scene.Children.Add(camera);
                            if (expanded.Contains(camera.Track)) outlinerExpanded.Add(camera);
                        }
                    }
                    else scene.Children.Add(new OutlinerItem { Name = track.Name, Track = track });
                }
                foreach (var (prop, parent, camera) in parents)
                {
                    var item = new OutlinerItem { Name = prop.Data.name, Track = prop.Track };
                    var group = camera > 0 ? scene.Children.First(child => child.CameraSlot == camera) :
                        parent != null && bones.TryGetValue(parent, out var node) ? node : scene;
                    group.Children.Add(item);
                    if (camera > 0 && prop == activeProp) outlinerExpanded.Add(group);
                }
                DrawOutlinerRows();
            }
            foreach (var row in outlinerRows)
            {
                row.name.EnableInClassList("active-tool", row.item.Track != null && selectedRows.Contains(row.item.Track));
                if (row.visibility != null) row.visibility.text = SceneVisibility(row.item.Track) == true ? "●" : "○";
            }
        }

        void DrawOutlinerRows()
        {
            outlinerScroll.Clear(); outlinerRows.Clear();
            string query = outlinerSearch.value.Trim();
            bool search = query.Length > 0;
            var matches = new HashSet<OutlinerItem>();
            IEnumerable<OutlinerItem> Children(OutlinerItem item)
            {
                foreach (var child in item.Children)
                {
                    if (search || poseTrackFilter == PoseTrackFilter.All || child.Owner == null ||
                        child.Part == poseTrackFilter)
                        yield return child;
                    else foreach (var nested in Children(child)) yield return nested;
                }
            }
            bool Match(OutlinerItem item, bool ancestorMatches)
            {
                bool self = ancestorMatches || item.Name.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0;
                bool match = self;
                foreach (var child in item.Children) match |= Match(child, self);
                if (match) matches.Add(item);
                return match;
            }
            void Draw(OutlinerItem item, int depth)
            {
                if (search && !matches.Contains(item)) return;
                var row = Box(outlinerScroll, "", "row", "outliner-row");
                row.style.paddingLeft = Mathf.Min(depth, 8) * 10;
                var children = Children(item).ToList();
                bool expandable = children.Count > 0;
                bool open = search || outlinerExpanded.Contains(item);
                var disclosure = Action(row, expandable ? (open ? "−" : "+") : "", expandable && !search, () => {
                    if (!outlinerExpanded.Add(item)) outlinerExpanded.Remove(item);
                    DrawOutlinerRows(); RefreshOutliner();
                });
                disclosure.AddToClassList("outliner-disclosure");
                disclosure.tooltip = expandable ? "階層を開閉" : "";
                if (!expandable) disclosure.style.visibility = Visibility.Hidden;
                var name = Action(row, item.Name, true);
                name.authoredText = IsAuthoredTrackName(item.Track);
                name.AddToClassList("outliner-name");
                if (item.CameraSlot > 0)
                {
                    name.name = item.CameraSlot == AccessoryPose.OutputSlot ? "outliner-camera-output" :
                        "outliner-camera-" + "ABC"[item.CameraSlot - 1];
                    name.RegisterCallback<ClickEvent>(e => {
                        if (CanEditCuts) SelectOutlinerItem(item, e.ctrlKey, e.shiftKey);
                    });
                }
                else if (item.Track == null) name.clicked += () => {
                    if (!outlinerExpanded.Add(item)) outlinerExpanded.Remove(item);
                    DrawOutlinerRows(); RefreshOutliner();
                };
                else name.RegisterCallback<ClickEvent>(e => SelectOutlinerItem(item, e.ctrlKey, e.shiftKey));
                bool? shown = SceneVisibility(item.Track);
                var visibility = !shown.HasValue ? null : Action(row, shown.Value ? "●" : "○", true, () => {
                    if (importing || exporting || modal != null || KeysCaptured()) return;
                    SetSceneVisibility(new[] { item.Track }, SceneVisibility(item.Track) == false);
                });
                if (visibility != null) {
                    visibility.AddToClassList("outliner-disclosure");
                    visibility.tooltip = item.Owner != null && item.Track != item.Owner.modelSwitch ? "ボーンマーカーの表示" : "表示を切り替え";
                }
                outlinerRows.Add((item, name, visibility));
                if (open) foreach (var child in children) Draw(child, depth + 1);
            }
            if (search) foreach (var item in outlinerRoots) Match(item, false);
            foreach (var item in outlinerRoots) Draw(item, 0);
            if (outlinerRows.Count == 0) outlinerScroll.Add(new Label("一致する項目なし"));
            foreach (var row in outlinerRows)
                row.name.EnableInClassList("active-tool", row.item.Track != null && selectedRows.Contains(row.item.Track));
        }

        bool IsAuthoredTrackName(MotionTrack track) =>
            track != null && (IsLyricTimelineTrack(track) || track is MotionTrack<AccessoryPose> || actor.modelTracks.Contains(track) ||
                drawOrder.Any(owner => owner.modelTracks.Contains(track) || owner.modelSwitch == track) ||
                additionalLights.Any(light => light.Track == track));

        static IEnumerable<OutlinerItem> AllOutlinerItems(OutlinerItem item) =>
            item.Children.SelectMany(AllOutlinerItems).Prepend(item);

        void NavigateSelection(KeyDownEvent e, KeyCode direction)
        {
            string area = CurrentKeyArea(e.target);
            if (area == "タイムライン")
            {
                if (direction != KeyCode.UpArrow && direction != KeyCode.DownArrow) return;
                bool next = direction == KeyCode.DownArrow;
                if (ribbonProfile) StepRibbonRow(next);
                else if (TrackRowCount > 0)
                {
                    int row = TrackRowIndex(selectedTrack) + (next ? 1 : -1);
                    SelectTrack(TrackAtRow(Mathf.Clamp(row, 0, TrackRowCount - 1)));
                }
                return;
            }
            if (area != "ビューポート" && area != "アウトライナー" || selectedTrack == null || KeysCaptured()) return;
            RefreshOutliner(true);
            var nodes = outlinerRoots.SelectMany(AllOutlinerItems).ToArray();
            var item = nodes.FirstOrDefault(n => n.Track == selectedTrack);
            if (item == null) return;
            var parent = nodes.FirstOrDefault(n => n.Children.Contains(item));
            var siblings = parent?.Children ?? outlinerRoots;
            int index = siblings.IndexOf(item);
            var target = direction switch {
                KeyCode.UpArrow => parent,
                KeyCode.DownArrow => item.Children.FirstOrDefault(),
                KeyCode.LeftArrow => siblings.ElementAtOrDefault(index - 1),
                _ => siblings.ElementAtOrDefault(index + 1)
            };
            if (target?.Track != null) SelectOutlinerItem(target, false, false);
        }

        void SelectOutlinerItem(OutlinerItem item, bool toggle, bool extend)
        {
            if (importing || exporting || KeysCaptured() || modal != null) return;
            bool parentPair = selectedTrack is MotionTrack<AccessoryPose> && (item.Track is MotionTrack<BonePose> || item.CameraSlot > 0);
            if (item.CameraSlot > 0 && parentPair && (toggle || extend) && item.Track == null)
            {
                SetShotRig(true);
                item.Track = item.CameraSlot == AccessoryPose.OutputSlot ? shotTrack : CameraAtIndex(item.CameraSlot - 1);
            }
            if (item.CameraSlot > 0 && (item.Track == null || !toggle && !extend))
            {
                selectedCut = -1;
                if (item.CameraSlot == AccessoryPose.OutputSlot)
                {
                    if (modelMode) ChangeMode(false);
                    SelectTrack(shotTrack ?? (MotionTrack)OutputCamera);
                    ShowOutputCamera();
                }
                else SelectCameraAttributes(item.CameraSlot - 1, false);
                outlinerAnchor = selectedTrack;
                return;
            }
            var current = new HashSet<MotionTrack>(toggle || extend ? selectedRows : Enumerable.Empty<MotionTrack>());
            var flat = outlinerRows.Select(row => row.item).Where(row => row.Track != null).ToList();
            int anchor = flat.FindIndex(row => row.Track == outlinerAnchor);
            if (extend && anchor >= 0 && !parentPair)
            {
                int at = flat.IndexOf(item);
                for (int i = Math.Min(anchor, at); i <= Math.Max(anchor, at); i++) current.Add(flat[i].Track);
            }
            else if (!current.Add(item.Track) && toggle) current.Remove(item.Track);
            if (!extend) outlinerAnchor = item.Track;
            var lead = current.Contains(item.Track) ? item : flat.LastOrDefault(row => current.Contains(row.Track)) ??
                outlinerRoots.SelectMany(AllOutlinerItems).LastOrDefault(row => current.Contains(row.Track));
            if (lead != null)
            {
                if (lead.Owner != null && (!modelMode || actor != lead.Owner)) ChooseMode(lead.Owner.label);
                else if (lead.Owner == null && modelMode) ChangeMode(false);
                if (!toggle && !extend && lead.Owner != null && lead.Track != lead.Owner.modelSwitch &&
                    poseTrackFilter != PoseTrackFilter.All && poseTrackFilter != lead.Part)
                    SetPoseTrackFilter(lead.Part, false);
            }
            if (!toggle && !extend && lead?.Owner != null && lead.Track == lead.Owner.modelSwitch &&
                outlinerExpanded.Add(lead)) DrawOutlinerRows();
            SelectTrack(lead?.Track);
            selectedRows.UnionWith(current);
            if (modelMode) boneSelection.AddRange(actor.bones.Where(b => current.Contains(b.Track)));
            if (lead?.Owner != null && lead.Track == lead.Owner.modelSwitch) ShowModelProperties();
            else if (lead != null) SelectInspector(lead.Owner != null && lead.Track is MotionTrack<float>
                ? InspectorTab.Expressions : InspectorTab.Channels);
            RefreshKeyButtons(); RefreshTimelineLabels(); RedrawOverlay();
        }
    }
}
