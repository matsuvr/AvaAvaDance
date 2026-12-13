using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AvaAvaDance.Import;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UniGLTF;
using UnityEngine;
using AvaAvaDance.Bindings;

namespace AvaAvaDance
{
    public sealed partial class DanceApp
    {
        [Serializable]
        sealed class SavedMotion
        {
            public string specVersion, scope, model, rigHash;
            public List<SavedTrack> tracks;
        }

        [Serializable]
        sealed class SavedTrack
        {
            public string name,id,activeLayer,activeClip;
            public MotionLayer[] layers;
            public int[] frames;
            public int[] materialGuards;
            public BonePose[] poses;
            public AccessoryPose[] props;
            public CameraPose[] cameras;
            public float[] weights;
            public EaseCurve[] weightCurves;
            public LightPose[] lights;
            public ShadowPose[] shadows;
            public GravityPose[] gravity;
            public SwitchPose[] switches;

            public (Type trackType, Array values) KeyValues()
            {
                if (poses?.Length > 0) return (typeof(MotionTrack<BonePose>), poses);
                if (props?.Length > 0) return (typeof(MotionTrack<AccessoryPose>), props);
                if (shadows?.Length > 0) return (typeof(MotionTrack<ShadowPose>), shadows);
                if (gravity?.Length > 0) return (typeof(MotionTrack<GravityPose>), gravity);
                if (switches?.Length > 0) return (typeof(MotionTrack<SwitchPose>), switches);
                if (weights?.Length > 0) return (typeof(MotionTrack<float>), weights);
                if (cameras?.Length > 0) return (typeof(MotionTrack<CameraPose>), cameras);
                return (typeof(MotionTrack<LightPose>), lights);
            }
        }

        void FileAction(string title, string extension, bool save, System.Action<string> action)
        {
            StopPlayback();
            try
            {
                string path = save ? PackageFileDialog.Save(title, extension) : PackageFileDialog.Open(title, extension);
                if (string.IsNullOrEmpty(path)) return;
                status.text = title + "　" + Path.GetFileName(path); action(path);
            }
            catch (Exception ex) { ReportActionError(title + "中止　", ex); }
        }

        static void WriteFile(string path, byte[] bytes) =>
            Ava.Extensions.AtomicFile.Write(path, temp => File.WriteAllBytes(temp, bytes));

        const int MaxMotionBytes = 16 * 1024 * 1024;
        const int MaxAvaMotionBytes = 128 * 1024 * 1024;
        static byte[] ReadMmdFile(string path) => Ava.Extensions.BoundedFile.Read(path, MaxMotionBytes);

