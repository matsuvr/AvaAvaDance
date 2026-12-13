using System;
using System.Linq;
using UnityEngine;

namespace AvaAvaDance
{
    public sealed partial class DanceApp
    {
        void CheckSceneLights()
        {
            var before = CaptureProject();
            var history = undo.ToArray(); var future = redo.ToArray();
            var originalTrack = selectedTrack; bool originalMode = modelMode;
            int originalFrame = frame;
            void Require(bool test,string message) { if(!test)throw new InvalidOperationException("Scene lights: "+message); }
            try {
                ChangeMode(false); RestoreAdditionalLights(Array.Empty<string>(), Array.Empty<LampSettings>()); ResetHistory();
                AddSceneLight(); var added = EditingLight;
                Require(added != lightTrack && additionalLights.Count == 1,"add and select");
                soloToggle.value = true;
                Require(!previewLamp.enabled && additionalLights.Single().Lamp.enabled, "solo preview");
                exporting = true;
                try { SyncRenderLamps(); Require(previewLamp.enabled && additionalLights.Single().Lamp.enabled, "export ignores solo"); }
                finally { exporting = false; SyncRenderLamps(); }
                Require(!previewLamp.enabled, "return to solo preview");
                SelectTrack(lightTrack);
                Require(previewLamp.enabled && !additionalLights.Single().Lamp.enabled && soloToggle.value, "solo follows selected light");
                soloToggle.value = false;
                lampPower.value = 2;
                Require(Mathf.Approximately(previewLamp.intensity,3.2f) && CaptureProject().mainLight.power == 2, "primary intensity and archive");
                ApplyHistory(false);
                Require(Mathf.Approximately(previewLamp.intensity,1.6f), "undo primary intensity");
                SelectTrack(added);
                SetFrame(10); var primary = lightTrack.Current;
                var pose = added.Current; pose.Color = Color.red; pose.Direction = Vector3.right;
                added.Preview(pose); RegisterKey(added);
                Require(added.Frames.Contains(10) && lightTrack.Current.Equals(primary),"independent key registration");
                ApplyHistory(false); Require(!added.Frames.Contains(10),"key undo");
                ApplyHistory(true); Require(added.Frames.Contains(10),"key redo");
                SetFrame(5);
                var item = additionalLights.Single();
                Require(item.Lamp.color == added.Current.Color && item.Lamp.intensity > 0,"timeline applies rendered light");
                string name = added.Name, identity = added.Id;
                Require(!RenameSceneObject(added, lightTrack.Name) && RenameSceneObject(added, "Key Light") &&
                    added.Id == identity && added.Frames.Contains(10), "rename preserves light identity and keys");
                ApplyHistory(false); Require(added.Name == name, "rename undo");
                ApplyHistory(true); Require(added.Name == "Key Light", "rename redo");
                item.Settings = new LampSettings { type=2, position=Vector3.right, range=8, cone=35, power=2 };
                ApplyLamp(item,added.Current);
                Require(item.Lamp.type==LightType.Spot && item.Lamp.transform.position==Vector3.right && item.Lamp.spotAngle==35,"spot cone and location");
                var savedLamps=CaptureProject().lamps;
                var savedNames = CaptureAdditionalLights(); var saved = CaptureMotion(false);
                RestoreAdditionalLights(Array.Empty<string>(), Array.Empty<LampSettings>()); RestoreAdditionalLights(savedNames,savedLamps); RestoreMotion(saved,false);
                Require(additionalLights.Single().Lamp.type==LightType.Spot && additionalLights.Single().Lamp.range==8,"saved local light");
                Require(additionalLights.Count == 1 && additionalLights[0].Track.Frames.Contains(10),"motion restore");
                editingLight = additionalLights[0].Track; SelectTrack(editingLight);
                RemoveSceneLight(); Require(additionalLights.Count == 0 && !item.Lamp.gameObject.activeSelf,"remove");
                ApplyHistory(false); Require(additionalLights.Count == 1 && item.Lamp.gameObject.activeSelf,"remove undo");
                ApplyHistory(true); Require(additionalLights.Count == 0,"remove redo");
                for (int i=0;i<MaximumAdditionalLights+2;i++)AddSceneLight();
                Require(additionalLights.Count == MaximumAdditionalLights,"bounded lights");
                bool rejected=false;
                try { RestoreAdditionalLights(new[]{"same","same"}, new[] { new LampSettings(), new LampSettings() }); } catch(System.IO.InvalidDataException) { rejected=true; }
                Require(rejected && additionalLights.Count == MaximumAdditionalLights,"reject malformed names before changing scene");
                editingLight=lightTrack;SelectTrack(lightTrack);RemoveSceneLight();
                Require(sceneTracks.Contains(lightTrack),"primary light cannot be removed");
            } finally {
                soloLight = null; mainLamp = before.mainLight ?? new LampSettings();
                RestoreAdditionalLights(before.additionalLights,before.lamps); RestoreMotion(before.sceneMotion,false);
                ResetHistory(); foreach(var group in history.Reverse())undo.Push(group);foreach(var group in future.Reverse())redo.Push(group);
                ChangeMode(originalMode);SelectTrack(originalTrack);SetFrame(originalFrame);RestoreMotion(before.sceneDraft,false,true);
                SyncControls();RefreshKeyButtons();
            }
        }
    }
}
