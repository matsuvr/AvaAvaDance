using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Ava.Extensions;
using AvaAvaDance.Import;
using UniGLTF;
using UnityEngine;
using AvaAvaDance.Bindings;
using Object=UnityEngine.Object;

namespace AvaAvaDance
{
    [Serializable] internal struct AccessoryPose
    {
        public Vector3 Position,Rotation;
        public float Scale,Opacity;
        public bool Hidden;
        public string Parent, Model, ParentId;
        internal const string CameraParent = "$camera";
        internal const int OutputSlot = 4;
        internal bool ScreenSpace => CameraSlot == OutputSlot;
        internal bool AlwaysOnTop => ScreenSpace && ParentId == "foreground";
        internal int CameraSlot => Model == CameraParent ? ParentId switch
        {
            "A" => 1, "B" => 2, "C" => 3, "output" or "foreground" => OutputSlot, _ => 0
        } : 0;
        public static AccessoryPose Initial => new AccessoryPose {Scale=1,Opacity=1};
        public static AccessoryPose Blend(AccessoryPose a, AccessoryPose b, float t)
        {
            if (a.ScreenSpace && b.ScreenSpace || a.Model == b.Model && a.ParentId == b.ParentId)
            {
                a.Position = Vector3.Lerp(a.Position, b.Position, t);
                a.Rotation = Vector3.Lerp(a.Rotation, b.Rotation, t);
                a.Scale = Mathf.Lerp(a.Scale, b.Scale, t);
            }
            a.Opacity = Mathf.Lerp(a.Opacity, b.Opacity, t);
            return a;
        }
    }

    public sealed partial class DanceApp
    {
        [Serializable] sealed class AccessoryData {
            public string id, name, sourceName, lyricId;
            public float meshUnit;
            public Vector3 pivot;
            internal bool IsSceneModel => IsSceneModelPath(sourceName);
            internal bool IsLyric => !string.IsNullOrEmpty(lyricId);
            internal Quaternion MeshBasis => IsSceneModel || IsLyric ? Quaternion.identity : Quaternion.Euler(0, 180, 0);
            [NonSerialized] public string sourcePath;
            public string[] textures;
            [NonSerialized] public byte[] mesh;
            [NonSerialized] public Dictionary<string,byte[]> images;
        }
        sealed class Prop {
            public AccessoryData Data;
            public GameObject Object;
            public Transform Model;
            public TextMesh Text;
            public Renderer[] Renderers;
            public MotionTrack<AccessoryPose> Track;
            public Material[] Materials;
            public Color[] Colors;
            public string[] Maps;
            public int[] Queues;
            public int ListIndex = -1, TrackIndex = -1, DraftFrame = -1;
            public AccessoryPose Draft;
            public SlotLook[] Looks;
        }
        readonly List<Prop> props=new List<Prop>();
        readonly Dictionary<Material,DirectXMesh.MaterialSurface> accessoryMaterials=new Dictionary<Material,DirectXMesh.MaterialSurface>();
        DropdownField propList, propParent;
        Toggle propVisible;
        Button propRemove,propRegister,propMatch,propLyrics;
        readonly FloatField[] pivotFields = new FloatField[3];
        FloatField[] propFields=new FloatField[8];
        Prop activeProp;
        readonly List<(Actor owner,BoneBinding bone,string label)> propParents=new List<(Actor,BoneBinding,string)>();
        static readonly (HumanBodyBones role, string label)[] CommonPropParents = {
            (HumanBodyBones.RightHand, "右手首"), (HumanBodyBones.LeftHand, "左手首"),
            (HumanBodyBones.RightLowerArm, "右ひじ"), (HumanBodyBones.LeftLowerArm, "左ひじ"),
            (HumanBodyBones.Head, "頭")
        };

        void RefreshPropParents()
        {
            propParents.Clear();
            foreach(var a in drawOrder){
                var names=new HashSet<string>(a.bones.GroupBy(b=>b.Track.Name).Where(g=>g.Count()>1).Select(g=>g.Key));
                var common = new Dictionary<Transform, string>();
                if (a.humanBones != null)
                    foreach (var (role, label) in CommonPropParents)
                        if (a.humanBones.TryGetValue(role, out var joint))
                            common[joint] = workspaceLanguage == "ja" ? label : role.ToString();
                foreach(var b in a.bones.OrderByDescending(b => common.ContainsKey(b.Joint))){
                    var label=b.Track.Name+(names.Contains(b.Track.Name)?" ("+b.Track.Id+")":"");
                    if (common.TryGetValue(b.Joint, out string roleName) && !label.Equals(roleName, StringComparison.OrdinalIgnoreCase))
                        label = roleName + " / " + label;
                    propParents.Add((a,b,drawOrder.Count>1?a.label+"："+label:label));
                }
            }
            if(propParent!=null)propParent.choices=SceneParents.Concat(propParents.Select(b=>b.label)).ToList();
        }
        int screenMode;
        readonly ScreenHistory previewHistory=new ScreenHistory(), movieHistory=new ScreenHistory();
        UnityEngine.Rendering.CommandBuffer screenCopy;
        sealed class ScreenHistory : IDisposable
        {
            public RenderTexture Input,Output;
            public float Sample=float.NaN;
            public long Document;
            public void Dispose(){
                foreach(var texture in new[]{Input,Output})if(texture!=null){texture.Release();UnityEngine.Object.Destroy(texture);}
                Input=Output=null;Sample=float.NaN;
            }
            public void Begin(int width,int height,Color background,float time,long document)
            {
                if(Input==null || Input.width!=width || Input.height!=height || Document!=document){
                    Dispose();Document=document;
                    Input=new RenderTexture(width,height,0){name="スクリーン入力"};Output=new RenderTexture(width,height,0){name="スクリーン出力"};
                    var previous=RenderTexture.active;
                    try{foreach(var texture in new[]{Input,Output}){texture.Create();RenderTexture.active=texture;GL.Clear(false,true,background);}}
                    finally{RenderTexture.active=previous;}
                }else if(!float.IsNaN(Sample) && Sample!=time){var prior=Input;Input=Output;Output=prior;}
                Sample=time;
            }
        }
        Vector3 propFloor => new Vector3(0,-1,0);
        Matrix4x4 EffectWorld=>Matrix4x4.TRS(propFloor,Quaternion.Euler(0,180,0),Vector3.one*SceneUnit).inverse;

