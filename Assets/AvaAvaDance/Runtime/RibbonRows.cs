using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace AvaAvaDance
{
    public sealed partial class DanceApp
    {
        sealed class RibbonRow
        {
            public string label,group;
            public MotionTrack track;
            public MotionLayer layer;
            public MotionTrack[] members;
            public bool layerGroup;
            public bool HasKey(int at)
            {
                if(members!=null)return layerGroup ? members.Any(t=>HasLayerKey(t.GroupedLayer,at)) : members.Any(t=>t.KeyAt(at)!=null);
                if(layer==null)return track.KeyAt(at)!=null;
                return HasLayerKey(layer,at);
            }
            static bool HasLayerKey(MotionLayer layer,int at)
            {
                if(layer.clips.Count==0)return layer.At(at).HasValue;
                return layer.clips.Any(c=>layer.Map(c,at,out var local,out _) && Math.Abs(local-Mathf.Round(local))<.01f && layer.Source(c.source).At(Mathf.RoundToInt(local)).HasValue);
            }
        }
        readonly List<RibbonRow> ribbonRows=new List<RibbonRow>();
        bool ribbonHasLayerGroups;
        bool animatedRowsOnly;
        void ToggleAnimatedRows()
        {
            animatedRowsOnly = !animatedRowsOnly;
            firstRow = 0;
            easyAnimatedRowsButton?.EnableInClassList("active-tool", animatedRowsOnly);
            RefreshFilteredRows();
            floatingTime?.ScrollTo(floatingTime.First, 0);
        }

        IEnumerable<MotionTrack> DisplayedKeyTracks()
        {
            var included = new HashSet<MotionTrack>();
            foreach (var row in ribbonRows)
            {
                if (row.members != null)
                {
                    foreach (var member in row.members)
                        if (member.Target == (row.layerGroup ? member.GroupedLayer : null) && included.Add(member)) yield return member;
                }
                else if (row.track.Target == row.layer && included.Add(row.track)) yield return row.track;
            }
        }

        void RefreshFilteredRows()
        {
            RefreshTimelineLabels();
            if (!ribbonProfile || !rangeSelected) return;
            var visible = DisplayedKeyTracks().ToHashSet();
            selectedKeys.RemoveWhere(key => !visible.Contains(key.track));
            RefreshKeyButtons();
        }
        enum PoseTrackFilter { MainBones, Fingers, Expressions, All }
        static readonly string[] PoseFilterLabels = { "主要ボーン", "手指", "表情", "すべて" };
        PoseTrackFilter poseTrackFilter;

        static Dictionary<MotionTrack, (PoseTrackFilter part, string family)> PoseTracks(Actor owner)
        {
            var parts = new Dictionary<MotionTrack, (PoseTrackFilter, string)>();
            var joints = new Dictionary<Transform, HumanBodyBones>();
            if (owner.humanBones != null)
                foreach (var role in owner.humanBones)
                    if (role.Value != null) joints.TryAdd(role.Value, role.Key);
            foreach (var bone in owner.bones)
            {
                if (bone.Joint != null && joints.TryGetValue(bone.Joint, out var role))
                {
                    string name = role.ToString();
                    if (name.Contains("Proximal") || name.Contains("Intermediate") || name.Contains("Distal"))
                        parts[bone.Track] = (PoseTrackFilter.Fingers, "指");
                    else
                    {
                        string family = name.Contains("Arm") || name.Contains("Hand") || name.Contains("Shoulder") ? "腕" :
                            name.Contains("Leg") || name.Contains("Foot") || name.Contains("Toes") ? "足" :
                            name.Contains("Head") || name.Contains("Eye") || name.Contains("Jaw") ? "顔" :
                            role == HumanBodyBones.Hips ? null : "体（上）";
                        parts[bone.Track] = (PoseTrackFilter.MainBones, family);
                    }
                }
                else if (joints.Count == 0 || owner.logicalControls.Contains(bone.Track))
                    parts[bone.Track] = (PoseTrackFilter.MainBones, null);
            }
            foreach (var chain in owner.ikChains) parts[chain.Handle.Track] = (PoseTrackFilter.MainBones, "IK");
            foreach (var track in owner.modelTracks.OfType<MotionTrack<float>>()) parts[track] = (PoseTrackFilter.Expressions, "表情");
            if (owner.modelSwitch != null) parts[owner.modelSwitch] = (PoseTrackFilter.MainBones, null);
            return parts;
        }
        void BuildRibbonRows()
        {
            ribbonRows.Clear();
            void Track(MotionTrack t,MotionLayer grouped=null)
            {
                ribbonRows.Add(new RibbonRow{track=t,layer=grouped,label=(grouped==null?"":"  ")+DisplayName(t)});
                if(grouped!=null && selectedTrack==t && t.Target==null)
                    ribbonRows.Add(new RibbonRow{track=t,label="    ベース"});
                foreach(var l in t.Layers)
                    if(l!=grouped)ribbonRows.Add(new RibbonRow{track=t,layer=l,label=(grouped==null?"  ":"    ")+l.name});
            }
            var parts = modelMode ? PoseTracks(actor) : null;
            var visible = MotionRows.Where(t => parts == null || poseTrackFilter == PoseTrackFilter.All ||
                parts.TryGetValue(t, out var part) && part.part == poseTrackFilter);
            bool showComposition = !modelMode || poseTrackFilter is PoseTrackFilter.All or PoseTrackFilter.MainBones;
            if (animatedRowsOnly)
            {
                ribbonHasLayerGroups = false;
                foreach (var track in showComposition ? visible.Concat(compositionTracks) : visible)
                {
                    if (track.Frames.Count > (track.ProtectFirstKey ? 1 : 0))
                        ribbonRows.Add(new RibbonRow { track = track, label = DisplayName(track) });
                    foreach (var layer in track.Layers)
                        if (layer.keys.Count > 0 || layer.clips.Count > 0)
                            ribbonRows.Add(new RibbonRow { track = track, layer = layer, label = DisplayName(track) + " / " + layer.name });
                }
                return;
            }
            var tracks = visible.Select(t => (track: t, layer: t.GroupedLayer)).ToArray();
            var groups=tracks.Where(t=>t.layer!=null).GroupBy(t=>t.layer.groupId).OrderBy(g=>g.Key,StringComparer.Ordinal).ToArray();
            ribbonHasLayerGroups=groups.Length>0;
            foreach(var group in groups)
            {
                string name=group.First().layer.group;
                bool open=WorkspacePreferences.GetInt(RibbonGroupPreference(group.Key))==1;
                ribbonRows.Add(new RibbonRow{group=group.Key,label=(open?"− ":"+ ")+name,
                    layerGroup=true,members=group.Select(t=>t.track).ToArray()});
                if(open)foreach(var entry in group)Track(entry.track,entry.layer);
            }
            foreach(var family in tracks.Where(t=>t.layer==null).Select(t=>t.track).GroupBy(t=>
                parts != null && parts.TryGetValue(t, out var part) && poseTrackFilter != PoseTrackFilter.Expressions &&
                poseTrackFilter != PoseTrackFilter.Fingers ? part.family : null))
            {
                if(family.Key==null){foreach(var t in family)Track(t);continue;}
                bool open=WorkspacePreferences.GetInt(RibbonGroupPreference(family.Key))==1;
                ribbonRows.Add(new RibbonRow{group=family.Key,label=(open?"− ":"+ ")+family.Key,members=family.ToArray()});
                if(open)foreach(var t in family)Track(t);
            }
            if (!showComposition) return;
            foreach (var group in compositionTracks.GroupBy(t => IsFinishTimelineTrack(t) ? "撮影の仕上げ" : "リリック"))
            {
                if (EasyWorkspace && !group.Any(t => t.LastFrame > 0)) continue;
                bool open = WorkspacePreferences.GetInt(RibbonGroupPreference(group.Key)) == 1;
                ribbonRows.Add(new RibbonRow { group = group.Key, label = (open ? "− " : "+ ") + group.Key, members = group.ToArray() });
                if (open) foreach (var track in group) Track(track);
            }
        }
        int TimelineRows => ribbonProfile?ribbonRows.Count:TrackRowCount;
        string selectedRibbonGroup;

        void StepRibbonRow(bool forward)
        {
            if (ribbonRows.Count == 0) return;
            int index = selectedRibbonGroup == null ? -1 : ribbonRows.FindIndex(row => row.group == selectedRibbonGroup);
            if (index < 0 && selectedTrack != null)
                index = ribbonRows.FindIndex(row => row.track == selectedTrack && row.layer == selectedTrack.Target);
            if (index < 0 && selectedTrack != null)
                index = ribbonRows.FindIndex(row => row.members?.Contains(selectedTrack) == true);
            index = Mathf.Clamp(index + (forward ? 1 : -1), 0, ribbonRows.Count - 1);
            var row = ribbonRows[index];
            if (row.members != null) ChooseGroup(row, true, frame, false, false);
            else
            {
                if (SetRibbonLayer(row.track, row.layer, true, frame)) ChangeLayerContext();
                SelectTrack(row.track);
            }
            if (index < firstRow || index >= firstRow + VisibleRows)
            {
                firstRow = Mathf.Clamp(index, 0, MaxFirstRow());
                RefreshTimelineLabels();
            }
        }

        static string RibbonGroupPreference(string group) => "Ribbon.Group."+group;
        void ChooseGroup(RibbonRow line,bool label,int at,bool toggle,bool allowExpansion = true)
        {
            if(label && allowExpansion && (toggle || line.layerGroup))
            {
                string key=RibbonGroupPreference(line.group);
                WorkspacePreferences.SetInt(key,WorkspacePreferences.GetInt(key)==0?1:0);
                if(line.layerGroup){RefreshTimelineLabels();return;}
            }
            var lead=line.members.FirstOrDefault();
            if(lead==null)return;
            bool changed = false;
            foreach (var track in line.members)
                changed |= SetRibbonLayer(track, line.layerGroup ? track.GroupedLayer : null, label, at);
            if (changed) ChangeLayerContext();
            SelectTrack(lead);selectedRows.UnionWith(line.members);
            selectedRibbonGroup = line.group;
            boneSelection.AddRange(actor.bones.Where(b=>selectedRows.Contains(b.Track)));
            if(!label)
            {
                rangeSelected=true;
                foreach (var track in line.members) SelectDocumentKeys(track, at, at);
            }
            RefreshTimelineLabels();RefreshKeyButtons();SyncCurve();RedrawOverlay();
        }
    }
}
