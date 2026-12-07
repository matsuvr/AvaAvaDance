using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using AvaAvaDance.Bindings;

namespace AvaAvaDance
{
    public sealed partial class DanceApp
    {
        [Serializable] sealed class TraceSettings
        {
            public bool configured;
            public int mode, start;
            public float opacity = .5f;
        }

        [Serializable] sealed class CameraLook
        {
            public bool configured;
            public float focus = 3, blur, glow, exposure, saturation = 1;
            public CameraLook Copy() => (CameraLook)MemberwiseClone();
        }

        static readonly (string label, float min, float max, Func<CameraLook,float> read, Action<CameraLook,float> write)[] lookFields = {
            ("ピント距離 (m)", .05f, 100, p => p.focus, (p, v) => p.focus = v),
            ("被写界深度のぼけ", 0, 8, p => p.blur, (p, v) => p.blur = v),
            ("明部の発光", 0, 2, p => p.glow, (p, v) => p.glow = v),
            ("露出 (EV)", -3, 3, p => p.exposure, (p, v) => p.exposure = v),
            ("彩度", 0, 2, p => p.saturation, (p, v) => p.saturation = v)
        };
        readonly FloatField[] finishFields = new FloatField[lookFields.Length];
        static readonly CameraLook neutralLook = new CameraLook();
        CameraLook compareBaseline;
        long compareDocument = -1;
        Toggle compareLook;
        bool CompareLookInView => !exporting && compareDocument == documentGeneration && compareLook?.value == true;
        CameraLook DisplayedCameraLook => CompareLookInView ? compareBaseline : viewOptions.look;

        void BuildCameraFinishInspector(WorkspaceNode panel)
        {
            var group = new Foldout { text = "撮影の仕上げ", name = "camera-finish" };
            group.AddToClassList("inspector-foldout");
            panel.Add(group);
            compareLook = new Toggle("変更前と比較") { name = "compare-camera-finish" };
            group.Add(compareLook);
            group.RegisterValueChangedCallback(e => {
                if (e.target != group) return;
                compareBaseline = viewOptions.look;
                compareDocument = documentGeneration;
                compareLook.SetValueWithoutNotify(false);
                RefreshViewportTitle();
            });
            compareLook.RegisterValueChangedCallback(_ => RefreshViewportTitle());
            for (int i = 0; i < lookFields.Length; i++)
            {
                var field = lookFields[i];
                var input = new FloatField(field.label) { isDelayed = true, formatString = "0.##" };
                finishFields[i] = input;
                group.Add(input);
                input.RegisterValueChangedCallback(e => {
                    if (!float.IsFinite(e.newValue) || e.newValue < field.min || e.newValue > field.max)
                    {
                        status.text = field.label + " (" + field.min + " ～ " + field.max + ")";
                        SyncFinishInspector();
                        return;
                    }
                    var after = (viewOptions.look ?? neutralLook).Copy();
                    field.write(after, e.newValue);
                    CommitCameraLook(after);
                });
            }
        }

        void SyncFinishInspector()
        {
            if (compareLook == null) return;
            if (compareDocument != documentGeneration)
            {
                compareLook.SetValueWithoutNotify(false);
                compareBaseline = viewOptions.look;
                compareDocument = documentGeneration;
            }
            var look = viewOptions.look ?? neutralLook;
            for (int i = 0; i < finishFields.Length; i++)
                finishFields[i].SetValueWithoutNotify(lookFields[i].read(look));
        }

        void CommitCameraLook(CameraLook after)
        {
            var before = viewOptions.look;
            after.configured = true;
            void Present(CameraLook look)
            {
                viewOptions.look = look;
                compareLook?.SetValueWithoutNotify(false);
                SyncFinishInspector();
                RefreshViewportTitle();
            }
            Present(after);
            PushOperation(cameraTrack, (_, forward) => Present(forward ? after : before));
        }

        Rect TraceSceneArea(Rect viewportRect)
        {
            bool split = !exporting && viewOptions.showVideo && viewOptions.trace?.mode == 2 &&
                videoPlayer != null && videoPlayer.texture != null;
            return split ? new Rect(viewportRect.x + viewportRect.width * .5f, viewportRect.y + viewportRect.height * .25f,
                viewportRect.width * .5f, viewportRect.height * .5f) : viewportRect;
        }

        Vector2 ProjectInScene(Vector3 viewportPoint)
        {
            var area = TraceSceneArea(overlay.contentRect);
            return new Vector2(area.x + viewportPoint.x * area.width, area.y + (1 - viewportPoint.y) * area.height);
        }

        Ray SceneRay(Vector2 pointer)
        {
            var area = TraceSceneArea(viewport.contentRect);
            return previewCamera.ViewportPointToRay(new Vector3((pointer.x-area.x)/area.width, 1-(pointer.y-area.y)/area.height, 0));
        }

        double ReferenceSeconds(float time, double length) =>
            Math.Max(0, Math.Min(length, (time - (viewOptions.trace?.start ?? 0)) / 30.0));

        static bool ValidProductionView(ViewOptions view)
        {
            var trace = view?.trace;
            var look = view?.look;
            return (view == null || float.IsFinite(view.followOrigin.sqrMagnitude)) &&
                (trace?.configured != true || trace.mode >= 0 && trace.mode <= 2 && Math.Abs((long)trace.start) <= MaxFrame &&
                    trace.opacity >= 0 && trace.opacity <= 1) &&
                (look?.configured != true || look.focus >= .05f && look.focus <= 100 && look.blur >= 0 && look.blur <= 8 &&
                    look.glow >= 0 && look.glow <= 2 && look.saturation >= 0 && look.saturation <= 2 &&
                    look.exposure >= -3 && look.exposure <= 3);
        }

