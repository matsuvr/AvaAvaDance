using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Rendering;
using AvaAvaDance.Bindings;
using UnityEngine.Video;

namespace AvaAvaDance
{
    public sealed partial class DanceApp
    {
        [Serializable] sealed class ViewOptions
        {
            public bool black, information, follow, hidden, translucent, wireframe, noAA, noAniso;
            public bool showImage, showVideo;
            public string imageName, videoName;
            public BackdropPlacement imagePlacement, videoPlacement;
            public TraceSettings trace;
            public CameraLook look;
            public LensSettings[] lenses;
            public string followActor, followBone;
            public Vector3 followOrigin;
            public float edgeWidth = -1;
            public bool customEdgeColor;
            public Color edgeColor = Color.black;
            public Color shadowTint = Color.white;
        }
        ViewOptions viewOptions = new ViewOptions();
        int previewWindowId;
        Vector2Int previewWindowSize = new Vector2Int(640,480);
        bool previewTop;
        Label infoLabel;
        int fpsLimit = 60;
        bool savePower, originalWireframe;



        void BindViewCommands()
        {
            Bind(Command.OutputSize, ShowOutputSize);
            Bind(Command.SeparateWindow, () => previewWindowId = previewWindowId == 0 ? NextDesktopWindowId() : 0, () => NativeDesktopActive, check:()=>previewWindowId != 0);
            Bind(Command.Topmost, () => previewTop=!previewTop, () => NativeDesktopActive, check:()=>previewTop);
            Bind(Command.Grid, () => gridToggle.value = !gridToggle.value, check: () => gridToggle.value);
            Bind(Command.FollowCamera, () => { viewOptions.follow = !viewOptions.follow; navigationView = null; ApplyView(); }, check: () => viewOptions.follow);
            Bind(Command.Information, () => { viewOptions.information = !viewOptions.information; UpdateViewInfo(); }, check: () => viewOptions.information);
            Bind(Command.GroundShadow, () => { groundShadow = !groundShadow; ApplyShadow(shadowTrack.Current); }, check: () => groundShadow);
            Bind(Command.ShadowColor, ShadowSettings);
            Bind(Command.TransparentGround, () => { transparentGround = !transparentGround; ApplyShadow(shadowTrack.Current); }, check: () => transparentGround);
            Bind(Command.TransparentModel, () => { viewOptions.translucent = !viewOptions.translucent; ForEachActor(drawOrder,ApplyModelDisplay); }, check: () => viewOptions.translucent);
            Bind(Command.HideModel, () => { viewOptions.hidden = !viewOptions.hidden; ForEachActor(drawOrder,ApplyModelDisplay); }, check: () => viewOptions.hidden);
            Bind(Command.EdgeWidth, EdgeSettings, () => HasOutline("_OutlineWidth"));
            Bind(Command.EdgeColor, EdgeColorSettings, () => HasOutline("_OutlineColor"));
            Bind(Command.Antialias, () => { viewOptions.noAA = !viewOptions.noAA; ResizePreview(); SyncFinishInspector(); }, check: () => !viewOptions.noAA);
            Bind(Command.Mipmap, () => { viewOptions.noAniso = !viewOptions.noAniso; ApplyFiltering(); }, check: () => !viewOptions.noAniso);
            Bind(Command.SelfShadow, () => { showSelfShadow = !showSelfShadow; ApplyShadow(shadowTrack.Current); }, check: () => showSelfShadow);
            Bind(Command.Wireframe, () => viewOptions.wireframe = !viewOptions.wireframe, check: () => viewOptions.wireframe);
            Bind(Command.Fullscreen, ToggleFullscreen,check: () => fullPreview);
            void Fps(Command id, int limit) => Bind(id, () => { fpsLimit = limit; ApplyFrameLimit(); }, check: () => fpsLimit == limit);
            Fps(Command.Unlimited, -1); Fps(Command.Limit30, 30); Fps(Command.Limit60, 60);
            Bind(Command.SavePower, () => { savePower = !savePower; ApplyFrameLimit(); }, check: () => savePower);
            Bind(Command.Black, () => { viewportBackground = 0; viewOptions.black = !viewOptions.black; UpdateBackdrop(); }, check: () => viewOptions.black);
            Bind(Command.LoadImage, () => FileAction("背景画像ファイル読込", Import.DirectXImage.Extensions+";jpeg", false, p => LoadBackdrop(p, false)));
            Bind(Command.ShowImage, () => ToggleBackdrop(false), () => backdropImage != null, () => viewOptions.showImage);
            Bind(Command.LoadVideo, () => FileAction("背景動画ファイル読込", BackdropVideoFilter, false, p => LoadBackdrop(p, true)));
            Bind(Command.ShowVideo, () => ToggleBackdrop(true), () => videoPlayer != null, () => viewOptions.showVideo);
        }

