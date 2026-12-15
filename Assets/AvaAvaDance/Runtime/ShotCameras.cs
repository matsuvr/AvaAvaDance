using System.Collections.Generic;
using AvaAvaDance.Bindings;
using UnityEngine;

namespace AvaAvaDance
{
    public sealed partial class DanceApp
    {
        const string ShotTrackName = "カメラ切替";
        static bool ReservedCameraName(string name) => name == ShotTrackName || name == SceneParents[2] || name == SceneParents[3];
        static bool IsShotSwitch(SavedTrack track) => track?.name == ShotTrackName && track.weights?.Length > 0;
        MotionTrack<float> shotTrack;
        MotionTrack<CameraPose> cameraB, cameraC;
        MotionTrack<CameraPose> CameraForShot(float value) => value < .25f ? cameraTrack : value < .75f ? cameraB : cameraC;
        MotionTrack<CameraPose> OutputCamera => CameraForShot(shotTrack?.Current ?? 0);
        CameraPose SampleShot(float time) => CameraForShot(shotTrack?.Sample(time) ?? 0).Sample(time);
        MotionTrack<CameraPose> EditingCamera => !modelMode && selectedTrack is MotionTrack<CameraPose> selected &&
            sceneTracks.Contains(selected) ? selected :
            !modelMode && !previewOutput && selectedTrack is MotionTrack<AccessoryPose> prop && prop.Current.CameraSlot is >= 1 and <= 3
                ? CameraAtIndex(prop.Current.CameraSlot - 1) ?? OutputCamera :
            selectedTrack is FinishTrack { Channel: < 2 } lens ? CameraAtIndex(lens.Camera) ?? OutputCamera : OutputCamera;

        string ShotLetter(MotionTrack<CameraPose> camera) => camera == cameraTrack ? "A" : camera == cameraB ? "B" : "C";

        bool WorkCameraVisible => !exporting && (viewFollowTarget != null && string.IsNullOrEmpty(viewOptions.followActor) ||
            !playing && (navigationDocument == documentGeneration && navigationView.HasValue || modelMode && !useCameraView && !viewOptions.follow));

        bool previewOutput;
        int selectedCut = -1;
        int movingCut = -1, proposedCut, minimumCut, maximumCut;
        float cutPointerStart;
        Label cutSelection;
        (int start, int camera, bool selected, bool split, bool editable)? displayedCut;
        Button splitCut, deleteCut, addCut;
        readonly Button[] assignCut = new Button[3];
        Button cameraViewButton, outputViewButton;

        MotionTrack<CameraPose> CameraAtIndex(int index) => index == 0 ? cameraTrack : index == 1 ? cameraB : cameraC;
        int CameraIndex(MotionTrack<CameraPose> camera) => camera == cameraTrack ? 0 : camera == cameraB ? 1 : 2;
        MotionTrack<CameraPose> ViewCamera => exporting || playing || previewOutput ? OutputCamera : EditingCamera;
        bool CanEditCuts => ContextAvailable && !KeysCaptured() && !projectOperationActive && timeDrag == TimeDrag.None;
        bool CutSelected => selectedCut >= 0 && (shotTrack == null ? selectedCut == 0 : shotTrack.KeyAt(selectedCut) != null);

        (int start, int end, int camera) CutAt(int at)
        {
            if (shotTrack == null) return (0, MaxFrame + 1, 0);
            var keys = new KeyFrames(shotTrack.Frames);
            int next = keys.LowerBound(at + 1);
            int start = next > 0 ? keys[next - 1] : 0;
            int end = next < keys.Count ? keys[next] : MaxFrame + 1;
            return (start, end, CameraIndex(CameraForShot(shotTrack.Sample(start))));
        }

        void SelectCameraAttributes(int index, bool preview)
        {
            StopPlayback();
            if (index != 0) SetShotRig(true);
            if (modelMode) ChangeMode(false);
            navigationView = null;
            previewOutput = preview;
            if (preview && viewFollowTarget != null && string.IsNullOrEmpty(viewOptions.followActor)) StopViewTargetFollow();
            useCameraView = true;
            SelectTrack(CameraAtIndex(index));
            SelectInspector(InspectorTab.Channels);
            rightDock.Q<ScrollView>("inspector-scroll").scrollOffset = Vector2.zero;
            ApplyView();
        }

        void SelectCut(int at)
        {
            var cut = CutAt(at);
            if (frame < cut.start || frame >= cut.end) SetFrame(cut.start);
            selectedCut = cut.start;
            SelectCameraAttributes(cut.camera, true);
            shotLane.Focus();
        }

