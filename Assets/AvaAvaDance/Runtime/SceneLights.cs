using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using AvaAvaDance.Bindings;

namespace AvaAvaDance
{
    public sealed partial class DanceApp
    {
        const int MaximumAdditionalLights = 7;
        [Serializable] sealed class LampSettings
        {
            public int type;
            public Vector3 position;
            public float range = 10, cone = 40, power = 1;
            internal LampSettings Copy() => (LampSettings)MemberwiseClone();
        }

        sealed class SceneLight
        {
            public MotionTrack<LightPose> Track;
            public Light Lamp;
            public LampSettings Settings = new LampSettings();
        }
        readonly List<SceneLight> additionalLights = new List<SceneLight>();
        readonly List<SceneLight> retainedLights = new List<SceneLight>();
        MotionTrack<LightPose> editingLight;
        LampSettings mainLamp = new LampSettings();
        MotionTrack<LightPose> soloLight;
        WorkspaceNode lampList;
        readonly List<(MotionTrack<LightPose> track, Button name, Label kind, Label power, Label swatch, Toggle enabled)> lampRows = new();
        static readonly List<string> LampTypes = new() { "方向光", "点光源", "スポットライト" };
        DropdownField lampType;
        FloatField lampPower, lampRange, lampAngle;
        readonly FloatField[] lampPosition = new FloatField[3];
        Toggle soloToggle;
        Button addLightButton, removeLightButton;
        MotionTrack<LightPose> EditingLight => editingLight != null && sceneTracks.Contains(editingLight) ? editingLight : lightTrack;
        LampSettings LampConfiguration(MotionTrack<LightPose> track) =>
            track == lightTrack ? mainLamp : additionalLights.Find(l => l.Track == track)?.Settings;

        void BuildLightSelector(WorkspaceNode parent)
        {
            lampList = Box(parent, "scene-light-list");
            var row = Box(parent, "scene-light-management", "row");
            addLightButton = Action(row, "照明追加", true, AddSceneLight);
            removeLightButton = Action(row, "照明削除", true, RemoveSceneLight);
            soloToggle = new Toggle("この灯だけを試す") { name = "light-preview-solo" };
            parent.Add(soloToggle);
            soloToggle.RegisterValueChangedCallback(e => {
                soloLight = e.newValue ? EditingLight : null;
                SyncRenderLamps();
            });
            lampType = new DropdownField("種類", LampTypes, 0) { name = "light-kind" };
            parent.Add(lampType);
            lampType.RegisterValueChangedCallback(_ => EditLampSettings(s => s.type = lampType.index));
            FloatField Number(string label, string id, Action<LampSettings,float> change)
            {
                var field = new FloatField(label) { name = id, isDelayed = true, formatString = "0.###" };
                parent.Add(field);
                field.RegisterValueChangedCallback(e => EditLampSettings(s => change(s, e.newValue)));
                return field;
            }
            lampPower = Number("強さ", "light-power", (s,v) => s.power = v);
            for (int i = 0; i < lampPosition.Length; i++) {
                int axis = i;
                lampPosition[i] = Number("XYZ"[i]+" (m)", "light-pos-"+i, (s,v) => s.position[axis] = v);
            }
            lampRange = Number("照射距離 (m)", "light-range", (s,v) => s.range = v);
            lampAngle = Number("スポット角 (°)", "light-cone", (s,v) => s.cone = v);
            SyncLightSelector();
        }

        void EditLampSettings(Action<LampSettings> edit)
        {
            var track = EditingLight;
            var before = LampConfiguration(track);
            if (before == null || exporting) return;
            var after = before.Copy();
            edit(after);
            if (!ValidLamp(after)) {
                status.text = "距離は0.01〜10000 m、角度は1〜179°、強さは0〜100です。";
                SyncLightSelector();
                return;
            }
            StopPlayback();
            void Present(MotionTrack<LightPose> target, LampSettings value)
            {
                if (target == lightTrack) { mainLamp = value; ApplyLight(target.Current); }
                else {
                    var item = additionalLights.Find(l => l.Track == target);
                    if (item != null) { item.Settings = value; ApplyLamp(item, target.Current); }
                }
                SyncLightSelector();
            }
            Present(track, after);
            PushOperation(track, (target,forward) => Present((MotionTrack<LightPose>)target, forward ? after : before));
        }