        void ShowTraceOptions()
        {
            ShowDialog("動画トレース表示", out var body);
            var before = viewOptions.trace?.configured == true ? viewOptions.trace : null;
            var settings = before ?? new TraceSettings();
            var layouts = new List<string> { "背景として出力", "半透明で重ねる", "左に動画・右に作品" };
            var layout = new DropdownField { choices = layouts, value = layouts[Mathf.Clamp(settings.mode, 0, 2)] };
            var start = new IntegerField("動画の開始フレーム") { value = settings.start };
            var alpha = new Slider("重ね表示の濃さ", 0, 1) { value = settings.opacity, showInputField = true };
            body.Add(layout); body.Add(start); body.Add(alpha);
            body.Add(new Label("開始位置は負数で途中から再生できます。重ね表示と左右比較は編集画面に表示します。"));
            Action(body, "適用", true, () => {
                if (Math.Abs((long)start.value) > MaxFrame || !float.IsFinite(alpha.value)) { status.text = "開始位置または濃さが範囲外です。"; return; }
                var after = new TraceSettings { configured = true, mode = layouts.IndexOf(layout.value), start = start.value, opacity = Mathf.Clamp01(alpha.value) };
                void Present(TraceSettings s) { viewOptions.trace = s; SyncVideo(frame); UpdateBackdrop(); RedrawOverlay(); }
                Present(after); PushOperation(cameraTrack, (_, forward) => Present(forward ? after : before)); CloseDialog();
            });
            Action(body, "キャンセル", true, CloseDialog);
        }

        void ShowCameraLook()
        {
            ShowDialog("ピント・発光・色調", out var body);
            var look = (viewOptions.look ?? neutralLook).Copy();
            var sliders = new List<Slider>();
            foreach (var field in lookFields)
            {
                var slider = new Slider(field.label, field.min, field.max) { value = field.read(look), showInputField = true };
                body.Add(slider); sliders.Add(slider);
                slider.RegisterValueChangedCallback(e => field.write(look, e.newValue));
            }
            Action(body, "初期値", true, () => {
                for (int i = 0; i < sliders.Count; i++) sliders[i].value = lookFields[i].read(neutralLook);
            });
            Action(body, "適用", true, () => {
                compareDocument = documentGeneration;
                compareBaseline = viewOptions.look;
                CommitCameraLook(look);
                CloseDialog();
            });
            Action(body, "キャンセル", true, CloseDialog);
        }

        Material cameraFinishMaterial;
        CommandBuffer cameraFinish;
        int finishMode = -1;
        static readonly int FinishBuffer = Shader.PropertyToID("_AvaFinishBuffer");
        static readonly int FinishLook = Shader.PropertyToID("_Look");
        static readonly int FinishSaturation = Shader.PropertyToID("_Saturation");
        static readonly int FinishReference = Shader.PropertyToID("_Reference");
        static readonly int FinishReferencePlacement = Shader.PropertyToID("_ReferencePlacement");
        static readonly int FinishTrace = Shader.PropertyToID("_Trace");

        void PrepareCameraFinish()
        {
            var trace = viewOptions.trace;
            var video = viewOptions.showVideo && !exporting && videoPlayer != null ? videoPlayer.texture : null;
            int mode = video != null && trace != null ? Mathf.Clamp(trace.mode, 0, 2) : 0;
            var current = DisplayedCameraLook;
            var look = current?.configured == true ? current : null;
            bool enabled = mode != 0 || look != null && (look.blur > 0 || look.glow > 0 || look.exposure != 0 || look.saturation != 1);
            if (!enabled) {
                if (cameraFinish != null && finishMode >= 0) { cameraFinish.Clear(); finishMode = -1; }
                return;
            }
            if (cameraFinish == null) {
                cameraFinishMaterial = new Material(Resources.Load<Shader>("CameraFinish"));
                cameraFinish = new CommandBuffer { name = "撮影仕上げ・トレース表示" };
                previewCamera.AddCommandBuffer(CameraEvent.AfterEverything, cameraFinish);
            }
            if (look?.blur > 0) previewCamera.depthTextureMode |= DepthTextureMode.Depth;
            var material = cameraFinishMaterial;
            material.SetVector(FinishLook, new Vector4(look?.focus ?? 3, look?.blur ?? 0, look?.glow ?? 0, look?.exposure ?? 0));
            material.SetFloat(FinishSaturation, look?.saturation ?? 1);
            material.SetTexture(FinishReference, video);
            var placement = CurrentBackdropPlacement(true);
            material.SetVector(FinishReferencePlacement, new Vector4(placement.x, placement.y, placement.scale, 0));
            material.SetVector(FinishTrace, new Vector4(mode, trace?.opacity ?? 0, previewCamera.aspect, video != null ? video.width / (float)Math.Max(1, video.height) : 1));
            if (finishMode >= 0) return;
            finishMode = mode;
            cameraFinish.GetTemporaryRT(FinishBuffer, -1, -1, 0, FilterMode.Bilinear, RenderTextureFormat.Default);
            cameraFinish.Blit(BuiltinRenderTextureType.CameraTarget, FinishBuffer);
            cameraFinish.Blit(FinishBuffer, BuiltinRenderTextureType.CameraTarget, material, 0);
            cameraFinish.ReleaseTemporaryRT(FinishBuffer);
        }

        void DisposeCameraFinish()
        {
            if (thumbnailPixels != null) { Destroy(thumbnailPixels); thumbnailPixels = null; }
            if (cameraFinish != null) {
                if (previewCamera != null) previewCamera.RemoveCommandBuffer(CameraEvent.AfterEverything, cameraFinish);
                cameraFinish.Release(); cameraFinish = null;
            }
            if (cameraFinishMaterial != null) Destroy(cameraFinishMaterial);
        }
    }
}
