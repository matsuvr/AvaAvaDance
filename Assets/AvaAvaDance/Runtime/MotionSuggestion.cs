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
        Action renderMotionPreview;

        bool CanSuggestMotion() => NativeDesktopActive && DesktopCallbacks.Address(MotionSuggestionProtocol.Callback) != IntPtr.Zero &&
            modelMode && actor?.avatar != null && actor.hipsHeight > 1e-5f && actor.humanBones.ContainsKey(HumanBodyBones.Hips);

        string MotionSuggestionTitle => AnimationLabel("モーション提案", "Motion suggestion");

        void ShowMotionSuggestion()
        {
            if (!CanSuggestMotion()) return;
            var gap = MotionGap(actor, frame);
            ShowMotionSuggestion(gap?.first ?? -1, gap?.last ?? -1);
        }

        void ShowMotionSuggestion(int gapStart, int gapEnd)
        {
            if (!CanSuggestMotion()) return;
            bool hasGap = gapStart >= 0 && gapEnd <= MaxFrame && gapEnd - gapStart > 1;
            int gapFrames = Math.Min(gapEnd - gapStart - 1, MotionSuggestionProtocol.MaxFrames);
            bool longGap = hasGap && gapEnd - gapStart - 1 > gapFrames;
            int gapFirst = hasGap ? Mathf.Clamp(frame - gapFrames / 2, gapStart + 1, gapEnd - gapFrames) : frame;
            int leftAnchor = gapFirst - 1, rightAnchor = gapFirst + gapFrames;
            bool fitGap = hasGap;
            var owner = actor;
            var document = documentGeneration;
            var placement = owner.rigToScene;
            var revisions = owner.modelTracks.Select(track => (track, track.Revision)).ToArray();
            var callback = DesktopCallbacks.Bind<MotionSuggestionCallback>(MotionSuggestionProtocol.Callback);
            int japaneseContext = workspaceLanguage == "ja" ? 1 : 0;
            var dialog = ShowDialog(MotionSuggestionTitle, out var body);
            dialog.AddToClassList("motion-suggestion-dialog");
            var prompt = new TextField(AnimationLabel("どんな動きにしますか？", "Describe the motion")) {
                name = "motion-suggestion-prompt", maxLength = MotionSuggestionProtocol.MaxPromptBytes
            };
            string inputLimits = AnimationLabel("日本語は100文字まで、その他は100トークンまで。",
                "Up to 100 Japanese characters or 100 tokens in other languages.");
            var usageLabel = new Label(inputLimits) { name = "motion-suggestion-usage" };
            var seconds = new FloatField(AnimationLabel("長さ（秒）", "Duration (seconds)")) {
                name = "motion-suggestion-duration", formatString = "0.###", isDelayed = true
            };
            var length = new IntegerField(AnimationLabel("長さ（フレーム）", "Duration (frames)")) {
                name = "motion-suggestion-frames", value = fitGap ? gapFrames : 4 * MotionSuggestionProtocol.Fps,
                isDelayed = true
            };
            seconds.SetValueWithoutNotify(length.value / (float)MotionSuggestionProtocol.Fps);
            var first = new IntegerField(AnimationLabel("開始フレーム", "First frame")) {
                name = "motion-suggestion-first", value = gapFirst
            };
            var info = new Label { name = "motion-suggestion-status" };
            var blend = new Toggle(AnimationLabel("前後の姿勢となじませる", "Blend with boundary poses")) { value = true };
            body.Add(prompt);
            var examples = Box(body, "motion-suggestion-examples", "row");
            foreach (var example in new[] { AnimationLabel("手を振る", "Wave a hand"), AnimationLabel("ゆっくり歩く", "Walk slowly") })
                Action(examples, example, true, () => prompt.value = example);
            body.Add(usageLabel);
            var mode = MotionPlacementField(body, "motion-suggestion-placement", hasGap, fitGap);
            var gapNote = new Label();
            if (longGap)
            {
                gapNote.text = AnimationLabel(
                    $"空き区間は {gapStart + 1}～{gapEnd - 1} F です。開始と長さを指定し、最大 {gapFrames} F ずつ生成できます。",
                    $"Gap at frames {gapStart + 1}–{gapEnd - 1}. Choose a start and length of up to {gapFrames} frames per suggestion.");
                gapNote.style.whiteSpace = WhiteSpace.Normal;
                body.Add(gapNote);
            }
            if (hasGap) body.Add(blend);
            body.Add(seconds);
            body.Add(length);
            body.Add(first);
            body.Add(info);
            var actions = Box(body, "motion-suggestion-actions", "row");
            var suggest = Action(actions, AnimationLabel("案を作成", "Suggest"), true);
            var apply = Action(actions, "", true);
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
            LayerKey[][] poses = null;
            int[] fitAnchors = Array.Empty<int>();
            suggest.clicked += StartSuggestion;
            apply.clicked += ApplySuggestion;
            dialog.RegisterCallback<DetachFromPanelEvent>(_ => renderMotionPreview = null);
            prompt.RegisterValueChangedCallback(change => PromptChanged(change.newValue));
            first.RegisterValueChangedCallback(_ => InvalidateSuggestion());
            seconds.RegisterValueChangedCallback(change =>
            {
                length.SetValueWithoutNotify(Mathf.RoundToInt(change.newValue * MotionSuggestionProtocol.Fps));
                InvalidateSuggestion();
            });
            length.RegisterValueChangedCallback(change =>
            {
                seconds.SetValueWithoutNotify(change.newValue / (float)MotionSuggestionProtocol.Fps);
                InvalidateSuggestion();
            });
            blend.RegisterValueChangedCallback(_ => InvalidateSuggestion());
            mode.RegisterValueChangedCallback(_ =>
            {
                bool wasGap = fitGap;
                fitGap = PlacementOf(mode) == MotionPlacement.FitGap;
                InvalidateSuggestion();
                if (fitGap)
                {
                    first.SetValueWithoutNotify(gapFirst);
                    length.value = gapFrames;
                }
                else if (wasGap)
                {
                    first.SetValueWithoutNotify(frame);
                    length.value = 4 * MotionSuggestionProtocol.Fps;
                }
                SetEditing(true);
            });
            SetEditing(true);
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
                int frames = length.value;
                if (frames < 1 || frames > MotionSuggestionProtocol.MaxFrames)
                {
                    info.text = AnimationLabel("長さは1〜240フレームで指定してください。", "Enter a duration of 1 to 240 frames.");
                    return;
                }
                if (fitGap && (first.value <= gapStart || first.value > gapEnd - frames))
                {
                    info.text = AnimationLabel($"生成範囲を {gapStart + 1}～{gapEnd - 1} F に収めてください。",
                        $"Keep the generated motion within frames {gapStart + 1}–{gapEnd - 1}.");
                    return;
                }
                if (first.value < 0 || first.value > MaxFrame - frames + 1)
                {
                    info.text = AnimationLabel("モーション全体が収まる開始フレームを指定してください。", "Choose a frame where the whole motion fits.");
                    return;
                }
                long request = ++motionSuggestionRequest;
                int operation = GpuEnabled(SuggestionGpuPreference) ? MotionSuggestionProtocol.Start : MotionSuggestionProtocol.StartCpu;
                if (Call(callback, operation, Encoding.UTF8.GetBytes(prompt.value), frames, request,
                    japaneseContext, out _) != MotionSuggestionProtocol.Ready)
                {
                    info.text = AnimationLabel("前の処理が終わってから、もう一度実行してください。", "Try again when the previous request has finished.");
                    return;
                }
                start = first.value;
                end = start + frames - 1;
                if (fitGap) { leftAnchor = start - 1; rightAnchor = end + 1; }
                InvalidateSuggestion();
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
                    var hips = ReadSuggestedRotation(values, MotionSuggestionProtocol.RestValues + 3);
                    var forward = math.mul(hips, new float3(0, 0, 1));
                    var right = math.mul(hips, new float3(1, 0, 0));
                    float yaw = math.lengthsq(forward.xz) > 1e-6f ? math.atan2(forward.x, forward.z) : math.atan2(-right.z, right.x);
                    var inverseHeading = quaternion.RotateY(-yaw);
                    info.text = AnimationLabel("編集中のモデルに合わせています…", "Retargeting to the current model…");
                    yield return null;
                    var timer = System.Diagnostics.Stopwatch.StartNew();
                    LayerKey[][] boundaryPoses = null;
                    int segment = 0;
                    for (int f = 0; f < frames && Current(); f++)
                    {
                        try
                        {
                            if (rig == null)
                            {
                                int boundary = Math.Max(0, start - 1);
                                rig = new InbetweenRig(this, owner, boundary, fitGap ? rightAnchor : boundary, false, reference);
                                poses = new LayerKey[frames][];
                                if (fitGap)
                                {
                                    fitAnchors = InbetweenAnchors(owner, leftAnchor, rightAnchor, true);
                                    boundaryPoses = fitAnchors.Select(rig.SampleKeys).ToArray();
                                }
                            }
                            int at = start + f;
                            var pose = DecodeSuggestedPose(values, f, inverseHeading);
                            int contactsAt = MotionSuggestionProtocol.RestValues + (f + 1) * MotionSuggestionProtocol.FrameValues - 4;
                            var contacts = new float4(values[contactsAt], values[contactsAt + 1], values[contactsAt + 2], values[contactsAt + 3]);
                            int source = PlacementOf(mode) == MotionPlacement.Insert ? start : at;
                            float mix = 0, weight = 1;
                            if (fitGap)
                            {
                                while (at > fitAnchors[segment + 1]) segment++;
                                int left = fitAnchors[segment], rightBoundary = fitAnchors[segment + 1];
                                if (at == rightBoundary)
                                {
                                    poses[f] = boundaryPoses[segment + 1];
                                    rig.ResetContacts();
                                    continue;
                                }
                                mix = (float)(at - left) / (rightBoundary - left);
                                if (blend.value) weight = Mathf.SmoothStep(0, 1, Mathf.Min(at - left, rightBoundary - at) / 6f);
                            }
                            var keys = rig.ToKeys(source, pose, contacts, true, weight);
                            for (int i = 0; i < keys.Length; i++)
                            {
                                keys[i].frame = at;
                                if (weight >= 1) continue;
                                var from = boundaryPoses[segment][i];
                                var to = boundaryPoses[segment + 1][i];
                                keys[i].position = Vector3.Lerp(Vector3.Lerp(from.position, to.position, mix), keys[i].position, weight);
                                keys[i].rotation = Quaternion.Slerp(Quaternion.Slerp(from.rotation, to.rotation, mix), keys[i].rotation, weight);
                            }
                            poses[f] = keys;
                        }
                        catch (Exception error)
                        {
                            info.text = AnimationLabel("モデルにモーション案を適用できません。", "The motion suggestion could not be retargeted.") + "\n" + error.Message;
                            rig = null;
                            poses = null;
                            break;
                        }
                        if (timer.ElapsedMilliseconds >= 8) { yield return null; timer.Restart(); }
                    }
                    if (!Current()) { TargetChanged(); yield break; }
                    SetEditing(true);
                    if (poses == null) yield break;
                    var began = Time.realtimeSinceStartupAsDouble;
                    renderMotionPreview = () =>
                    {
                        if (!Current())
                        {
                            TargetChanged();
                            previewCamera.Render();
                            return;
                        }
                        int f = (int)((Time.realtimeSinceStartupAsDouble - began) * MotionSuggestionProtocol.Fps % frames);
                        int source = PlacementOf(mode) == MotionPlacement.Insert ? start : start + f;
                        rig.RenderPreview(source, poses[f]);
                    };
                    info.text = AnimationLabel($"{start}〜{end} フレームを試写中", $"Previewing frames {start} to {end}");
                    suggest.text = AnimationLabel("別案を生成", "Generate another");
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
                examples.SetEnabled(enabled);
                mode.SetEnabled(enabled);
                blend.SetEnabled(enabled && fitGap);
                if (longGap) gapNote.style.display = fitGap ? DisplayStyle.Flex : DisplayStyle.None;
                bool editRange = enabled && (!fitGap || longGap);
                seconds.SetEnabled(editRange);
                length.SetEnabled(editRange);
                first.SetEnabled(editRange);
                suggest.SetEnabled(enabled && promptFits);
                apply.text = fitGap ? AnimationLabel("区間に適用", "Apply to gap") : mode.value;
                apply.tooltip = apply.text;
                apply.SetEnabled(false);
            }

            void InvalidateSuggestion()
            {
                if (poses == null) return;
                renderMotionPreview = null;
                poses = null;
                rig = null;
                apply.SetEnabled(false);
                suggest.text = AnimationLabel("案を作成", "Suggest");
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
                if (poses == null) return;
                try
                {
                    int count;
                    if (fitGap)
                    {
                        var curves = rig.CreateCurves();
                        var left = rig.SampleKeys(leftAnchor);
                        var right = rig.SampleKeys(rightAnchor);
                        for (int i = 0; i < curves.Length; i++)
                        {
                            curves[i][leftAnchor] = left[i];
                            foreach (var pose in poses) curves[i][pose[i].frame] = pose[i];
                            curves[i][rightAnchor] = right[i];
                        }
                        count = CommitGeneratedGap(rig.Tracks, curves, fitAnchors.ToHashSet());
                    }
                    else
                    {
                        var edits = new List<KeyChange>();
                        for (int i = 0; i < rig.Tracks.Length; i++)
                        {
                            var track = (MotionTrack<BonePose>)rig.Tracks[i];
                            foreach (var pose in poses)
                            {
                                var held = track.Sample(PlacementOf(mode) == MotionPlacement.Insert ? start : pose[i].frame);
                                var desired = (BonePose)pose[i].Into(held, true);
                                edits.Add(new KeyChange { Track = track, Frame = pose[i].frame, After = desired });
                            }
                        }
                        PlaceMotion(PlacementOf(mode), start, poses.Length, edits);
                        count = edits.Count;
                    }
                    CloseDialog();
                    if (start == end) SetFrame(start);
                    else StartPlayback(PlaybackRange.Specified(start, end));
                    status.text = AnimationLabel($"モーション提案を追加しました（{count} キー）。", $"Motion suggestion added ({count} keys).");
                }
                catch (Exception error) when (error is InvalidOperationException || error is ArgumentException || error is InvalidDataException)
                { info.text = error.Message; }
            }
        }

        static unsafe int Call(MotionSuggestionCallback callback, int operation, byte[] data, int frames, long request,
            int japaneseContext, out int progress)
        {
            fixed (byte* pointer = data)
                return callback(operation, (IntPtr)pointer, data?.Length ?? 0, frames, request, japaneseContext, out progress);
        }

        static quaternion ReadSuggestedRotation(float[] data, int r) => MotionBricks.RotationFrom6D(
            new float3(data[r], data[r + 1], data[r + 2]), new float3(data[r + 3], data[r + 4], data[r + 5]));

        static SomaPose DecodeSuggestedPose(float[] data, int frameIndex, quaternion inverseHeading)
        {
            int first = MotionSuggestionProtocol.RestValues;
            int at = first + frameIndex * MotionSuggestionProtocol.FrameValues;
            var pose = new SomaPose {
                RootPosition = math.mul(inverseHeading, new float3(data[at] - data[first], data[at + 1], data[at + 2] - data[first + 2]))
            };
            Span<quaternion> world = stackalloc quaternion[SomaSkeleton.JointCount];
            for (int j = 0; j < world.Length; j++)
            {
                int r = at + 3 + j * 6;
                world[j] = ReadSuggestedRotation(data, r);
                pose.LocalRotations[j] = j == 0 ? math.mul(inverseHeading, world[j]) :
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
