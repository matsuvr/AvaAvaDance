using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using AvaAvaDance.Bindings;

namespace AvaAvaDance
{
    public sealed partial class DanceApp
    {
        const int DistanceChannel = 6, ScaleChannel = 7;
        readonly HashSet<int> channelSelection = new();
        MotionTrack channelOwner;
        WorkspaceNode channelStatus;
        int channelAnchor = -1;
        float[] copiedChannelValues = Array.Empty<float>();

        static bool HasNumericChannels(MotionTrack track) => track is MotionTrack<BonePose> ||
            track is MotionTrack<CameraPose> || track is MotionTrack<AccessoryPose>;

        bool ChannelIsEditable(MotionTrack track, int axis) =>
            HasNumericChannels(track) && (axis < 6 && CanRegisterAt(track, frame) ||
            track.Target == null && (axis == DistanceChannel && track is MotionTrack<CameraPose> ||
                axis == ScaleChannel && track is MotionTrack<AccessoryPose>));

        static bool CanRegisterAt(MotionTrack track, int at)
        {
            if (track == null || track.Target?.muted == true || !track.LocalTime(at, out _)) return false;
            var layer = track.Target;
            if (layer == null || layer.clips.Count == 0) return true;
            var clip = layer.clips.Find(c => c.id == track.ActiveClip);
            return clip != null && layer.Map(clip, at, out _, out float weight) && weight > .000001f;
        }

        float ChannelValue(object pose, int axis) => pose switch {
            BonePose bone => axis < 3 ? bone.Position[axis] / BonePositionUnit : SignedAngles(bone.Rotation)[axis - 3],
            CameraPose cam => axis < 3 ? cam.Center[axis] : axis < 6 ? cam.Angles[axis - 3] : cam.Distance,
            AccessoryPose prop => axis < 3 ? prop.Position[axis] : axis < 6 ? prop.Rotation[axis - 3] : prop.Scale,
            _ => 0
        };

        object MergeChannels(object pose, object values, IEnumerable<int> axes)
        {
            var rotation = pose is BonePose bone ? SignedAngles(bone.Rotation) : Vector3.zero;
            bool rotateBone = false;
            foreach (int axis in axes)
            {
                float value = values is float number ? number : ChannelValue(values, axis);
                switch (pose)
                {
                    case BonePose b:
                        if (axis < 3) b.Position[axis] = value * BonePositionUnit;
                        else { rotation[axis - 3] = value; rotateBone = true; }
                        pose = b;
                        break;
                    case CameraPose c:
                        if (axis < 3) c.Center[axis] = value;
                        else if (axis < 6) c.Angles[axis - 3] = value;
                        else c.Distance = value;
                        pose = c;
                        break;
                    case AccessoryPose a:
                        if (axis < 3) a.Position[axis] = value;
                        else if (axis < 6) a.Rotation[axis - 3] = value;
                        else a.Scale = value;
                        pose = a;
                        break;
                }
            }
            if (rotateBone && pose is BonePose updated) { updated.Rotation = Quaternion.Euler(rotation); return updated; }
            return pose;
        }

        void BindChannelField(FloatField field, int axis)
        {
            field.RegisterValueChangedCallback(e => {
                var track = selectedTrack;
                if (!float.IsFinite(e.newValue) || !CanEditChannels || !ChannelIsEditable(track, axis))
                { SyncControls(); return; }
                float value = Mathf.Clamp(e.newValue, axis == ScaleChannel ? 0 : -100000, 100000);
                if (track is MotionTrack<BonePose>)
                {
                    BeginDraftGesture();
                    EditTransform(axis, value);
                    FinishDraftGesture();
                }
                else {
                    SetChannelValues(track, MergeChannels(track.CurrentValue, value, new[] { axis }), true);
                }
            });
            field.RegisterCallback<PointerDownEvent>(e => {
                if (e.button != 0) return;
                SelectChannel(axis, e.shiftKey, e.ctrlKey);
                if (e.ctrlKey || e.shiftKey)
                {
                    e.StopImmediatePropagation(); e.PreventDefault();
                }
            }, TrickleDown.TrickleDown);
        }