        void SyncLightSelector()
        {
            if (selectedTrack is MotionTrack<LightPose> selected && sceneTracks.Contains(selected)) {
                if (soloLight != null && selected != editingLight) { soloLight = selected; SyncRenderLamps(); }
                editingLight = selected;
            }
            if (lampList == null || lightTrack == null) return;
            var tracks = sceneTracks.OfType<MotionTrack<LightPose>>();
            if (!lampRows.Select(r => r.track).SequenceEqual(tracks)) {
                lampList.Clear();
                lampRows.Clear();
                foreach (var track in tracks) {
                    var row = Box(lampList, "", "row");
                    var toggle = new Toggle { name = "lamp-on-"+track.Id, tooltip = "点灯" };
                    row.Add(toggle);
                    toggle.RegisterValueChangedCallback(e => { StopPlayback(); SetSceneVisibility(new[] { track }, e.newValue); SyncLightSelector(); });
                    var swatch = new Label { name = "lamp-color-"+track.Id };
                    swatch.style.width = 14; swatch.style.minWidth = 14;
                    row.Add(swatch);
                    var choose = Action(row, track.Name, true, () => {
                        StopPlayback(); ChangeMode(false); SelectTrack(track);
                    });
                    choose.name = "lamp-select-"+track.Id;
                    choose.style.flexGrow = 1;
                    var kind = new Label();
                    var power = new Label();
                    row.Add(kind); row.Add(power);
                    lampRows.Add((track,choose,kind,power,swatch,toggle));
                }
            }
            foreach (var row in lampRows) {
                var config = LampConfiguration(row.track);
                if (config == null) continue;
                string kind = row.track == lightTrack ? "主照明・影" : LampTypes[config.type];
                row.name.text = row.track.Name;
                row.name.authoredText = row.track != lightTrack;
                row.name.tooltip = row.track.Name;
                row.kind.text = kind;
                row.power.text = "×"+config.power.ToString("0.##");
                row.power.tooltip = "強さ";
                row.name.EnableInClassList("active-tool", row.track == EditingLight);
                row.enabled.SetValueWithoutNotify(SceneVisibility(row.track) == true);
                row.swatch.style.BackgroundColor = "#"+ColorUtility.ToHtmlStringRGB(row.track.Current.Color);
                row.swatch.tooltip = "#"+ColorUtility.ToHtmlStringRGB(row.track.Current.Color);
            }
            var active = LampConfiguration(EditingLight);
            if (active == null) return;
            if (soloLight != null && !sceneTracks.Contains(soloLight)) soloLight = null;
            soloToggle.SetValueWithoutNotify(soloLight == EditingLight);
            lampType.SetValueWithoutNotify(LampTypes[active.type]);
            lampType.SetEnabled(EditingLight != lightTrack);
            lampPower.SetValueWithoutNotify(active.power);
            for (int i = 0; i < 3; i++) {
                lampPosition[i].SetValueWithoutNotify(active.position[i]);
                lampPosition[i].EnableInClassList("hidden", active.type == 0);
                lightSliders[i+3]?.EnableInClassList("hidden", active.type == 1);
            }
            lampRange.SetValueWithoutNotify(active.range);
            lampRange.EnableInClassList("hidden", active.type == 0);
            lampAngle.SetValueWithoutNotify(active.cone);
            lampAngle.EnableInClassList("hidden", active.type != 2);
            addLightButton.SetEnabled(additionalLights.Count < MaximumAdditionalLights && !exporting);
            removeLightButton.SetEnabled(EditingLight != lightTrack && !exporting);
        }

        void SyncRenderLamps()
        {
            if (previewLamp == null) return;
            var single = exporting ? null : soloLight;
            previewLamp.enabled = single == null || single == lightTrack;
            foreach (var item in additionalLights) item.Lamp.enabled = single == null || single == item.Track;
        }

        SceneLight CreateSceneLight(string name)
        {
            var go = new GameObject(name);
            go.transform.SetParent(previewRig.transform, false);
            var lamp = go.AddComponent<Light>(); lamp.type = LightType.Directional;
            lamp.cullingMask = 1 << 30; lamp.shadows = LightShadows.None;
            lamp.renderMode = LightRenderMode.ForcePixel;
            var item = new SceneLight { Lamp = lamp };
            item.Track = new MotionTrack<LightPose>(name,LightPose.Initial,LightPose.Blend,p => ApplyLamp(item,p));
            retainedLights.Add(item);
            return item;
        }