        void BuildAccessories(WorkspaceNode bottom)
        {
            accessory=Panel(bottom,"accessory","アクセサリ操作");
            propList=Choice(accessory,new[]{"アクセサリ未読込"}, "アクセサリ操作");
            propList.RegisterValueChangedCallback(e=>{
                var prop=props.Find(p=>p.Data.name==e.newValue); if(prop!=null)SelectTrack(prop.Track);
            });
            var row=Box(accessory,"prop-buttons","row");
            Action(row,"読込",true,PickAccessory);
            propRemove=Action(row,"削除",false,()=>RemoveProp(activeProp));
            propLyrics = Action(accessory, "リリックを配置…", true, () => {
                if (activeProp?.Data.IsLyric == true) FindLyric(activeProp.Data.lyricId)?.OpenEditor(frame);
                else ShowLyricPlacement();
            });
            propLyrics.name = "prop-lyrics";
            propVisible=new Toggle("表示");accessory.Add(propVisible);
            propVisible.RegisterValueChangedCallback(e=>EditProp(p=>{p.Hidden=!e.newValue;return p;}));
            propParent=Choice(accessory,SceneParents, "外部親");
            propParent.name = "prop-parent";
            propParent.tooltip = "親を変更（現在の位置と向きを維持）";
            propParent.authoredChoiceStart=SceneParents.Length;
            propParent.RegisterValueChangedCallback(e=>{
                int index = propParent.index;
                if (index < SceneParents.Length) ParentProp(activeProp, null, null, index);
                else
                {
                    var choice = propParents[index - SceneParents.Length];
                    ParentProp(activeProp, choice.owner, choice.bone);
                }
            });
            propMatch = Action(accessory, "位置と回転軸を一致", false, () => MatchProp(activeProp));
            propMatch.name = "prop-match";
            propMatch.tooltip = "ボーンの原点または画面中央に移動し、親の回転軸に合わせます";
            screenCoordinates = new Label("XY は画面左下からの %　Z はカメラからの距離");
            accessory.Add(screenCoordinates);
            propForeground = new Toggle("常に最前面に表示") { name = "prop-foreground" };
            accessory.Add(propForeground);
            propForeground.RegisterValueChangedCallback(e => {
                var pose = activeProp.Track.Current;
                pose.ParentId = e.newValue ? "foreground" : "output";
                SetPropBinding(activeProp, pose);
            });
            for(int i=0;i<8;i++) {
                if(i==0 || i==3 || i==6)row=Box(accessory,"prop-values-"+i,"row");
                int axis=i;
                var f=new FloatField(new[]{"X","Y","Z","Rx","Ry","Rz","Si","Tr"}[i]) {isDelayed=true,formatString="0.##"};
                propFields[i]=f;row.Add(f);f.RegisterValueChangedCallback(e=>EditProp(p=>{
                    if(axis<3)p.Position[axis]=e.newValue;else if(axis<6)p.Rotation[axis-3]=e.newValue;
                    else if(axis==6)p.Scale=e.newValue;else p.Opacity=e.newValue;
                    return p;
                }));
            }
            row = Box(accessory, "prop-pivot", "row");
            for (int i = 0; i < pivotFields.Length; i++)
            {
                int axis = i;
                var field = new FloatField("P" + "xyz"[i]) { isDelayed = true, formatString = "0.###", tooltip = "回転ピボット（モデル原点から）" };
                pivotFields[i] = field;
                row.Add(field);
                field.RegisterValueChangedCallback(e => EditPivot(axis, e.newValue));
            }
            propRegister=Action(accessory,"登録",false,()=>RegisterKey(activeProp?.Track));
        }

        const string WorldParent = "ワールド（地面）";
        static readonly string[] SceneParents = { WorldParent, "撮影カメラ A", "撮影カメラ B", "撮影カメラ C", "出力カメラ（画面座標）" };
        Label screenCoordinates;
        Toggle propForeground;