        bool fullPreview;
        void ToggleFullscreen()
        {
            fullPreview=!fullPreview;
            MenuRoot.Q("workspace").EnableInClassList("fullscreen-preview",fullPreview);
            MenuRoot.Q("help-line").EnableInClassList("hidden",fullPreview);
            MenuRoot.Q("workspace").Focus();
            ApplyView();
        }

        void InitView()
        {
            infoLabel = new Label { pickingMode = PickingMode.Ignore }; viewport.Add(infoLabel);
            infoLabel.style.position = Position.Absolute; infoLabel.style.left = 8; infoLabel.style.top = 30;
            Camera.onPreCull += PrepareViewRender; Camera.onPreRender += BeginViewRender; Camera.onPostRender += EndViewRender;
            ApplyFrameLimit(); ApplyFiltering(); UpdateViewInfo(); InitBackdrop();
        }

        void PrepareViewRender(Camera c)
        {
            if (c != previewCamera) return;
            SyncRenderLamps();
            PositionCameraProps();
            PrepareLyricText();
            PrepareCameraFinish();
            PrepareForeground();
        }

        const int ForegroundLayer = 28;
        CommandBuffer foregroundCommands;
        readonly List<Material> foregroundMaterials = new();

        void PrepareForeground()
        {
            foregroundCommands?.Clear();
            if (motionPreviewRender || !props.Exists(p => p.Object.activeSelf && p.Object.layer == ForegroundLayer)) return;
            if (foregroundCommands == null)
            {
                foregroundCommands = new CommandBuffer { name = "画面最前面" };
                previewCamera.AddCommandBuffer(CameraEvent.AfterEverything, foregroundCommands);
            }
            foregroundCommands.SetRenderTarget(BuiltinRenderTextureType.CameraTarget);
            foregroundCommands.ClearRenderTarget(true, false, Color.clear);
            foreach (var prop in props)
            {
                if (prop.Object.layer != ForegroundLayer) continue;
                foreach (var renderer in prop.Renderers)
                {
                    if (!renderer.enabled || !renderer.gameObject.activeInHierarchy || renderer.forceRenderingOff) continue;
                    renderer.GetSharedMaterials(foregroundMaterials);
                    for (int i = 0; i < foregroundMaterials.Count; i++)
                        foregroundCommands.DrawRenderer(renderer, foregroundMaterials[i], i, 0);
                }
            }
            foregroundMaterials.Clear();
        }
        void BeginViewRender(Camera c) { if (c == previewCamera) { originalWireframe = GL.wireframe; if (viewOptions.wireframe) GL.wireframe = true; } }
        void EndViewRender(Camera c) { if (c == previewCamera) GL.wireframe = originalWireframe; }
        void ApplyFrameLimit() { QualitySettings.vSyncCount = 0; Application.targetFrameRate = savePower && !Application.isFocused && !lastToolFocus ? 5 : fpsLimit; }
        void OnApplicationFocus(bool focus) { ApplyFrameLimit(); ReleaseWorkspaceInput(focus); if (!focus) CloseMenu(); }
        void ApplyFiltering() => QualitySettings.anisotropicFiltering = viewOptions.noAniso ? AnisotropicFiltering.Disable : AnisotropicFiltering.ForceEnable;
        void UpdateViewInfo()
        {
            if (infoLabel == null) return;
            infoLabel.EnableInClassList("hidden", !viewOptions.information);
            if (viewOptions.information) infoLabel.text = "フレーム " + frame + "　" + (modelMode ? actor.label : SceneModeName);
        }
        void DisposeView()
        {
            if (foregroundCommands != null)
            {
                if (previewCamera != null) previewCamera.RemoveCommandBuffer(CameraEvent.AfterEverything, foregroundCommands);
                foregroundCommands.Release();
                foregroundCommands = null;
            }
            Camera.onPreCull -= PrepareViewRender; Camera.onPreRender -= BeginViewRender; Camera.onPostRender -= EndViewRender;
            DisposeCameraFinish(); previewHistory.Dispose();movieHistory.Dispose();
            accessoryMaterials.Clear();foreach(var prop in props)if(prop.Object!=null)Destroy(prop.Object);
            previewWindowId=0; RestoreModelDisplay(); DisposeBackdrop();
        }
        void RestoreModelDisplay()
        {
            foreach (var entry in actor.originals) if (entry.Key != null) entry.Key.sharedMaterials = entry.Value;
            foreach (var mat in actor.ghosts) Destroy(mat);
            actor.originals.Clear(); actor.ghosts.Clear();
        }
        void ApplyModelDisplay()
        {
            boundLookRevision = materialInspectorRevision = -1;
            RestoreModelDisplay();
            foreach (var r in actor.shadowCasters)
            {
                r.forceRenderingOff = viewOptions.hidden;
                var materials = r.sharedMaterials;
                if (!viewOptions.translucent && !materials.Any(m=>m!=null && actor.modelOverrides.toons.Any(t=>t.material==m.name))) continue;
                actor.originals[r] = materials;
                r.sharedMaterials = materials.Select(m => {
                    if (m == null) return null;
                    var toon=actor.modelOverrides.toons.Find(t=>t.material==m.name);
                    if(toon!=null && !viewOptions.translucent) {
                        var replacement=new Material(Resources.Load<Shader>("MmdToon"));actor.ghosts.Add(replacement);
                        if(m.HasProperty("_MainTex")){replacement.mainTexture=m.mainTexture;replacement.mainTextureOffset=m.mainTextureOffset;replacement.mainTextureScale=m.mainTextureScale;}
                        replacement.color=m.HasProperty("_Color")?m.color:Color.white;
                        replacement.SetTexture("_Ramp",ToonImage(toon));return replacement;
                    }
                    if(!viewOptions.translucent)return m;
                    var ghost = new Material(Shader.Find("Standard")); actor.ghosts.Add(ghost);
                    if (m.HasProperty("_MainTex")) { ghost.mainTexture = m.mainTexture; ghost.mainTextureScale = m.mainTextureScale; ghost.mainTextureOffset = m.mainTextureOffset; }
                    var color = m.HasProperty("_Color") ? m.color : Color.white; color.a *= .5f; ghost.color = color;
                    ghost.SetFloat("_Mode", 2); ghost.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
                    ghost.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha); ghost.SetInt("_ZWrite", 0);
                    ghost.EnableKeyword("_ALPHABLEND_ON"); ghost.renderQueue = (int)RenderQueue.Transparent;
                    return ghost;
                }).ToArray();
            }
            RedrawOverlay();
        }