        void SelectChannel(int axis, bool extend = false, bool toggle = false)
        {
            if (axis < 0 || !CanEditChannels || !ChannelIsEditable(selectedTrack, axis)) return;
            if (extend && channelAnchor >= 0)
            {
                for (int i = Math.Min(channelAnchor, axis); i <= Math.Max(channelAnchor, axis); i++)
                    if (ChannelIsEditable(selectedTrack, i)) channelSelection.Add(i);
            }
            else
            {
                if (!toggle) channelSelection.Clear();
                if (!channelSelection.Add(axis)) channelSelection.Remove(axis);
                channelAnchor = axis;
            }
            SyncChannelSelection();
        }

        bool CanEditChannels => !playing && !importing && !exporting && modal == null && importDialog == null && !KeysCaptured();

        void SetChannelValues(MotionTrack track, object pose, bool key)
        {
            if (!ValidPose(pose))
            {
                status.text = pose is AccessoryPose { ScreenSpace: true }
                    ? "画面座標の Z は 0 より大きい値を指定してください。" : "入力値が範囲外です。";
                SyncChannelBox();
                return;
            }
            if (track is MotionTrack<CameraPose>) navigationView = null;
            SetDraftValues(new Dictionary<MotionTrack, object> { [track] = pose }, key);
        }

        int ContextChannel(WorkspaceNode element)
        {
            var field = element as FloatField ?? element.GetFirstAncestorOfType<FloatField>();
            return field == null ? -1 : Array.IndexOf(transformFields, field);
        }

        void AddChannelContext(DesktopContext ctx, int axis)
        {
            StopPlayback();
            var track = selectedTrack;
            if (!ChannelIsEditable(track, axis)) return;
            int[] editable = Enumerable.Range(0, transformFields.Length).Where(i => ChannelIsEditable(track, i)).ToArray();
            int[] highlighted = channelSelection.OrderBy(i => i).ToArray();
            int[] axes = highlighted.Contains(axis) ? highlighted.Intersect(editable).ToArray() : new[] { axis };
            GuardSceneTracks(ctx, new[] { track });
            ctx.Guard(() => selectedTrack == track && channelSelection.SetEquals(highlighted));

            void SelectAxes(int[] selection)
            {
                channelSelection.Clear();
                channelSelection.UnionWith(selection);
                channelAnchor = axis;
                SyncChannelSelection();
            }
            void Item(string ja, string en, Action run, bool enabled = true) =>
                ctx.Item(SceneLabel(ja, en), () => { SelectAxes(axes); run(); }, enabled);
            void SetValues(object pose, bool key) => SetChannelValues(track, pose, key);
            Item("選択チャネルを登録", "Key selected channels", () => RegisterChannels(track, axes));
            Item("すべてのチャネルを登録", "Key all keyable channels", () => RegisterChannels(track, editable));
            ctx.Separator();
            Item("選択チャネルの値をコピー", "Copy selected channel values",
                () => copiedChannelValues = axes.Select(i => ChannelValue(track.CurrentValue, i)).ToArray());
            var copied = copiedChannelValues;
            object pasted = track.CurrentValue;
            bool canPaste = copied.Length == axes.Length || copied.Length == 1;
            if (canPaste)
                for (int i = 0; i < axes.Length; i++)
                    pasted = MergeChannels(pasted, copied[copied.Length == 1 ? 0 : i], new[] { axes[i] });
            Item("選択チャネルに値を貼り付け", "Paste channel values", () => SetValues(pasted, true), canPaste && ValidPose(pasted));
            Item("選択チャネルを評価値に戻す", "Revert selected channels to evaluated values",
                () => SetValues(MergeChannels(track.CurrentValue, track.SampleValue(frame), axes), false));
            object defaults = track is MotionTrack<CameraPose> ? (object)CameraPose.Initial :
                track is MotionTrack<BonePose> ? BonePose.Rest : AccessoryPose.Initial;
            if (track.CurrentValue is AccessoryPose { ScreenSpace: true })
                defaults = new AccessoryPose { Position = new Vector3(50, 50, CameraPose.Initial.Distance), Scale = 1 };
            Item("選択チャネルを初期値に戻す", "Reset selected channels to defaults",
                () => SetValues(MergeChannels(track.CurrentValue, defaults, axes), true));
            ctx.Group(SceneLabel("チャネル選択", "Select channels"), () => {
                Item("移動 XYZ", "Translate XYZ", () => SelectAxes(editable.Where(i => i < 3).ToArray()));
                Item("回転 XYZ", "Rotate XYZ", () => SelectAxes(editable.Where(i => i >= 3 && i < 6).ToArray()));
                Item("すべて", "All keyable", () => SelectAxes(editable));
            });
            AddSceneKeyRemoval(ctx, new[] { track });
            Item("補間カーブを表示", "Show interpolation curves", () => {
                SelectInspector(InspectorTab.Curve);
                if (axis <= DistanceChannel && (track is MotionTrack<CameraPose> || track is MotionTrack<BonePose>))
                    curveChannel.index = Mathf.Clamp(axis < 3 ? axis : axis < 6 ? 3 : 4, 0, curveChannel.choices.Count - 1);
            }, track is MotionTrack<CameraPose> || track is MotionTrack<BonePose>);
        }

