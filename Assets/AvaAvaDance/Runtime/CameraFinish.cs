using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.PostProcessing;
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
            public float temperature, contrast, grain, bloom;
            public float vignette, chromaticAberration, lensDistortion, autoExposureTarget;
            public float ambientOcclusion, aperture, shutterAngle;
            public FinishAntialias antialias;
            public CameraLook Copy() => (CameraLook)MemberwiseClone();
        }

        enum FinishAntialias { Standard, FXAA, SMAA, TAA }
        static readonly List<string> antialiasChoices = new List<string> { "標準", "FXAA", "SMAA", "TAA" };
        DropdownField finishAntialias;
        static readonly (string property, string label, float min, float max, Func<CameraLook,float> read, Action<CameraLook,float> write)[] lookFields = {
            (nameof(CameraLook.focus), "ピント距離 (m)", .05f, 100, p => p.focus, (p, v) => p.focus = v),
            (nameof(CameraLook.blur), "被写界深度のぼけ", 0, 8, p => p.blur, (p, v) => p.blur = v),
            (nameof(CameraLook.glow), "明部の発光", 0, 2, p => p.glow, (p, v) => p.glow = v),
            (nameof(CameraLook.exposure), "露出 (EV)", -3, 3, p => p.exposure, (p, v) => p.exposure = v),
            (nameof(CameraLook.saturation), "彩度", 0, 2, p => p.saturation, (p, v) => p.saturation = v),
            (nameof(CameraLook.temperature), "色温度", -100, 100, p => p.temperature, (p, v) => p.temperature = v),
            (nameof(CameraLook.contrast), "コントラスト", -100, 100, p => p.contrast, (p, v) => p.contrast = v),
            (nameof(CameraLook.bloom), "ブルーム", 0, 5, p => p.bloom, (p, v) => p.bloom = v),
            (nameof(CameraLook.grain), "フィルムグレイン", 0, 1, p => p.grain, (p, v) => p.grain = v),
            (nameof(CameraLook.vignette), "ビネット", 0, 1, p => p.vignette, (p, v) => p.vignette = v),
            (nameof(CameraLook.chromaticAberration), "色収差", 0, 1, p => p.chromaticAberration, (p, v) => p.chromaticAberration = v),
            (nameof(CameraLook.lensDistortion), "レンズ歪み", -60, 60, p => p.lensDistortion, (p, v) => p.lensDistortion = v),
            (nameof(CameraLook.autoExposureTarget), "自動露出の目標輝度", 0, 1, p => p.autoExposureTarget, (p, v) => p.autoExposureTarget = v),
            (nameof(CameraLook.ambientOcclusion), "アンビエントオクルージョン", 0, 4, p => p.ambientOcclusion, (p, v) => p.ambientOcclusion = v),
            (nameof(CameraLook.aperture), "絞り（F値・0でオフ）", 0, 32, p => p.aperture, (p, v) => p.aperture = v),
            (nameof(CameraLook.shutterAngle), "シャッター角（度）", 0, 360, p => p.shutterAngle, (p, v) => p.shutterAngle = v)
        };
        readonly FloatField[] finishFields = new FloatField[lookFields.Length];
        static readonly CameraLook neutralLook = new CameraLook();
        CameraLook compareBaseline;
        long compareDocument = -1;
        Toggle compareLook;
        bool CompareLookInView => !exporting && compareDocument == documentGeneration && compareLook?.value == true;
        CameraLook DisplayedCameraLook => CompareLookInView ? compareBaseline : CurrentCameraLook;

        readonly Button[] finishMarks = new Button[lookFields.Length];
        Toggle depthEnabled;
        Button fieldOfViewMark;

        static Foldout AttributeGroup(WorkspaceNode panel, string label, bool open = true)
        {
            var group = new Foldout { text = label, value = open };
            group.AddToClassList("inspector-foldout");
            panel.Add(group);
            return group;
        }

        void BuildCameraFinishInspector(WorkspaceNode panel)
        {
            var depth = AttributeGroup(panel, "被写界深度");
            depthEnabled = new Toggle("有効") { name = "camera-depth-enabled" };
            depth.Add(depthEnabled);
            depthEnabled.RegisterValueChangedCallback(e => SetLensEnabled(e.newValue));
            Action(panel, "Post  ·  撮影の仕上げ", true, ShowCameraLook).name = "camera-finish";
            var post = inspectorPages[(int)InspectorTab.Post];
            compareLook = new Toggle("変更前と比較") { name = "compare-camera-finish" };
            post.Add(compareLook);
            compareLook.RegisterValueChangedCallback(_ => RefreshCameraFinish());
            var glow = AttributeGroup(post, "発光");
            var color = AttributeGroup(post, "色調");
            var other = AttributeGroup(post, "詳細設定", false);
            for (int i = 0; i < lookFields.Length; i++)
            {
                int channel = i;
                var field = lookFields[i];
                var group = i < 2 ? depth :
                    i == 2 || field.property == nameof(CameraLook.bloom) ? glow : i <= 6 ? color : other;
                var row = Box(group, "attribute-" + field.property, "row", "camera-attribute");
                var input = new FloatField(field.label) { name = "finish-" + field.property, LabelWidth = 104,
                    isDelayed = true, formatString = "0.###", tooltip = field.label + "  (" + field.min + " ～ " + field.max + ")" };
                finishFields[i] = input;
                row.Add(input);
                input.RegisterValueChangedCallback(e => EditFinishNumber(channel, e.newValue));
                var mark = finishMarks[i] = Action(row, "◇", true, () => KeyFinish(InspectorFinish(channel)));
                mark.name = "key-" + field.property;
                mark.AddToClassList("attribute-key");
            }
            finishAntialias = new DropdownField(FinishAALabel, antialiasChoices, 0);
            other.Add(finishAntialias);
            finishAntialias.RegisterValueChangedCallback(_ => {
                if (finishAntialias.index < 0 || !CanEditChannels) return;
                CommitFinishKeys(new[] { FinishEdit(finishTracks[lookFields.Length], frame, finishAntialias.index) });
            });
        }

        void UpdateKeyMark(Button mark, MotionTrack track, bool draft)
        {
            bool keyed = track.KeyAt(frame) != null;
            mark.text = draft ? "✎" : keyed ? "◆" : track.Frames.Count > 0 ? "◇" : "＋";
            mark.tooltip = draft ? "未登録変更" : keyed ? "登録済み" : "キーを設定";
            mark.EnableInClassList("channel-key", keyed);
            mark.EnableInClassList("channel-draft", draft);
        }

        void SyncFinishInspector()
        {
            if (compareLook == null || finishTracks[0] == null) return;
            if (compareDocument != documentGeneration)
            {
                compareLook.SetValueWithoutNotify(false);
                compareBaseline = CurrentCameraLook?.Copy();
                compareDocument = documentGeneration;
            }
            if (finishInspectorRefresh)
            {
                finishInspectorRefresh = false;
                RefreshCameraFinish();
            }
            depthEnabled.SetValueWithoutNotify(!Lens(CameraIndex(EditingCamera)).disabled);
            finishAntialias.SetValueWithoutNotify(antialiasChoices[(int)finishTracks[lookFields.Length].Number]);
            finishAntialias.SetEnabled(!viewOptions.noAA);
            for (int i = 0; i < finishFields.Length; i++)
            {
                var track = InspectorFinish(i);
                finishFields[i].SetValueWithoutNotify(track.Number);
                UpdateKeyMark(finishMarks[i], track, track.Draft.HasValue);
            }
            UpdateKeyMark(fieldOfViewMark, EditingCamera, EditingCamera.Current.ViewAngle != EditingCamera.Sample(frame).ViewAngle);
        }

        void ClearFinishDrafts()
        {
            bool changed = false;
            foreach (var track in finishTracks)
            {
                if (track?.Draft == null) continue;
                track.Seek(frame);
                changed = true;
            }
            if (changed)
            {
                SyncFinishInspector();
                ApplyView();
            }
        }

        void ChangeStaticFinish(FinishTrack track, CameraLook next, LensSettings[] lenses)
        {
            var before = viewOptions.look;
            var previous = viewOptions.lenses;
            void Apply(MotionTrack _, bool forward)
            {
                viewOptions.look = forward ? next : before;
                viewOptions.lenses = forward ? lenses : previous;
                track.Revision++;
                finishSampleDirty = finishInspectorRefresh = true;
                compareLook.SetValueWithoutNotify(false);
                _historyView = default;
                SyncControls();
                ApplyView();
            }
            Apply(track, true);
            PushOperation(track, Apply);
        }

        LensSettings[] CopyLenses() => new[] { Lens(0), Lens(1), Lens(2) };

        void SetLensEnabled(bool enabled)
        {
            if (!CanEditChannels) { SyncFinishInspector(); return; }
            var lenses = CopyLenses();
            lenses[CameraIndex(EditingCamera)].disabled = !enabled;
            ChangeStaticFinish(InspectorFinish(0), viewOptions.look, lenses);
        }

        void EditFinishNumber(int channel, float value)
        {
            if (!CanEditChannels || !ValidFinishValue(channel, value))
            {
                status.text = finishFields[channel].tooltip;
                SyncFinishInspector();
                return;
            }
            var track = InspectorFinish(channel);
            if (track.KeyAt(frame) != null)
                CommitFinishKeys(new[] { FinishEdit(track, frame, value) });
            else if (track.Frames.Count > 0)
            {
                track.Draft = value == track.Sample(frame) ? null : value;
                compareLook.SetValueWithoutNotify(false);
                finishSampleDirty = true;
                SyncFinishInspector();
                ApplyView();
            }
            else if (channel < 2)
            {
                var lenses = CopyLenses();
                if (channel == 0) lenses[track.Camera].focus = value;
                else lenses[track.Camera].blur = value;
                ChangeStaticFinish(track, viewOptions.look, lenses);
            }
            else
            {
                var next = (BaseCameraLook ?? neutralLook).Copy();
                next.configured = true;
                lookFields[channel].write(next, value);
                ChangeStaticFinish(track, next, viewOptions.lenses);
            }
        }

        void KeyFinish(FinishTrack track)
        {
            if (CanEditChannels) CommitFinishKeys(new[] { FinishEdit(track, frame, track.Number) });
        }

        int FinishField(WorkspaceNode element)
        {
            var field = element as FloatField ?? element.GetFirstAncestorOfType<FloatField>();
            return field == null ? -1 : Array.IndexOf(finishFields, field);
        }

        void AddFinishContext(DesktopContext ctx, int channel)
        {
            if (!CanEditChannels) return;
            var track = InspectorFinish(channel);
            int at = frame;
            ctx.Guard(() => CanEditChannels && frame == at && InspectorFinish(channel) == track);
            ctx.Item(SceneLabel("キーを設定", "Set Key"), () => KeyFinish(track));
            ctx.Item(SceneLabel("現在のキーを削除", "Delete Current Key"), () =>
                CommitFinishKeys(new[] { new KeyChange { Track = track, Frame = at, DocumentFrame = at } }), track.KeyAt(at) != null);
            ctx.Separator();
            ctx.Item("Value Graph", () => { SelectTrack(track); SetKeyframeTab(3); });
            ctx.Item("Interpolation Curves", () => { SelectTrack(track); SetKeyframeTab(1); }, track.Frames.Count > 1);
        }

        void RefreshCameraFinish()
        {
            ResizePreview();
            RefreshViewportTitle();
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
            Vector2 point = MapLensPoint(viewportPoint, toDisplay: true);
            return new Vector2(area.x + point.x * area.width, area.y + (1 - point.y) * area.height);
        }

        Ray SceneRay(Vector2 pointer)
        {
            var area = TraceSceneArea(viewport.contentRect);
            var point = new Vector2((pointer.x-area.x)/area.width, 1-(pointer.y-area.y)/area.height);
            return previewCamera.ViewportPointToRay(MapLensPoint(point, toDisplay: false));
        }

        Vector2 MapLensPoint(Vector2 point, bool toDisplay)
        {
            var look = DisplayedCameraLook;
            if (look?.configured != true || Mathf.Approximately(look.lensDistortion, 0)) return point;
            var center = new Vector2(.5f, .5f);
            Vector2 offset = point - center;
            float radius = offset.magnitude;
            if (radius == 0) return center;
            float theta = Mathf.Deg2Rad * 1.6f * Mathf.Max(Mathf.Abs(look.lensDistortion), 1);
            float sigma = 2 * Mathf.Tan(theta * .5f);
            bool expand = (look.lensDistortion > 0) != toDisplay;
            float mapped = expand ? Mathf.Tan(Mathf.Min(radius * theta, 1.5707f)) / sigma : Mathf.Atan(radius * sigma) / theta;
            return center + offset * (mapped / radius);
        }

        double ReferenceSeconds(float time, double length) =>
            Math.Max(0, Math.Min(length, (time - (viewOptions.trace?.start ?? 0)) / 30.0));

        static bool ValidProductionView(ViewOptions view)
        {
            var trace = view?.trace;
            var look = view?.look;
            return (view == null || float.IsFinite(view.followOrigin.sqrMagnitude)) &&
                (view?.lenses == null || view.lenses.Length == 0 || view.lenses.Length == 3 &&
                    Array.TrueForAll(view.lenses, lens => ValidFinishValue(0, lens.focus) && ValidFinishValue(1, lens.blur))) &&
                (trace?.configured != true || trace.mode >= 0 && trace.mode <= 2 && Math.Abs((long)trace.start) <= MaxFrame &&
                    trace.opacity >= 0 && trace.opacity <= 1) &&
                (look?.configured != true || Array.TrueForAll(lookFields, field => {
                    float value = field.read(look);
                    return value >= field.min && value <= field.max;
                })) && (look == null || (uint)look.antialias <= (uint)FinishAntialias.TAA);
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
            if (!CanEditCuts) return;
            ShowOutputCamera();
            SelectInspector(InspectorTab.Post);
            rightDock.Q<ScrollView>("inspector-scroll").scrollOffset = Vector2.zero;
        }

        Material cameraFinishMaterial;
        PostProcessLayer postLayer;
        PostProcessVolume postVolume;
        ColorGrading grading;
        Grain filmGrain;
        Bloom lightBloom;
        Vignette _vignette;
        ChromaticAberration _chromaticAberration;
        LensDistortion _lensDistortion;
        AutoExposure _autoExposure;
        AmbientOcclusion _ambientOcclusion;
        DepthOfField _depthOfField;
        MotionBlur _motionBlur;
        bool _renderingMovieFrames;
        (long document, RenderTexture target, MotionTrack<CameraPose> camera, CameraLook look, bool moving, bool perspective, FinishAntialias aa) _historyView;
        float _historyFrame;

        FinishAntialias DisplayedAntialias => viewOptions.noAA || DisplayedCameraLook?.configured != true
            ? FinishAntialias.Standard : DisplayedCameraLook.antialias;

        int CameraSamples => !viewOptions.noAA && DisplayedAntialias == FinishAntialias.Standard ? 4 : 1;

        void InitializePostEffects()
        {
            var resources = Resources.Load<CameraPostResources>("CameraPostResources");
            postLayer = previewCamera.gameObject.AddComponent<PostProcessLayer>();
            postLayer.Init(resources.stack);
            const int volumeLayer = 30;
            postLayer.volumeLayer = 1 << volumeLayer;
            postLayer.fastApproximateAntialiasing.keepAlpha = true;
            postVolume = PostProcessManager.instance.QuickVolume(volumeLayer, 0);
            var profile = postVolume.profile;
            grading = profile.AddSettings<ColorGrading>();
            grading.gradingMode.Override(GradingMode.LowDefinitionRange);
            filmGrain = profile.AddSettings<Grain>();
            filmGrain.colored.Override(false);
            lightBloom = profile.AddSettings<Bloom>();
            lightBloom.threshold.Override(.75f);
            _vignette = profile.AddSettings<Vignette>();
            _chromaticAberration = profile.AddSettings<ChromaticAberration>();
            _lensDistortion = profile.AddSettings<LensDistortion>();
            _autoExposure = profile.AddSettings<AutoExposure>();
            _autoExposure.eyeAdaptation.Override(EyeAdaptation.Fixed);
            _autoExposure.minLuminance.Override(-5);
            _autoExposure.maxLuminance.Override(5);
            _ambientOcclusion = profile.AddSettings<AmbientOcclusion>();
            _ambientOcclusion.mode.Override(AmbientOcclusionMode.ScalableAmbientObscurance);
            _ambientOcclusion.ambientOnly.Override(false);
            _depthOfField = profile.AddSettings<DepthOfField>();
            _motionBlur = profile.AddSettings<MotionBlur>();
        }

        void PreparePostEffects()
        {
            var look = DisplayedCameraLook;
            var aa = DisplayedAntialias;
            bool moving = _renderingMovieFrames || (playing && !exporting);
            bool singleFrame = (exporting && !_renderingMovieFrames) || motionPreviewRender;
            if (singleFrame && aa == FinishAntialias.TAA) aa = FinishAntialias.SMAA;
            int height = previewCamera.pixelHeight;
            int motionTile = Mathf.Max(8, Mathf.CeilToInt((height / 20) / 8f) * 8);
            bool motionBlur = moving && !singleFrame && look?.shutterAngle > 0 &&
                height >= 20 && previewCamera.pixelWidth >= motionTile;
            bool opticalFocus = look?.aperture > 0 && !previewCamera.orthographic;
            if (postLayer != null && postLayer.enabled) previewCamera.depthTextureMode &= ~postLayer.cameraDepthFlags;
            if (look?.configured != true || (look.grain == 0 && look.bloom == 0 && look.contrast == 0 &&
                look.temperature == 0 && look.vignette == 0 && look.chromaticAberration == 0 && look.lensDistortion == 0 &&
                look.autoExposureTarget == 0 && look.ambientOcclusion == 0 && !opticalFocus && !motionBlur && aa == FinishAntialias.Standard))
            {
                if (postLayer != null) postLayer.enabled = false;
                _historyView = default;
                return;
            }
            if (postLayer == null) InitializePostEffects();
            grading.enabled.Override(look.contrast != 0 || look.temperature != 0);
            grading.contrast.Override(look.contrast);
            grading.temperature.Override(look.temperature);
            filmGrain.enabled.Override(look.grain > 0);
            filmGrain.intensity.Override(look.grain);
            lightBloom.enabled.Override(look.bloom > 0);
            lightBloom.intensity.Override(look.bloom);
            _vignette.enabled.Override(look.vignette > 0);
            _vignette.intensity.Override(look.vignette);
            _chromaticAberration.enabled.Override(look.chromaticAberration > 0);
            _chromaticAberration.intensity.Override(look.chromaticAberration);
            _lensDistortion.enabled.Override(look.lensDistortion != 0);
            _lensDistortion.intensity.Override(look.lensDistortion);
            _autoExposure.enabled.Override(look.autoExposureTarget > 0);
            _autoExposure.keyValue.Override(look.autoExposureTarget);
            _ambientOcclusion.enabled.Override(look.ambientOcclusion > 0);
            _ambientOcclusion.intensity.Override(look.ambientOcclusion);
            _depthOfField.enabled.Override(opticalFocus);
            _depthOfField.focusDistance.Override(Mathf.Max(.1f, look.focus));
            _depthOfField.aperture.Override(Mathf.Max(.05f, look.aperture));
            _motionBlur.enabled.Override(motionBlur);
            _motionBlur.shutterAngle.Override(look.shutterAngle);
            postLayer.antialiasingMode = aa switch {
                FinishAntialias.FXAA => PostProcessLayer.Antialiasing.FastApproximateAntialiasing,
                FinishAntialias.SMAA => PostProcessLayer.Antialiasing.SubpixelMorphologicalAntialiasing,
                FinishAntialias.TAA => postLayer.temporalAntialiasing.IsSupported()
                    ? PostProcessLayer.Antialiasing.TemporalAntialiasing : PostProcessLayer.Antialiasing.SubpixelMorphologicalAntialiasing,
                _ => PostProcessLayer.Antialiasing.None
            };
            postLayer.enabled = true;
            var historyView = (documentGeneration, previewCamera.targetTexture, ViewCamera,
                look, moving, !previewCamera.orthographic, aa);
            if ((motionBlur || aa == FinishAntialias.TAA) && (historyView != _historyView ||
                evaluationTime < _historyFrame || (!moving && evaluationTime != _historyFrame)))
                postLayer.ResetHistory();
            _historyView = historyView;
            _historyFrame = evaluationTime;
        }

        CommandBuffer cameraFinish;
        bool _finishCommandsRecorded;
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
            float blur = look?.aperture > 0 && !previewCamera.orthographic ? 0 : look?.blur ?? 0;
            bool enabled = mode != 0 || look != null && (blur > 0 || look.glow > 0 || look.exposure != 0 || look.saturation != 1);
            if (!enabled) {
                if (_finishCommandsRecorded) { cameraFinish.Clear(); _finishCommandsRecorded = false; }
                return;
            }
            if (cameraFinish == null) {
                cameraFinishMaterial = new Material(Resources.Load<Shader>("CameraFinish"));
                cameraFinish = new CommandBuffer { name = "撮影仕上げ・トレース表示" };
                previewCamera.AddCommandBuffer(CameraEvent.AfterEverything, cameraFinish);
            }
            if (blur > 0) previewCamera.depthTextureMode |= DepthTextureMode.Depth;
            var material = cameraFinishMaterial;
            material.SetVector(FinishLook, new Vector4(look?.focus ?? 3, blur, look?.glow ?? 0, look?.exposure ?? 0));
            material.SetFloat(FinishSaturation, look?.saturation ?? 1);
            material.SetTexture(FinishReference, video);
            var placement = CurrentBackdropPlacement(true);
            material.SetVector(FinishReferencePlacement, new Vector4(placement.x, placement.y, placement.scale, 0));
            material.SetVector(FinishTrace, new Vector4(mode, trace?.opacity ?? 0, previewCamera.aspect, video != null ? video.width / (float)Math.Max(1, video.height) : 1));
            if (_finishCommandsRecorded) return;
            cameraFinish.GetTemporaryRT(FinishBuffer, -1, -1, 0, FilterMode.Bilinear, RenderTextureFormat.Default);
            cameraFinish.Blit(BuiltinRenderTextureType.CameraTarget, FinishBuffer);
            cameraFinish.Blit(FinishBuffer, BuiltinRenderTextureType.CameraTarget, material, 0);
            cameraFinish.ReleaseTemporaryRT(FinishBuffer);
            _finishCommandsRecorded = true;
        }

        void DisposeCameraFinish()
        {
            if (postLayer != null) { postLayer.enabled = false; Destroy(postLayer); }
            if (postVolume != null) RuntimeUtilities.DestroyVolume(postVolume, true, true);
            if (thumbnailPixels != null) { Destroy(thumbnailPixels); thumbnailPixels = null; }
            if (cameraFinish != null) {
                if (previewCamera != null) previewCamera.RemoveCommandBuffer(CameraEvent.AfterEverything, cameraFinish);
                cameraFinish.Release(); cameraFinish = null;
                _finishCommandsRecorded = false;
            }
            if (cameraFinishMaterial != null) Destroy(cameraFinishMaterial);
        }
    }
}