        bool HasOutline(string property) => actor.shadowCasters.SelectMany(r => actor.originals.TryGetValue(r, out var a) ? a : r.sharedMaterials)
            .Any(m => m != null && m.HasProperty(property));
        void ShadowSettings()
        {
            ShowDialog("地面影色設定", out var body);
            var slider = new Slider("明るさ", 0, 2) { value = groundBrightness, showInputField = true };
            body.Add(slider); slider.RegisterValueChangedCallback(e => { groundBrightness = e.newValue; ApplyShadow(shadowTrack.Current); });
            for(int i=0;i<3;i++){
                int ch=i;var f=new SliderInt("RGB"[i].ToString(),0,255){value=Mathf.RoundToInt(viewOptions.shadowTint[i]*255),showInputField=true};
                body.Add(f);f.RegisterValueChangedCallback(e=>{viewOptions.shadowTint[ch]=e.newValue/255f;ApplyShadow(shadowTrack.Current);});
            }
            Action(body, "閉じる", true, CloseDialog);
        }
        void EdgeSettings()
        {
            ShowDialog("エッジ太さ", out var body);
            var slider = new Slider("太さ", 0, 1) { value = Mathf.Max(0, viewOptions.edgeWidth), showInputField = true };
            body.Add(slider); slider.RegisterValueChangedCallback(e => { viewOptions.edgeWidth = e.newValue; ApplyModelDisplay(); });
            Action(body, "閉じる", true, CloseDialog);
        }
        void EdgeColorSettings()
        {
            ShowDialog("エッジ色", out var body);
            for (int i = 0; i < 3; i++) {
                int channel = i;
                var slider = new SliderInt("RGB"[i].ToString(), 0, 255) { value = Mathf.RoundToInt(viewOptions.edgeColor[i]*255), showInputField = true };
                body.Add(slider); slider.RegisterValueChangedCallback(e => {
                    viewOptions.edgeColor[channel] = e.newValue / 255f; viewOptions.customEdgeColor = true; ApplyModelDisplay();
                });
            }
            Action(body, "閉じる", true, CloseDialog);
        }