        void RegisterChannels(MotionTrack track, int[] axes)
        {
            if (!CanEditChannels || selectedTrack != track || axes.Any(i => !ChannelIsEditable(track, i))) return;
            CommitKeys(ChannelEdits(track, axes));
        }

        void RegisterTransformChannels(params int[] axes)
        {
            if (!CanEditChannels) return;
            var tracks = SelectedRegistrationTracks().Where(t => axes.All(axis => ChannelIsEditable(t, axis))).ToArray();
            if (tracks.Length > 0) CommitKeys(tracks.SelectMany(t => ChannelEdits(t, axes)));
        }

        IEnumerable<KeyChange> ChannelEdits(MotionTrack track, int[] axes)
        {
            object draft = track.CurrentValue;
            object sample = track.SampleValue(frame);
            var desired = MergeChannels(sample, draft, axes);
            return RegistrationEditsForDraft(track, desired).Select(change => {
                if (change.Frame == frame && change.Layer == null ||
                    change.Layer != null && track.LocalTime(frame, out int local) && change.Frame == local)
                {
                    change.PreviousDraft = draft;
                    change.PreserveChannels = axes;
                }
                return change;
            });
        }

        void SyncChannelSelection()
        {
            for (int i = 0; i < transformFields.Length; i++)
                transformFields[i].EnableInClassList("channel-selected", channelSelection.Contains(i));
        }

        static string KeyDestination(MotionTrack track)
        {
            var layer = track.Target;
            if (layer == null) return "Base Animation";
            int index = layer.clips.FindIndex(c => c.id == track.ActiveClip);
            return index < 0 ? layer.name : $"{layer.name} / Clip {index + 1} [{layer.clips[index].RangeLabel}]";
        }

