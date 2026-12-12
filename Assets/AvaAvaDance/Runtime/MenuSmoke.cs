using MmdText = Ava.Extensions.MmdText;
using System;
using System.Collections;
using System.IO;
using System.Linq;
using UnityEngine;
using AvaAvaDance.Bindings;

namespace AvaAvaDance
{
    public sealed partial class DanceApp
    {
        static byte[] VsqFixture()
        {
            var text=MmdText.Encode("DM:0000:[Master]\nPreMeasure=0\n[EventList]\n0=ID#0001\n[ID#0001]\nLength=480\nLyricHandle=h#0001\n[h#0001]\nL0=\"あ\",\"a\"\n");
            using var s=new MemoryStream();using var w=new BinaryWriter(s);
            w.Write(new byte[]{77,84,104,100,0,0,0,6,0,0,0,1,1,224,77,84,114,107});
            byte[] len=text.Length<128?new[]{(byte)text.Length}:new[]{(byte)(128+(text.Length>>7)),(byte)(text.Length&127)};
            int size=7+3+len.Length+text.Length+4;
            w.Write(new byte[]{0,0,(byte)(size>>8),(byte)size,0,255,81,3,7,161,32,0,255,1});
            w.Write(len);w.Write(text);w.Write(new byte[]{0,255,47,0});return s.ToArray();
        }