        const int BackdropLimit = 128 * 1024 * 1024;
        const string BackdropVideoFilter = "avi;mp4;mov";
        static readonly string[] BackdropVideoExtensions = BackdropVideoFilter.Split(';');
        Texture2D backdropImage;
        BackdropVideo backdropVideo;
        VideoPlayer videoPlayer => backdropVideo?.Player;
        Material backdropMaterial;
        static readonly int BackdropAspect = Shader.PropertyToID("_Aspect");
        static readonly int BackdropBorder = Shader.PropertyToID("_Border");
        static readonly int BackdropPlacementProperty = Shader.PropertyToID("_Placement");
        CommandBuffer backdropCommands;
        byte[] imageBytes, videoBytes;
        Texture lastBackdrop;
        bool gradientBackdrop;
        void InitBackdrop()
        {
            backdropMaterial = new Material(Resources.Load<Shader>("Backdrop"));
            backdropCommands = new CommandBuffer { name = "MMD背景" };
            previewCamera.AddCommandBuffer(CameraEvent.BeforeForwardOpaque, backdropCommands);
            UpdateBackdrop();
        }
        void LoadBackdrop(string path, bool video)
        {
            if (new FileInfo(path).Length > BackdropLimit) throw new IOException("背景ファイルは128 MiBまでです。");
            string name = Path.GetFileName(path);
            byte[] bytes = File.ReadAllBytes(path);
            if (video)
            {
                RunProjectAction(LoadBackdropVideoAsync(name, bytes));
                return;
            }
            var before = (viewOptions.imageName, imageBytes, viewOptions.showImage);
            SetBackdropImage(name, bytes, true);
            PushOperation(cameraTrack, (_, forward) => {
                if (forward) SetBackdropImage(name, bytes, true);
                else SetBackdropImage(before.imageName, before.imageBytes, before.showImage);
            });
        }

        void ToggleBackdrop(bool video)
        {
            bool before = video ? viewOptions.showVideo : viewOptions.showImage;
            void Show(bool value)
            {
                if (video) { viewOptions.showVideo = value; SyncVideo(frame); }
                else viewOptions.showImage = value;
                UpdateBackdrop();
            }
            Show(!before);
            PushOperation(cameraTrack, (_, forward) => Show(forward != before));
        }

        void SetBackdropImage(string name, byte[] bytes, bool show)
        {
            if (bytes != imageBytes)
            {
                Texture2D texture = bytes == null ? null : AccessoryTexture(name, bytes);
                if (backdropImage != null) Destroy(backdropImage);
                backdropImage = texture;
                imageBytes = bytes;
            }
            viewOptions.imageName = name;
            viewOptions.showImage = show;
            UpdateBackdrop();
        }

        async Task LoadBackdropVideoAsync(string name, byte[] bytes)
        {
            try
            {
                using var operation = BeginProjectOperation();
                var before = (viewOptions.videoName, videoBytes, viewOptions.showVideo);
                await SetBackdropVideoAsync(name, bytes, true);
                undo.Push(new[] { new KeyChange {
                    Track = cameraTrack, Frame = frame,
                    ReplayAsync = forward => forward ? SetBackdropVideoAsync(name, bytes, true) :
                        SetBackdropVideoAsync(before.videoName, before.videoBytes, before.showVideo)
                } });
                redo.Clear();
                RefreshKeyButtons();
            }
            catch (Exception ex) { if (this != null) ReportActionError("", ex); }
        }

