using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using AvaAvaDance.Bindings;
using AvaAvaDance.Import;
using UniGLTF;
using UnityEngine;

namespace AvaAvaDance
{
    public sealed partial class DanceApp
    {
        static readonly string[] MaterialExtensions = { "vrma", "avamotion", "avapose", "bvh", "fbx", "anim", "vpd", "unitypackage" };

        sealed class PreparedMotion
        {
            internal readonly string Format;
            internal readonly int Duration;
            internal readonly List<KeyChange> Keys;
            internal readonly HashSet<Transform> Driven;

            internal PreparedMotion(string format, int duration, List<KeyChange> keys, HashSet<Transform> driven = null)
            {
                Format = format;
                Duration = duration;
                Keys = keys;
                Driven = driven ?? new HashSet<Transform>();
            }
        }

        static bool MaterialTarget(Actor owner) => owner.avatar != null && owner.controller == null &&
            owner.humanBones != null && !MissingAvatarBones(owner.humanBones.ContainsKey).Any();

        static bool IsMotionMaterialPath(string path) =>
            MaterialExtensions.Contains(Path.GetExtension(path).TrimStart('.'), StringComparer.OrdinalIgnoreCase);

        void OpenMotionMaterial() =>
            FileAction("モーション・ポーズを挿入", string.Join(";", MaterialExtensions), false, OpenMotionMaterial);

        void OpenMotionMaterial(string path) => OpenMotionMaterial(path, null);

        void OpenMotionMaterial(string path, List<UnityPackageReader.PackageAsset> assets)
        {
            if (!drawOrder.Any(MaterialTarget))
            {
                status.text = "素材の挿入には Unity Humanoid の必須ボーンを持つアバターが必要です。";
                return;
            }
            StopPlayback();
            if (Path.GetExtension(path).Equals(".unitypackage", StringComparison.OrdinalIgnoreCase))
                RunProjectAction(OpenMaterialPackage(path, assets));
            else ShowMaterialForm(path, Array.Empty<UnityPackageReader.PackageAsset>());
        }

        async Task OpenMaterialPackage(string path, List<UnityPackageReader.PackageAsset> assets)
        {
            try
            {
                using var operation = assets == null ? BeginProjectOperation() : null;
                var document = documentGeneration;
                status.text = "パッケージ内のモーション素材を探しています。";
                UnityPackageReader.PackageAsset[] Sources(List<UnityPackageReader.PackageAsset> package) => package
                    .Where(a => a.HasFile(".anim") || a.HasFile(".fbx"))
                    .OrderBy(a => a.Path.EndsWith(".fbx", StringComparison.OrdinalIgnoreCase))
                    .ThenBy(a => a.Path, StringComparer.Ordinal).ToArray();
                var sources = assets != null ? Sources(assets) : await Task.Run(() => Sources(UnityPackageReader.Read(path)));
                if (this == null || document != documentGeneration) return;
                if (sources.Length == 0) throw new InvalidDataException("パッケージに .anim または .fbx の素材がありません。");
                ShowMaterialForm(path, sources);
            }
            catch (Exception ex) { if (this != null) ReportActionError("パッケージ読込中止　", ex); }
        }