        void CheckVsqxLipSync(string dir)
        {
            void Check(bool ok, string what) { if (!ok) throw new InvalidOperationException("VSQX: " + what); }
            var lips = morphGroups[1].Tracks;
            var tracks = new[] { "あ", "IH", "vrc.v_ou", "ee", "o" }
                .Select(name => new MotionTrack<float>("表情：" + name, 0, Mathf.Lerp, _ => {})).ToArray();
            lips.InsertRange(0, tracks); actor.modelTracks.AddRange(tracks);
            try
            {
                foreach (bool v3 in new[] { true, false })
                {
                    string root = v3 ? "vsq3" : "vsq4", pos = v3 ? "posTick" : "t", dur = v3 ? "durTick" : "dur";
                    string part = v3 ? "musicalPart" : "vsPart", lyric = v3 ? "lyric" : "y", phones = v3 ? "phnms" : "p";
                    string Note(int t, int length, string y, string p) => $"<note><{pos}>{t}</{pos}><{dur}>{length}</{dur}><{lyric}>{y}</{lyric}><{phones}>{p}</{phones}></note>";
                    string Part(int t, string notes) => $"<{part}><{pos}>{t}</{pos}><playTime>1440</playTime>{notes}</{part}>";
                    string xml = $"<{root} xmlns=\"http://www.yamaha.co.jp/vocaloid/schema/{root}/\"><masterTrack><resolution>480</resolution><preMeasure>1</preMeasure>" +
                        (v3 ? "<timeSig><posMes>0</posMes><nume>3</nume><denomi>4</denomi></timeSig>" : "<timeSig><m>0</m><nu>3</nu><de>4</de></timeSig>") +
                        $"<tempo><{pos}>0</{pos}><{(v3 ? "bpm" : "v")}>12000</{(v3 ? "bpm" : "v")}></tempo>" +
                        $"<tempo><{pos}>1920</{pos}><{(v3 ? "bpm" : "v")}>6000</{(v3 ? "bpm" : "v")}></tempo></masterTrack><vsTrack>" +
                        Part(1680, Note(0, 480, "か", "k a") + Note(480, 480, "い", "i")) +
                        Part(2880, Note(0, 240, "う", "M") + Note(240, 240, "え", "") + Note(480, 240, "お", "o")) + $"</vsTrack></{root}>";
                    string path = Path.Combine(dir, root + ".VSQX"); File.WriteAllText(path, xml);
                    SetFrame(60); int history = undo.Count;
                    Import.PackageFileDialog.AutomationChooser = (title, extensions, saving) => {
                        Check(extensions == "vsq;vsqx;tssprj" && !saving, "open filter"); return path;
                    };
                    try { Check(Execute(Command.LipSync), "menu command"); }
                    finally { Import.PackageFileDialog.AutomationChooser = null; }
                    int[] begins = { 68, 90, 135, 150, 165 }, ends = { 90, 120, 150, 165, 180 };
                    for (int i = 0; i < tracks.Length; i++)
                        Check(Equals(tracks[i].KeyAt(begins[i]), 1f) && Equals(tracks[i].KeyAt(ends[i]), 0f),
                            root + " timing/vowel " + i);
                    Check(undo.Count == history + 1, "single undo transaction");
                    ApplyHistory(false); Check(tracks[0].KeyAt(68) == null, "undo");
                    ApplyHistory(true); Check(Equals(tracks[0].KeyAt(68), 1f), "redo");
                    int before = undo.Count, keys = tracks.Sum(t => t.Frames.Count());
                    File.WriteAllText(path, xml.Replace(v3 ? "<durTick>480</durTick>" : "<dur>480</dur>", v3 ? "<durTick>0</durTick>" : "<dur>0</dur>"));
                    try { ImportLipSync(path); throw new Exception("Accepted malformed VSQX"); }
                    catch (InvalidDataException) {}
                    Check(undo.Count == before && tracks.Sum(t => t.Frames.Count()) == keys, "invalid file is atomic");
                    File.WriteAllText(path, xml); SetFrame(MaxFrame);
                    try { ImportLipSync(path); throw new Exception("Accepted out-of-range VSQX"); }
                    catch (InvalidDataException) {}
                    Check(undo.Count == before && tracks.Sum(t => t.Frames.Count()) == keys, "frame limit is atomic");
                    ApplyHistory(false);
                }
                Debug.Log("AVA_VSQX_LIP_SYNC PASS V3/V4 menu/filter, vowels, tempo, premeasure, parts, offset, undo/redo and atomic errors");
            }
            finally
            {
                Import.PackageFileDialog.AutomationChooser = null;
                foreach (var track in tracks) { lips.Remove(track); actor.modelTracks.Remove(track); }
                DiscardHistory(undo, t => tracks.Contains(t)); DiscardHistory(redo, t => tracks.Contains(t));
                SetFrame(0);
            }
        }
        static byte[] TssprjFixture()
        {
            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream);
            void Count(int n) {
                int width = n > 255 ? 2 : n > 0 ? 1 : 0;
                writer.Write((byte)width);
                for (int i = 0; i < width; i++) writer.Write((byte)(n >> (i * 8)));
            }
            void Text(string text) { writer.Write(System.Text.Encoding.UTF8.GetBytes(text)); writer.Write((byte)0); }
            void Node(string name, int attributes) { Text(name); Count(attributes); }
            void Integer(string name, int value) { Text(name); Count(5); writer.Write((byte)1); writer.Write(value); }
            void String(string name, string value) {
                Text(name); Count(System.Text.Encoding.UTF8.GetByteCount(value) + 2); writer.Write((byte)5); Text(value);
            }
            Node("StateInformation", 0); Count(1); Node("Song", 0); Count(2);
            Node("Tempo", 0); Count(2);
            foreach (int clock in new[] { 0, 960 }) {
                Node("Sound", 2); Integer("Clock", clock); Integer("Tempo", clock == 0 ? 120 : 60); Count(0);
            }
            Node("Score", 0); Count(5);
            int[] starts = { 480, 1440, 2400, 2880, 3360 };
            string[] phones = { "k,a", "sh,i", "u", "", "o" };
            for (int i = 0; i < starts.Length; i++) {
                Node("Note", i == 3 ? 3 : 4); Integer("Clock", starts[i]); Integer("Duration", i == 0 ? 960 : 480);
                String("Lyric", "あいうえお"[i].ToString());
                if (i != 3) String("Phoneme", phones[i]);
                Count(0);
            }
            return stream.ToArray();
        }
        void CheckTssprjLipSync(string dir)
        {
            void Check(bool ok, string what) { if (!ok) throw new InvalidOperationException("TSSPRJ: " + what); }
            var lips = morphGroups[1].Tracks;
            var tracks = new[] { "あ", "IH", "vrc.v_ou", "ee", "o" }
                .Select(name => new MotionTrack<float>("表情：" + name, 0, Mathf.Lerp, _ => {})).ToArray();
            lips.InsertRange(0, tracks); actor.modelTracks.AddRange(tracks);
            bool profile = ribbonProfile;
            var chooser = Import.PackageFileDialog.AutomationChooser;
            string path = Path.Combine(dir, "lip.TSSPRJ");
            byte[] bytes = TssprjFixture();
            try
            {
                foreach (bool moving in new[] { false, true })
                {
                    ApplyProfile(moving); File.WriteAllBytes(path, bytes); SetFrame(60);
                    tracks[0].Write(68, .25f);
                    int history = undo.Count;
                    Import.PackageFileDialog.AutomationChooser = (title, extensions, saving) => {
                        Check(extensions == "vsq;vsqx;tssprj" && !saving, "open filter"); return path;
                    };
                    try { Check(Execute(Command.LipSync), "menu command"); }
                    finally { Import.PackageFileDialog.AutomationChooser = chooser; }
                    int[] begins = { 68, 90, 120, 135, 150 }, ends = { 90, 105, 135, 150, 165 };
                    for (int i = 0; i < tracks.Length; i++)
                        Check(Equals(tracks[i].KeyAt(begins[i]), 1f) && Equals(tracks[i].KeyAt(ends[i]), 0f), "timing/vowel " + i);
                    Check(undo.Count == history + 1, "single undo transaction");
                    ApplyHistory(false);
                    Check(Equals(tracks[0].KeyAt(68), .25f) && tracks[0].KeyAt(90) == null &&
                        tracks.Skip(1).All(t => t.Frames.Count == 1), "undo restores overwritten key and removes new keys");
                    ApplyHistory(true); Check(Equals(tracks[0].KeyAt(68), 1f), "redo");
                    int before = undo.Count, keys = tracks.Sum(t => t.Frames.Count);
                    File.WriteAllBytes(path, bytes.Take(bytes.Length - 1).ToArray());
                    try { ImportLipSync(path); throw new Exception("Accepted truncated TSSPRJ"); }
                    catch (InvalidDataException) {}
                    Check(undo.Count == before && tracks.Sum(t => t.Frames.Count) == keys, "invalid file is atomic");
                    File.WriteAllBytes(path, bytes); SetFrame(MaxFrame - 100);
                    try { ImportLipSync(path); throw new Exception("Accepted out-of-range TSSPRJ"); }
                    catch (InvalidDataException) {}
                    Check(undo.Count == before && tracks.Sum(t => t.Frames.Count) == keys, "frame limit after valid notes is atomic");
                    ApplyHistory(false);
                }
                Debug.Log("AVA_TSSPRJ_LIP_SYNC PASS both layouts, menu/filter, vowels, tempo changes, offset, undo/redo and atomic errors");
            }
            finally
            {
                Import.PackageFileDialog.AutomationChooser = chooser;
                foreach (var track in tracks) { lips.Remove(track); actor.modelTracks.Remove(track); }
                DiscardHistory(undo, t => tracks.Contains(t)); DiscardHistory(redo, t => tracks.Contains(t));
                ApplyProfile(profile); SetFrame(0);
            }
        }
        IEnumerator CheckBackdropVideoFiles(string directory, string mp4, string mov, Action<string> fail)
        {
            var chooser=Import.PackageFileDialog.AutomationChooser;
            try
            {
                foreach (string source in new[] { mp4, mov })
                {
                    string name=Path.GetFileName(source);
                    string project=Path.Combine(directory,"backdrop-"+Path.GetExtension(name).Substring(1)+"."+ProjectExtension);
                    if (!File.Exists(source))
                    {
                        fail("FAIL missing background fixture: "+source); yield break;
                    }
                    byte[] original=File.ReadAllBytes(source);
                    bool picked=false;
                    Import.PackageFileDialog.AutomationChooser=(title,extensions,saving)=>{
                        picked=title=="背景動画ファイル読込" && extensions=="avi;mp4;mov" && !saving;
                        return source;
                    };
                    SetFrame(0);
                    if (!Execute(Command.LoadVideo) || !picked || videoPlayer==null ||
                        viewOptions.videoName!=name || !viewOptions.showVideo || !videoBytes.SequenceEqual(original))
                    {
                        fail("FAIL background import "+name+": "+status.text); yield break;
                    }
                    for (int pass=0;pass<2;pass++)
                    {
                        var limit=Time.realtimeSinceStartupAsDouble+10;
                        while ((videoPlayer.texture==null || lastBackdrop!=videoPlayer.texture) &&
                               Time.realtimeSinceStartupAsDouble<limit) yield return null;
                        if (videoPlayer.texture==null || lastBackdrop!=videoPlayer.texture)
                        {
                            fail("FAIL background display "+name+": "+status.text); yield break;
                        }
                        SetFrame(15);
                        limit=Time.realtimeSinceStartupAsDouble+5;
                        while (Math.Abs(videoPlayer.time-.5)>.05 &&
                               Time.realtimeSinceStartupAsDouble<limit) yield return null;
                        if (Math.Abs(videoPlayer.time-.5)>.05)
                        {
                            fail("FAIL background seek "+name+": "+videoPlayer.time); yield break;
                        }
                        if (pass!=0) continue;
                        string error=null;
                        try
                        {
                            SaveProject(project);
                            SetBackdrop(null,null,true); viewOptions.showVideo=false; UpdateBackdrop();
                            OpenProject(project);
                        }
                        catch(Exception ex) { error="FAIL background project "+name+": "+ex; }
                        if (error!=null || videoPlayer==null || viewOptions.videoName!=name ||
                            !viewOptions.showVideo || frame!=15 || !videoBytes.SequenceEqual(original))
                        {
                            fail(error??("FAIL restored background "+name)); yield break;
                        }
                    }
                }
            }
            finally { Import.PackageFileDialog.AutomationChooser=chooser; }
        }