        sealed class BackdropVideo : IDisposable
        {
            internal readonly VideoPlayer Player;
            internal readonly string FilePath;
            internal long ReadyFrame = -1, RequestedFrame = -1;
            internal string Error;

            internal BackdropVideo(GameObject rig, string extension)
            {
                FilePath = Path.Combine(Application.temporaryCachePath, Guid.NewGuid().ToString("N") + extension);
                Player = rig.AddComponent<VideoPlayer>();
                Player.playOnAwake = false;
                Player.renderMode = VideoRenderMode.APIOnly;
                Player.audioOutputMode = VideoAudioOutputMode.None;
                Player.sendFrameReadyEvents = true;
                Player.prepareCompleted += Prepared;
                Player.frameReady += FrameReady;
                Player.errorReceived += Failed;
            }

            static void Prepared(VideoPlayer player) => player.Play();
            void Failed(VideoPlayer player, string message) => Error = message;

            void FrameReady(VideoPlayer player, long index)
            {
                if (RequestedFrame < 0)
                {
                    player.Pause();
                    RequestedFrame = index;
                }
                ReadyFrame = index;
            }

            public void Dispose()
            {
                if (Player != null)
                {
                    Player.prepareCompleted -= Prepared;
                    Player.frameReady -= FrameReady;
                    Player.errorReceived -= Failed;
                    Player.sendFrameReadyEvents = false;
                    Player.Stop();
                    Player.enabled = false;
                    Destroy(Player);
                }
                try { File.Delete(FilePath); }
                catch (IOException ex) { Debug.LogWarning(ex.Message); }
            }
        }

        async Task SetBackdropVideoAsync(string name, byte[] bytes, bool show)
        {
            if (bytes != videoBytes)
            {
                BackdropVideo next = null;
                if (bytes != null)
                {
                    string ext = Path.GetExtension(name);
                    if (string.IsNullOrEmpty(ext) || !BackdropVideoExtensions.Contains(ext.Substring(1), StringComparer.OrdinalIgnoreCase))
                        throw new InvalidDataException("背景動画には AVI・MP4・MOV を指定してください。");
                    next = new BackdropVideo(previewRig, ext);
                    try
                    {
                        File.WriteAllBytes(next.FilePath, bytes);
                        next.Player.url = next.FilePath;
                        next.Player.Prepare();
                        double limit = Time.realtimeSinceStartupAsDouble + 10;
                        while (next.ReadyFrame < 0 || next.Player.texture == null)
                        {
                            if (next.Error != null || Time.realtimeSinceStartupAsDouble >= limit)
                                throw new InvalidDataException("背景動画読込失敗　" + name + "　" + (next.Error ?? "タイムアウト") + "（MP4・MOV は H.264 を推奨）");
                            await Task.Yield();
                            if (this == null) throw new OperationCanceledException();
                        }
                    }
                    catch { next.Dispose(); throw; }
                }
                ReplaceBackdropVideo(next, bytes);
            }
            viewOptions.videoName = name;
            viewOptions.showVideo = show;
            SyncVideo(frame);
            UpdateBackdrop();
            RedrawOverlay();
        }

        void ReplaceBackdropVideo(BackdropVideo next, byte[] bytes)
        {
            var previous = backdropVideo;
            backdropVideo = next;
            videoBytes = bytes;
            if (previous == null) return;
            UpdateBackdrop();
            UpdateScreenMaterials();
            previous.Dispose();
        }

        async Task CloseBackdropVideoAsync()
        {
            StopPlayback();
            var video = backdropVideo;
            double limit = Time.realtimeSinceStartupAsDouble + 2;
            while (video.ReadyFrame != video.RequestedFrame && video.Error == null && Time.realtimeSinceStartupAsDouble < limit)
                await Task.Yield();
            ReplaceBackdropVideo(null, null);
            while (video.Player != null) await Task.Yield();
        }

        int viewportBackground;

        void CycleViewportBackground()
        {
            viewportBackground = (viewportBackground + 1) % 4;
            UpdateBackdrop();
        }