        static Quaternion ParentAxes(Prop prop, BoneBinding bone) => bone == null ? Quaternion.identity :
            bone.Joint.rotation * (prop.Data.IsSceneModel || prop.Data.IsLyric ? bone.EditingBasis : Quaternion.identity);

        static float ParentScale(Prop prop, Actor owner) => (prop.Data.IsSceneModel || prop.Data.IsLyric) && owner != null ? owner.placementScale : 1;

        Pose PropFrame(Prop prop, AccessoryPose pose, out float scale)
        {
            scale = 1;
            if (pose.ScreenSpace)
                return new Pose(previewCamera.transform.position, previewCamera.transform.rotation);
            if (pose.CameraSlot > 0)
                return CameraFrame(CameraAtIndex(pose.CameraSlot - 1)?.Current ?? CameraPose.Initial);
            var bone = ResolvePropParent(pose, out var owner);
            if (bone != null) scale = ParentScale(prop, owner);
            return new Pose(bone?.Joint.position ?? propFloor, ParentAxes(prop, bone));
        }

        Vector2 ScreenFrameSize(float depth)
        {
            float height = 2 * (previewCamera.orthographic ? previewCamera.orthographicSize :
                depth * Mathf.Tan(previewCamera.fieldOfView * Mathf.Deg2Rad * .5f));
            var size = new Vector2(height * previewCamera.aspect, height);
            if (!ShowShotGate) return size;
            var gate = ShotGateFraction;
            return Vector2.Scale(size, new Vector2(gate.Width, gate.Height));
        }


        void SetLocalPosition(ref AccessoryPose pose, Vector3 offset, ref float scale)
        {
            pose.Position = offset / (SceneUnit * scale);
            if (!pose.ScreenSpace) return;
            var size = ScreenFrameSize(offset.z);
            pose.Position.x = 50 + 100 * offset.x / size.x;
            pose.Position.y = 50 + 100 * offset.y / size.y;
            scale = size.y / 2;
        }

        void ParentProp(Prop prop, Actor owner, BoneBinding bone, int slot = 0)
        {
            var pose = prop.Track.Current;
            if (slot == 2 || slot == 3) SetShotRig(true);
            pose.Model = slot > 0 ? AccessoryPose.CameraParent : owner?.id;
            pose.Parent = slot > 0 ? SceneParents[slot] : bone?.Track.Name;
            pose.ParentId = slot == AccessoryPose.OutputSlot ? "output" : slot > 0 ? "ABC"[slot - 1].ToString() : bone?.Track.Id;
            var parent = PropFrame(prop, pose, out float scale);
            var inverse = Quaternion.Inverse(parent.rotation);
            var target = prop.Object.transform;
            var offset = inverse * (target.position - parent.position);
            if (pose.ScreenSpace && offset.z <= previewCamera.nearClipPlane)
                offset = Vector3.forward * (CameraPose.Initial.Distance * SceneUnit);
            SetLocalPosition(ref pose, offset, ref scale);
            pose.Rotation = SignedAngles(inverse * target.rotation * Quaternion.Inverse(prop.Data.MeshBasis));
            pose.Scale = target.localScale.x / (prop.Data.meshUnit * scale);
            SetPropBinding(prop, pose);
        }

        void MatchProp(Prop prop)
        {
            var pose = prop.Track.Current;
            pose.Position = pose.Rotation = Vector3.zero;
            if (pose.CameraSlot > 0)
            {
                pose.Position.z = CameraPose.Initial.Distance;
                if (pose.ScreenSpace) pose.Position.x = pose.Position.y = 50;
                if (prop.Data.IsLyric) pose.Rotation.y = 180;
            }
            SetPropBinding(prop, pose);
        }

        void SetPropBinding(Prop prop, AccessoryPose pose)
        {
            if (!ValidPose(pose)) throw new InvalidDataException("アクセサリの姿勢が不正です。");
            if (modelMode) ChangeMode(false);
            WriteKey(prop.Track, pose);
            SelectInspector(InspectorTab.Channels);
            RefreshOutliner();
        }