        void ApplyLamp(SceneLight item, LightPose pose)
        {
            var s = item.Settings;
            var lamp = item.Lamp;
            lamp.type = s.type == 1 ? LightType.Point : s.type == 2 ? LightType.Spot : LightType.Directional;
            lamp.transform.position = s.position;
            lamp.range = s.range; lamp.spotAngle = s.cone;
            ApplySceneLight(lamp, pose);
            lamp.intensity *= s.power;
        }

        static bool ValidLamp(LampSettings s) => s != null && s.type >= 0 && s.type <= 2 &&
            float.IsFinite(s.position.sqrMagnitude) && s.range >= .01f && s.range <= 10000 &&
            s.cone >= 1 && s.cone <= 179 && s.power >= 0 && s.power <= 100;

        void SetSceneLightPresent(SceneLight item, bool present, int index)
        {
            if (present && !additionalLights.Contains(item)) {
                additionalLights.Insert(Mathf.Clamp(index,0,additionalLights.Count),item);
                sceneTracks.Add(item.Track); item.Lamp.gameObject.SetActive(true); item.Track.Seek(frame);
            } else if (!present) {
                if (soloLight == item.Track) { soloLight = null; SyncRenderLamps(); }
                additionalLights.Remove(item); sceneTracks.Remove(item.Track); item.Lamp.gameObject.SetActive(false);
                selectedRows.Remove(item.Track); selectedKeys.RemoveWhere(k => k.track == item.Track);
            }
            var target = present ? item.Track : lightTrack;
            ChangeMode(false); SelectTrack(target);
        }

        void AddSceneLight()
        {
            if (exporting || additionalLights.Count >= MaximumAdditionalLights) return;
            StopPlayback();
            int number = 2;
            while (retainedLights.Any(l => l.Track.Name == "照明 " + number) || sceneTracks.Any(t => t.Name == "照明 " + number)) number++;
            var item = CreateSceneLight("照明 " + number); int index = additionalLights.Count;
            SetSceneLightPresent(item,true,index);
            PushOperation(lightTrack,(_,forward) => SetSceneLightPresent(item,forward,index));
        }

        void RemoveSceneLight()
        {
            if (exporting) return;
            var item = additionalLights.FirstOrDefault(l => l.Track == EditingLight);
            if (item == null) return;
            StopPlayback(); int index = additionalLights.IndexOf(item);
            SetSceneLightPresent(item,false,index);
            PushOperation(lightTrack,(_,forward) => SetSceneLightPresent(item,!forward,index));
        }

        string[] CaptureAdditionalLights() => additionalLights.Select(l => l.Track.Name).ToArray();

        void ReleaseInactiveSceneLights()
        {
            if (undo.Count != 0 || redo.Count != 0) return;
            foreach (var item in retainedLights.Where(l => !additionalLights.Contains(l)).ToArray()) {
                if (item.Lamp != null) Destroy(item.Lamp.gameObject);
                retainedLights.Remove(item);
            }
        }

        void RestoreAdditionalLights(string[] names, LampSettings[] settings = null)
        {
            names ??= Array.Empty<string>();
            if (names.Length > MaximumAdditionalLights || names.Any(n => string.IsNullOrWhiteSpace(n) || n.Length > 80 || n == lightTrack.Name) || names.Distinct().Count() != names.Length)
                throw new InvalidDataException("追加照明の名前または数が不正です。");
            if (settings?.Length == 0) settings = null;
            if (settings != null && (settings.Length != names.Length || settings.Any(s => !ValidLamp(s))))
                throw new InvalidDataException("照明設定が不正です。");
            foreach (var item in retainedLights) {
                sceneTracks.Remove(item.Track);
                if (item.Lamp != null) item.Lamp.gameObject.SetActive(false);
            }
            additionalLights.Clear(); editingLight = lightTrack; soloLight = null; SyncRenderLamps();
            foreach (var name in names) {
                var item = retainedLights.FirstOrDefault(l => l.Track.Name == name) ?? CreateSceneLight(name);
                item.Settings = settings?[additionalLights.Count] ?? new LampSettings();
                additionalLights.Add(item); sceneTracks.Add(item.Track); item.Lamp.gameObject.SetActive(true); item.Track.Seek(frame);
            }
            SyncLightSelector();
        }
    }
}
