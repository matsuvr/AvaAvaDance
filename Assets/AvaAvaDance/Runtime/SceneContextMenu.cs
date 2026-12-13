using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using AvaAvaDance.Bindings;

namespace AvaAvaDance
{
    public sealed partial class DanceApp
    {
        string SceneLabel(string japanese, string english) => englishMenus ? english : japanese;

        static bool InScenePanel(WorkspaceNode panel, WorkspaceNode element) =>
            panel != null && (element == panel || panel.Contains(element));

        MotionTrack InspectorContextTrack(WorkspaceNode e)
        {
            if (InScenePanel(cameraPanel, e)) return EditingCamera;
            if (InScenePanel(lightPanel, e)) return EditingLight;
            if (InScenePanel(accessory, e)) return activeProp?.Track;
            if (InScenePanel(shadowPanel, e)) return shadowTrack;
            if (InScenePanel(bone, e)) return actor.selectedBone?.Track;
            foreach (var group in morphGroups)
                if (InScenePanel(group?.Control, e)) return group.Current;
            if (e == channelTarget || InScenePanel(channelStatus, e)) return selectedTrack;
            return null;
        }

        bool HasSceneFieldContext(WorkspaceNode e) => ContextChannel(e) >= 0 || FinishField(e) >= 0 || InspectorContextTrack(e) != null;

        void AddSceneContext(DesktopContext ctx)
        {
            var e = ctx.element;
            int channel = FinishField(e);
            if (channel >= 0) { AddFinishContext(ctx, channel); return; }
            int axis = ContextChannel(e);
            if (axis >= 0) { AddChannelContext(ctx, axis); return; }
            if (InScenePanel(outliner, e) && !InScenePanel(outlinerSearch, e))
            {
                StopPlayback();
                var item = outlinerRows.FirstOrDefault(row => InScenePanel(row.name.parent, e)).item;
                if (item?.Track != null) AddObjectContext(ctx, item.Track, item.Owner);
                if (item?.Track != null) AddObjectMaterialContext(ctx, item.Track);
                AddOutlinerTreeContext(ctx, item);
                if (item?.Track == null) AddCreateContext(ctx);
                return;
            }
            if (InScenePanel(viewport, e))
            {
                StopPlayback();
                var point = viewport.WorldToLocal(e.LocalToWorld(ctx.local));
                var track = PickSceneTrack(point, out var owner, out var hitPosition, out var surface);
                if (surface.renderer != null)
                    AddMaterialContext(ctx, surface.renderer, surface.index);
                if (track != null) AddObjectContext(ctx, track, owner);
                else
                {
                    ctx.Item(SceneLabel("選択を解除", "Deselect all"), () => SelectSceneTracks(null), selectedTrack != null);
                    AddCreateContext(ctx);
                }
                ctx.Group(SceneLabel("ビュー", "View"), () => {
                    ctx.Item(SceneLabel("クリック位置をビューの中心にする", "Center view on clicked point"),
                        () => FocusViewportPoint(point, hitPosition), previewCamera != null);
                    ctx.Item(SceneLabel("全体を表示", "Frame all"), () => FrameViewport(false));
                    ctx.Item(SceneLabel("選択対象を表示", "Frame selection"), () => FrameViewport(true), selectedRows.Count != 0);
                    ctx.Item(SceneLabel("アニメーションカメラ", "Look through animation camera"), ShowAnimatedCamera);
                    foreach (var view in new[] { ("正面", "Front", 0, 0), ("背面", "Back", 0, 180),
                        ("左面", "Left", 0, -90), ("右面", "Right", 0, 90), ("上面", "Top", 90, 0), ("下面", "Bottom", -90, 0) })
                        ctx.Item(SceneLabel(view.Item1, view.Item2), () => SetViewAngles(view.Item3, view.Item4));
                });
                ctx.Group(SceneLabel("表示", "Show"), () => {
                    foreach (var command in new[] { Command.Grid, Command.ToggleMarkers, Command.ToggleHandles,
                        Command.ToggleExtendedHandles, Command.Wireframe, Command.ShowBodies, Command.Fullscreen })
                        AddContextCommand(ctx, command);
                });
                return;
            }
            var target = InspectorContextTrack(e);
            if (target != null)
            {
                StopPlayback();
                ctx.Guard(() => InspectorContextTrack(e) == target);
                AddObjectContext(ctx, target, drawOrder.Find(a => a.modelTracks.Contains(target)), inspector: true);
            }
        }

