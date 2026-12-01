using System;
using System.Linq;
using AvaAvaDance.Bindings;

namespace AvaAvaDance
{
    public sealed partial class DanceApp
    {
        string SceneObjectName(MotionTrack track) =>
            drawOrder.Find(a => a.modelSwitch == track)?.label ?? track.Name;

        bool SceneNameInUse(MotionTrack track, string name)
        {
            if (track is MotionTrack<SwitchPose>)
                return name == SceneModeName || drawOrder.Any(a => a.modelSwitch != track && a.label == name);
            // An inactive light can return through Undo and needs its name on restore.
            return sceneTracks.Any(t => t != track && t.Name == name) ||
                retainedLights.Any(l => l.Track != track && l.Track.Name == name);
        }

        void SetSceneObjectName(MotionTrack track, string name)
        {
            var owner = drawOrder.Find(a => a.modelSwitch == track);
            var lamp = additionalLights.Find(l => l.Track == track);
            var prop = props.Find(p => p.Track == track);
            if (owner == null && lamp == null && prop == null) return;
            // A model or accessory may have been imported with the old name since the edit.
            string unique = name;
            for (int i = 2; SceneNameInUse(track, unique); i++)
            {
                string suffix = " (" + i + ")";
                unique = name.Substring(0, Math.Min(name.Length, 80 - suffix.Length)) + suffix;
            }
            if (owner != null)
            {
                owner.label = unique;
                RefreshModeChoices();
                RefreshPropParents();
            }
            else
            {
                track.Name = unique;
                if (prop != null)
                {
                    prop.Data.name = unique;
                    prop.Object.name = unique;
                }
                if (lamp != null) lamp.Lamp.name = unique;
            }
            sourceRevision++;
            outlinerTracks = Array.Empty<MotionTrack>();
            SyncControls();
            RefreshTimelineLabels();
            RefreshViewportTitle();
        }

        bool RenameSceneObject(MotionTrack track, string name)
        {
            if (string.IsNullOrWhiteSpace(name) || name.Length > 80 || name.Any(char.IsControl) ||
                SceneNameInUse(track, name)) return false;
            var previous = SceneObjectName(track);
            if (previous == name) return true;
            SetSceneObjectName(track, name);
            PushOperation(track, (current, forward) => SetSceneObjectName(current, forward ? name : previous));
            return true;
        }

        void RenameSceneObjectDialog(MotionTrack track)
        {
            var before = SceneObjectName(track);
            ShowDialog(SceneLabel("名前を変更", "Rename") + "  " + before, out var body);
            var field = new TextField(SceneLabel("名前", "Name")) { name = "scene-object-name", value = before, maxLength = 80 };
            body.Add(field);
            var error = new Label();
            body.Add(error);
            Action(body, SceneLabel("適用", "Apply"), true, () => {
                if (RenameSceneObject(track, field.value?.Trim())) CloseDialog();
                else error.text = SceneLabel("重複しない名前を入力してください。", "Enter a unique name.");
            });
            Action(body, SceneLabel("キャンセル", "Cancel"), true, CloseDialog);
        }
    }
}