        void SetCutCamera(int at, int index)
        {
            if (!CanEditCuts || at < 0) return;
            if (shotTrack == null && at == 0 && index == 0) { SelectCut(0); return; }
            SetShotRig(true);
            CommitKeys(new[] { new KeyChange { Track = shotTrack, Frame = at, DocumentFrame = frame, After = index * .5f } });
            SelectCut(at);
        }

        bool CanSplitCut => CutSelected && selectedCut < frame && frame < CutAt(selectedCut).end;

        void SplitCut()
        {
            if (CanSplitCut) SetCutCamera(frame, CutAt(selectedCut).camera);
        }

        void DeleteCut()
        {
            if (!CanEditCuts || !CutSelected || selectedCut == 0) return;
            int at = selectedCut;
            CommitKeys(new[] { new KeyChange { Track = shotTrack, Frame = at, DocumentFrame = frame } });
            SelectCut(at);
        }

        void RefreshCutTools()
        {
            if (cutSelection == null || cameraTrack == null) return;
            bool selected = CutSelected;
            var cut = CutAt(selected ? selectedCut : frame);
            bool editable = CanEditCuts;
            bool split = CanSplitCut;
            var state = (cut.start, cut.camera, selected, split, editable);
            if (displayedCut == state) return;
            displayedCut = state;
            cutSelection.text = (selected ? "選択カット " : "▶  ") + "ABC"[cut.camera] + "   " + cut.start + " F";
            cutSelection.tooltip = selected ? "選択カット" : "撮影プレビュー";
            splitCut.SetEnabled(editable && split);
            deleteCut.SetEnabled(editable && selected && cut.start > 0);
            addCut.SetEnabled(editable);
            for (int i = 0; i < assignCut.Length; i++)
            {
                assignCut[i].SetEnabled(editable && selected);
                assignCut[i].EnableInClassList("active-tool", selected && cut.camera == i);
            }
            shotLane.MarkDirtyRepaint();
        }

        void AddCutContext(DesktopContext ctx, float x)
        {
            if (!CanEditCuts) return;
            SelectCut(x < NameWidth ? CutSelected ? selectedCut : frame : TimeAt(x, null));
            int at = selectedCut, position = frame;
            var track = shotTrack;
            long version = track?.Revision ?? 0;
            ctx.Guard(() => CanEditCuts && shotTrack == track && (track?.Revision ?? 0) == version &&
                selectedCut == at && frame == position);
            ctx.Item(AnimationLabel("再生位置で分割", "Split at playhead"), SplitCut, CanSplitCut);
            ctx.Group(AnimationLabel("カメラを変更", "Change camera"), () => {
                for (int i = 0; i < 3; i++)
                {
                    int index = i;
                    ctx.Item(AnimationLabel("カメラ ", "Camera ") + "ABC"[i], () => SetCutCamera(at, index), true, CutAt(at).camera == i);
                }
            });
            ctx.Item(AnimationLabel("カット境界を削除", "Delete cut boundary"), DeleteCut, at > 0);
            ctx.Item(AnimationLabel("切替キーを追加", "Add camera switch"), ShowShotCamera);
        }

        void ShowOutputCamera()
        {
            if (cameraTrack == null || exporting || KeysCaptured()) return;
            StopPlayback();
            navigationView = null;
            if (viewFollowTarget != null && string.IsNullOrEmpty(viewOptions.followActor)) StopViewTargetFollow();
            useCameraView = true;
            previewOutput = true;
            ApplyView();
        }

        void SetShotRig(bool enabled)
        {
            if (enabled == (shotTrack != null)) return;
            displayedCut = null;
            if (!enabled) {
                CancelCutDrag();
                selectedCut = -1;
                previewOutput = false;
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
            if (!CanEditCuts) return;
            ShowDialog("撮影カメラとカット", out var body);
            var names = new List<string> { "カメラ A", "カメラ B", "カメラ C" };
            var choice = new DropdownField { choices = names, tooltip = "カメラを変更", value = names[CameraIndex(EditingCamera)] };
            body.Add(choice);
            body.Add(new Label("各カメラの位置・回転・画角をタイムラインで編集できます。切替キーを登録したフレームから、そのカメラを撮影に使います。"));
            void SelectCamera(bool cut) {
                int index = names.IndexOf(choice.value);
                CloseDialog();
                if (cut) SetCutCamera(frame, index);
                else { selectedCut = -1; SelectCameraAttributes(index, false); }
            }
            Action(body, "カメラを編集", true, () => SelectCamera(false));
            Action(body, "現在フレームに切替キーを登録", true, () => SelectCamera(true));
            Action(body, "撮影結果を表示", true, () => {
                CloseDialog(); ShowOutputCamera();
            });
            Action(body, "閉じる", true, CloseDialog);
        }
    }
}