        void AddCreateContext(DesktopContext ctx)
        {
            ctx.Group(SceneLabel("作成", "Create"), () => {
                AddContextCommand(ctx, Command.ImportModel);
                AddContextCommand(ctx, Command.ImportProp);
                AddContextCommand(ctx, Command.AddLight);
            });
        }

        void GuardSceneTracks(DesktopContext ctx, MotionTrack[] tracks)
        {
            var at = frame;
            var selected = selectedTrack;
            var rows = selectedRows.ToArray();
            var bones = boneSelection.ToArray();
            var catalog = sourceRevision;
            var states = tracks.Select(t => (t, t.Revision, t.ActiveLayer, t.ActiveClip, t.CurrentValue)).ToArray();
            ctx.Guard(() => CanEditChannels && !physicsBaking && frame == at && sourceRevision == catalog &&
                selectedTrack == selected && selectedRows.SetEquals(rows) && boneSelection.SequenceEqual(bones) &&
                states.All(s => s.t.Revision == s.Revision && s.t.ActiveLayer == s.ActiveLayer &&
                    s.t.ActiveClip == s.ActiveClip && Equals(s.t.CurrentValue, s.CurrentValue) &&
                    (sceneTracks.Contains(s.t) || drawOrder.Any(owner => owner.modelTracks.Contains(s.t)))));
        }

        void SelectSceneTracks(MotionTrack lead, IEnumerable<MotionTrack> others = null)
        {
            if (lead == null)
            {
                SelectTrack(null);
                return;
            }
            var owner = drawOrder.Find(a => a.modelTracks.Contains(lead));
            if (owner != null && (!modelMode || owner != actor)) ChooseMode(owner.label);
            else if (owner == null && modelMode) ChangeMode(false);
            SelectTrack(lead);
            outlinerAnchor = lead;
            if (others != null) selectedRows.UnionWith(others);
            if (modelMode) boneSelection.AddRange(actor.bones.Where(b => selectedRows.Contains(b.Track)));
            if (lead == owner?.modelSwitch) ShowModelProperties();
            RefreshKeyButtons(); RefreshTimelineLabels(); RedrawOverlay();
        }