        void ShowMaterialForm(string path, UnityPackageReader.PackageAsset[] packages)
        {
            var owners = drawOrder.Where(MaterialTarget).ToArray();
            var dialog = ShowDialog("モーション・ポーズを挿入", out var body);
            body.Add(new Label(Path.GetFileName(path)));
            DropdownField source = null;
            if (packages.Length > 0)
            {
                source = new DropdownField("パッケージ内の素材", packages.Select(a => a.Path).ToList(), 0) { name = "material-source", authoredChoiceStart = 0 };
                body.Add(source);
            }
            var target = Array.IndexOf(owners, actor) >= 0 ? actor : owners[0];
            var targets = new List<(Actor owner, Toggle toggle)>();
            if (owners.Length == 1) body.Add(new Label("対象アバター　" + target.label));
            else
            {
                body.Add(new Label("対象アバター（複数選択可）"));
                foreach (var owner in owners)
                {
                    var toggle = new Toggle(owner.label) { name = "material-target-" + owner.id, value = owner == target };
                    targets.Add((owner, toggle)); body.Add(toggle);
                }
            }
            var first = new IntegerField("挿入フレーム") { name = "material-first", value = frame, isDelayed = true };
            var sizing = new Toggle("体格に合わせてサイジング") { name = "material-sizing", value = true };
            var reduce = new Toggle("同じ姿勢が続くキーをまとめる") { name = "material-reduce", value = true };
            body.Add(first); body.Add(sizing); body.Add(reduce);
            body.Add(new Label("素材の長さだけ、全アバターとシーンの後続キーを後ろへ移動します。"));
            var report = new Label { name = "material-report" }; body.Add(report);
            Action(body, "挿入", true, () => RunProjectAction(Insert())).name = "material-insert";
            Action(body, "キャンセル", true, CloseDialog);

            async Task Insert()
            {
                if (importing || exporting) return;
                try
                {
                    using var operation = BeginProjectOperation();
                    var selected = owners.Length == 1 ? owners : targets.Where(pair => pair.toggle.value).Select(pair => pair.owner).ToArray();
                    if (selected.Length == 0) throw new InvalidDataException("対象アバターを選択してください。");
                    int at = first.value;
                    if (at < 0 || at > MaxFrame) throw new InvalidDataException("挿入フレームが編集範囲外です。");
                    long document = documentGeneration;
                    var revisions = selected.SelectMany(o => o.modelTracks).Select(t => (track: t, t.Revision)).ToArray();
                    var asset = source == null ? ReadMaterialFile(path) : packages[source.index];
                    bool fit = sizing.value, simplify = reduce.value;
                    var keys = new List<KeyChange>();
                    int duration = 0;
                    foreach (var owner in selected)
                    {
                        if (!drawOrder.Contains(owner)) throw new InvalidOperationException("対象アバターが変更されました。");
                        report.text = owner.label + " のキーを準備しています。";
                        var material = PrepareMaterial(owner, at, asset);
                        if (duration > 0 && material.Duration != duration) throw new InvalidDataException("アバター間で素材の長さが一致しません。");
                        duration = material.Duration;
                        PrepareInsertedIk(owner, at, material);
                        if (fit) await SizeMotionMaterial(owner, at, duration, material.Keys);
                        keys.AddRange(simplify ? ReduceMaterialKeys(material.Keys) : material.Keys);
                        if (keys.Count > MaxHumanoidKeys) throw new InvalidDataException("全対象のキー数が挿入上限を超えています。");
                    }
                    if (this == null || modal != dialog || documentGeneration != document || selected.Any(owner => !drawOrder.Contains(owner)) ||
                        revisions.Any(pair => pair.track.Revision != pair.Revision))
                        throw new InvalidOperationException("準備中に対象が変更されました。");
                    CommitMaterialInsertion(at, duration, keys);
                    CloseDialog();
                    ChooseMode(selected[0].label);
                    SetFrame(at);
                    status.text = $"{Path.GetFileName(asset.Path)} を挿入　{at}～{at + duration - 1} フレーム　{selected.Length} 体";
                }
                catch (Exception error)
                {
                    if (this != null) { report.text = error.Message; ReportActionError("素材の挿入中止　", error); }
                }
            }
        }

        static IEnumerable<KeyChange> ReduceMaterialKeys(List<KeyChange> keys)
        {
            foreach (var group in keys.GroupBy(key => key.Track))
            {
                var ordered = group.OrderBy(key => key.Frame).ToArray();
                for (int i = 0; i < ordered.Length; i++)
                {
                    if (i > 0 && i + 1 < ordered.Length && ordered[i].After is BonePose current &&
                        ordered[i - 1].After is BonePose previous && ordered[i + 1].After is BonePose next &&
                        current.Curves == null && previous.Curves == null && next.Curves == null &&
                        current.Equals(previous) && current.Equals(next)) continue;
                    yield return ordered[i];
                }
            }
        }

        static UnityPackageReader.PackageAsset ReadMaterialFile(string path)
        {
            string extension = Path.GetExtension(path).ToLowerInvariant();
            long limit = extension switch {
                ".avamotion" => MaxAvaMotionBytes, ".anim" or ".bvh" or ".fbx" => UnityPackageReader.MaxFileBytes,
                _ => MaxMotionBytes
            };
            using var input = File.OpenRead(path);
            if (input.Length == 0 || input.Length > limit) throw new InvalidDataException("素材のサイズが範囲外です。");
            var bytes = new byte[(int)input.Length];
            ReadFully(input, bytes, bytes.Length);
            string meta = null;
            if (extension == ".fbx" && File.Exists(path + ".meta") && new FileInfo(path + ".meta").Length <= 4*1024*1024)
                meta = File.ReadAllText(path + ".meta");
            return new UnityPackageReader.PackageAsset(null, path, bytes, meta);
        }

