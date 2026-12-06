using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using AvaAvaDance.Bindings;
using AvaAvaDance.Inbetween;
using Unity.Mathematics;
using UnityEngine;

namespace AvaAvaDance
{
    public sealed partial class DanceApp
    {
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        delegate int MotionSuggestionCallback(int operation, IntPtr data, int size, int frames, long request,
            int japaneseContext, out int progress);

        long motionSuggestionRequest;

        bool CanSuggestMotion() => NativeDesktopActive && DesktopCallbacks.Address(MotionSuggestionProtocol.Callback) != IntPtr.Zero &&
            modelMode && actor?.avatar != null && actor.hipsHeight > 1e-5f && actor.humanBones.ContainsKey(HumanBodyBones.Hips);

        string MotionSuggestionTitle => AnimationLabel("モーション提案", "Motion suggestion");

        void ShowMotionSuggestion()
        {
            var owner = actor;
            var document = documentGeneration;
            var placement = owner.rigToScene;
            var revisions = owner.modelTracks.Select(track => (track, track.Revision)).ToArray();
            var callback = DesktopCallbacks.Bind<MotionSuggestionCallback>(MotionSuggestionProtocol.Callback);
            int japaneseContext = workspaceLanguage == "ja" ? 1 : 0;
            var dialog = ShowDialog(MotionSuggestionTitle, out var body);
            var prompt = new TextField(AnimationLabel("どんな動きにしますか？", "Describe the motion")) {
                name = "motion-suggestion-prompt", maxLength = MotionSuggestionProtocol.MaxPromptBytes
            };
            string inputLimits = AnimationLabel("日本語は100文字まで、その他は100トークンまで。",
                "Up to 100 Japanese characters or 100 tokens in other languages.");
            var usageLabel = new Label(inputLimits) { name = "motion-suggestion-usage" };
            var seconds = new IntegerField(AnimationLabel("長さ（秒）", "Duration (seconds)")) {
                name = "motion-suggestion-duration", value = 4
            };
            var first = new IntegerField(AnimationLabel("開始フレーム", "First frame")) {
                name = "motion-suggestion-first", value = frame
            };
            var info = new Label { name = "motion-suggestion-status" };
            body.Add(prompt);
            body.Add(usageLabel);
            body.Add(seconds);
            body.Add(first);
            body.Add(info);
            var actions = Box(body, "motion-suggestion-actions", "row");
            var suggest = Action(actions, AnimationLabel("案を作成", "Suggest"), true);
            var apply = Action(actions, AnimationLabel("追加して再生", "Add and play"), true);
            suggest.SetEnabled(false);
            apply.SetEnabled(false);
            Action(actions, AnimationLabel("キャンセル", "Cancel"), true, CloseDialog).name = "motion-suggestion-cancel";
            suggest.name = "motion-suggestion-start";
            apply.name = "motion-suggestion-apply";
            dialog.userData = (Action)CloseDialog;
            prompt.Focus();

            int start = 0, end = 0;
            long promptRevision = 0;
            bool promptFits = false;
            InbetweenRig rig = null;
            SortedDictionary<int, LayerKey>[] curves = null;
            suggest.clicked += StartSuggestion;
            apply.clicked += ApplySuggestion;
            prompt.RegisterValueChangedCallback(change => PromptChanged(change.newValue));
            first.RegisterValueChangedCallback(_ => InvalidateSuggestion());
            seconds.RegisterValueChangedCallback(_ => InvalidateSuggestion());
            bool Current() => modal == dialog && CanSuggestMotion() && actor == owner && documentGeneration == document &&
                owner.rigToScene == placement && owner.modelTracks.Count == revisions.Length &&
                revisions.All(item => item.track.Revision == item.Revision);

            void PromptChanged(string text)
            {
                long revision = ++promptRevision;
                promptFits = false;
                suggest.SetEnabled(false);
                info.text = "";
                InvalidateSuggestion();
                if (string.IsNullOrWhiteSpace(text))
                {
                    usageLabel.text = inputLimits;
                    return;
                }
                if (Encoding.UTF8.GetByteCount(text) > MotionSuggestionProtocol.MaxPromptBytes)
                {
                    usageLabel.text = AnimationLabel("入力が長すぎます。短くしてください。", "The input is too long. Shorten it.");
                    return;
                }
                usageLabel.text = AnimationLabel("入力の長さを確認中…", "Checking input length…");
                StartCoroutine(CheckPrompt(text, revision));
            }

            IEnumerator CheckPrompt(string text, long revision)
            {
                bool Latest() => modal == dialog && promptRevision == revision;
                yield return new WaitForSecondsRealtime(.25f);
                if (!Latest()) yield break;
                byte[] input = Encoding.UTF8.GetBytes(text);
                long request = ++motionSuggestionRequest;
                int result = MotionSuggestionProtocol.Pending;
                while (Latest())
                {
                    result = Call(callback, MotionSuggestionProtocol.CheckPrompt, input, 0, request, japaneseContext, out _);
                    if (result != MotionSuggestionProtocol.Pending) break;
                    yield return new WaitForSecondsRealtime(.1f);
                }
                if (!Latest()) yield break;
                if (result != MotionSuggestionProtocol.Ready)
                {
                    ShowCheckFailure();
                    yield break;
                }

                var reply = new byte[1024];
                result = MotionSuggestionProtocol.Pending;
                try
                {
                    while (Latest())
                    {
                        result = Call(callback, MotionSuggestionProtocol.Poll, reply, 0, request, japaneseContext, out _);
                        if (result != MotionSuggestionProtocol.Pending) break;
                        yield return new WaitForSecondsRealtime(.05f);
                    }
                    if (!Latest()) yield break;
                    if (result == MotionSuggestionProtocol.Ready)
                    {
                        ShowUsage(MotionSuggestionPromptUsage.Read(reply));
                        suggest.SetEnabled(promptFits);
                    }
                    else
                    {
                        ShowCheckFailure();
                        if (result < 0 && result >= -reply.Length)
                            info.text = Encoding.UTF8.GetString(reply, 0, -result);
                    }
                }
                finally
                {
                    if (result == MotionSuggestionProtocol.Pending)
                        Call(callback, MotionSuggestionProtocol.Cancel, null, 0, request, japaneseContext, out _);
                }
            }

            void ShowCheckFailure() => usageLabel.text = AnimationLabel("入力の長さを確認できませんでした。",
                "Could not check the input length.");

            void ShowUsage(MotionSuggestionPromptUsage usage)
            {
                promptFits = usage.Fits;
                int characterLimit = MotionSuggestionProtocol.JapaneseCharacters;
                int tokenLimit = MotionSuggestionProtocol.PromptTokens;
                usageLabel.text = usage.Japanese
                    ? AnimationLabel($"{usage.Characters}/{characterLimit} 文字", $"{usage.Characters}/{characterLimit} characters")
                    : AnimationLabel($"{usage.Tokens}/{tokenLimit} トークン", $"{usage.Tokens}/{tokenLimit} tokens");
                if (!usage.WithinInputLimit)
                    usageLabel.text += AnimationLabel("　上限まで短くしてください。", "   Shorten the input to fit.");
                else if (!usage.Fits)
                {
                    int modelLimit = MotionSuggestionProtocol.ModelTokens;
                    usageLabel.text += AnimationLabel(
                        $"　モデルの上限を超えています（前処理込み {usage.TotalTokens}/{modelLimit} トークン）。",
                        $"   Shorten to fit the model ({usage.TotalTokens}/{modelLimit} tokens with preprocessing).");
                }
            }

            void StartSuggestion()
            {
                if (!Current()) { TargetChanged(); return; }
                if (!promptFits) return;
                if (seconds.value < 1 || seconds.value > MotionSuggestionProtocol.MaxFrames / MotionSuggestionProtocol.Fps)
                {
                    info.text = AnimationLabel("長さは1〜8秒で指定してください。", "Enter a duration of 1–8 seconds.");
                    return;
                }
                int frames = seconds.value * MotionSuggestionProtocol.Fps;
                if (first.value < 0 || first.value > MaxFrame - frames + 1)
                {
                    info.text = AnimationLabel("モーション全体が収まる開始フレームを指定してください。", "Choose a frame where the whole motion fits.");
                    return;
                }
                long request = ++motionSuggestionRequest;
                if (Call(callback, MotionSuggestionProtocol.Start, Encoding.UTF8.GetBytes(prompt.value), frames, request,
                    japaneseContext, out _) != MotionSuggestionProtocol.Ready)
                {
                    info.text = AnimationLabel("前の処理が終わってから、もう一度実行してください。", "Try again when the previous request has finished.");
                    return;
                }
                start = first.value;
                end = start + frames - 1;
                rig = null;
                curves = null;
                SetEditing(false);
                StartCoroutine(Receive(frames, request));
            }

            IEnumerator Receive(int frames, long request)
            {
                var buffer = new byte[MotionSuggestionProtocol.ResultValues(frames) * sizeof(float)];
                int result = MotionSuggestionProtocol.Pending;
                try
                {
                    while (Current())
                    {
                        result = Call(callback, MotionSuggestionProtocol.Poll, buffer, frames, request, japaneseContext, out int progress);
                        if (result != MotionSuggestionProtocol.Pending) break;
                        info.text = progress == 0
                            ? AnimationLabel("モデルを準備中…", "Preparing models…")
                            : AnimationLabel($"モーション案を計算中（{progress}/{MotionSuggestionProtocol.Steps}）",
                                $"Preparing motion suggestion ({progress}/{MotionSuggestionProtocol.Steps})");
                        yield return new WaitForSecondsRealtime(.1f);
                    }
                    if (!Current()) { TargetChanged(); yield break; }
                    if (result == MotionSuggestionProtocol.PromptTooLong)
                    {
                        ShowUsage(MotionSuggestionPromptUsage.Read(buffer));
                        info.text = "";
                        SetEditing(true);
                        yield break;
                    }
                    if (result != MotionSuggestionProtocol.Ready)
                    {
                        info.text = AnimationLabel("モーション案を作成できませんでした。", "The motion suggestion failed.");
                        if (result < 0 && result >= -buffer.Length)
                            info.text += "\n" + Encoding.UTF8.GetString(buffer, 0, -result);
                        SetEditing(true);
                        yield break;
                    }

                    var values = new float[buffer.Length / sizeof(float)];
                    Buffer.BlockCopy(buffer, 0, values, 0, buffer.Length);
                    var reference = new Vector3[SomaSkeleton.JointCount];
                    for (int i = 0; i < reference.Length; i++)
                        reference[i] = new Vector3(values[i * 3], values[i * 3 + 1], values[i * 3 + 2]);
                    info.text = AnimationLabel("編集中のモデルに合わせています…", "Retargeting to the current model…");
                    yield return null;
                    var timer = System.Diagnostics.Stopwatch.StartNew();
                    for (int f = 0; f < frames && Current(); f++)
                    {
                        try
                        {
                            if (rig == null)
                            {
                                rig = new InbetweenRig(this, owner, start, end, false, reference);
                                curves = rig.CreateCurves();
                            }
                            int at = start + f;
                            var pose = DecodeSuggestedPose(values, f);
                            var keys = rig.ToKeys(at, pose, default, false, 1);
                            for (int i = 0; i < keys.Length; i++)
                                curves[i][at] = keys[i];
                        }
                        catch (Exception error)
                        {
                            info.text = AnimationLabel("モデルにモーション案を適用できません。", "The motion suggestion could not be retargeted.") + "\n" + error.Message;
                            rig = null;
                            curves = null;
                            break;
                        }
                        if (timer.ElapsedMilliseconds >= 8) { yield return null; timer.Restart(); }
                    }
                    if (!Current()) { TargetChanged(); yield break; }
                    SetEditing(true);
                    if (curves == null) yield break;
                    info.text = AnimationLabel($"{start}〜{end} フレームに追加できます。", $"Ready to add at frames {start}–{end}.");
                    apply.SetEnabled(true);
                }
                finally
                {
                    if (result == MotionSuggestionProtocol.Pending)
                        Call(callback, MotionSuggestionProtocol.Cancel, null, 0, request, japaneseContext, out _);
                }
            }

            void SetEditing(bool enabled)
            {
                prompt.SetEnabled(enabled);
                seconds.SetEnabled(enabled);
                first.SetEnabled(enabled);
                suggest.SetEnabled(enabled && promptFits);
                apply.SetEnabled(false);
            }

            void InvalidateSuggestion()
            {
                if (curves == null) return;
                curves = null;
                rig = null;
                apply.SetEnabled(false);
                info.text = AnimationLabel("変更した内容でもう一度、案を作成してください。", "Request a new suggestion with the edited settings.");
            }

            void TargetChanged()
            {
                if (modal != dialog) return;
                CloseDialog();
                status.text = AnimationLabel("対象モデルが変更されたためモーション提案を取り消しました。",
                    "Motion suggestion cancelled because the target changed.");
            }

            void ApplySuggestion()
            {
                if (!Current()) { TargetChanged(); return; }
                if (curves == null) return;
                try
                {
                    int count = CommitMotionLayers(owner, rig.Tracks, curves, start, end, MotionSuggestionTitle);
                    CloseDialog();
                    StartPlayback(PlaybackRange.Specified(start, end));
                    status.text = AnimationLabel($"モーション提案を追加しました（{count} キー）。", $"Motion suggestion added ({count} keys).");
                }
                catch (InvalidOperationException error) { info.text = error.Message; }
            }
        }