        void AddObjectContext(DesktopContext ctx, MotionTrack clicked, Actor owner, bool inspector = false)
        {
            AddVrmConstraintsContext(ctx, owner);
            var selection = selectedRows.Concat(boneSelection.Select(b => (MotionTrack)b.Track)).Distinct().ToArray();
            var targets = !inspector && selection.Contains(clicked) ? selection : new[] { clicked };
            GuardSceneTracks(ctx, targets);
            void Target() => SelectSceneTracks(clicked, targets);
            ctx.Item(SceneLabel("選択", "Select") + "  " + (clicked == owner?.modelSwitch ? owner.label : clicked.Name),
                () => SelectSceneTracks(clicked));
            if (clicked is MotionTrack<BonePose> || clicked == owner?.modelSwitch || clicked is MotionTrack<AccessoryPose> || clicked is MotionTrack<CameraPose>)
                ctx.Item(SceneLabel("対象を画面に収める", "Frame target"), () => { Target(); FrameViewport(true); });
            ctx.Item(SceneLabel("アウトライナーで表示", "Reveal in Outliner"), () => { Target(); RevealOutlinerTrack(clicked); },
                clicked is not MotionTrack<float>);
            ctx.Item(SceneLabel("属性を表示", "Show attributes"), () => {
                Target(); SelectInspector(clicked is MotionTrack<float> ? InspectorTab.Expressions :
                    HasNumericChannels(clicked) || owner != null ? InspectorTab.Channels : InspectorTab.Scene);
            });
            ctx.Separator();
            ctx.Item(SceneLabel("現在フレームにキーを登録", "Set key at current frame"),
                () => { Target(); CommitKeys(targets.SelectMany(RegistrationEdits)); }, targets.All(t => CanRegisterAt(t, frame)));
            AddSceneKeyRemoval(ctx, targets);
            ctx.Item(SceneLabel("未登録の変更を戻す", "Revert to evaluated values"),
                () => { Target(); SetDraftValues(targets.ToDictionary(t => t, t => t.SampleValue(frame))); },
                targets.Any(t => t.HasDraft(frame)));
            if (clicked is MotionTrack<BonePose> pose)
            {
                ctx.Group(SceneLabel("ボーン", "Bone"), () => {
                    foreach (var tool in new[] { (BoneTool.Select, "選択ツール", "Select tool"), (BoneTool.Move, "移動ツール", "Move tool"),
                        (BoneTool.Rotate, "回転ツール", "Rotate tool") })
                        ctx.Item(SceneLabel(tool.Item2, tool.Item3), () => { Target(); SelectBoneTool(tool.Item1); }, true, boneTool == tool.Item1);
                    ctx.Item(SceneLabel("ローカル座標", "Local axes"), ToggleCoordinateSpace, true, localAxes);
                    ctx.Separator();
                    ctx.Item(SceneLabel("ポーズをコピー", "Copy pose"), () => { poseClipboard = pose.Current; SyncBoneControls(); });
                    var copied = poseClipboard;
                    var bones = targets.OfType<MotionTrack<BonePose>>().ToArray();
                    ctx.Item(SceneLabel("ポーズを貼り付け", "Paste pose"), () => {
                        Target(); SetDraftValues(bones.ToDictionary(t => (MotionTrack)t, _ => (object)copied.Value), true);
                    }, copied.HasValue);
                    ctx.Item(SceneLabel("レストポーズに戻す", "Reset to rest pose"), () => {
                        Target(); SetDraftValues(bones.ToDictionary(t => (MotionTrack)t, _ => (object)BonePose.Rest), true);
                    });
                    ctx.Item(SceneLabel("外部親を設定…", "Set external parent…"), () => { Target(); Execute(Command.ExternalParent); });
                });
            }
            bool? visible = SceneVisibility(clicked);
            if (visible.HasValue)
            {
                bool show = !visible.Value;
                bool markers = clicked is MotionTrack<BonePose>;
                var sameKind = targets.Where(t => (t is MotionTrack<BonePose>) == markers && SceneVisibility(t).HasValue).ToArray();
                ctx.Item(markers ? SceneLabel(show ? "マーカーを表示" : "マーカーを隠す", show ? "Show markers" : "Hide markers") :
                    SceneLabel(show ? "表示" : "非表示", show ? "Show" : "Hide"), () => SetSceneVisibility(sameKind, show));
            }
            if (clicked == owner?.modelSwitch)
            {
                ctx.Item(SceneLabel("モデルの位置・回転…", "Model position and rotation…"), () => { Target(); ShowModelPlacement(); });
                ctx.Item(SceneLabel("モデルを削除", "Delete model"), () => { Target(); RemoveCurrentAvatar(); });
            }
            if (clicked is MotionTrack<AccessoryPose>)
            {
                ctx.Item(SceneLabel("スケールツール", "Scale tool"), () => { Target(); SelectBoneTool(BoneTool.Scale); },
                    clicked.Target == null, boneTool == BoneTool.Scale);
                ctx.Item(SceneLabel("アクセサリを削除", "Delete accessory"), () => RemoveProp(props.Find(p => p.Track == clicked)));
            }
            if (additionalLights.Any(lamp => lamp.Track == clicked))
                ctx.Item(SceneLabel("照明を削除", "Delete light"), () => { Target(); RemoveSceneLight(); });
            if (clicked == owner?.modelSwitch || clicked is MotionTrack<AccessoryPose> || additionalLights.Any(l => l.Track == clicked))
                ctx.Item(SceneLabel("名前を変更…", "Rename…"), () => RenameSceneObjectDialog(clicked));
        }

        void AddSceneKeyRemoval(DesktopContext ctx, MotionTrack[] tracks)
        {
            var edits = new List<KeyChange>();
            foreach (var track in tracks)
                if (CanRegisterAt(track, frame) && track.LocalTime(frame, out int local) &&
                    (local != 0 || track.Target != null) && track.EditKey(local) != null)
                    edits.Add(new KeyChange { Track = track, Frame = local, Layer = track.ActiveLayer, DocumentFrame = frame });
            ctx.Item(SceneLabel("現在フレームのトラックキーを削除", "Delete track key at current frame"),
                () => CommitKeys(edits), edits.Count > 0);
        }