        void SaveMotion(string path)
        {
            if (!path.EndsWith(".avamotion", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("モーションの保存には .avamotion を指定してください。");
            WriteFile(path, EncodeMotion(CaptureMotion(modelMode), Path.GetFileNameWithoutExtension(path)));
        }

        byte[] EncodeMotion(SavedMotion motion, string name)
        {
            return EncodeMotion(motion, BuildAnimationGltf(name, motion.scope == "model"));
        }

        async Task<byte[]> EncodeProjectMotion(SavedMotion motion, string name, Actor owner, IAwaitCaller caller, CancellationToken cancellation,
            Action<int,int> sampleProgress = null)
        {
            cancellation.ThrowIfCancellationRequested();
            var data = await BuildAnimationGltfAsync(name, owner, false, caller, cancellation, sampleProgress);
            return await caller.Run(() => EncodeMotion(motion, data));
        }

        static byte[] EncodeMotion(SavedMotion motion, ExportingGltfData data)
        {
            var payload = new JRaw(JsonUtility.ToJson(motion));
            if (data != null)
            {
                var formatter = new UniJSON.JsonFormatter();
                GltfSerializer.Serialize(formatter, data.Gltf);
                var root = AvaGlb.ParseJson(GltfJsonUtil.FindUsedExtensionsAndUpdateJson(formatter.ToString()));
                var extensions = (JObject)(root["extensions"] ??= new JObject());
                extensions[AvaGlb.MotionExtension] = payload;
                ((JArray)(root["extensionsUsed"] ??= new JArray())).Insert(0, AvaGlb.MotionExtension);
                var projection = Glb.Create(root.ToString(Formatting.None), data.BinBytes);
                var projected = EncodeProjection(projection, MaxAvaMotionBytes);
                if (projected != null) return projected;
            }

            using var output = new MemoryStream();
            AvaGlb.WriteHeader(output, AvaGlb.Root(AvaGlb.MotionExtension, payload), MaxAvaMotionBytes - 20, 0);
            return output.ToArray();
        }

        static byte[] EncodeProjection(Glb projection, int limit)
        {
            long length = 12 + 8 + AvaGlb.Align4(projection.Json.Bytes.Length)
                             + 8 + AvaGlb.Align4(projection.Binary.Bytes.Length);
            if (length > limit) return null;
            var bytes = new byte[(int)length];
            using var stream = new MemoryStream(bytes);
            using var writer = new BinaryWriter(stream);
            GlbHeader.WriteTo(stream);
            writer.Write(bytes.Length);
            projection.Json.WriteTo(stream);
            projection.Binary.WriteTo(stream);
            return bytes;
        }

        SavedMotion CaptureMotion(bool model, bool draft = false, bool contentOnly = false) =>
            CaptureMotionAsync(model ? actor : null, draft, contentOnly, new ImmediateCaller()).GetAwaiter().GetResult();

        async Task<SavedMotion> CaptureMotionAsync(Actor owner, bool draft, bool contentOnly, IAwaitCaller caller)
        {
            var tracks = owner != null ? owner.modelTracks : sceneTracks;
            var motion = new SavedMotion {
                specVersion = AvaGlb.Version, scope = owner != null ? "model" : "scene",
                model = owner?.avatar.name, rigHash = owner?.rigProfile?.sourceHash, tracks = new List<SavedTrack>(draft && contentOnly ? 0 : tracks.Count)
            };
            foreach (var track in tracks)
            {
                await caller.NextFrameIfTimedOut();
                if (draft && contentOnly && !track.HasDraft(frame)) continue;
                motion.tracks.Add(await CaptureTrackAsync(track, draft, contentOnly, caller));
            }
            return motion;
        }

        async Task<SavedTrack> CaptureTrackAsync(MotionTrack track, bool draft, bool contentOnly, IAwaitCaller caller)
        {
            var saved = new SavedTrack { name = track.Name, frames = draft ? new[] { 0 } : track.Frames.ToArray() };
            if (!draft)
            {
                saved.id = track.Id;
                if (track.MaterialGuards.Count > 0) saved.materialGuards = track.MaterialGuards.OrderBy(f => f).ToArray();
                saved.activeLayer = contentOnly ? null : track.ActiveLayer;
                saved.activeClip = contentOnly ? null : track.ActiveClip;
                saved.layers = track.Layers.ToArray();
            }

            async Task<T[]> Values<T>(MotionTrack<T> typed) where T : struct
            {
                var values = new T[saved.frames.Length];
                bool captureCurves = !draft && track is MotionTrack<float>;
                for (int i = 0; i < values.Length; i++)
                {
                    if (i > 0 && (i & 511) == 0) await caller.NextFrameIfTimedOut();
                    int f = saved.frames[i];
                    values[i] = draft ? typed.Current : typed.KeyForCapture(i, f);
                    if (captureCurves)
                    {
                        var curve = track.CurveAt(f);
                        if (curve.custom) (saved.weightCurves ??= new EaseCurve[values.Length])[i] = curve;
                    }
                }
                return values;
            }

            switch (track)
            {
                case MotionTrack<CameraPose> t: saved.cameras = await Values(t); break;
                case MotionTrack<LightPose> t: saved.lights = await Values(t); break;
                case MotionTrack<float> t: saved.weights = await Values(t); break;
                case MotionTrack<ShadowPose> t: saved.shadows = await Values(t); break;
                case MotionTrack<GravityPose> t: saved.gravity = await Values(t); break;
                case MotionTrack<SwitchPose> t: saved.switches = await Values(t); break;
                case MotionTrack<AccessoryPose> t: saved.props = await Values(t); break;
                case MotionTrack<BonePose> t: saved.poses = await Values(t); break;
                default: throw new InvalidOperationException("Unknown motion track: " + track.Name);
            }
            return saved;
        }

        void LoadMotion(string path)
        {
            using var stream = File.OpenRead(path);
            var motion = DecodeMotion(stream);
            bool createRig = !modelMode && shotTrack == null && motion.tracks?.Any(IsShotSwitch) == true;
            if (createRig) SetShotRig(true);
            try { OverwriteMotion(motion, createRig); }
            catch { if (createRig) SetShotRig(false); throw; }
        }

        static void PreserveAccessoryParents(MotionTrack<AccessoryPose> track, SavedTrack saved, List<KeyValuePair<int, object>> keys)
        {
            var previous = (AccessoryPose)track.KeyAt(0);
            foreach (int at in track.Frames)
            {
                var current = (AccessoryPose)track.KeyAt(at);
                if (current.Model == previous.Model && current.ParentId == previous.ParentId) continue;
                previous = current;
                int next = Array.BinarySearch(saved.frames, at);
                if (next >= 0) continue;
                next = ~next;
                var value = saved.props[next - 1];
                if (next < saved.frames.Length)
                    value = AccessoryPose.Blend(value, saved.props[next], Mathf.InverseLerp(saved.frames[next - 1], saved.frames[next], at));
                keys.Add(new KeyValuePair<int, object>(at, value));
            }
            if (keys.Count > saved.frames.Length) keys.Sort((a, b) => a.Key.CompareTo(b.Key));
            for (int i = 0; i < keys.Count; i++)
            {
                int at = keys[i].Key;
                var local = (AccessoryPose)track.BaseValue(at);
                var incoming = (AccessoryPose)keys[i].Value;
                if (incoming.ScreenSpace != local.ScreenSpace)
                    throw new InvalidDataException($"「{track.Name}」の {at} フレームで画面座標の設定が異なります。親の座標系を合わせてから読み込んでください。");
                incoming.Model = local.Model;
                incoming.Parent = local.Parent;
                incoming.ParentId = local.ParentId;
                keys[i] = new KeyValuePair<int, object>(at, incoming);
            }
        }

        sealed class OverwriteState
        {
            internal SavedTrack Data;
            internal List<KeyValuePair<int, object>> Keys;
            internal object Draft;

            internal static OverwriteState Capture(MotionTrack track, object draft = null) => new() {
                Data = new SavedTrack {
                    layers = track.Layers.ToArray(), activeLayer = track.ActiveLayer, activeClip = track.ActiveClip,
                    materialGuards = track.MaterialGuards.ToArray()
                },
                Keys = track.Frames.Select(f => new KeyValuePair<int, object>(f, track.SnapshotKey(f))).ToList(),
                Draft = draft
            };

            internal void Restore(MotionTrack target) =>
                WriteMotionTrack(target, Data, Keys, new ImmediateCaller()).GetAwaiter().GetResult();
        }

        void OverwriteMotion(SavedMotion motion, bool createRig)
        {
            var caller = new ImmediateCaller();
            var loaded = ValidateMotionTracks(motion, actor, modelMode, caller, false, true).GetAwaiter().GetResult();
            if (loaded.Count == 0) throw new InvalidDataException("読み込めるトラックがありません。");
            if (!modelMode)
            {
                foreach (var entry in loaded)
                    if (entry.Key is MotionTrack<AccessoryPose> prop)
                        PreserveAccessoryParents(prop, entry.Value.data, entry.Value.keys);
                if (shotTrack != null && !loaded.ContainsKey(shotTrack))
                    loaded.Add(shotTrack, (new SavedTrack(), new List<KeyValuePair<int, object>> { new(0, 0f) }));
            }
            string ownerId = modelMode ? actor.id : null;
            var spans = modelMode ? actor.materialSpans : null;
            int at = frame;
            var rig = (cameraB, cameraC, shotTrack);
            var history = loaded.Select(entry => {
                var track = entry.Key;
                var draft = track.HasDraft(at) ? track.CurrentValue : null;
                return new KeyChange {
                    Track = track, Frame = at,
                    Before = OverwriteState.Capture(track, draft),
                    After = new OverwriteState { Data = entry.Value.data, Keys = entry.Value.keys }
                };
            }).ToArray();

            void Replay(MotionTrack _, bool forward)
            {
                var owner = ownerId == null ? null : drawOrder.Single(a => a.id == ownerId);
                if (createRig && forward && shotTrack == null)
                {
                    (cameraB, cameraC, shotTrack) = rig;
                    sceneTracks.Add(cameraB); sceneTracks.Add(cameraC); sceneTracks.Add(shotTrack);
                }
                var tracks = (owner?.modelTracks ?? sceneTracks).ToDictionary(t => t.Id);
                var held = HoldOtherDrafts(at, history.Select(change => tracks[change.Track.Id]));
                foreach (var change in history)
                {
                    var state = (OverwriteState)(forward ? change.After : change.Before);
                    state.Restore(tracks[change.Track.Id]);
                }
                if (createRig && !forward)
                {
                    if (sceneSelection == shotTrack || sceneSelection == cameraB || sceneSelection == cameraC)
                    {
                        sceneSelection = cameraTrack;
                        if (!modelMode) SelectTrack(cameraTrack);
                    }
                    SetShotRig(false);
                }
                if (owner != null) owner.materialSpans = forward ? Array.Empty<MaterialSpan>() : spans;
                ForEachActor(calculationOrder, InvalidateDynamics);
                SetFrame(at);
                RestoreHeldDrafts(held);
                if (!forward)
                    foreach (var change in history)
                        if (change.Before is OverwriteState { Draft: { } draft }) tracks[change.Track.Id].Restore(draft);
                if (!forward || held?.Count > 0)
                {
                    ForEachActor(calculationOrder, RefreshRigPreview);
                    SyncControls();
                    RedrawOverlay();
                }
                RefreshTimelineLabels();
            }
            history[0].Replay = Replay;
            Replay(null, true);
            undo.Push(history);
            redo.Clear();
            RefreshKeyButtons();
        }

        static SavedMotion DecodeMotion(Stream stream)
        {
            if (stream.Length > MaxAvaMotionBytes) throw new InvalidDataException("モーションファイルが大きすぎます。");
            return DecodeMotion(AvaGlb.Read(stream, MaxAvaMotionBytes, out _, out _));
        }

        static SavedMotion DecodeMotion(JObject root)
        {
            var payload = AvaGlb.Extension(root, AvaGlb.MotionExtension);
            return JsonUtility.FromJson<SavedMotion>(payload.ToString(Formatting.None));
        }

        void RestoreMotion(SavedMotion motion, bool model, bool draft = false) =>
            RestoreMotionAsync(motion, model, new ImmediateCaller(), draft).GetAwaiter().GetResult();

        async Task<Dictionary<MotionTrack, (SavedTrack data, List<KeyValuePair<int, object>> keys)>> ValidateMotionTracks(
            SavedMotion motion, Actor owner, bool model, IAwaitCaller caller, bool draft, bool allowMissingGeneratedTracks)
        {
            if (motion == null || motion.specVersion != AvaGlb.Version || motion.tracks == null)
                throw new InvalidDataException("AvaAvaDanceのモーション形式を選択してください。");
            if (motion.scope != (model ? "model" : "scene") || (model && (owner.avatar == null || motion.model != owner.avatar.name)))
                throw new InvalidDataException("保存時と同じモデルまたはカメラ編集を選択してください。");
            if (model && allowMissingGeneratedTracks && !string.IsNullOrEmpty(motion.rigHash) && motion.rigHash != owner.rigProfile?.sourceHash)
                throw new InvalidDataException("同名ですが保存元と異なるモデルです。保存元のモデルを選ぶか、「モーション・ポーズを挿入…」で体格に合わせて変換してください。");
            var expected = (model ? owner.modelTracks : sceneTracks).ToDictionary(t => (t.Name, t.GetType()));
            var loaded = new Dictionary<MotionTrack, (SavedTrack data, List<KeyValuePair<int, object>> keys)>();
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (var saved in motion.tracks)
            {
                await caller.NextFrameIfTimedOut();
                if (saved?.name == null || saved.frames == null || saved.frames.Length == 0 || saved.frames[0] != 0)
                    throw new InvalidDataException("トラックが現在の編集対象と一致しません。");
                if (!draft && !allowMissingGeneratedTracks && (!Guid.TryParseExact(saved.id, "N", out _) || !ids.Add(saved.id)))
                    throw new InvalidDataException("トラックの識別子が不正または重複しています。");
                var (type, values) = saved.KeyValues();
                if (!expected.TryGetValue((saved.name, type), out var track) || loaded.ContainsKey(track))
                    throw new InvalidDataException("トラックが現在の編集対象と一致しません。");
                if (values == null || values.Length != saved.frames.Length)
                    throw new InvalidDataException("キー数が一致しません。");
                if (saved.weightCurves?.Length > 0 && (draft || !(track is MotionTrack<float>) ||
                    saved.weightCurves.Length != values.Length || saved.weightCurves.Any(c=>!c.Valid)))
                    throw new InvalidDataException("表情の補間曲線が不正です。");
                var keys = new List<KeyValuePair<int, object>>(values.Length);
                for (int i = 0; i < values.Length; i++)
                {
                    if (i > 0 && (i & 511) == 0) await caller.NextFrameIfTimedOut();
                    int f = saved.frames[i];
                    if (f < 0 || f > MaxFrame || (i > 0 && f <= saved.frames[i-1]))
                        throw new InvalidDataException("フレーム番号が不正です。");
                    var value = values.GetValue(i);
                    if (!allowMissingGeneratedTracks && value is AccessoryPose prop &&
                        !string.IsNullOrEmpty(prop.Model) && prop.Model != AccessoryPose.CameraParent && ResolvePropParent(prop) == null)
                        throw new InvalidDataException("アクセサリの親ボーンが見つかりません。");
                    if (!ValidPose(value)) throw new InvalidDataException("登録値が不正です。");
                    if (saved.weightCurves?.Length > 0) value = new MorphKey {Weight=(float)value, Curve=saved.weightCurves[i]};
                    keys.Add(new KeyValuePair<int, object>(f, value));
                }
                if(!draft)
                {
                    if (saved.materialGuards?.Length > 0 && (!model || saved.materialGuards.Length > saved.frames.Length ||
                        saved.materialGuards.Any(f => f <= 0 || Array.BinarySearch(saved.frames, f) < 0)))
                        throw new InvalidDataException("素材の境界キーがトラックと一致しません。");
                    if(saved.layers?.Length>0)
                    {
                        if(!track.SupportsLayers || saved.layers.Length>256 || saved.layers.Any(l=>l==null) || saved.layers.Select(l=>l.id).Distinct().Count()!=saved.layers.Length ||
                            saved.layers.Count(l=>!string.IsNullOrEmpty(l.group))>(track is MotionTrack<BonePose>?1:0))
                            throw new InvalidDataException("レイヤー構成が不正です。");
                        foreach(var layer in saved.layers) layer.Validate();
                    }
                }
                loaded.Add(track, (saved, keys));
            }
            var optional = new HashSet<MotionTrack>();
            if (allowMissingGeneratedTracks)
            {
                if (model)
                {
                    optional.UnionWith(owner.logicalControls);
                    optional.UnionWith(owner.bones.Where(b => b.AddedForVrmConstraint).Select(b => b.Track));
                }
                if (!model && shotTrack != null) optional.UnionWith(new MotionTrack[] { shotTrack, cameraB, cameraC });
                optional.UnionWith(new MotionTrack[] { gravityTrack, shadowTrack, owner.modelSwitch });
                optional.UnionWith(owner.ikChains.Select(c => c.Handle.Track));
                var joints = owner.authoredLinks.Keys.Concat(owner.authoredLinks.Values.SelectMany(d => d.Children)).ToHashSet();
                optional.UnionWith(owner.bones.Where(b => joints.Contains(b.Joint)).Select(b => b.Track));
            }
            var missing = expected.Values.FirstOrDefault(t => !loaded.ContainsKey(t) && !optional.Contains(t));
            if (missing != null) throw new InvalidDataException("必要なトラックがありません: " + missing.Name);
            return loaded;
        }

        async Task RestoreMotionAsync(SavedMotion motion, bool model, IAwaitCaller caller, bool draft = false)
        {
            var loaded = await ValidateMotionTracks(motion, actor, model, caller, draft, false);
            foreach (var entry in loaded)
            {
                var track = entry.Key;
                if (draft) { track.Restore(entry.Value.keys[0].Value); continue; }
                var saved = entry.Value.data;
                track.Id = saved.id;
                await WriteMotionTrack(track, saved, entry.Value.keys, caller);
            }
            if (!draft) { if (model) actor.materialSpans = Array.Empty<MaterialSpan>(); InvalidateDynamics(); }
            DiscardHistory(undo, loaded.ContainsKey); DiscardHistory(redo, loaded.ContainsKey);
        }

        static async Task WriteMotionTrack(MotionTrack track, SavedTrack saved, List<KeyValuePair<int, object>> keys, IAwaitCaller caller)
        {
            track.Layers.Clear(); if(saved.layers!=null) track.Layers.AddRange(saved.layers);
            track.ActiveLayer=track.Layers.Any(l=>l.id==saved.activeLayer)?saved.activeLayer:null;
            track.ActiveClip=track.Target?.clips.Find(c=>c.id==saved.activeClip)?.id;
            for (int i = track.Frames.Count - 1; i > 0; i--) {
                track.Write(track.Frames[i], null);
                if ((i & 511) == 0) await caller.NextFrameIfTimedOut();
            }
            for (int i = 0; i < keys.Count; i++) {
                if ((i & 511) == 0) await caller.NextFrameIfTimedOut();
                var key = keys[i];
                track.Write(key.Key, key.Value);
            }
            if (saved.materialGuards != null) track.MaterialGuards.UnionWith(saved.materialGuards);
        }

        static bool VectorOK(Vector3 v) => float.IsFinite(v.sqrMagnitude) && v.sqrMagnitude <= 1e12f;

        static bool ValidPose(object value)
        {
            if (value is AccessoryPose prop) return VectorOK(prop.Position) && VectorOK(prop.Rotation) &&
                (string.IsNullOrEmpty(prop.Model) ? string.IsNullOrEmpty(prop.ParentId) && string.IsNullOrEmpty(prop.Parent) :
                    prop.Model == AccessoryPose.CameraParent ? prop.CameraSlot != 0 : !string.IsNullOrEmpty(prop.ParentId)) && (!prop.ScreenSpace || prop.Position.z > 0) &&
                prop.Scale >= 0 && prop.Scale <= 100000 && prop.Opacity >= 0 && prop.Opacity <= 1;
            if (value is ShadowPose shadow) return shadow.Mode >= 0 && shadow.Mode <= 2 && shadow.Range >= 0 && shadow.Range <= 9999;
            if (value is GravityPose g) return g.Acceleration >= 0 && g.Acceleration <= 1000 && VectorOK(g.Direction) && g.NoiseAmount >= 0 && g.NoiseAmount <= 100;
            if (value is SwitchPose sw) return sw.DisabledIK==null || (sw.DisabledIK.Length<=2048 && sw.DisabledIK.All(n=>!string.IsNullOrEmpty(n)));
            if (value is float weight) return float.IsFinite(weight);
            if (value is CameraPose camera)
                return CurveSet.Valid(camera.Curves) && VectorOK(camera.Center) && VectorOK(camera.Angles) && Mathf.Abs(camera.Distance) <= 100000
                    && camera.ViewAngle >= 1 && camera.ViewAngle <= 135 && (camera.boundary == null || camera.boundary.Length == 0 ||
                        camera.HasBoundary && ValidPose(camera.boundary[0].Pose));
            if (value is BonePose bone)
                return CurveSet.Valid(bone.Curves) && VectorOK(bone.Position) && Mathf.Abs(Quaternion.Dot(bone.Rotation, bone.Rotation) - 1) < .001f;
            var lamp = (LightPose)value;
            return VectorOK(lamp.Direction) && lamp.Color.r >= 0 && lamp.Color.r <= 1 && lamp.Color.g >= 0
                && lamp.Color.g <= 1 && lamp.Color.b >= 0 && lamp.Color.b <= 1;
        }

        void WritePreview(string path)
        {
            var previous = RenderTexture.active;
            var image = new Texture2D(previewTexture.width, previewTexture.height, TextureFormat.RGB24, false);
            try
            {
                previewCamera.Render();
                RenderTexture.active = previewTexture;
                image.ReadPixels(new Rect(0,0,image.width,image.height),0,0);
                image.Apply();
                string ext=Path.GetExtension(path).ToLowerInvariant();
                byte[] data=ext==".jpg" || ext==".jpeg"?image.EncodeToJPG(95):image.EncodeToPNG();
                if(ext!=".png" && ext!=".jpg" && ext!=".jpeg")data=DirectXImage.Convert(data,ext);
                WriteFile(path,data);
            }
            finally { RenderTexture.active = previous; Destroy(image); }
        }
    }
}