        void EditPivot(int axis, float value)
        {
            var prop = activeProp;
            var before = prop.Data.pivot;
            var after = before;
            after[axis] = value;
            if (!VectorOK(after) || before == after) { SyncProp(); return; }
            void Apply(MotionTrack track, Vector3 pivot)
            {
                var target = props.First(p => p.Track == track);
                target.Data.pivot = pivot;
                target.Model.localPosition = -pivot * SceneUnit;
                sourceRevision++;
                SyncProp();
            }
            Apply(prop.Track, after);
            PushOperation(prop.Track, (track, forward) => Apply(track, forward ? after : before));
        }
        void EditProp(Func<AccessoryPose,AccessoryPose> change)
        {
            if(activeProp==null)return;
            var value=change(activeProp.Track.Current);
            if (ValidPose(value))
            {
                var track = activeProp.Track;
                SetDraftValues(new Dictionary<MotionTrack, object> { [track] = value }, track.Target == null);
                if (selectedTrack != track) SelectTrack(track);
            }
            SyncProp();
        }
        void SyncProp()
        {
            if(propList==null)return;
            var list=props.Select(p=>p.Data.name).ToList();if(list.Count==0)list.Add("アクセサリ未読込");
            propList.authoredChoiceStart=props.Count==0?1:0;
            propList.choices=list;propList.SetValueWithoutNotify(activeProp?.Data.name??list[0]);propList.SetEnabled(props.Count>1);
            bool ready=activeProp!=null;
            propLyrics.text = ready && activeProp.Data.IsLyric ? "歌詞を編集…" : "リリックを配置…";
            propLyrics.SetEnabled(HasLyricLayers());
            propRemove.text = ready && activeProp.Data.IsLyric ? "画面に戻す" : "削除";
            propRemove.SetEnabled(ready);propRegister.SetEnabled(ready);propVisible.SetEnabled(ready);
            var value=ready?activeProp.Track.Current:AccessoryPose.Initial;
            propVisible.SetValueWithoutNotify(!value.Hidden);
            var parent=ResolvePropParent(value);
            propParent.SetValueWithoutNotify(value.CameraSlot > 0 ? SceneParents[value.CameraSlot] :
                propParents.Find(b=>b.bone==parent).label??WorldParent);
            bool bind = ready && activeProp.Track.Target == null;
            propParent.SetEnabled(bind);
            propMatch.SetEnabled(bind && (parent != null || value.CameraSlot > 0));
            screenCoordinates.EnableInClassList("hidden", !value.ScreenSpace);
            propForeground.EnableInClassList("hidden", !value.ScreenSpace);
            propForeground.SetValueWithoutNotify(value.AlwaysOnTop);
            propForeground.SetEnabled(bind && value.ScreenSpace);
            pivotFields[0].parent.EnableInClassList("hidden", !ready || activeProp.Model == null);
            for (int i = 0; i < pivotFields.Length; i++)
                pivotFields[i].SetValueWithoutNotify(ready ? activeProp.Data.pivot[i] : 0);
            for(int i=0;i<8;i++) {
                propFields[i].SetEnabled(ready);
                propFields[i].SetValueWithoutNotify(i<3?value.Position[i]:i<6?value.Rotation[i-3]:i==6?value.Scale:value.Opacity);
            }
        }

        void ApplyProp(Prop prop,AccessoryPose pose)
        {
            var obj=prop.Object;obj.SetActive(!pose.Hidden);
            PositionProp(prop,pose);
            for(int i=0;i<prop.Materials.Length;i++) {
                var m=prop.Materials[i];
                if (!m.HasProperty("_Color")) continue;
                Color color=prop.Colors[i];color.a*=pose.Opacity;m.color=color;
                if (prop.Queues != null && (!m.HasProperty("_SrcBlend") || prop.Queues[i] >= 3000)) continue;
                if (prop.Queues != null && pose.Opacity >= 1)
                {
                    m.SetInt("_SrcBlend",1);m.SetInt("_DstBlend",0);m.SetInt("_ZWrite",1);
                    m.DisableKeyword("_ALPHABLEND_ON");
                    m.renderQueue=prop.Queues[i];
                    continue;
                }
                bool blend=color.a<.999f || prop.Maps[i]?.EndsWith(".tga",StringComparison.OrdinalIgnoreCase)==true;
                m.SetInt("_SrcBlend",blend?5:1);m.SetInt("_DstBlend",blend?10:0);m.SetInt("_ZWrite",blend?0:1);
                if(blend)m.EnableKeyword("_ALPHABLEND_ON");else m.DisableKeyword("_ALPHABLEND_ON");
                m.renderQueue=blend?3000:2000;
            }
        }

        BoneBinding ResolvePropParent(AccessoryPose pose) => ResolvePropParent(pose, out _);

        BoneBinding ResolvePropParent(AccessoryPose pose, out Actor owner)
        {
            owner = null;
            if (string.IsNullOrEmpty(pose.Model) || pose.Model == AccessoryPose.CameraParent) return null;
            owner = drawOrder.Find(a => a.id == pose.Model);
            return owner?.bones.Find(b => b.Track.Id == pose.ParentId);
        }