        void CheckMenuCompatibility(string dir)
        {
            void Check(bool ok,string what) {if(!ok)throw new InvalidOperationException("MMD: "+what);}
            void Key(KeyCode key,InputModifiers modifiers=0,WorkspaceNode target=null) {
                var destination = target ?? menuLayer ?? (focusedHeading == null ? MenuRoot.Q("workspace") : menuButtons[focusedHeading.Id]);
                destination.Focus();
                destination.SendEvent(new KeyDownEvent { keyCode = key, modifiers = modifiers });
                (destination.panel == null ? MenuRoot.Q("workspace") : destination).SendEvent(new KeyUpEvent { keyCode = key, modifiers = modifiers });
            }
            string motionFilter=null;
            var chooser=Import.PackageFileDialog.AutomationChooser;
            try {
                Import.PackageFileDialog.AutomationChooser=(title,extensions,saving)=>{motionFilter=extensions;return null;};
                Execute(Command.LoadMotion);
            } finally {Import.PackageFileDialog.AutomationChooser=chooser;}
            Check(motionFilter!=null && motionFilter.Split(';').Contains("avamotion") && motionFilter.Split(';').Contains("vrma"),"public motion formats");
            try {ImportMotionFile(Path.Combine(dir,"unsupported.bin"));throw new InvalidOperationException("Unsupported motion import");}
            catch(InvalidDataException) {}
            if(!Application.isEditor && !Debug.isDebugBuild)
                Check(packages.All(p=>!p.manifest.developmentOnly),"internal reference tools hidden");
            bool sizingProfile=ribbonProfile;
            foreach(bool moving in new[]{false,true}){
                ApplyProfile(moving);
                Check(Execute(Command.MotionSizing),"built-in motion sizing command");
                Check(modal?.Q<DropdownField>("sizing-source")!=null && modal.Q<Button>("sizing-run")!=null,
                    "sizing dialog is bound in both layouts");
                CloseDialog();
            }
            ApplyProfile(false);
            Check(combinedMenus.Length>=11 && menuButtons.Count==combinedMenus.Length,"menu count");
            const InputModifiers ctrlAlt = InputModifiers.Control | InputModifiers.Alt;
            void Menu(KeyCode access)
            {
                Key(KeyCode.F10, ctrlAlt);
                Key(access);
            }
            foreach (var group in combinedMenus)
            {
                Menu((KeyCode)group.Access(englishMenus));
                Check(menuGroup?.Id == group.Id, "Menu access " + group.Access(englishMenus));
                Key(KeyCode.Escape);
            }
            foreach (var shortcut in workspaceKeys)
            {
                Check(ResolveShortcut(shortcut.Chord, GlobalArea) == shortcut.Id, "Unique shortcut " + shortcut.Id);
                Check(Enum.TryParse<KeyCode>(shortcut.Chord.Split('+').Last(), out var key) &&
                    Chord(new KeyDownEvent { keyCode = key, modifiers =
                        (shortcut.Chord.Contains("Ctrl+") ? InputModifiers.Control : 0) |
                        (shortcut.Chord.Contains("Alt+") ? InputModifiers.Alt : 0) |
                        (shortcut.Chord.Contains("Shift+") ? InputModifiers.Shift : 0) }) == shortcut.Chord, "Keyboard input " + shortcut.Chord);
            }
            Check(ResolveShortcut("Ctrl+Shift+E", GlobalArea) == null, "Maya rotate insert must not switch effects");
            Check(ResolveShortcut("Ctrl+Alt+Shift+E", GlobalArea) == "ava.mme.enabled", "Effect shortcut");
            void OpenSettings(KeyCode item)
            {
                Menu(KeyCode.W);
                Key(KeyCode.S);
                Check(submenu?.Id == Command.SettingsPreferences, "Windows > Settings/Preferences");
                Key(item);
                Check(modal != null && menuLayer == null, "settings command opens its dialog");
            }
            void ClickSetting(string name) => ClickSmokeButton(modal.Q<Button>(name));
            string previousPresets = WorkspacePreferences.GetString(OutputPresetPreference, null);
            string previousShortcuts = WorkspacePreferences.GetString(ShortcutPreference, null);
            int previousFolder = WorkspacePreferences.GetInt("RememberFileFolder", -1);
            bool rememberFolder = Import.PackageFileDialog.RememberFolder;
            bool gridBefore = gridToggle.value;
            int previousLimit = fpsLimit;
            try
            {
                OpenSettings(KeyCode.P);
                ClickSetting("preferences-category-files");
                modal.Q<Toggle>("preferences-remember-folder").value = !rememberFolder;
                ClickSetting("preferences-category-output");
                var presetName = modal.Q("output-presets").Q<TextField>();
                presetName.value = "";
                ClickSetting("preferences-category-files");
                Check(modal.Q<Toggle>("preferences-remember-folder").value != rememberFolder && Import.PackageFileDialog.RememberFolder == rememberFolder,
                    "category switching preserves the unsaved draft");
                ClickSetting("preferences-save");
                Check(modal?.Q("preferences-page-output")?.Hidden == false && Import.PackageFileDialog.RememberFolder == rememberFolder &&
                    WorkspacePreferences.GetString(OutputPresetPreference, null) == previousPresets, "invalid preset blocks every preference write and selects Output");
                presetName.value = "Preferences smoke test";
                ClickSetting("preferences-save");
                Check(modal == null && Import.PackageFileDialog.RememberFolder != rememberFolder &&
                    ReadOutputPresets().First().name == "Preferences smoke test", "valid preferences save together");
                OpenSettings(KeyCode.P);
                ClickSetting("preferences-category-files");
                modal.Q<Toggle>("preferences-remember-folder").value = rememberFolder;
                Key(KeyCode.Escape, target: modal);
                Check(modal == null && Import.PackageFileDialog.RememberFolder != rememberFolder, "Escape discards preference drafts");

                OpenSettings(KeyCode.F);
                modal.Q<DropdownField>("preferences-preview-limit").index = 2;
                Key(KeyCode.Escape, target: modal);
                Check(fpsLimit == previousLimit, "cancelled performance settings keep the preview limit");
                OpenSettings(KeyCode.F);
                modal.Q<DropdownField>("preferences-preview-limit").index = 0;
                ClickSetting("performance-settings-apply");
                Check(modal == null && fpsLimit == 30, "performance settings apply the preview limit");

                OpenSettings(KeyCode.H);
                modal.Q<DropdownField>("hotkey-command").value = "core.Grid";
                var capture = modal.Q<TextField>("hotkey-binding");
                Key(KeyCode.F8, InputModifiers.Control, capture);
                Check(capture.value == "Ctrl+F8", "hotkey capture");
                ClickSetting("hotkey-apply");
                Check(modal == null && WorkspacePreferences.GetString(ShortcutPreference).Contains("全体|core.Grid=Ctrl+F8"),
                    "hotkey is saved from the Windows menu");
                LoadKeyOverrides();
                Key(KeyCode.F8, InputModifiers.Control);
                Check(gridToggle.value != gridBefore, "saved hotkey runs its command");
                OpenSettings(KeyCode.H);
                modal.Q<DropdownField>("hotkey-scope").value = "タイムライン";
                modal.Q<DropdownField>("hotkey-command").value = "core.PlayStop";
                Check(modal.Q<TextField>("hotkey-binding").value == "Alt+V", "Inherited default shortcut");
                Key(KeyCode.F8, InputModifiers.Control, modal.Q<TextField>("hotkey-binding"));
                ClickSetting("hotkey-apply");
                Check(modal != null && modal.Q<Toggle>("hotkey-replace").style.display == DisplayStyle.Flex, "Conflict with inherited assignment");
                modal.Q<Toggle>("hotkey-replace").value = true;
                ClickSetting("hotkey-apply");
                LoadKeyOverrides();
                Check(ResolveShortcut("Ctrl+F8", "タイムライン") == "core.PlayStop" &&
                    ResolveShortcut("Ctrl+F8", "ビューポート") == "core.Grid" &&
                    ResolveShortcut("Alt+V", "タイムライン") == null, "Replace only inside timeline");
                void ChangePlaybackKey(string action)
                {
                    OpenSettings(KeyCode.H);
                    modal.Q<DropdownField>("hotkey-scope").value = "タイムライン";
                    modal.Q<DropdownField>("hotkey-command").value = "core.PlayStop";
                    ClickSetting(action);
                    ClickSetting("hotkey-apply");
                    LoadKeyOverrides();
                }
                ChangePlaybackKey("hotkey-clear");
                Check(ResolveShortcut("Alt+V", "タイムライン") == null && ResolveShortcut("Ctrl+F8", "タイムライン") == null, "Unbind");
                ChangePlaybackKey("hotkey-reset");
                Check(ResolveShortcut("Alt+V", "タイムライン") == "core.PlayStop", "Restore default");
                OpenSettings(KeyCode.M);
                Check(modal.Q<Label>("dialog-title").text == "プラグイン マネージャ", "plug-in manager entry");
            }
            finally
            {
                CloseDialog();
                if (previousPresets == null) WorkspacePreferences.DeleteKey(OutputPresetPreference);
                else WorkspacePreferences.SetString(OutputPresetPreference, previousPresets);
                if (previousShortcuts == null) WorkspacePreferences.DeleteKey(ShortcutPreference);
                else WorkspacePreferences.SetString(ShortcutPreference, previousShortcuts);
                LoadKeyOverrides();
                if (previousFolder == -1) WorkspacePreferences.DeleteKey("RememberFileFolder");
                else WorkspacePreferences.SetInt("RememberFileFolder", previousFolder);
                gridToggle.value = gridBefore;
                fpsLimit = previousLimit;
                ApplyFrameLimit();
            }
            Menu(KeyCode.V); Key(KeyCode.G); Check(!gridToggle.value && menuLayer==null,"View/G");
            Menu(KeyCode.V); Key(KeyCode.G); Check(gridToggle.value,"View/G repeat");
            Key(KeyCode.F1); Key(KeyCode.M);
            Check(submenu?.Id==Command.Enhance && subList.Q<Button>("ModelNames")!=null,"nested access");
            Key(KeyCode.Escape); Check(submenu==null && menuGroup?.Id==Command.Help,"close submenu");Key(KeyCode.Escape);
            bool black = viewOptions.black;
            Key(KeyCode.B, InputModifiers.Alt);
            Check(viewportBackground == 1 && viewOptions.black == black && menuLayer == null, "Preview background");
            for (int i = 0; i < 3; i++) Key(KeyCode.B, InputModifiers.Alt);
            Key(KeyCode.M, InputModifiers.Control);
            Check(MenuRoot.Q("menu").ClassListContains("hidden"), "Hide menu bar");
            Key(KeyCode.M, InputModifiers.Control);
            Check(!MenuRoot.Q("menu").ClassListContains("hidden"), "Show menu bar");
            if(NativeDesktopActive) {
                Execute(Command.SeparateWindow);Check(previewWindowId!=0,"preview window opens");
                Execute(Command.Topmost);Check(previewTop,"topmost");Execute(Command.Topmost);
                Execute(Command.SeparateWindow);Check(previewWindowId==0,"preview closes");
            }
            int f = frame;
            SelectInspector(InspectorTab.Channels);
            Key(KeyCode.A, InputModifiers.Control, transformFields[0]);
            Check(inspectorTab == InspectorTab.Channels, "Ctrl+A in a field stays local");
            Key(KeyCode.A, InputModifiers.Control);
            Check(inspectorTab == InspectorTab.Scene && !inspectorCollapsed, "Ctrl+A shows scene attributes");
            Key(KeyCode.A, InputModifiers.Control);
            Check(inspectorTab == InspectorTab.Channels && !inspectorCollapsed, "Ctrl+A returns to Channel Box");
            Key(KeyCode.Space, InputModifiers.Control);
            Check(fullPreview, "Ctrl+Space shows full preview");
            Key(KeyCode.Escape);
            Check(!fullPreview, "Escape leaves full preview");
            Key(KeyCode.Period, InputModifiers.Alt, transformFields[0]);
            Key(KeyCode.V, InputModifiers.Alt, transformFields[0]);
            Check(frame == f && !playing, "Field focus");
            foreach (bool moving in new[] { true, false })
            {
                ApplyProfile(moving);
                Key(KeyCode.E); Check(boneTool == BoneTool.Rotate, "E");
                Key(KeyCode.W); Check(boneTool == BoneTool.Move, "W");
                Key(KeyCode.Q); Check(boneTool == BoneTool.Select, "Q");
                Key(KeyCode.LeftAlt, InputModifiers.Alt, timeline);
                Key(KeyCode.V, InputModifiers.Alt, timeline);
                Check(playing && menuLayer == null, "Alt+V plays");
                Key(KeyCode.F1);
                Key(KeyCode.Escape);
                Check(playing && menuLayer == null, "Escape closes menu first");
                Key(KeyCode.Escape);
                Check(!playing, "Escape stops playback");
                Key(KeyCode.Period, InputModifiers.Alt);
                Check(frame == f + 1 && transformKey == KeyCode.None, "Alt+period");
                Key(KeyCode.Comma, InputModifiers.Alt);
                Check(frame == f, "Alt+comma");
                Key(KeyCode.Tab);
                Check(modelMode, "Tab does not switch target");
                bool markers = showMarkers, handles = showHandles, translucent = viewOptions.translucent;
                foreach (var key in new[] { KeyCode.X, KeyCode.C, KeyCode.V, KeyCode.I, KeyCode.K, KeyCode.U, KeyCode.J, KeyCode.R, KeyCode.P })
                    Key(key, target: timeline);
                Check(markers == showMarkers && handles == showHandles && translucent == viewOptions.translucent &&
                    !playing && modal == null && boneTool == BoneTool.Select, "Reserved keys stay free");
            }
            Key(KeyCode.PageDown, InputModifiers.Control); Check(!modelMode, "Cycle target");
            Key(KeyCode.PageUp, InputModifiers.Control); Check(modelMode, "Previous target");
            var track = actor.bones[0].Track;
            SelectTrack(track); SetFrame(80);
            Key(KeyCode.Return);
            Check(track.KeyAt(80) == null, "Enter does not register");
            Key(KeyCode.S); Check(track.KeyAt(80) != null, "S sets key");
            SetFrame(76); Key(KeyCode.I); Key(KeyCode.K);
            Check(track.KeyAt(80) != null, "Bare I/K leave columns alone");
            Key(KeyCode.I, ctrlAlt | InputModifiers.Shift);
            Check(track.KeyAt(81) != null, "Insert bone column");
            Key(KeyCode.H, ctrlAlt);
            Check(actor.modelTracks.OfType<MotionTrack<float>>().All(t => t.KeyAt(76) != null), "Register expressions");
            Key(KeyCode.Z, InputModifiers.Control); Key(KeyCode.Y, InputModifiers.Control);
            Check(actor.modelTracks.OfType<MotionTrack<float>>().All(t => t.KeyAt(76) != null), "Ctrl+Y redo");
            SelectTrack(track); SetFrame(76); Key(KeyCode.Period);
            Check(frame == 81 && transformKey == KeyCode.None, "Period seeks next key");
            Key(KeyCode.Comma); Check(frame < 81, "Comma seeks previous key");
            SetFrame(81);
            string vpd=Path.Combine(dir,"pose.vpd"),motionPath=Path.Combine(dir,"bones.avamotion");
            var lips=morphGroups[1].Tracks;
            var testLip=new MotionTrack<float>("表情：あ",0,Mathf.Lerp,_=>{});lips.Add(testLip);actor.modelTracks.Add(testLip);
            var vsq=Path.Combine(dir,"lip.vsq");File.WriteAllBytes(vsq,VsqFixture());SetFrame(0);ImportVsq(vsq);
            Check(Equals(testLip.KeyAt(0),1f) && Equals(testLip.KeyAt(15),0f),"VSQ lyric timing");
            lips.Remove(testLip);actor.modelTracks.Remove(testLip);DiscardHistory(undo,t=>t==testLip);DiscardHistory(redo,t=>t==testLip);
            CheckVsqxLipSync(dir);
            CheckTssprjLipSync(dir);
            ApplyProfile(sizingProfile);
            CheckPlaybackModes();
            CheckTimelineRetiming(dir);
            CheckEditingAndOutput(dir);
            CheckSceneLights();
            CheckPlacementAndFollow();
            CheckProductionTools(dir);
            CheckClearBookmarks();
            var pose=actor.bones[0].Track.Current;pose.Rotation=Quaternion.Euler(12,15,18);pose.Position=new Vector3(.1f,.2f,.3f);pose.PhysicsOff=true;
            actor.bones[0].Track.Preview(pose);SaveVpd(vpd);actor.bones[0].Track.Preview(BonePose.Rest);LoadVpd(vpd);
            Check(Quaternion.Angle(actor.bones[0].Track.Current.Rotation,pose.Rotation)<.1f && Vector3.Distance(actor.bones[0].Track.Current.Position,pose.Position)<.0001f,"VPD");
            actor.bones[0].Track.Preview(pose);RegisterKey(actor.bones[0].Track);SaveMotion(motionPath);actor.bones[0].Track.Write(frame,BonePose.Rest);LoadMotion(motionPath);
            var actual=(BonePose)actor.bones[0].Track.KeyAt(frame);
            Check(actual.PhysicsOff && Quaternion.Angle(actual.Rotation,pose.Rotation)<.1f && Vector3.Distance(actual.Position,pose.Position)<.0001f,"bone AvaMotion");
            string camera=Path.Combine(dir,"camera.avamotion");ChangeMode(false);SetFrame(80);var cp=CameraPose.Initial;
            cp.Center=new Vector3(1,2,3);cp.Angles=new Vector3(9,-22,39);cp.Distance=26;cp.Perspective=false;
            cameraTrack.Preview(cp);RegisterKey(cameraTrack);SaveMotion(camera);cameraTrack.Write(frame,null);LoadMotion(camera);
            var ck=(CameraPose)cameraTrack.KeyAt(frame);
            Check(Vector3.Distance(ck.Angles,cp.Angles)<.001f && ck.Distance==26 && !ck.Perspective,"camera AvaMotion");
            byte[] bytes=File.ReadAllBytes(camera);File.WriteAllBytes(camera+".bad",bytes.Take(bytes.Length-1).ToArray());
            int history=undo.Count;try {LoadMotion(camera+".bad");throw new Exception("Accepted truncated AvaMotion");}
            catch(EndOfStreamException){} catch(InvalidDataException){}
            Check(undo.Count==history,"partial AvaMotion edited history");
            var tex=new Texture2D(2,2);tex.SetPixels(Enumerable.Repeat(Color.cyan,4).ToArray());tex.Apply();
            var image=tex.EncodeToPNG();Destroy(tex);
            string bitmap=Path.Combine(dir,"frame.bmp");WritePreview(bitmap);
            byte[] bmp=File.ReadAllBytes(bitmap);Check(bmp[0]=='B' && bmp[1]=='M',"BMP image export");
            SetBackdrop("frame.bmp",bmp,false);Check(backdropImage!=null && backdropImage.width==previewTexture.width,"BMP panel import");
            SetBackdrop("test.png",image,false);viewOptions.showImage=true;UpdateBackdrop();
            string fixture=Path.Combine(dir,"prop.x");
            File.WriteAllText(fixture, "xof 0303txt 0032\nMesh { 3; -1.0;0.0;0.0;,1.0;0.0;0.0;,0.0;2.0;0.0;; 1; 3;0,1,2;; }");
            LoadAccessory(fixture);
            var baseProp = activeProp;
            var propMaterial = baseProp.Materials[0];
            var propRenderer = baseProp.Object.GetComponent<Renderer>();
            LoadAccessory(fixture);
            var peerProp = activeProp;
            Check(peerProp != baseProp && selectedTrack == peerProp.Track, "second accessory import selects its own track");
            peerProp.Data.name = baseProp.Data.name;
            peerProp.Object.name = baseProp.Object.name;
            var peerRenderer = peerProp.Object.GetComponent<Renderer>();
            peerRenderer.sharedMaterial = propMaterial;
            SelectInspector(InspectorTab.Materials);
            Check(inspectorSlots[materialChoice.index].renderer == peerRenderer &&
                materialChoice.choices.Distinct().Count() == materialChoice.choices.Count, "distinct same-name material targets");
            materialChoice.index = inspectorSlots.FindIndex(e => e.renderer == propRenderer);
            var editEmission = materialFields.Q<FloatField>("material-Emission");
            Check(editEmission != null, "material inspector follows the selected accessory");
            var originalEmission = propMaterial.GetColor("_EmissionColor");
            editEmission.value = 2f;
            PrepareRenderLooks();
            try {
                var rendered = propRenderer.sharedMaterials[0];
                Check(rendered != propMaterial && rendered.IsKeywordEnabled("_EMISSION") &&
                    Mathf.Approximately(rendered.GetColor("_EmissionColor").maxColorComponent, 2f), "edited slot renders emission");
                Check(propMaterial.GetColor("_EmissionColor") == originalEmission && peerRenderer.sharedMaterial == propMaterial,
                    "slot emission preserves shared material and other renderer");
            } finally { RestoreRenderLooks(); }
            materialFields.Q<Button>("material-reset-Emission").SendEvent(new NavigationSubmitEvent());
            Check(CaptureMaterialLooks().Length == 0, "material property reset");
            ApplyHistory(false);
            Check(CaptureMaterialLooks().Single().emission == 2f, "material reset undo");
            SelectInspector(InspectorTab.Channels);
            RemoveProp(peerProp);
            SelectTrack(baseProp.Track);
            var ap=AccessoryPose.Initial;ap.Position=new Vector3(1,2,3);activeProp.Track.Preview(ap);RegisterKey(activeProp.Track);
            var original=actor;var source=actor.modelAssets.First(a=>a.Guid==actor.modelGuid);var payload=actor.modelAssets.ToList();
            ImportModel(source,payload,payload.Find(a=>a.Guid==original.prefabGuid));
            Check(drawOrder.Count==2 && actor.label!=original.label,"second model");
            var second=actor;SetFrame(90);RegisterKey(actor.bones[0].Track);CycleModel(true);
            Check(actor==original && modelMode && actor.bones[0].Track.KeyAt(90)==null,"independent actors");
            calculationOrder.Reverse();drawOrder.Reverse();ApplyDrawOrder();
            string project=Path.Combine(dir,"menu.avaproject");SaveProject(project);NewProject();OpenProject(project);
            var restoredSlot = EnumerateMaterials().First(e => e.slot.ActorId == props[0].Data.id);
            Check(CaptureMaterialLooks().Single().slot == restoredSlot.slot.Id, "stable material slot after reopening");
            PrepareRenderLooks();
            try {
                Check(Mathf.Approximately(restoredSlot.renderer.sharedMaterials[restoredSlot.index].GetColor("_EmissionColor").maxColorComponent, 2f),
                    "material appearance after reopening");
            } finally { RestoreRenderLooks(); }
            Check(viewOptions.showImage && imageBytes.SequenceEqual(image),"embedded project background");
            Check(props.Count==1 && props[0].Track.Current.Position==ap.Position,"X import and project restore");
            Check(drawOrder.Count==2 && drawOrder[0].id==second.id && calculationOrder[0].id==second.id && actor.id==original.id && drawOrder[0].bones[0].Track.KeyAt(90)!=null,"persisted model order and motion");
            ChangeMode(true);
            var standard=MmdMenu.Bar.SelectMany(g=>g.Children).SelectMany(e=>e.Children.Length==0?new[]{e}:e.Children)
                .Where(e=>e.Id!=Command.Separator && e.Id<Command.ExportMp4).ToArray();
            Check(standard.Length==95 && standard.All(e=>commands.ContainsKey(e.Id)),"standard command coverage");
            Debug.Log("AVA_MMD_MENU standard="+standard.Length+" bound="+standard.Count(e=>commands.ContainsKey(e.Id)));
        }
    }
}