        PreparedMotion PrepareMaterial(Actor owner, int at, UnityPackageReader.PackageAsset asset)
        {
            string path = asset.Path;
            switch (Path.GetExtension(path).ToLowerInvariant())
            {
                case ".avamotion":
                    using (var stream = new MemoryStream(asset.Data, false))
                    {
                        var native = DecodeMotion(stream);
                        if (native?.scope != "model") throw new InvalidDataException("アバター用のモーションを選択してください。");
                        if (native.model == owner.avatar.name &&
                            (string.IsNullOrEmpty(native.rigHash) || native.rigHash == owner.rigProfile?.sourceHash))
                            return PrepareNativeMaterial(owner, at, native);
                    }
                    goto case ".vrma";
                case ".vrma":
                    using (var data = new GlbBinaryParser(asset.Data, Path.GetFileName(path)).Parse())
                        return PrepareVrma(owner, at, new VrmaClip(data, MaxFrame - at));
                case ".fbx": case ".anim": case ".bvh":
                    return ReadHumanoidMotion(owner, at, asset);
                case ".avapose": case ".vpd":
                    bool vpd = path.EndsWith(".vpd", StringComparison.OrdinalIgnoreCase);
                    var values = vpd ? ReadVpdValues(owner, asset.Data, at) : ReadPoseValues(owner, asset.Data, at, out _);
                    var keys = values.Select(pair => new KeyChange { Track = pair.Key, Frame = at, After = pair.Value }).ToList();
                    var driven = owner.bones.Where(b => values.ContainsKey(b.Track)).Select(b => b.Joint).ToHashSet();
                    return new PreparedMotion("ポーズ", 1, keys, driven);
                default: throw new InvalidDataException("対応するモーション・ポーズ素材を選択してください。");
            }
        }

        PreparedMotion PrepareNativeMaterial(Actor owner, int at, SavedMotion motion)
        {
            var loaded = ValidateMotionTracks(motion, owner, true, new ImmediateCaller(), false, true).GetAwaiter().GetResult();
            var keys = new List<KeyChange>();
            foreach (var entry in loaded)
            {
                var saved = entry.Value.data;
                if (saved.layers?.Length > 0)
                {
                    var source = new MotionTrack<BonePose>(saved.name, BonePose.Rest, BonePose.Blend, _ => { });
                    foreach (var key in entry.Value.keys) source.Write(key.Key, key.Value);
                    source.Layers.AddRange(saved.layers);
                    int last = source.LastFrame;
                    if (last > MaxFrame - at || last + 1L + keys.Count > MaxHumanoidKeys)
                        throw new InvalidDataException("素材のレイヤーが挿入可能な長さを超えています。");
                    for (int frame = 0; frame <= last; frame++)
                    {
                        var pose = source.Sample(frame); pose.Curves = null;
                        keys.Add(new KeyChange { Track = entry.Key, Frame = at + frame, After = pose });
                    }
                }
                else
                {
                    if (saved.frames[^1] > MaxFrame - at || (long)saved.frames.Length + keys.Count > MaxHumanoidKeys)
                        throw new InvalidDataException("素材のキーが挿入可能な長さを超えています。");
                    keys.AddRange(entry.Value.keys.Select(pair => new KeyChange { Track = entry.Key, Frame = at + pair.Key, After = pair.Value }));
                }
            }
            int end = keys.Max(key => key.Frame);
            foreach (var last in keys.GroupBy(key => key.Track).Select(group => group.Last()).ToArray())
                if (last.Frame < end) keys.Add(new KeyChange { Track = last.Track, Frame = end, After = last.After });
            return new PreparedMotion("AvaMotion", end - at + 1, keys);
        }

        static void PrepareInsertedIk(Actor owner, int start, PreparedMotion material)
        {
            if (material.Keys.Any(key => key.Track == owner.modelSwitch && key.Frame == start)) return;
            var ik = owner.ikChains.Where(c => material.Driven.Any(t => c.Tip.IsChildOf(t))).Select(c => c.Handle.Track.Name).ToArray();
            if (ik.Length == 0) return;
            var state = owner.modelSwitch.Sample(start);
            state.DisabledIK = (state.DisabledIK ?? Array.Empty<string>()).Union(ik).ToArray();
            material.Keys.Add(new KeyChange { Track = owner.modelSwitch, Frame = start, After = state });
        }

        void ApplyPreparedMotion(PreparedMotion material, int at)
        {
            CommitHumanoidMotion(material.Keys, material.Driven, at, at + material.Duration - 1);
            status.text = $"{material.Format} 読込　{at}～{at + material.Duration - 1} フレーム";
        }
    }
}