        void ReleasePropBindings(Actor removed)
        {
            var history = undo.Concat(redo).ToArray();
            var placements = props.Concat(history.SelectMany(group => group).Select(c => c.Placement).Where(p => p != null))
                .Distinct().ToDictionary(p => p.Track);
            bool Attached(AccessoryPose pose) => ResolvePropParent(pose, out var owner) != null && owner == removed;
            AccessoryPose World(Prop prop, AccessoryPose pose)
            {
                var basis = PropFrame(prop, pose, out float scale);
                pose.Position = (basis.position - propFloor) / SceneUnit + basis.rotation * (pose.Position * scale);
                pose.Rotation = SignedAngles(basis.rotation * Quaternion.Euler(pose.Rotation));
                pose.Scale *= scale;
                pose.Parent = pose.ParentId = pose.Model = null;
                return pose;
            }
            void ReleaseTrack(Prop prop, MotionTrack<AccessoryPose> track)
            {
                var sampled = track.Sample(frame);
                foreach (int at in track.Frames.ToArray())
                {
                    var key = (AccessoryPose)track.KeyAt(at);
                    if (Attached(key)) track.Write(at, World(prop, key));
                }
                if (Attached(sampled))
                {
                    var keyPose = World(prop, sampled);
                    var delta = track.LayerContribution(frame);
                    keyPose.Position -= delta.position;
                    keyPose.Rotation = SignedAngles(Quaternion.Euler(keyPose.Rotation) * Quaternion.Inverse(delta.rotation));
                    track.Write(frame, keyPose);
                }
            }
            foreach (var prop in placements.Values)
            {
                var current = prop.Track.Current;
                ReleaseTrack(prop, prop.Track);
                if (prop.DraftFrame >= 0 && Attached(prop.Draft)) prop.Draft = World(prop, prop.Draft);
                if (Attached(current) && props.Contains(prop)) prop.Track.Preview(World(prop, current));
            }
            void ReleaseOverwrite(Prop prop, OverwriteState state)
            {
                if (state.Draft is AccessoryPose draft && Attached(draft)) state.Draft = World(prop, draft);
                if (!state.Keys.Any(key => Attached((AccessoryPose)key.Value))) return;
                var saved = new MotionTrack<AccessoryPose>(prop.Track.Name, AccessoryPose.Initial, AccessoryPose.Blend, _ => { });
                if (state.Data.layers != null) saved.Layers.AddRange(state.Data.layers);
                foreach (var key in state.Keys) saved.Write(key.Key, key.Value);
                ReleaseTrack(prop, saved);
                state.Keys = saved.Frames.Select(at => new KeyValuePair<int, object>(at, saved.KeyAt(at))).ToList();
            }
            void UpdateBindings(IList<KeyChange> changes)
            {
                for (int i = 0; i < changes.Count; i++)
                {
                    var edit = changes[i];
                    if (edit.Track is not MotionTrack<AccessoryPose> track || !placements.TryGetValue(track, out var prop)) continue;
                    object ConvertPose(object value) => value is AccessoryPose pose && Attached(pose) ? World(prop, pose) : value;
                    if (edit.Layer == null)
                    {
                        if (edit.Before is OverwriteState before) ReleaseOverwrite(prop, before);
                        if (edit.After is OverwriteState after) ReleaseOverwrite(prop, after);
                        edit.Before = ConvertPose(edit.Before);
                        edit.After = ConvertPose(edit.After);
                    }
                    edit.PreviousDraft = ConvertPose(edit.PreviousDraft);
                    edit.AfterDraft = ConvertPose(edit.AfterDraft);
                    changes[i] = edit;
                }
            }
            foreach (var group in history) UpdateBindings(group);
            UpdateBindings(keyClipboard);
        }
        void PositionProp(Prop prop,AccessoryPose pose)
        {
            var parent = PropFrame(prop, pose, out float scale);
            var offset = pose.Position * (SceneUnit * scale);
            if (pose.ScreenSpace)
            {
                var size = ScreenFrameSize(offset.z);
                offset.x = (pose.Position.x - 50) * size.x / 100;
                offset.y = (pose.Position.y - 50) * size.y / 100;
                scale = size.y / 2;
            }
            int layer = pose.AlwaysOnTop ? ForegroundLayer : 30;
            if (prop.Object.layer != layer)
            {
                prop.Object.layer = layer;
                foreach (var renderer in prop.Renderers) renderer.gameObject.layer = layer;
            }
            var target = prop.Object.transform;
            target.SetPositionAndRotation(parent.position + parent.rotation * offset,
                parent.rotation * Quaternion.Euler(pose.Rotation) * prop.Data.MeshBasis);
            target.localScale = Vector3.one * (prop.Data.meshUnit * pose.Scale * scale);
        }

        void PositionCameraProps()
        {
            foreach (var prop in props)
                if (prop.Track.Current.CameraSlot > 0) PositionProp(prop, prop.Track.Current);
        }
        void LateUpdate()
        {
            SyncSpringBoneLimits();
            UpdateVrmNodeConstraints();
            foreach (var prop in props)
                if (prop.Track.Current.Parent != null || prop.Track.Current.ParentId != null) PositionProp(prop, prop.Track.Current);
            UpdateTargetViewFollow();
        }
        static bool IsSceneModelPath(string path) => path != null &&
            (path.EndsWith(".fbx", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".glb", StringComparison.OrdinalIgnoreCase));

        void PickAccessory() => FileAction("アクセサリ読込", "x;fbx;glb", false, ImportAccessoryFile);

        string FbxAccessoryNotice => AnimationLabel(
            "単体の FBX では色と画像を自動取得できません。読み込み後、表示したい部分を右クリックしてマテリアルを割り当ててください。",
            "Standalone FBX props load without colors or textures. Right-click a surface after import to assign a material.");