        void UpdateBackdrop()
        {
            Texture video = videoPlayer != null ? videoPlayer.texture : null;
            var backdrop = MovieOutputView.Backdrop(exporting, viewOptions.black,
                viewOptions.showImage, backdropImage != null, viewOptions.showVideo && (viewOptions.trace?.mode ?? 0) == 0, video != null);
            int background = exporting ? 0 : viewportBackground;
            previewCamera.backgroundColor = background switch {
                1 => Color.black,
                2 => new Color(.2f, .2f, .2f),
                3 => new Color(.65f, .65f, .65f),
                _ => backdrop.Black ? Color.black : Color.white
            };
            if (backdropCommands == null) return;
            Texture texture = backdrop.Kind == MovieBackdrop.Video ? video : backdrop.Kind == MovieBackdrop.Image ? backdropImage : null;
            if (texture != null) {
                float imageAspect = texture.width / (float)texture.height;
                backdropMaterial.SetFloat(BackdropAspect, imageAspect / previewCamera.aspect);
                backdropMaterial.SetColor(BackdropBorder, previewCamera.backgroundColor);
                var placement = CurrentBackdropPlacement(backdrop.Kind == MovieBackdrop.Video);
                var transform = new Vector4(placement.x, placement.y, placement.scale, 0);
                if (ShowShotGate)
                {
                    var gate = ShotGateFraction;
                    transform.x *= gate.Width;
                    transform.y *= gate.Height;
                    transform.z *= gate.Width * Mathf.Max(1, previewCamera.aspect / imageAspect) /
                        Mathf.Max(1, MovieOutputView.Aspect(movie.width, movie.height) / imageAspect);
                }
                backdropMaterial.SetVector(BackdropPlacementProperty, transform);
            }
            bool gradient = background == 0 && backdrop.Kind == MovieBackdrop.Gradient;
            if (lastBackdrop == texture && gradientBackdrop == gradient) return;
            lastBackdrop = texture;
            gradientBackdrop = gradient;
            backdropCommands.Clear();
            if (texture != null) backdropCommands.Blit(texture, BuiltinRenderTextureType.CameraTarget, backdropMaterial, 0);
            else if (gradient) backdropCommands.Blit(Texture2D.whiteTexture, BuiltinRenderTextureType.CameraTarget, backdropMaterial, 1);
        }
        long VideoFrameAt(float time) => BackdropPlacement.VideoFrame(ReferenceSeconds(time, videoPlayer.length),
            videoPlayer.frameRate, videoPlayer.frameCount);

        void SyncVideo(float time)
        {
            if ((viewOptions.showVideo || screenMode == 3) && videoPlayer != null && videoPlayer.isPrepared && videoPlayer.canSetTime)
            {
                long desired = VideoFrameAt(time);
                if (desired == backdropVideo.RequestedFrame) return;
                backdropVideo.RequestedFrame = desired;
                backdropVideo.ReadyFrame = -1;
                videoPlayer.frame = desired;
            }
        }

        async Task WaitForBackdropAsync(float time)
        {
            if (videoPlayer == null || (screenMode != 3 && (!viewOptions.showVideo || (viewOptions.trace?.mode ?? 0) != 0))) return;
            SyncVideo(time);
            long desired = VideoFrameAt(time);
            double limit = Time.realtimeSinceStartupAsDouble + 10;
            while (backdropVideo.ReadyFrame != desired || videoPlayer.texture == null)
            {
                if (cancelExport) return;
                if (backdropVideo.Error != null || Time.realtimeSinceStartupAsDouble >= limit)
                    throw new IOException("背景動画 " + viewOptions.videoName + " のフレーム " + desired + " を取得できません。 " + backdropVideo.Error);
                await Task.Yield();
                if (this == null) throw new OperationCanceledException();
            }
            UpdateBackdrop();
        }
        void DisposeBackdrop()
        {
            if (previewCamera != null && backdropCommands != null) previewCamera.RemoveCommandBuffer(CameraEvent.BeforeForwardOpaque, backdropCommands);
            backdropCommands?.Release(); backdropCommands = null;
            if (backdropImage != null) Destroy(backdropImage);
            backdropVideo?.Dispose();
            if (backdropMaterial != null) Destroy(backdropMaterial);
        }
    }
}
