using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace AvaAvaDance
{
    public sealed partial class DanceApp : MonoBehaviour
    {
        private PanelSettings panel;
        private VisualElement timeline, viewport, bone, morph, camera, light, accessory;
        private Label status, viewportTitle, viewportNote;
        private DropdownField modeField;
        private IntegerField frameField;
        private int frame;
        private bool modelMode;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSplashScreen)]
        private static void OnBeforeSplash()
        {
            if (!NativeDesktopActive && !Application.isBatchMode)
            {
                if (!Application.isEditor) Application.Quit();
                return;
            }
            // Start pure-managed background verification, pass parsing, and JIT warm-up
            // so they finish completely during Unity's splash screen.
            Import.OfficialShaderStore.BeginPreload();
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Boot()
        {
            if (!NativeDesktopActive && !Application.isBatchMode)
            {
                if (!Application.isEditor) Application.Quit();
                return;
            }
            if (FindObjectOfType<DanceApp>() == null)
                new GameObject("AvaAvaDance").AddComponent<DanceApp>();
        }

        private void OnEnable()
        {
            var startup = System.Array.IndexOf(System.Environment.GetCommandLineArgs(), "-avaStartupTiming") >= 0
                ? System.Diagnostics.Stopwatch.StartNew() : null;
            var startupPhases = startup != null ? new List<string>() : null;
            void StartupPhase(string name)
            {
                if (startup != null) startupPhases.Add("AVA_STARTUP " + name + " " + startup.Elapsed.TotalMilliseconds.ToString("F3", System.Globalization.CultureInfo.InvariantCulture));
            }
            StartupPhase("begin");
            var savedPanel = Resources.Load<PanelSettings>("MainPanel");
            panel = savedPanel != null ? Instantiate(savedPanel) : ScriptableObject.CreateInstance<PanelSettings>();
            panel.scaleMode = PanelScaleMode.ConstantPixelSize;
            var japaneseFont = Resources.Load<Font>("MPLUS1p-Regular");
            if (japaneseFont != null)
            {
                var textSettings = ScriptableObject.CreateInstance<PanelTextSettings>();
                // In desktop host mode the native UI renders all visible text; Unity only needs
                // unhinted font metrics for layout, avoiding 90px SDFAA CPU rasterization on frame 1.
                textSettings.defaultFontAsset = NativeDesktopActive
                    ? UnityEngine.TextCore.Text.FontAsset.CreateFontAsset(japaneseFont, 16, 1, UnityEngine.TextCore.LowLevel.GlyphRenderMode.SMOOTH, 256, 256)
                    : UnityEngine.TextCore.Text.FontAsset.CreateFontAsset(japaneseFont);
                panel.textSettings = textSettings;
            }
            panel.themeStyleSheet = Resources.Load<ThemeStyleSheet>("ClassicTheme");
            float initialWidth = 1280, initialHeight = 900;
            if (NativeDesktopActive && TryParseInitialDesktopSize(out float hostW, out float hostH, out float hostScale))
            {
                initialWidth = desktopWidth = hostW;
                initialHeight = desktopHeight = hostH;
                desktopScale = hostScale;
            }
            ResizeNativeLayout(initialWidth, initialHeight);
            var document = gameObject.AddComponent<UIDocument>();
            document.panelSettings = panel;
            var root = document.rootVisualElement;
            root.AddToClassList("root");
            root.RegisterCallback<KeyDownEvent>(MainMenuKey,TrickleDown.TrickleDown);
            root.styleSheets.Add(Resources.Load<StyleSheet>("Classic"));
            StartupPhase("panel");
            var scroll = new ScrollView(ScrollViewMode.VerticalAndHorizontal);
            scroll.style.flexGrow = 1;
            root.Add(scroll);
            var workspace = scroll.contentContainer;
            workspace.name = "workspace";
            workspace.AddToClassList("workspace");
            workspace.style.flexGrow = 0;
            float lastWorkspaceWidth = -1, lastWorkspaceHeight = -1;
            void ResizeWorkspace()
            {
                float width = scroll.contentViewport.contentRect.width;
                float height = scroll.contentViewport.contentRect.height;
                if (width <= 0 || height <= 0) return;
                if (Mathf.Approximately(width, lastWorkspaceWidth) && Mathf.Approximately(height, lastWorkspaceHeight)) return;
                lastWorkspaceWidth = width;
                lastWorkspaceHeight = height;
                workspace.style.width = Mathf.Max(0, width);
                ResizeAnimationWorkspace(workspace, width, height);
            }
            root.RegisterCallback<GeometryChangedEvent>(_ => ResizeWorkspace());
            scroll.RegisterCallback<GeometryChangedEvent>(_ => ResizeWorkspace());
            scroll.contentViewport.RegisterCallback<GeometryChangedEvent>(_ => ResizeWorkspace());
            workspace.focusable = true;
            BuildAnimationWorkspace(workspace);
            if (NativeDesktopActive && desktopWidth > 0 && desktopHeight > 0)
            {
                lastWorkspaceWidth = desktopWidth;
                lastWorkspaceHeight = desktopHeight;
                workspace.style.width = desktopWidth;
                ResizeAnimationWorkspace(workspace, desktopWidth, desktopHeight);
            }
            StartupPhase("workspace");
            status = new Label("準備完了");
            var help = Box(root, "help-line", "help-line", "row");
            status.name = "status"; status.AddToClassList("status"); help.Add(status);
            var hint = new Label { name = "hover-help", pickingMode = PickingMode.Ignore };
            help.Add(hint);
            root.RegisterCallback<PointerOverEvent>(e => {
                string text = "";
                for (var item = e.target as VisualElement; item != null && item != root; item = item.parent)
                {
                    if (string.IsNullOrEmpty(item.tooltip)) continue;
                    text = item.tooltip; break;
                }
                hint.text = text;
            });
            root.RegisterCallback<PointerLeaveEvent>(_ => hint.text = "");
            SetupAvatarImport(workspace.Q("model"), viewport);
            StartupPhase("shaders");
            EnsurePreview();
            StartupPhase("preview");
            BuildSceneTracks(); InitEnvironment(); InitView(); InitSurfaceRendering();
            StartupPhase("scene");
            ChangeMode(false); ApplyProfile(true); ResizeWorkspace(); workspace.schedule.Execute(workspace.Focus); MarkSaved();
            StartupPhase("profile");
            Application.wantsToQuit += QuitProject;
            StartMcp();
            StartNativeDesktop();
            StartupPhase("ready");
            if (startupPhases != null) Debug.Log(string.Join("\n", startupPhases));
        }

        private const string SceneModeName = "カメラ・照明・アクセサリ";
        private Button modeSwitch;
        private Toggle visibilityToggle;

        private void ChangeMode(bool model)
        {
            modelMode = model && actor.avatar != null;
            modeField.choices = new List<string> { SceneModeName }; foreach(var item in drawOrder) modeField.choices.Add(item.label);
            modeField.SetValueWithoutNotify(modelMode ? actor.label : SceneModeName);
            modeField.SetEnabled(actor.avatar != null);
            modeSwitch.text = modelMode ? "カメラ編集へ" : "モデル編集へ";
            modeSwitch.tooltip = modelMode ? "編集中のモデル: "+actor.label+"。カメラ編集に切り替えます。" :
                actor.avatar == null ? "現在はカメラ編集です。モデルを読み込むと切り替えられます。" : "現在はカメラ編集です。モデル編集に切り替えます。";
            modeSwitch.SetEnabled(actor.avatar != null);
            visibilityToggle.SetEnabled(actor.avatar != null);
            visibilityToggle.SetValueWithoutNotify(actor.avatar != null && actor.avatar.activeSelf);
            bone.EnableInClassList("hidden", !modelMode); morph.EnableInClassList("hidden", !modelMode);
            camera.EnableInClassList("hidden", false); light.EnableInClassList("hidden", false);
            firstRow = 0;
            SelectTrack(modelMode ? (actor.modelSelection ?? (MotionTrack)actor.selectedBone?.Track ?? actor.modelTracks.Find(t => t is MotionTrack<float>)) : sceneSelection);
            ApplyView();
        }

        private static VisualElement Box(VisualElement parent, string name, params string[] classes)
        {
            var element = new VisualElement { name = name };
            foreach (var c in classes) element.AddToClassList(c);
            parent.Add(element); return element;
        }
        private static VisualElement Panel(VisualElement parent, string type, string title)
        {
            var panel = Box(parent, type, "panel", type);
            var label = new Label(title); label.AddToClassList("header"); panel.Add(label); return panel;
        }
        private static Button Action(VisualElement parent, string text, bool enabled, System.Action callback = null)
        {
            var button = new Button(callback) { text = text, tooltip = callback != null || enabled ? text : text + "：未実装（配置確認用）" };
            button.SetEnabled(enabled); parent.Add(button); return button;
        }
        private static void Buttons(VisualElement parent, params string[] names)
        {
            var row = Box(parent, "buttons", "row");
            foreach (var name in names) Action(row, name, false);
        }
        private static DropdownField Choice(VisualElement parent, string[] choices)
        {
            var field = new DropdownField(new List<string>(choices), 0);
            if (choices.Length == 1) field.SetEnabled(false);
            parent.Add(field); return field;
        }
        private static void Line(DesktopPainter painter, Vector2 start, Vector2 end, Color color)
        {
            painter.strokeColor = color; painter.lineWidth = 1;
            painter.BeginPath(); painter.MoveTo(start); painter.LineTo(end); painter.Stroke();
        }
        private void OnDestroy() { StopNativeDesktop(); ReleaseNativeLayout(); StopMcp(); SaveWorkspacePosition(); operations?.Dispose();floatingTime?.Dispose();floatingWave?.Dispose(); DisposeExtensions(); DisposeSurfaceRendering(); Application.wantsToQuit -= QuitProject; if (soundtrack != null && soundtrack.clip != null) Destroy(soundtrack.clip); DisposeView(); DisposePreview(); if (panel != null) Destroy(panel); }
    }
}