        bool? SceneVisibility(MotionTrack track) => track?.CurrentValue switch {
            BonePose => !hiddenBoneMarkers.Contains(track),
            SwitchPose model => !model.Hidden,
            AccessoryPose prop => !prop.Hidden,
            LightPose lamp => lamp.Direction.sqrMagnitude >= .000001f,
            _ => null
        };

        void SetSceneVisibility(IEnumerable<MotionTrack> tracks, bool show)
        {
            var values = new Dictionary<MotionTrack, object>();
            foreach (var track in tracks)
            {
                if (SceneVisibility(track) == show) continue;
                switch (track.CurrentValue)
                {
                    case BonePose _:
                        if (show) hiddenBoneMarkers.Remove(track); else hiddenBoneMarkers.Add(track);
                        break;
                    case SwitchPose model: model.Hidden = !show; values.Add(track, model); break;
                    case AccessoryPose prop: prop.Hidden = !show; values.Add(track, prop); break;
                    case LightPose lamp:
                        lamp.Direction = show ? ((LightPose)track.SampleValue(frame)).Direction : Vector3.zero;
                        if (show && lamp.Direction.sqrMagnitude < .000001f) lamp.Direction = LightPose.Initial.Direction;
                        values.Add(track, lamp);
                        break;
                }
            }
            if (values.Count > 0) SetDraftValues(values, true);
            RefreshOutliner(); RedrawOverlay();
        }

        void AddOutlinerTreeContext(DesktopContext ctx, OutlinerItem item)
        {
            var nodes = (item == null ? outlinerRoots.SelectMany(AllOutlinerItems) : AllOutlinerItems(item)).ToArray();
            if (item != null)
            {
                var parent = outlinerRoots.SelectMany(AllOutlinerItems).FirstOrDefault(n => n.Children.Contains(item));
                var children = item.Children.Where(n => n.Track != null).Select(n => n.Track).ToArray();
                ctx.Item(SceneLabel("親を選択", "Select parent"), () => SelectSceneTracks(parent.Track), parent?.Track != null);
                ctx.Item(SceneLabel("子を選択", "Select children"), () => SelectSceneTracks(children[0], children), children.Length > 0);
            }
            if (nodes.Length == 0 || item != null && item.Children.Count == 0) return;
            var descendants = nodes.Where(n => n.Track != null).Select(n => n.Track).ToArray();
            ctx.Item(SceneLabel("階層を選択", "Select hierarchy"), () => SelectSceneTracks(descendants.First(), descendants), descendants.Length > 0);
            ctx.Item(SceneLabel("階層をすべて展開", "Expand hierarchy"), () => {
                outlinerExpanded.UnionWith(nodes.Where(n => n.Children.Count != 0)); DrawOutlinerRows();
            }, string.IsNullOrWhiteSpace(outlinerSearch.value));
            ctx.Item(SceneLabel("階層を折りたたむ", "Collapse hierarchy"), () => {
                outlinerExpanded.ExceptWith(nodes); DrawOutlinerRows();
            }, string.IsNullOrWhiteSpace(outlinerSearch.value));
        }

        void RevealOutlinerTrack(MotionTrack track)
        {
            if (!outlinerOpen) ShowOutliner();
            outlinerSearch.value = "";
            RefreshOutliner();
            bool Reveal(OutlinerItem item)
            {
                if (item.Track == track) return true;
                if (!item.Children.Any(Reveal)) return false;
                outlinerExpanded.Add(item);
                return true;
            }
            if (!outlinerRoots.Any(Reveal)) return;
            var found = outlinerRoots.SelectMany(AllOutlinerItems).First(i => i.Track == track);
            if (found.Owner != null && found.Track != found.Owner.modelSwitch &&
                poseTrackFilter != PoseTrackFilter.All && found.Part != poseTrackFilter)
                SetPoseTrackFilter(found.Part, false);
            DrawOutlinerRows();
            var row = outlinerRows.First(r => r.item.Track == track).name;
            outlinerScroll.schedule.Execute(() => { if (outlinerScroll.Contains(row)) outlinerScroll.ScrollTo(row); });
        }
    }
}
