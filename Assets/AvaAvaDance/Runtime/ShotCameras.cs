using System.Collections.Generic;
using AvaAvaDance.Bindings;
using UnityEngine;

namespace AvaAvaDance
{
    public sealed partial class DanceApp
    {
        const string ShotTrackName = "カメラ切替";
        MotionTrack<float> shotTrack;
        MotionTrack<CameraPose> cameraB, cameraC;
        MotionTrack<CameraPose> CameraForShot(float value) => value < .25f ? cameraTrack : value < .75f ? cameraB : cameraC;
        MotionTrack<CameraPose> OutputCamera => CameraForShot(shotTrack?.Current ?? 0);
        CameraPose SampleShot(float time) => CameraForShot(shotTrack?.Sample(time) ?? 0).Sample(time);
        MotionTrack<CameraPose> EditingCamera => !modelMode && selectedTrack is MotionTrack<CameraPose> selected &&
            sceneTracks.Contains(selected) ? selected : OutputCamera;

        string ShotLetter(MotionTrack<CameraPose> camera) => camera == cameraTrack ? "A" : camera == cameraB ? "B" : "C";

        bool WorkCameraVisible => !exporting && (viewFollowTarget != null && string.IsNullOrEmpty(viewOptions.followActor) ||
            !playing && (navigationDocument == documentGeneration && navigationView.HasValue || modelMode && !useCameraView && !viewOptions.follow));

        void ShowOutputCamera()
        {
            if (cameraTrack == null || exporting || KeysCaptured()) return;
            StopPlayback();
            navigationView = null;
            if (viewFollowTarget != null && string.IsNullOrEmpty(viewOptions.followActor)) StopViewTargetFollow();
            useCameraView = true;
            if (!modelMode && selectedTrack is MotionTrack<CameraPose> && shotTrack != null)
                SelectTrack(shotTrack);
            ApplyView();
        }

        void SetShotRig(bool enabled)
        {
            if (enabled == (shotTrack != null)) return;
            if (!enabled) {
                sceneTracks.Remove(cameraB); sceneTracks.Remove(cameraC); sceneTracks.Remove(shotTrack);
                cameraB = cameraC = null; shotTrack = null; return;
            }
            MotionTrack<CameraPose> Camera(string name) => new MotionTrack<CameraPose>(name, CameraPose.Initial, CameraPose.Blend, _ => ApplyView());
            cameraB = Camera("撮影カメラ B"); cameraC = Camera("撮影カメラ C");
            shotTrack = new MotionTrack<float>(ShotTrackName, 0, (a,b,t) => a, _ => ApplyView());
            sceneTracks.Add(cameraB); sceneTracks.Add(cameraC); sceneTracks.Add(shotTrack);
        }

        void ShowShotCamera()
        {
            ShowDialog("撮影カメラとカット", out var body);
            var names = new List<string> { "カメラ A", "カメラ B", "カメラ C" };
            var choice = new DropdownField { choices = names, value = names[shotTrack == null || EditingCamera == cameraTrack ? 0 : EditingCamera == cameraB ? 1 : 2] };
            body.Add(choice);
            body.Add(new Label("各カメラの位置・回転・画角をタイムラインで編集できます。切替キーを登録したフレームから、そのカメラを撮影に使います。"));
            void SelectCamera(bool cut) {
                int index = names.IndexOf(choice.value);
                StopPlayback(); SetShotRig(true); ChangeMode(false); navigationView = null;
                var selected = index == 0 ? cameraTrack : index == 1 ? cameraB : cameraC;
                if (cut) {
                    CommitKeys(new[] { new KeyChange { Track = shotTrack, Frame = frame, After = index * .5f } });
                    SelectTrack(shotTrack);
                } else SelectTrack(selected);
                ApplyView(); CloseDialog();
            }
            Action(body, "カメラを編集", true, () => SelectCamera(false));
            Action(body, "現在フレームに切替キーを登録", true, () => SelectCamera(true));
            Action(body, "撮影結果を表示", true, () => {
                ShowOutputCamera(); CloseDialog();
            });
            Action(body, "閉じる", true, CloseDialog);
        }
    }
}