        static unsafe int Call(MotionSuggestionCallback callback, int operation, byte[] data, int frames, long request,
            int japaneseContext, out int progress)
        {
            fixed (byte* pointer = data)
                return callback(operation, (IntPtr)pointer, data?.Length ?? 0, frames, request, japaneseContext, out progress);
        }

        static SomaPose DecodeSuggestedPose(float[] data, int frameIndex)
        {
            int first = MotionSuggestionProtocol.RestValues;
            int at = first + frameIndex * MotionSuggestionProtocol.FrameValues;
            var pose = new SomaPose {
                RootPosition = new float3(data[at] - data[first], data[at + 1], data[at + 2] - data[first + 2])
            };
            Span<quaternion> world = stackalloc quaternion[SomaSkeleton.JointCount];
            for (int j = 0; j < world.Length; j++)
            {
                int r = at + 3 + j * 6;
                world[j] = MotionBricks.RotationFrom6D(new float3(data[r], data[r + 1], data[r + 2]),
                    new float3(data[r + 3], data[r + 4], data[r + 5]));
                pose.LocalRotations[j] = j == 0 ? world[j] :
                    math.normalize(math.mul(math.inverse(world[SomaSkeleton.Parents[j]]), world[j]));
            }
            return pose;
        }

        void ShowMotionSuggestionLicenses()
        {
            string title = SceneLabel("モーション提案のライセンス", "Motion suggestion licenses");
            string folder = Path.Combine(Path.GetDirectoryName(Application.dataPath), "licenses");
            ShowDialog(title, out var body);
            foreach (string filename in new[] { "THIRD_PARTY_NOTICES.txt", "LICENSE-Apache-2.0.txt",
                "LICENSE-NVIDIA-Open-Model.txt", "LICENSE-llama.cpp.txt", "LICENSE-LLVM-OpenMP.txt",
                "LICENSE-ONNX-Runtime.txt", "ONNX-Runtime-ThirdPartyNotices.txt" })
            {
                Action(body, filename, true, () =>
                {
                    ShowDialog(filename, out var text);
                    try { text.Add(new Label(File.ReadAllText(Path.Combine(folder, filename)))); }
                    catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
                    {
                        text.Add(new Label(SceneLabel("ライセンス文書を読み込めませんでした。", "The license document could not be read.")));
                    }
                    Action(text, SceneLabel("戻る", "Back"), true, ShowMotionSuggestionLicenses);
                });
            }
            Action(body, SceneLabel("戻る", "Back"), true, ShowAbout);
        }
    }
}
