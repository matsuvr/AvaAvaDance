---
title: "Record and generate motion"
description: "Create bone keys from video, record VMC, fix foot sliding, and generate AI transitions."
---

## Estimate motion from video

Select a Humanoid model and move to the insertion frame. Open **Display → Background → Estimate motion from video…** and choose an AVI, MP4, or MOV showing one person whose whole body is visible. The installer includes the pose models. The app processes the video locally and writes editable bone keys at 30 fps from the current frame.

## Record VMC motion

1. Load the same VRM in Virtual Motion Capture and AvaAvaDance on the same PC. Enable OSC motion output and send to `127.0.0.1` on port `39539`.
2. Select the avatar and choose **Animation → Record VMC motion…**. Start and stop the recording.
3. Confirm the insertion frame and insert. Root, bone, and expression keys are written at 30 fps, replacing the corresponding base keys in the recorded span. Undo reverts the insertion in one step.

## Fix foot sliding

Select at least two frames and choose **Set foot IK for a range…** from **Animation** or the timeline context menu. Confirm the range and floor height (scene Y in metres), then apply. Each planted foot stays in place and keeps its orientation. The app can adjust the hips and writes the corrections to an editable layer. One Undo reverts the layer and IK changes.

## Generate transitions with AI

Set pose keys at least four frames apart on a VRM or Humanoid model. Right-click the timeline, choose **AI inbetweening**, set the range, and generate. The original keys are preserved. Review the generated layer and use Undo to remove the result in one step.

First use downloads NVIDIA MotionBricks-SOMA-RP-v1 (about 758 MB for FP32). Windows prefers DirectML on a compatible GPU and falls back to the CPU. A compatible GPU can also use mixed FP16. Generation runs offline after the download. [MotionBricks model and terms](https://github.com/NVlabs/motionbricks/blob/54fc563aeaaf819a753d72cc9fdc6713989cdd43/docs/soma_model.md)