        void SyncRegistrationSummary()
        {
            if (keyDestination == null) return;
            var track = selectedTrack;
            keyDestination.EnableInClassList("hidden", track == null);
            keyState.parent.EnableInClassList("hidden", track == null);
            if (track == null)
            {
                transportRegisterButton?.EnableInClassList("pending-key", false);
                SyncEasyPoseHud(null, false, false);
                return;
            }
            bool HasKey(MotionTrack t) => t.LocalTime(frame, out int local) && t.EditKey(local) != null &&
                (t.Target != null || t.EnabledKey(local));
            string destination = KeyDestination(track);
            string state = !CanRegisterAt(track, frame) ? "編集不可（現在の登録先）" :
                track.HasDraft(frame) ? "未登録の変更" : HasKey(track) ? "登録済み" : "未登録";
            keyDestination.text = "登録先　" + destination;
            if (RegistersSelectedSet)
            {
                var tracks = SelectedRegistrationTracks().ToArray();
                if (tracks.Length > 1)
                {
                    keyDestination.text = tracks.All(t => KeyDestination(t) == destination)
                        ? $"登録先　{destination} ({tracks.Length})" : $"複数の登録先 ({tracks.Length})";
                    if (tracks.Any(t => !CanRegisterAt(t, frame))) state = "一部は登録不可";
                    else if (tracks.Any(t => t.HasDraft(frame))) state = "未登録の変更";
                    else {
                        int registered = tracks.Count(HasKey);
                        state = registered == 0 ? "未登録" : registered == tracks.Length ? "登録済み" : "一部は登録済み";
                    }
                }
            }
            bool pending = state == "未登録の変更";
            keyDestination.tooltip = keyDestination.text;
            keyState.text = state;
            keyState.EnableInClassList("pending-key", pending);
            keyMode.text = autoKey ? "オートキー ON" : "オートキー OFF";
            transportRegisterButton?.EnableInClassList("pending-key", pending);
            SyncEasyPoseHud(track, pending, state == "登録済み");
        }

        void SyncEasyPoseHud(MotionTrack track, bool pending, bool registered)
        {
            if (easyPoseHud == null) return;
            bool show = EasyWorkspace && (actor.avatar != null || drawOrder.Count > 0);
            easyPoseHud.EnableInClassList("hidden", !show);
            if (!show) return;
            easyPoseHud.EnableInClassList("pending-key", pending);
            if (track == null)
            {
                easyPoseTarget.text = "";
                easyPoseHint.text = "ボーンまたは IK ハンドルを選んでポーズを作成";
                return;
            }
            easyPoseTarget.text = DisplayName(track);
            easyPoseHint.text = pending
                ? "未登録の変更あり → S または「登録」でキー登録"
                : registered
                    ? "登録済み → 時間を進めて次のポーズへ（再生: Alt+V）"
                    : "ドラッグまたは W 移動 / E 回転でポーズ作成";
        }

        void SyncChannelBox()
        {
            SyncRegistrationSummary();
            var track = selectedTrack;
            if (track != channelOwner)
            {
                channelOwner = track; channelSelection.Clear(); channelAnchor = -1;
                SyncChannelSelection();
            }
            else if (channelSelection.RemoveWhere(axis => !ChannelIsEditable(track, axis)) != 0)
            {
                if (!channelSelection.Contains(channelAnchor)) channelAnchor = -1;
                SyncChannelSelection();
            }
            bool numeric = HasNumericChannels(track);
            bool hasKey = numeric && track.LocalTime(frame, out int local) && track.EditKey(local) != null &&
                (track.Target != null || track.EnabledKey(local));
            var value = numeric ? track.CurrentValue : null;
            var sampled = numeric ? track.SampleValue(frame) : null;
            for (int i = 0; i < transformFields.Length; i++)
            {
                var field = transformFields[i];
                bool visible = numeric && (i < 6 || i == DistanceChannel && track is MotionTrack<CameraPose> ||
                    i == ScaleChannel && track is MotionTrack<AccessoryPose>);
                field.EnableInClassList("hidden", !visible);
                if (!visible) continue;
                bool editable = ChannelIsEditable(track, i);
                float current = ChannelValue(value, i), saved = ChannelValue(sampled, i);
                float difference = i >= 3 && i < 6 ? Mathf.DeltaAngle(saved, current) : saved - current;
                bool changed = Mathf.Abs(difference) > .00001f;
                field.EnableInClassList("channel-draft", editable && changed);
                field.EnableInClassList("channel-key", editable && !changed && hasKey);
                field.EnableInClassList("channel-locked", !editable);
                field.tooltip = !editable ? "編集不可（現在の登録先）" : changed ? "未登録の変更" :
                    hasKey ? "現在フレームに登録済み" : "補間値（現在フレームにキーなし）";
                field.SetEnabled(editable);
                field.SetValueWithoutNotify(current);
            }
            channelStatus.EnableInClassList("hidden", !numeric);
        }
    }
}