        void DropSceneModel(string path, Actor dropOwner)
        {
            StopPlayback();
            ShowDialog(Path.GetFileName(path), out var body);
            bool fbx = path.EndsWith(".fbx", StringComparison.OrdinalIgnoreCase);
            if (fbx) body.Add(new Label(FbxAccessoryNotice));
            Action(body, "背景・アクセサリとして読み込む", true, () => {
                CloseDialog();
                try { ImportAccessoryFile(path); }
                catch (Exception ex) { ReportActionError("読込中止: ", ex); }
            });
            if (fbx)
                Action(body, AnimationLabel("モーション素材として挿入", "Insert motion material"), true, () => { CloseDialog(); OpenMotionMaterial(path, null, (dropOwner, frame)); });
            else
                Action(body, AnimationLabel("アバターとして読み込む", "Import avatar"), true, () => { CloseDialog(); ImportPickedPackage(path); });
            Action(body, AnimationLabel("キャンセル", "Cancel"), true, CloseDialog);
        }

        void ImportAccessoryFile(string path)
        {
            if (!IsSceneModelPath(path) && !path.EndsWith(".x", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("FBX、GLB、X を選択してください。");
            LoadAccessory(path);
            SelectInspector(InspectorTab.Channels);
            if (path.EndsWith(".fbx", StringComparison.OrdinalIgnoreCase)) status.text = FbxAccessoryNotice;
        }

        void LoadAccessory(string path)
        {
            if(props.Count>=255)throw new IOException("アクセサリ上限です。");
            string basis=Path.GetFileNameWithoutExtension(path);
            var pose=AccessoryPose.Initial;
            string name=basis;
            for(int n=2;SceneNameInUse(null,name);n++)name=basis+" ("+n+")";
            var data=new AccessoryData {id=Guid.NewGuid().ToString("N"),name=name,sourceName=Path.GetFileName(path),sourcePath=Path.GetFullPath(path),
                meshUnit=1,mesh=IsSceneModelPath(path) ? ReadModelFile(path).Data : ReadMmdFile(path),
                textures=Array.Empty<string>(),images=new Dictionary<string,byte[]>(StringComparer.OrdinalIgnoreCase)};
            var imported = AddProp(data,Path.GetDirectoryName(Path.GetFullPath(path)));
            imported.Track.Write(0,pose); imported.Track.Seek(frame);
            ChangeMode(false); SelectTrack(imported.Track);
            RecordPropChange(imported, true);
        }
        Prop AddProp(AccessoryData data,string sourceDir=null, Prop restored = null)
        {
            var obj=new GameObject(data.name);obj.layer=30;obj.transform.SetParent(previewRig.transform,false);
            var prop = restored ?? new Prop { Data = data };
            prop.Object = obj;
            try
            {
                if (data.IsLyric) CreateLyricText(prop);
                else if (data.IsSceneModel) LoadSceneModel(prop);
                else LoadDirectX(prop, sourceDir);
                prop.Track ??= new MotionTrack<AccessoryPose>(data.name,AccessoryPose.Initial,AccessoryPose.Blend,p=>ApplyProp(prop,p));
                prop.Track.Seek(frame);
            }
            catch { Destroy(obj); throw; }
            sourceRevision++;
            props.Insert(prop.ListIndex < 0 ? props.Count : Math.Min(prop.ListIndex, props.Count), prop);
            sceneTracks.Insert(prop.TrackIndex < 0 ? sceneTracks.Count : Math.Min(prop.TrackIndex, sceneTracks.Count), prop.Track);
            activeProp = prop;
            if (prop.DraftFrame == frame) prop.Track.Preview(prop.Draft);
            if (prop.Looks != null) foreach (var look in prop.Looks) SetSlotLook(look.slot, look);
            ApplyPropOrder();
            UpdateScreenMaterials();SyncProp(); RefreshTimelineLabels();
            return prop;
        }

        void LoadSceneModel(Prop prop)
        {
            var data = prop.Data;
            bool fbx = data.sourceName.EndsWith(".fbx", StringComparison.OrdinalIgnoreCase);
            var model = fbx ? FbxNative.Load(data.mesh, data.name) : LoadPropGlb(data);
            prop.Model = model.transform;
            prop.Model.SetParent(prop.Object.transform, false);
            prop.Model.localPosition = -data.pivot * SceneUnit;
            foreach (var node in model.GetComponentsInChildren<Transform>(true)) node.gameObject.layer = 30;
            prop.Renderers = model.GetComponentsInChildren<Renderer>(true);
            if (!prop.Renderers.Any(r => r.enabled && r.gameObject.activeInHierarchy))
                throw new InvalidDataException("表示可能なメッシュがありません。");
            var materials = prop.Renderers.SelectMany(r => r.sharedMaterials).Distinct().ToArray();
            if (fbx)
                foreach (var material in materials) material.shader = Shader.Find("Standard");
            prop.Materials = materials;
            prop.Colors = materials.Select(m => m.HasProperty("_Color") ? m.color : Color.white).ToArray();
            prop.Queues = materials.Select(m => m.renderQueue).ToArray();
            prop.Maps = new string[materials.Length];
        }

        GameObject LoadPropGlb(AccessoryData model)
        {
            using var data = new GlbBinaryParser((byte[])model.mesh.Clone(), "prop").Parse();
            if (data.GLTF.buffers.Any(b => !Embedded(b.uri)) || data.GLTF.images.Any(i => !Embedded(i.uri)))
                throw new InvalidDataException("GLB のバッファと画像を内蔵してください。");
            RigFiles.ValidateHierarchy(RigFiles.GltfParents(data.GLTF.nodes));
            using var context = new ImporterContext(data, settings: new ImporterContextSettings(loadAnimation: false),
                materialGenerator: new VrmMaterialGenerator(data, shaderLibrary, new List<MissingMaterialShader>()));
            try
            {
                var instance = context.Load();
                instance.ShowMeshes();
                instance.EnableUpdateWhenOffscreen();
                return instance.gameObject;
            }
            finally
            {
                foreach (var node in context.Nodes)
                    if (node != null && node.parent == null) Destroy(node.gameObject);
            }
        }

        void LoadDirectX(Prop prop, string sourceDir)
        {
            var data=prop.Data;
            var obj=prop.Object;
            var mesh=DirectXMesh.Load(data.mesh,out var surfaces,out var maps);
            var colors=surfaces.Select(s=>s.diffuse).ToArray();
            var owned=obj.AddComponent<FbxOwnedResources>();owned.Own(mesh);
            obj.AddComponent<MeshFilter>().sharedMesh=mesh;
            var mats=new Material[colors.Length];
            var cache=new Dictionary<string,Texture2D>(StringComparer.OrdinalIgnoreCase);
            for(int i=0;i<mats.Length;i++) {
                var m=new Material(Shader.Find("Standard"));owned.Own(m);mats[i]=m;
                string map=maps[i];
                if(string.IsNullOrEmpty(map) || IsScreen(map))continue;
                if(!data.images.TryGetValue(map,out var bytes) && sourceDir!=null) {
                    string full;
                    try{full=BoundedFile.ResolveRelative(sourceDir,sourceDir,map);}
                    catch(InvalidDataException){continue;}
                    try{
                        int remaining=(int)Math.Min(MaxMotionBytes,BackdropLimit-data.images.Values.Sum(b=>(long)b.Length));
                        bytes=BoundedFile.Read(BoundedFile.LocalFile(full),remaining);
                    }
                    catch(FileNotFoundException){continue;}
                    catch(DirectoryNotFoundException){continue;}
                    data.images[map]=bytes;
                }
                if(bytes==null)continue;
                if(!cache.TryGetValue(map,out var tex)) {
                    tex=AccessoryTexture(map,bytes);cache.Add(map,tex);owned.Own(tex);
                }
                m.mainTexture=tex;
            }
            data.textures=data.images.Keys.ToArray();
            var renderer = obj.AddComponent<MeshRenderer>();
            renderer.sharedMaterials=mats;
            prop.Renderers = new Renderer[] { renderer };
            prop.Materials=mats;prop.Colors=colors;prop.Maps=maps;
            for(int i=0;i<mats.Length;i++)accessoryMaterials[mats[i]]=surfaces[i];
        }

        static Texture2D AccessoryTexture(string name,byte[] bytes)
        {
            string ext=Path.GetExtension(name).ToLowerInvariant();
            if(ext!=".png" && ext!=".jpg" && ext!=".jpeg")bytes=DirectXImage.Convert(bytes,".png");
            var image=new Texture2D(2,2);
            if(!image.LoadImage(bytes) || image.width>8192 || image.height>8192){Destroy(image);throw new InvalidDataException("アクセサリ画像を読み込めません。");}return image;
        }

        void RemoveProp(Prop prop)
        {
            if(prop==null)return;
            if (prop.Data.IsLyric && FindLyric(prop.Data.lyricId) is LyricMotionTrack row)
            {
                ChangeLyricPlacement(row, prop, false);
                return;
            }
            StopPlayback();
            RecordPropChange(prop, false);
            DetachProp(prop);
        }

        void RecordPropChange(Prop prop, bool added)
        {
            PushOperation(cameraTrack, (_, forward) => {
                if (forward == added)
                {
                    AddProp(prop.Data, restored: prop);
                    ChangeMode(false);
                    SelectTrack(prop.Track);
                }
                else
                {
                    prop = props.Single(p => p.Data.id == prop.Data.id);
                    DetachProp(prop);
                }
            }, prop);
        }

        void DeleteProp(Prop prop)
        {
            DiscardHistory(undo,t=>t==prop.Track);DiscardHistory(redo,t=>t==prop.Track);
            DetachProp(prop);
        }

        void DetachProp(Prop prop)
        {
            prop.ListIndex = props.IndexOf(prop);
            prop.TrackIndex = sceneTracks.IndexOf(prop.Track);
            prop.DraftFrame = prop.Track.HasDraft(frame) ? frame : -1;
            prop.Draft = prop.Track.Current;
            prop.Looks = RemoveOwnerLooks(prop.Data.id);
            keyClipboard.RemoveAll(k=>k.Track==prop.Track);selectedKeys.RemoveWhere(k=>k.track==prop.Track);
            selectedRows.Remove(prop.Track);
            foreach(var m in prop.Materials)accessoryMaterials.Remove(m);
            sourceRevision++;props.Remove(prop);sceneTracks.Remove(prop.Track);prop.Object.SetActive(false);Destroy(prop.Object);
            ApplyPropOrder();
            if(activeProp==prop)activeProp=props.FirstOrDefault();
            if(sceneSelection==prop.Track)sceneSelection=cameraTrack;
            if(selectedTrack==prop.Track)SelectTrack(sceneSelection);
            SyncProp();RefreshKeyButtons();RefreshTimelineLabels();
        }
        void ApplyPropOrder()
        {
            for (int i = 0; i < props.Count; i++)
                foreach (var renderer in props[i].Renderers) renderer.sortingOrder = i;
        }

        void MoveProp(MotionTrack track, int index)
        {
            var prop = props.First(p => p.Track == track);
            props.Remove(prop);
            props.Insert(index, prop);
            int next = 0;
            for (int i = 0; i < sceneTracks.Count; i++)
                if (sceneTracks[i] is MotionTrack<AccessoryPose>) sceneTracks[i] = props[next++].Track;
            ApplyPropOrder();
            SyncProp();
            RefreshTimelineLabels();
        }

        void ShowAccessoryEdit()
        {
            ShowDialog("アクセサリ編集",out var body);
            var list=new DropdownField(props.Select(p=>p.Data.name).ToList(),Math.Max(0,props.IndexOf(activeProp))) { authoredChoiceStart=0, tooltip="アクセサリ操作" };body.Add(list);
            void Move(int step) {
                int i=list.index,j=Mathf.Clamp(i+step,0,props.Count-1);if(i==j)return;
                var prop = props[i];
                MoveProp(prop.Track, j);
                PushOperation(prop.Track, (track, forward) => MoveProp(track, forward ? j : i));
                list.choices=props.Select(p=>p.Data.name).ToList();list.SetValueWithoutNotify(prop.Data.name);
            }
            Action(body,"上へ",true,()=>Move(-1));Action(body,"下へ",true,()=>Move(1));Action(body,"閉じる",true,CloseDialog);
        }
        static bool IsScreen(string map)=>string.Equals(Path.GetFileName(map),"screen.bmp",StringComparison.OrdinalIgnoreCase);
        void UpdateScreenMaterials()
        {
            Texture image=screenMode==3?videoPlayer?.texture:screenMode!=0?(exporting?movieHistory:previewHistory).Input:null;
            foreach(var prop in props)for(int i=0;i<prop.Materials.Length;i++)
                if(IsScreen(prop.Maps[i]))prop.Materials[i].mainTexture=image;
        }
        void PrepareScreenHistory(Camera camera)
        {
            screenCopy.Clear();
            if(!props.Any(p=>p.Maps.Any(IsScreen)))return;
            var target=camera.targetTexture;
            if(screenMode==1 || screenMode==2){
                int width=screenMode==2?target.height*4/3:target.width;
                var history=exporting?movieHistory:previewHistory;
                history.Begin(width,target.height,camera.backgroundColor,evaluationTime,documentGeneration);
                screenCopy.Blit(UnityEngine.Rendering.BuiltinRenderTextureType.CameraTarget,history.Output);
            }
            UpdateScreenMaterials();
        }
        void BindPropCommands()
        {
            Bind(Command.PlaceLyric, ShowLyricPlacement, HasLyricLayers);
            bool CanParent() => selectedRows.Count == 2 && (modelMode ? actor.selectedBone?.Track == selectedTrack :
                selectedTrack is MotionTrack<CameraPose> || shotTrack != null && selectedTrack == shotTrack) &&
                activeProp != null && selectedRows.Contains(activeProp.Track) && activeProp.Track.Target == null;
            bool HasParent() => activeProp != null && selectedTrack == activeProp.Track && activeProp.Track.Target == null &&
                (activeProp.Track.Current.CameraSlot > 0 || ResolvePropParent(activeProp.Track.Current) != null);
            Bind(Command.ParentProp, () => {
                if (modelMode) ParentProp(activeProp, actor, actor.selectedBone);
                else ParentProp(activeProp, null, null, selectedTrack == shotTrack ? AccessoryPose.OutputSlot :
                    CameraIndex((MotionTrack<CameraPose>)selectedTrack) + 1);
            }, CanParent);
            Bind(Command.UnparentProp, () => ParentProp(activeProp, null, null), HasParent);
            Bind(Command.MatchProp, () => MatchProp(activeProp), HasParent);
            Bind(Command.AccessoryEdit,ShowAccessoryEdit,()=>props.Count>0);
            Bind(Command.SelectAccessory,()=>{SelectTrack(activeProp.Track);SelectKeys(0,MaxFrame,false);},()=>!modelMode && activeProp!=null);
            void Mode(Command id,int index)=>Bind(id,()=>{screenMode=index; SyncVideo(frame); UpdateScreenMaterials();},check:()=>screenMode==index);
            Mode(Command.ScreenOff,0);Mode(Command.ScreenFull,1);Mode(Command.ScreenFourThree,2);Mode(Command.ScreenVideo,3);
        }
    }
}
