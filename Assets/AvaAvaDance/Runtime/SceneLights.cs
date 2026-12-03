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
        DropdownField lightSelector;
        Button addLightButton, removeLightButton;
        MotionTrack<LightPose> EditingLight => editingLight != null && sceneTracks.Contains(editingLight) ? editingLight : lightTrack;

        void BuildLightSelector(WorkspaceNode parent)
        {
            lightSelector = new DropdownField { name = "scene-light-selector", tooltip = "編集する方向光（影は主照明）", authoredChoiceStart = 1 };
            parent.Add(lightSelector);
            lightSelector.RegisterValueChangedCallback(e => {
                var target = sceneTracks.OfType<MotionTrack<LightPose>>().FirstOrDefault(t => t.Name == e.newValue);
                if (target == null) return;
                StopPlayback(); editingLight = target; ChangeMode(false); SelectTrack(target);
            });
            var row = Box(parent,"scene-light-management","row");
            addLightButton = Action(row,"照明追加",true,AddSceneLight);
            removeLightButton = Action(row,"照明削除",true,RemoveSceneLight);
            Action(parent, "照明の種類・位置…", true, ShowLocalLamp);
            SyncLightSelector();
        }

        void SyncLightSelector()
        {
            if (selectedTrack is MotionTrack<LightPose> selected && sceneTracks.Contains(selected)) editingLight = selected;
            if (lightSelector == null || lightTrack == null) return;
            lightSelector.choices = sceneTracks.OfType<MotionTrack<LightPose>>().Select(t => t.Name).ToList();
            lightSelector.SetValueWithoutNotify(EditingLight.Name);
            addLightButton?.SetEnabled(additionalLights.Count < MaximumAdditionalLights && !exporting);
            removeLightButton?.SetEnabled(EditingLight != lightTrack && !exporting);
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
            lamp.intensity = (s.type == 1 ? 1.6f : lamp.intensity) * s.power;
        }

        void ShowLocalLamp()
        {
            var lamp = additionalLights.Find(l => l.Track == EditingLight);
            if (lamp == null) { status.text = "照明を追加し、その照明を選んでください。"; return; }
            ShowDialog("照明の種類・位置", out var body);
            var before = lamp.Settings;
            var types = new List<string> { "方向光", "点光源", "スポットライト" };
            var kind = new DropdownField { choices = types, value = types[before.type] }; body.Add(kind);
            FloatField Field(string name, float value) {
                var f = new FloatField(name) { value = value }; body.Add(f); return f;
            }
            var x = Field("X (m)", before.position.x); var y = Field("Y (m)", before.position.y); var z = Field("Z (m)", before.position.z);
            var range = Field("照射距離 (m)", before.range); var cone = Field("スポット角 (°)", before.cone); var power = Field("強さ", before.power);
            void Present(LampSettings settings) { lamp.Settings = settings; ApplyLamp(lamp, lamp.Track.Current); }
            Action(body, "適用", true, () => {
                var after = new LampSettings { type = types.IndexOf(kind.value), position = new Vector3(x.value,y.value,z.value), range = range.value, cone = cone.value, power = power.value };
                if (!ValidLamp(after)) { status.text = "距離は0.01〜10000 m、角度は1〜179°、強さは0〜100です。"; return; }
                Present(after); PushOperation(lamp.Track, (_,forward) => Present(forward ? after : before)); CloseDialog();
            });
            Action(body, "キャンセル", true, CloseDialog);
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
            additionalLights.Clear(); editingLight = lightTrack;
            foreach (var name in names) {
                var item = retainedLights.FirstOrDefault(l => l.Track.Name == name) ?? CreateSceneLight(name);
                item.Settings = settings?[additionalLights.Count] ?? new LampSettings();
                additionalLights.Add(item); sceneTracks.Add(item.Track); item.Lamp.gameObject.SetActive(true); item.Track.Seek(frame);
            }
            SyncLightSelector();
        }
    }
}
