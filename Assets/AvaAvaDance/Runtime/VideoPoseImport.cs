using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AvaAvaDance.Bindings;
using AvaAvaDance.Import;
using UnityEngine;

namespace AvaAvaDance
{
    public sealed partial class DanceApp
    {
        void ChooseVideoPose()
        {
            if (actor.humanBones == null || actor.humanBones.Count == 0)
            {
                status.text = "Humanoidモデルを選んでください。";
                return;
            }
            ShowDialog("人物動画からモーションを生成", out var body);
            body.Add(new Label("全身が映る1人の動画を選んでください。端末内で姿勢を推定し、30 fps のキーを作成します。"));
            var placement = MotionPlacementField(body, "video-pose-placement", MotionGap(actor, frame).HasValue);
            Action(body, "動画を選んで解析", true, () => FileAction("人物動画", BackdropVideoFilter, false,
                path => RunProjectAction(EstimateVideoPose(path, PlacementOf(placement))))).name = "video-pose-open";
            Action(body, "キャンセル", true, CloseDialog);
        }

        async Task EstimateVideoPose(string path, MotionPlacement placement = MotionPlacement.Insert)
        {
            using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(destroyCancellationToken);
            WorkspaceNode dialog = null;
            try
            {
                CloseDialog();
                using var operation = BeginProjectOperation();
                dialog = ShowDialog("人物動画を解析中", out var body);
                var info = new Label("人物を検出しています。");
                body.Add(info);
                Action(body, "キャンセル", true, cancellation.Cancel);
                dialog.RegisterCallback<DetachFromPanelEvent>(_ => cancellation.Cancel());
                var progress = new Progress<int>(count => {
                    if (this != null && modal == dialog)
                        info.text = $"動画の {count / (double)TimelineFps:F1} 秒まで解析しました。";
                });
                await ImportVideoPoseAsync(path, cancellation.Token, progress, placement);
            }
            catch (OperationCanceledException) { if (this != null) status.text = "人物動画の解析をキャンセルしました。"; }
            catch (Exception ex) { if (this != null) ReportActionError("人物動画の解析中止　", ex); }
            finally { if (this != null && modal == dialog) CloseDialog(); }
        }

        async Task ImportVideoPoseAsync(string path, CancellationToken token, IProgress<int> progress, MotionPlacement placement = MotionPlacement.Insert)
        {
            StopPlayback();
            var owner = actor;
            if (!modelMode || owner.avatar == null || owner.humanBones == null)
                throw new InvalidOperationException("Humanoidモデルを選んでください。");

            var bound = owner.bones.Select(b => b.Joint).ToHashSet();
            int bones = VideoPoseMotion.Roles.Count(role => owner.humanBones.TryGetValue(role, out var joint) && bound.Contains(joint));
            if (bones == 0) throw new InvalidDataException("モデルと対応する Humanoid ボーンがありません。");
            int start = frame;
            int limit = Math.Min(VideoPoseMotion.MaxFrames, Math.Min(MaxFrame - start + 1, MaxHumanoidKeys / bones));
            long document = documentGeneration;
            var revisions = owner.modelTracks.Select(t => (track: t, t.Revision)).ToArray();
            string models = Path.Combine(Application.streamingAssetsPath, "VideoPose");
            var motion = await Task.Run(() => {
                token.ThrowIfCancellationRequested();
                using var inference = new VideoPoseInference(models);
                var result = new VideoPoseMotion();
                int reported = 0;
                PoseVideoReader.Read(path, limit, token, (pixels, width, height, first, count, timeSeconds) => {
                    try
                    {
                        var observation = inference.Detect(pixels, width, height, timeSeconds, token);
                        result.Append(observation, width, height, count);
                    }
                    catch (Exception ex) when (!(ex is OperationCanceledException))
                    {
                        throw new InvalidDataException($"動画の {timeSeconds:F3} 秒で姿勢推定に失敗しました。{ex.Message}", ex);
                    }
                    if (first + count - reported >= TimelineFps)
                    {
                        reported = first + count;
                        progress.Report(reported);
                    }
                });
                return result;
            }, token);
            token.ThrowIfCancellationRequested();
            if (documentGeneration != document || actor != owner || frame != start || !modelMode || owner.avatar == null ||
                owner.modelTracks.Count != revisions.Length || revisions.Any(p => p.track.Revision != p.Revision))
                throw new InvalidOperationException("解析中に作品、モデル、フレームまたはキーが変わりました。");
            var material = PrepareSkeleton(owner, start, motion.Build(), "人物動画");
            PrepareInsertedIk(owner, start, material);
            var range = PlaceMotion(placement, start, material.Duration, material.Keys);
            if (frame != range.first) SetFrame(range.first);
            status.text = $"人物動画を配置　{range.first}～{range.last} フレーム";
        }
    }
}
