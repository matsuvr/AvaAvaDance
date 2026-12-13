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
                    var prior = (videoBytes, viewOptions.showVideo, viewOptions.videoName);
                    bool executed = Execute(Command.LoadVideo);
                    while (importing) yield return null;
                    if (!executed || !picked || videoPlayer==null ||
                        viewOptions.videoName!=name || !viewOptions.showVideo || !videoBytes.SequenceEqual(original))
                    {
                        fail("FAIL background import "+name+": "+status.text); yield break;
                    }
                    var loaded = videoBytes;
                    var player = videoPlayer;
                    int depth = undo.Count;
                    string invalid = Path.Combine(directory, "broken.mp4");
                    File.WriteAllBytes(invalid, new byte[] { 1, 2, 3 });
                    LoadBackdrop(invalid, true);
                    while (importing) yield return null;
                    if (videoPlayer != player || videoBytes != loaded || viewOptions.videoName != name ||
                        !viewOptions.showVideo || undo.Count != depth || !status.text.Contains("broken.mp4"))
                    {
                        fail("FAIL damaged video replaced the backdrop or history: " + status.text); yield break;
                    }
                    ApplyHistory(false);
                    while (importing) yield return null;
                    if (videoBytes != prior.videoBytes || viewOptions.showVideo != prior.showVideo ||
                        viewOptions.videoName != prior.videoName || undo.Count != depth - 1)
                    {
                        fail("FAIL background Undo: " + status.text); yield break;
                    }
                    ApplyHistory(true);
                    while (importing) yield return null;
                    if (videoBytes != loaded || videoPlayer == null || !viewOptions.showVideo || undo.Count != depth)
                    {
                        fail("FAIL background Redo: " + status.text); yield break;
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
                        var still = WriteOutputImageAsync(Path.Combine(directory, name + ".png"), 160, 90);
                        while (!still.IsCompleted) yield return null;
                        if (still.IsFaulted) { fail("FAIL background image export: " + still.Exception); yield break; }
                        limit=Time.realtimeSinceStartupAsDouble+5;
                        while (Math.Abs(videoPlayer.time-.5)>.05 &&
                               Time.realtimeSinceStartupAsDouble<limit) yield return null;
                        if (Math.Abs(videoPlayer.time-.5)>.05)
                        {
                            fail("FAIL background seek "+name+": "+videoPlayer.time); yield break;
                        }
                        if (pass!=0)
                        {
                            yield return ExportMovie(Path.Combine(directory, name + ".avi"),
                                new MovieSettings { first="0", last="5", width=160, height=90, audio=false });
                            if (movieError!=null) { fail("FAIL background movie: " + movieError); yield break; }
                            continue;
                        }
                        string error=null;
                        try
                        {
                            SaveProject(project);
                            ReplaceBackdropVideo(null,null); viewOptions.showVideo=false; UpdateBackdrop();
                        }
                        catch(Exception ex) { error="FAIL background project "+name+": "+ex; }
                        if (error != null) { fail(error); yield break; }
                        var opening = OpenProjectAsync(project);
                        while (!opening.IsCompleted) yield return null;
                        if (opening.IsFaulted) { fail("FAIL background project: " + opening.Exception); yield break; }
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

        string CheckMaterialAssignment(Prop grip, Prop stage, byte[] image, string dir)
        {
            void Check(bool ok, string message)
            {
                if (!ok) throw new InvalidOperationException("Material assignment: " + message);
            }
            var target = EnumerateMaterials().First(s => s.slot.ActorId == grip.Data.id);
            var source = EnumerateMaterials().First(s => s.slot.ActorId == stage.Data.id);
            var avatar = EnumerateMaterials().First(s => s.slot.ActorId == actor.id);
            var original = target.renderer.sharedMaterials[target.index];
            var menu = new DesktopContext();
            AddMaterialContext(menu, target.renderer, target.index);
            Check(menu.entries.Count >= 4, "context commands for the clicked material");
            menu.actions[0]();
            modal.Q<TextField>("material-name").value = "Copper";
            modal.Q<TextField>("material-color").value = "#D04020";
            modal.Q<Slider>("material-metallic").value = .65f;
            string path = Path.Combine(dir, "material.png");
            File.WriteAllBytes(path, image);
            var chooser = Import.PackageFileDialog.AutomationChooser;
            try
            {
                Import.PackageFileDialog.AutomationChooser = (_, _, _) => path;
                ClickSmokeButton(modal.Q<Button>("material-image"));
            }
            finally { Import.PackageFileDialog.AutomationChooser = chooser; File.Delete(path); }
            ClickSmokeButton(modal.Q<Button>("material-apply"));
            Check(modal == null && inspectorSlotId == target.slot.Id, "assign and inspect");
            string id = slotLooks[target.slot.Id].assignment;
            Check(sceneMaterials[id].data.image.SequenceEqual(image), "image captured before file removal");
            ApplyHistory(false);
            Check(!slotLooks.ContainsKey(target.slot.Id) && !sceneMaterials.ContainsKey(id), "undo creation");
            ApplyHistory(true);
            Check(slotLooks[target.slot.Id].assignment == id, "redo creation");
            FocusMaterial(avatar.slot.Id);
            var assignment = materialFields.Q<DropdownField>("material-assignment");
            assignment.index = assignment.choices.IndexOf("Copper");
            Check(slotLooks[avatar.slot.Id].assignment == id, "assign the same material to an avatar");
            ClickSmokeButton(materialFields.Q<Button>("material-edit"));
            modal.Q<Slider>("material-smoothness").value = .25f;
            ClickSmokeButton(modal.Q<Button>("material-apply"));
            PrepareRenderLooks();
            try
            {
                foreach (var item in new[] { target, avatar })
                {
                    var m = item.renderer.sharedMaterials[item.index];
                    Check(m.name == "Copper" && m.mainTexture != null && m.mainTexture.width == 2 &&
                        ColorUtility.ToHtmlStringRGB(m.color) == "D04020" &&
                        Mathf.Approximately(m.GetFloat("_Metallic"), .65f) && Mathf.Approximately(m.GetFloat("_Glossiness"), .25f),
                        "shared color map and shader settings");
                }
            }
            finally { RestoreRenderLooks(); }
            Check(target.renderer.sharedMaterials[target.index] == original, "original preserved");
            Check(shadowDraws.Any(draw => draw.renderer == avatar.renderer && draw.slot == avatar.index &&
                draw.material.mainTexture == sceneMaterials[id].texture), "assigned image used for shadows");
            ClickSmokeButton(materialFields.Q<Button>("material-restore"));
            Check(!slotLooks.ContainsKey(avatar.slot.Id), "reset one target");
            var allSlots = EnumerateMaterials(includeEmpty: true).Where(e => e.slot.ActorId == actor.id).Select(e => e.slot.Id).ToArray();
            ChangeAssignment(actor.modelSwitch, allSlots, id);
            Check(allSlots.All(key => slotLooks[key].assignment == id), "assign all material slots");
            ApplyHistory(false);
            Check(!slotLooks.ContainsKey(avatar.slot.Id), "undo assignment to all slots");
            ChangeAssignment(grip.Track, new[] { target.slot.Id }, source.slot.Id);
            PrepareRenderLooks();
            try
            {
                var from = source.renderer.sharedMaterials[source.index];
                var assigned = target.renderer.sharedMaterials[target.index];
                Check(assigned.shader == from.shader && assigned.name == from.name && assigned != from, "imported material assignment");
            }
            finally { RestoreRenderLooks(); }
            ApplyHistory(false);
            Check(slotLooks[target.slot.Id].assignment == id, "undo imported assignment");
            SelectInspector(InspectorTab.Channels);
            SelectTrack(grip.Track);
            return id;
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
            string motionPath=Path.Combine(dir,"bones.avamotion");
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
            foreach (string extension in new[] { ".pmx", ".pmd", ".vmd", ".vpd", ".vac" })
                Check(!IsMotionMaterialPath("unsupported" + extension) && UnsupportedMmdFile("unsupported" + extension), extension);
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
            SetBackdropImage("test.png", image, false);
            LoadBackdrop(bitmap,false);Check(backdropImage!=null && backdropImage.width==previewTexture.width,"BMP panel import");
            ApplyHistory(false);
            Check(imageBytes == image && !viewOptions.showImage && viewOptions.imageName == "test.png", "undo image replacement");
            ApplyHistory(true);
            Check(viewOptions.showImage && imageBytes.SequenceEqual(bmp), "redo image replacement");
            ApplyHistory(false);
            ToggleBackdrop(false);
            ApplyHistory(false);
            Check(!viewOptions.showImage, "undo background visibility");
            ApplyHistory(true);
            Check(viewOptions.showImage, "redo background visibility");
            string fixture=Path.Combine(dir,"prop.x");
            File.WriteAllText(fixture, "xof 0303txt 0032\nMesh { 3; -1.0;0.0;0.0;,1.0;0.0;0.0;,0.0;2.0;0.0;; 1; 3;0,1,2;; }");
            LoadAccessory(fixture);
            var baseProp = activeProp;
            var hidden = baseProp.Track.Current;
            hidden.Hidden = true;
            baseProp.Track.Preview(hidden);
            int sampled = 0;
            void CheckPropRender(Camera rendering)
            {
                if (rendering == previewCamera && exporting && baseProp.Object.activeSelf && !baseProp.Track.Current.Hidden)
                    sampled++;
            }
            Camera.onPreCull += CheckPropRender;
            try
            {
                RenderMoviePreview(movie);
                Check(!baseProp.Object.activeSelf && baseProp.Track.Current.Hidden && sampled == 1, "movie thumbnail excludes prop drafts and restores them");
                WriteOutputImage(Path.Combine(dir, "registered-prop.png"), 160, 90);
                Check(!baseProp.Object.activeSelf && baseProp.Track.Current.Hidden && sampled == 2, "image export excludes prop drafts and restores them");
            }
            finally { Camera.onPreCull -= CheckPropRender; baseProp.Track.Seek(frame); }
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
            Check(slotLooks.Count == 0, "material property reset");
            ApplyHistory(false);
            Check(slotLooks.Values.Single().emission == 2f, "material reset undo");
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
            Check(slotLooks.Values.Single().slot == restoredSlot.slot.Id, "stable material slot after reopening");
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
            SetFrame(0);
            var folder = Path.Combine(dir, "inputs");
            var stageFile = Path.Combine(folder, "stage.glb");
            var gripFile = Path.Combine(folder, "grip.fbx");
            var dancer = ReadModelFile(Path.Combine(folder, "dancer.vrm"));
            ImportModel(dancer, new System.Collections.Generic.List<Import.UnityPackageReader.PackageAsset> { dancer }, null);
            try
            {
                Import.PackageFileDialog.AutomationChooser = (_, filter, _) =>
                    filter.Split(';').Contains("glb") && filter.Split(';').Contains("fbx") ? stageFile : null;
                Check(Execute(Command.ImportProp), "File Import background");
            }
            finally { Import.PackageFileDialog.AutomationChooser = chooser; }
            var stage = activeProp;
            Check(!RenameSceneObject(stage.Track, ShotTrackName) && !RenameSceneObject(stage.Track, SceneParents[2]),
                "reserve camera names before first cut");
            ApplyHistory(false);
            Check(!props.Contains(stage) && !sceneTracks.Contains(stage.Track), "undo stage import");
            ApplyHistory(true);
            Check(activeProp == stage && selectedTrack == stage.Track, "redo selects restored stage");
            Check(stage.Renderers.Length == 2 && stage.Renderers.All(r => r.enabled && r.gameObject.layer == 30) &&
                stage.Object.transform.position == propFloor, "multi-mesh GLB background");
            Key(KeyCode.W);
            Check(ShowPropHandles && boneTool == BoneTool.Move && ProjectRig()["axes"]?.Count() == 3, "prop move handles");
            Key(KeyCode.E);
            Check(ShowPropHandles && boneTool == BoneTool.Rotate && (bool)ProjectRig()["rotate"], "prop rotation handles");
            Key(KeyCode.R);
            Check(ShowPropHandles && (bool)ProjectRig()["scale"], "prop scale handles");
            float oldScale = stage.Track.Current.Scale;
            BeginDraftGesture();
            gizmoAxis = 0;
            gizmoDirection = Vector2.right;
            DragRigHandle(new Vector2(30, 0), false, RotationGesture.Normal);
            EndRigHandle();
            Check(stage.Track.Current.Scale > oldScale, "scale drag");
            ApplyHistory(false);
            Check(stage.Track.Current.Scale == oldScale, "undo scale drag");
            Key(KeyCode.Q);
            Check(!ShowPropHandles, "prop selection tool");
            var count = props.Count;
            try { ImportAccessoryFile(Path.Combine(folder, "empty.glb")); throw new Exception("empty GLB accepted"); }
            catch (InvalidDataException) { }
            Check(props.Count == count && activeProp == stage && selectedTrack == stage.Track, "failed prop import preserves selection");
            ImportAccessoryFile(gripFile);
            var grip = activeProp;
            string assignedMaterialId = CheckMaterialAssignment(grip, stage, image, dir);
            BoneBinding Human(HumanBodyBones role) => actor.bones.Single(b => b.Joint == actor.humanBones[role]);
            var joint = Human(HumanBodyBones.RightLowerArm);
            var target = grip.Object.transform;
            var originalRotation = target.rotation;
            RefreshOutliner(true);
            var entries = outlinerRoots.SelectMany(AllOutlinerItems).ToArray();
            SelectOutlinerItem(entries.Single(e => e.Track == grip.Track), false, false);
            SelectOutlinerItem(entries.Single(e => e.Track == joint.Track), false, true);
            Key(KeyCode.P);
            Check(ResolvePropParent(grip.Track.Current) == joint && (target.position - propFloor).magnitude < .0001f &&
                Quaternion.Angle(target.rotation, originalRotation) < .05f, "Parent preserves world transform");
            Check(Execute(Command.MatchProp), "Match parent axes");
            Check(target.position == joint.Joint.position && Quaternion.Angle(target.rotation, joint.Joint.rotation * joint.EditingBasis) < .05f,
                "match aligns pivot and visible bone axes");
            pivotFields[1].value = 1.25f;
            ApplyHistory(false);
            Check(grip.Data.pivot == Vector3.zero, "undo grip pivot");
            ApplyHistory(true);
            var offset = grip.Track.Current;
            offset.Position = new Vector3(.6f, .3f, -.1f);
            offset.Rotation = new Vector3(12, 45, -20);
            WriteKey(grip.Track, offset);
            var expectedAxes = joint.Joint.rotation * joint.EditingBasis;
            bool previousSpace = localAxes;
            localAxes = true;
            Check((HandleAxis(0) - expectedAxes * Quaternion.Euler(offset.Rotation) * Vector3.right).magnitude < .0001f,
                "viewport local rotation handle follows prop axes");
            localAxes = previousSpace;
            Check((target.position - joint.Joint.position - expectedAxes * (offset.Position * SceneUnit)).magnitude < .0001f,
                "local offset in aligned bone axes");
            var restPosition = target.position;
            var restRotation = target.rotation;
            var restOrigin = joint.Joint.position;
            var restJoint = joint.Joint.rotation;
            var turn = BonePose.Rest;
            turn.Rotation = Quaternion.Euler(33, -51, 77);
            joint.Track.Write(12, turn);
            EvaluateAnimation(6, true);
            LateUpdate();
            var delta = joint.Joint.rotation * Quaternion.Inverse(restJoint);
            Check(Quaternion.Angle(delta, Quaternion.identity) > 1 && (target.position - joint.Joint.position - delta * (restPosition - restOrigin)).magnitude < .0001f &&
                Quaternion.Angle(target.rotation, delta * restRotation) < .05f && stage.Object.transform.position == propFloor,
                "prop follows bone twist and swing, background stays fixed");
            Check((target.GetChild(0).TransformPoint(grip.Data.pivot * SceneUnit) - target.position).magnitude < .0001f &&
                grip.Data.pivot.y == 1.25f, "grip pivot stays at rotation origin");
            SetFrame(12);
            var world = target.position;
            var orientation = target.rotation;
            Key(KeyCode.P, InputModifiers.Shift);
            Check(ResolvePropParent(grip.Track.Current) == null && (target.position - world).magnitude < .0001f &&
                Quaternion.Angle(target.rotation, orientation) < .05f, "unparent preserves world transform");
            SetFrame(6);
            Check(grip.Track.Current.Position == offset.Position && ResolvePropParent(grip.Track.Current) == joint, "parent switch is stepped");
            var foreignScene = CaptureMotion(false);
            var incomingGrip = foreignScene.tracks.Single(t => t.id == grip.Track.Id);
            var importedPose = offset;
            importedPose.Model = "foreign-model";
            importedPose.ParentId = "foreign-bone";
            importedPose.Position = Vector3.right;
            incomingGrip.frames = new[] { 0 };
            incomingGrip.props = new[] { importedPose };
            OverwriteMotion(foreignScene, false);
            Check(ResolvePropParent(grip.Track.Current) == joint && grip.Track.Current.Position == Vector3.right &&
                grip.Track.KeyAt(12) is AccessoryPose detached && ResolvePropParent(detached) == null, "Scene import keeps local parent switches");
            ApplyHistory(false);
            Check(grip.Track.Current.Position == offset.Position && ResolvePropParent(grip.Track.Current) == joint, "Undo imported grip motion");
            SetFrame(0);
            foreach (var role in new[] { HumanBodyBones.RightHand, HumanBodyBones.Head })
            {
                var binding = Human(role);
                ImportAccessoryFile(stageFile);
                propParent.index = SceneParents.Length + propParents.FindIndex(item => item.bone == binding);
                Check(Execute(Command.MatchProp), "match " + role);
                binding.Track.Write(12, turn);
                EvaluateAnimation(6, true);
                var attached = activeProp.Object.transform;
                Check(attached.position == binding.Joint.position &&
                    Quaternion.Angle(attached.rotation, binding.Joint.rotation * binding.EditingBasis) < .05f, "playback " + role);
                SetFrame(0);
            }
            ApplyModelPlacement(actor, Vector3.up, new Vector3(0, 45, 0), 1.5f);
            SetFrame(6);
            Check(Mathf.Approximately(target.localScale.x, 1.5f) &&
                (target.position - joint.Joint.position - joint.Joint.rotation * joint.EditingBasis * (offset.Position * (SceneUnit * 1.5f))).magnitude < .0001f &&
                stage.Object.transform.position == propFloor, "scale follows owner only");
            ImportAccessoryFile(stageFile);
            var attachedStage = activeProp;
            var cameraTarget = attachedStage.Object.transform;
            void ParentToCamera(int slot)
            {
                RefreshOutliner(true);
                var items = outlinerRoots.SelectMany(AllOutlinerItems).ToArray();
                SelectOutlinerItem(items.Single(e => e.Track == attachedStage.Track), false, false);
                SelectOutlinerItem(items.Single(e => e.CameraSlot == slot), false, true);
                Key(KeyCode.P);
                RefreshOutliner(true);
                Check(attachedStage.Track.Current.CameraSlot == slot && outlinerRoots.SelectMany(AllOutlinerItems)
                    .Single(e => e.CameraSlot == slot).Children.Any(e => e.Track == attachedStage.Track), "camera parent hierarchy");
            }
            ParentToCamera(2);
            ShowAnimatedCamera();
            Check(ViewCamera == cameraB && EditingCamera == cameraB && OutputCamera == cameraTrack, "camera parent selects B without changing output");
            DragViewportCamera(new Vector2(12, 5), 1, false, false, false);
            Check(WorkCameraVisible && !cameraB.HasDraft(frame) && !cameraTrack.HasDraft(frame), "prop navigation does not edit a shot");
            var workView = ViewportView;
            Key(KeyCode.F6, InputModifiers.Control | InputModifiers.Shift);
            Check(WorkCameraVisible && selectedTrack == attachedStage.Track && ViewportView.Angles.y == 180 &&
                ViewportView.Center == workView.Center && !cameraB.HasDraft(frame) && !cameraTrack.HasDraft(frame),
                "A preset view changes the working view and retains the prop selection");
            SelectTrack(lightTrack);
            int previousHistory = undo.Count;
            BeginHeldTransform(KeyCode.Alpha1, 0, true);
            Check(transformKey == KeyCode.None && !CanDragAxes && !Available(Command.ZeroAngles) && !Available(Command.EditTransform),
                "A light cannot activate a camera transform");
            DragAxis(0, true, 12);
            Check(selectedTrack == lightTrack && !cameraTrack.HasDraft(frame) && undo.Count == previousHistory,
                "The axis control does not move an unrelated camera");
            SelectTrack(attachedStage.Track);
            ShowAnimatedCamera();
            Check((cameraTarget.position - propFloor).magnitude < .0001f, "camera parent preserves world position");
            Check(Execute(Command.MatchProp), "match B");
            var cameraMotion = CameraPose.Initial;
            cameraMotion.Angles = new Vector3(20, -50, 37);
            cameraMotion.Center += Vector3.right * 6;
            cameraMotion.Distance = 64;
            cameraMotion.ViewAngle = 65;
            cameraB.Write(12, cameraMotion);
            SetFrame(12);
            var cameraFrame = CameraFrame(cameraMotion);
            Check((cameraTarget.position - cameraFrame.position - cameraFrame.rotation * Vector3.forward *
                (CameraPose.Initial.Distance * SceneUnit)).magnitude < .0001f &&
                Quaternion.Angle(cameraTarget.rotation, cameraFrame.rotation) < .05f, "prop follows camera B rotation and translation");
            var atB = cameraTarget.position;
            Key(KeyCode.P, InputModifiers.Shift);
            Check(attachedStage.Track.Current.CameraSlot == 0 && (cameraTarget.position - atB).magnitude < .0001f, "camera unparent");
            SetFrame(6);
            ParentToCamera(AccessoryPose.OutputSlot);
            Check(Execute(Command.MatchProp), "match output");
            var plane = attachedStage.Track.Current;
            plane.Position = new Vector3(65, 30, 22);
            WriteKey(attachedStage.Track, plane);
            void CheckScreenPosition(float depth)
            {
                var gate = ShowShotGate ? ShotGateFraction : (Width: 1f, Height: 1f);
                var point = previewCamera.WorldToViewportPoint(cameraTarget.position);
                Check((point - new Vector3(.5f + .15f * gate.Width, .5f - .2f * gate.Height, depth * SceneUnit)).magnitude < .0001f,
                    "output XY and camera depth " + point);
            }
            CheckScreenPosition(22);
            transformFields[2].value = 0;
            Check(transformFields[2].value == 22 && attachedStage.Track.Current.Position.z == 22, "reject zero screen depth");
            transformFields[2].value = -1;
            Check(transformFields[2].value == 22 && attachedStage.Track.Current.Position.z == 22, "reject negative screen depth");
            plane.Position.z = 60;
            WriteKey(attachedStage.Track, plane);
            CheckScreenPosition(60);
            SetCutCamera(6, 1);
            ShowOutputCamera();
            CheckScreenPosition(60);
            cameraMotion.Perspective = false;
            cameraB.Preview(cameraMotion);
            CheckScreenPosition(60);
            SetFrame(6);
            SelectTrack(attachedStage.Track);
            propForeground.value = true;
            Check(attachedStage.Renderers.All(r => r.gameObject.layer == ForegroundLayer), "foreground isolates all meshes");
            ApplyHistory(false);
            Check(attachedStage.Renderers.All(r => r.gameObject.layer == 30), "undo foreground");
            ApplyHistory(true);
            SaveProject(project);
            foreach (var binding in new[] { joint, Human(HumanBodyBones.RightHand), Human(HumanBodyBones.Head) })
                binding.Track.Write(12, null);
            joint.Track.Write(3, joint.Track.Sample(3));
            joint.Track.MaterialGuards.Add(3);
            SetFrame(6);
            var beforeInsert = grip.Object.transform.position;
            CommitMaterialInsertion(6, 2, new[] { new KeyChange { Track = drawOrder[0].bones[0].Track, Frame = 6, After = turn } });
            Check(grip.Track.KeyAt(14) != null && ResolvePropParent(grip.Track.Current) == joint, "ripple moves the parent switch");
            RemoveCurrentAvatar();
            ApplyHistory(false);
            Check(grip.Track.KeyAt(12) != null && grip.Track.KeyAt(14) == null && string.IsNullOrEmpty(grip.Track.Current.ParentId) &&
                (grip.Object.transform.position - beforeInsert).magnitude < .0001f, "undo ripple after removing the static parent");
            ApplyHistory(true);
            Check(grip.Track.KeyAt(14) != null && grip.Track.Frames.All(f => string.IsNullOrEmpty(((AccessoryPose)grip.Track.KeyAt(f)).Model)) &&
                (grip.Object.transform.position - beforeInsert).magnitude < .0001f, "redo ripple keeps world-space history");
            NewProject();
            File.Delete(stageFile);
            File.Delete(gripFile);
            OpenProject(project);
            SetFrame(6);
            var restored = props.Single(p => p.Data.id == grip.Data.id);
            var restoredGrip = EnumerateMaterials().First(item => item.slot.ActorId == restored.Data.id);
            Check(slotLooks[restoredGrip.slot.Id].assignment == assignedMaterialId &&
                sceneMaterials[assignedMaterialId].data.image.SequenceEqual(image), "assigned texture embedded in project");
            PrepareRenderLooks();
            try
            {
                var assigned = restoredGrip.renderer.sharedMaterials[restoredGrip.index];
                Check(assigned.name == "Copper" && assigned.mainTexture.width == 2, "assigned material rendered after reopen");
            }
            finally { RestoreRenderLooks(); }
            var planeRestored = props.Single(p => p.Data.id == attachedStage.Data.id);
            Check(planeRestored.Track.Current.AlwaysOnTop && planeRestored.Track.Current.Position == plane.Position &&
                planeRestored.Renderers.All(r => r.gameObject.layer == ForegroundLayer), "camera plane round trip");
            SetFrame(12);
            Check(planeRestored.Renderers.All(r => r.gameObject.layer == 30), "key restores normal depth");
            SetFrame(6);
            Check(restored.Data.pivot == grip.Data.pivot && ResolvePropParent(restored.Track.Current)?.Track.Id == joint.Track.Id &&
                restored.Track.Current.Model == offset.Model && props.Single(p => p.Data.id == stage.Data.id).Renderers.Length == 2,
                "embedded FBX and GLB, parent and pivot round trip");
            Check(props.Select((p, i) => p.Renderers.All(r => r.sortingOrder == i)).All(valid => valid),
                "project restores accessory drawing order");
            int priorIndex = props.IndexOf(restored);
            RemoveProp(restored);
            Check(!props.Contains(restored), "delete grip");
            ApplyHistory(false);
            Check(props[priorIndex] == restored && restored.Renderers.All(r => r.sortingOrder == priorIndex) &&
                ResolvePropParent(restored.Track.Current)?.Track.Id == joint.Track.Id, "undo deletion restores order and parent");
            ApplyHistory(true);
            Check(!props.Contains(restored), "redo grip deletion");
            ApplyHistory(false);
            var sourceSlot = EnumerateMaterials().First(item => item.slot.ActorId == actor.id).slot;
            ChangeAssignment(restored.Track, new[] { restoredGrip.slot.Id }, sourceSlot.Id);
            var heldPosition = restored.Object.transform.position;
            var heldRotation = restored.Object.transform.rotation;
            var heldScale = restored.Object.transform.localScale;
            var heldDraft = restored.Track.Current;
            heldDraft.Position += Vector3.up;
            restored.Track.Preview(heldDraft);
            var draftPosition = restored.Object.transform.position;
            var replacement = CaptureMotion(false);
            replacement.tracks.Single(t => t.id == restored.Track.Id).props[0].Position += Vector3.right;
            OverwriteMotion(replacement, false);
            var replacedPosition = restored.Object.transform.position;
            Check((heldPosition - replacedPosition).magnitude > .001f, "overwrite changes the held prop");
            RemoveCurrentAvatar();
            SetFrame(6);
            Check(string.IsNullOrEmpty(restored.Track.Current.Model) && string.IsNullOrEmpty(restored.Track.Current.ParentId) &&
                (replacedPosition - restored.Object.transform.position).magnitude < .0001f &&
                Quaternion.Angle(heldRotation, restored.Object.transform.rotation) < .05f &&
                heldScale == restored.Object.transform.localScale, "removing model keeps held prop in world space");
            ApplyHistory(false);
            Check(string.IsNullOrEmpty(restored.Track.Current.Model) && restored.Track.HasDraft(frame) &&
                (draftPosition - restored.Object.transform.position).magnitude < .0001f, "undo after removal restores the draft in world space");
            SetFrame(6);
            Check((heldPosition - restored.Object.transform.position).magnitude < .0001f, "undo after removal restores world keys");
            ApplyHistory(true);
            Check(string.IsNullOrEmpty(restored.Track.Current.ParentId) &&
                (replacedPosition - restored.Object.transform.position).magnitude < .0001f, "redo after removal preserves world placement");
            ApplyHistory(false);
            ApplyHistory(false);
            Check(slotLooks[restoredGrip.slot.Id].assignment == assignedMaterialId, "undo restores the shared material");
            ApplyHistory(true);
            Check(!slotLooks.ContainsKey(restoredGrip.slot.Id), "redo cannot restore a deleted material source");
            ApplyHistory(true);
            Debug.Log("AVA_MMD_MENU standard="+standard.Length+" bound="+standard.Count(e=>commands.ContainsKey(e.Id)));
        }
    }
}
