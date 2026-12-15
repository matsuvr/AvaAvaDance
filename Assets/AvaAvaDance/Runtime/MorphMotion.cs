using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using AvaAvaDance.Bindings;

namespace AvaAvaDance
{
    public sealed partial class DanceApp
    {
        sealed class MorphGroup
        {
            public DropdownField List;
            public Slider Weight;
            public FloatField Number;
            public WorkspaceNode Control;
            public List<MotionTrack<float>> Tracks = new List<MotionTrack<float>>();
            public MotionTrack<float> Current => List.index >= 0 && List.index < Tracks.Count ? Tracks[List.index] : null;
        }

        readonly MorphGroup[] morphGroups = new MorphGroup[4];
        static readonly string[] MorphCategories = { "目", "リップ", "まゆ", "その他" };

        void BuildMorphControls(WorkspaceNode bottom)
        {
            morph = Panel(bottom, "morph", "表情操作");
            var grid = Box(morph, "morph-grid", "morph-grid");
            for (int i = 0; i < morphGroups.Length; i++)
            {
                var group = new MorphGroup(); morphGroups[i] = group;
                var control = Box(grid, "morph-" + i, "morph-control"); group.Control = control;
                var category = new Foldout { text = MorphCategories[i], value = true };
                category.AddToClassList("inspector-foldout"); control.Add(category);
                var header = Box(category, "weight-row", "row");
                group.List = Choice(header, new[] { "なし" }, category.text);
                group.List.style.flexGrow = 1;
                Action(header, "登録", true, () => RegisterKey(group.Current)).style.flexGrow = 0;
                var weights=Box(category,"weight-edit","row");
                group.Weight=new Slider(0,1) { tooltip = category.text }; weights.Add(group.Weight);
                group.Number=new FloatField{tooltip=category.text,isDelayed=true,formatString="0.###"};weights.Add(group.Number);
                group.Number.RegisterValueChangedCallback(e=>{
                    if(group.Current==null || !float.IsFinite(e.newValue)){SyncMorphControls();return;}
                    var track = group.Current;
                    SetDraftValues(new Dictionary<MotionTrack, object> { [track] = e.newValue }, true);
                    if (selectedTrack != track) SelectTrack(track);
                });
                group.List.RegisterValueChangedCallback(_ => { if (group.Current != null) SelectTrack(group.Current); });
                BindDraftSlider(group.Weight, () => group.Current);
                group.Weight.RegisterValueChangedCallback(e =>
                {
                    var track = group.Current;
                    if (track == null || !float.IsFinite(e.newValue)) { SyncMorphControls(); return; }
                    EditDraftSlider(group.Weight, track, Mathf.Clamp01(e.newValue));
                    if (selectedTrack != track) SelectTrack(track);
                });
            }
        }

        int MorphCategory(string name)
        {
            var control=actor.controller?.morphs?.FirstOrDefault(m=>m.name==name);
            if(control?.category>=1 && control.category<=4)return control.category-1;
            string n = name.ToLowerInvariant();
            bool Match(params string[] parts) => parts.Any(n.Contains);
            if (Match("まゆ","眉","brow","mayu")) return 2;
            if (Match("まばたき","ウィンク","目","瞳","eye","wink","blink","lash")) return 0;
            if (Match("口","舌","リップ","mouth","lip","vrc.v_","viseme","tongue") ||
                new[] { "あ","い","う","え","お","a","i","u","e","o","aa","ih","ou","ee","oh" }.Contains(n)) return 1;
            return 3;
        }

        void BindMorphs(bool useMeshMorphs)
        {
            if (actor.vrm != null && !useMeshMorphs)
            {
                var expressions = actor.vrm.Runtime.Expression;
                foreach (var key in expressions.ExpressionKeys)
                    if (!key.IsLookAt) AddMorph(key.Name, weight => expressions.SetWeight(key, Mathf.Clamp01(weight)));
            }
            else BindMeshMorphs();
            foreach (var group in morphGroups)
            {
                group.List.choices = group.Tracks.Select(MorphName).ToList();
                group.List.authoredChoiceStart = 0;
                group.List.SetValueWithoutNotify(group.List.choices.FirstOrDefault() ?? "なし");
            }
            SyncMorphControls();
        }

        void AddMorph(string name, Action<float> apply,float initial=0)
        {
            var track = new MotionTrack<float>("表情：" + name, initial, Mathf.Lerp, apply);
            actor.modelTracks.Add(track);
            morphGroups[MorphCategory(name)].Tracks.Add(track);
        }

        void BindMeshMorphs()
        {
            var targets = new Dictionary<string, List<(SkinnedMeshRenderer renderer, int index)>>();
            foreach (var skin in actor.avatar.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                var mesh = skin.sharedMesh;
                for (int i = 0; i < mesh.blendShapeCount; i++)
                {
                    string name = mesh.GetBlendShapeName(i);
                    if (!targets.TryGetValue(name, out var list))
                        targets.Add(name, list = new List<(SkinnedMeshRenderer, int)>());
                    list.Add((skin, i));
                }
            }
            foreach (var item in targets)
            {
                var destinations = item.Value;
                var first = destinations[0];
                float initial = first.renderer.GetBlendShapeWeight(first.index);
                var offsets = destinations.Select(target => target.renderer.GetBlendShapeWeight(target.index) - initial).ToArray();
                AddMorph(item.Key, weight =>
                {
                    for (int i = 0; i < destinations.Count; i++)
                    {
                        var (skin, index) = destinations[i];
                        skin.SetBlendShapeWeight(index, 100 * weight + offsets[i]);
                    }
                }, initial / 100);
            }
        }

        void SyncMorphControls()
        {
            foreach (var group in morphGroups)
            {
                group.Control.SetEnabled(group.Tracks.Count > 0);
                group.List.SetEnabled(group.Tracks.Count > 1);
                if (selectedTrack is MotionTrack<float> selected && group.Tracks.Contains(selected))
                    group.List.SetValueWithoutNotify(selected.Name.Substring(3));
                group.Weight.SetValueWithoutNotify(Mathf.Clamp01(group.Current?.Current ?? 0));
                group.Number.SetValueWithoutNotify(group.Current?.Current ?? 0);
            }
        }
    }
}
