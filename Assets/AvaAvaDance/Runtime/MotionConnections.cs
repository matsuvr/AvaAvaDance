using System;
using System.Collections.Generic;
using System.Linq;
using AvaAvaDance.Bindings;
using UnityEngine;

namespace AvaAvaDance
{
    public sealed partial class DanceApp
    {
        (int first, int last) ConnectionRange(int at) =>
            MotionGap(actor, at) ?? FootPlantRange(at);

        void OpenConnectionInbetween(int at)
        {
            if (MotionGap(actor, at) is { } gap) ShowInbetween(gap.first, gap.last);
            else ShowInbetween(at);
        }

        void OpenConnectionCurve((int first, int last) range)
        {
            if (!ModelBones()) return;
            var owner = actor;
            long document = documentGeneration;
            ShowDialog(AnimationLabel("全身の補間カーブ", "Whole-body interpolation"), out var body);
            var first = new IntegerField(AnimationLabel("開始フレーム", "First frame")) { name = "connection-first", value = range.first };
            var last = new IntegerField(AnimationLabel("終了フレーム", "Last frame")) { name = "connection-last", value = range.last };
            body.Add(first); body.Add(last);
            var preset = new DropdownField(AnimationLabel("補間", "Interpolation"), new List<string> {
                AnimationLabel("イーズイン・アウト", "Ease in and out"), AnimationLabel("イーズイン", "Ease in"),
                AnimationLabel("イーズアウト", "Ease out"), AnimationLabel("線形", "Linear") }, 0);
            body.Add(preset);
            var message = new Label(); body.Add(message);
            Action(body, AnimationLabel("適用", "Apply"), true, () => {
                if (owner != actor || documentGeneration != document || !modelMode) { CloseDialog(); return; }
                if (first.value < 0 || last.value > MaxFrame || last.value <= first.value)
                { message.text = AnimationLabel("開始より後の終了フレームを指定してください。", "Choose an end after the start."); return; }
                var curve = new[] { Controls(64, 0, 64, 127), Controls(64, 0, 127, 64), Controls(0, 64, 64, 127), default }[preset.index];
                var edits = ConnectBodyCurves(owner, first.value, last.value, curve);
                status.text = AnimationLabel($"{first.value}～{last.value} F の補間を適用（{edits} キー）",
                    $"Applied interpolation at frames {first.value}–{last.value} ({edits} keys)");
                CloseDialog();
            }).name = "connection-apply";
            Action(body, AnimationLabel("キャンセル", "Cancel"), true, CloseDialog);
        }

        int ConnectBodyCurves(Actor owner, int first, int last, EaseCurve curve)
        {
            var changes = new Dictionary<(MotionTrack track, int frame), BonePose>();
            var released = new List<KeyChange>();
            bool gap = last - first > 1 && MotionGap(owner, first + 1) == (first, last);
            var a = owner.modelSwitch?.Sample(first) ?? default;
            var b = owner.modelSwitch?.Sample(last) ?? default;
            var bridges = owner.ikChains.Where(c => c.FootRole.HasValue && a.Enabled(c.Handle.Track.Name) != b.Enabled(c.Handle.Track.Name)).ToArray();
            if (bridges.Length > 0)
            {
                using var evaluation = new MotionEvaluationScope(this);
                foreach (int at in new[] { first, last })
                {
                    EvaluateMotionAt(at, null);
                    foreach (var chain in bridges)
                    {
                        var handle = chain.Handle;
                        if (owner.modelSwitch.Current.Enabled(handle.Track.Name))
                        {
                            foreach (var bone in owner.bones.Where(j => j.Joint == chain.Upper || j.Joint == chain.Lower || j.Joint == chain.Tip))
                            {
                                var pose = bone.Track.Current;
                                pose.Rotation = Quaternion.Inverse(bone.RestRotation) * bone.Joint.localRotation;
                                changes[(bone.Track, at)] = bone.Track.BaseRegistrationValue(at, pose);
                            }
                        }
                        else
                        {
                            var pose = handle.Track.Current;
                            var parent = handle.Joint.parent;
                            pose.Position = parent.InverseTransformPoint(chain.Tip.position) - handle.RestPosition;
                            pose.Rotation = Quaternion.Inverse(parent.rotation * handle.RestRotation) * chain.Tip.rotation;
                            changes[(handle.Track, at)] = handle.Track.BaseRegistrationValue(at, pose);
                        }
                    }
                }
            }
            foreach (var track in BodyTracks(owner).Cast<MotionTrack<BonePose>>())
            {
                var arrivals = new KeyFrames(track.Frames).Between(first + 1, last).ToList();
                bool hasGuard = gap && arrivals.RemoveAll(at => {
                    if (at >= last || !track.MaterialGuards.Contains(at)) return false;
                    released.Add(new KeyChange { Track = track, Frame = at, DocumentFrame = frame });
                    return true;
                }) > 0;
                if (hasGuard || changes.ContainsKey((track, first)) || changes.ContainsKey((track, last)))
                { if (!arrivals.Contains(last)) arrivals.Add(last); }
                if (arrivals.Count == 0) continue;
                if (track.KeyAt(first) == null && !changes.ContainsKey((track, first)))
                    changes[(track, first)] = MotionBoundary(track, first, false, out _);
                foreach (var at in arrivals)
                {
                    if (!changes.TryGetValue((track, at), out var pose)) pose = (BonePose)track.BaseValue(at);
                    pose.Curves = SetAxes(pose.Curves, curve, 4);
                    changes[(track, at)] = pose;
                }
            }
            return CommitKeys(released.Concat(changes.Select(pair => new KeyChange { Track = pair.Key.track, Frame = pair.Key.frame,
                DocumentFrame = frame, After = pair.Value }))).Count;
        }

        void AddMotionWorkflowContext(DesktopContext ctx, int at)
        {
            if (modelMode && MotionGap(actor, at) is { } gap)
            {
                ctx.Item(AnimationLabel($"カーブでつなぐ（{gap.first}～{gap.last} F）", $"Connect with curves ({gap.first}–{gap.last} F)"),
                    () => OpenConnectionCurve(gap), ModelBones());
                ctx.Item(AnimationLabel("AI中割りでつなぐ…", "Connect with AI inbetweening…"),
                    () => ShowInbetween(gap.first, gap.last), CanInbetween() && gap.last - gap.first >= 4);
                ctx.Item(AnimationLabel("モーション提案で間を埋める…", "Fill gap with suggested motion…"),
                    () => ShowMotionSuggestion(gap.first, gap.last), CanSuggestMotion());
                ctx.Item(AnimationLabel("歩行モーションで間を埋める…", "Fill gap with walk motion…"),
                    () => ShowWalkGenerator(gap.first, gap.last, true), CanGenerateWalk());
            }
            ctx.Group(AnimationLabel("モーション素材", "Motion materials"), () => {
                foreach (var id in new[] { Command.InsertMotionMaterial, Command.MotionSuggestion, Command.GenerateWalk, Command.VideoPose, Command.VmcCapture,
                    Command.MotionSizing, Command.AutoFootIK, Command.ConnectCurve, Command.Inbetween })
                {
                    var command = MmdMenu.Bar[4].Children.First(c => c.Id == id);
                    ctx.Item(command.Label(englishMenus), () => { SetFrame(at); Execute(id); }, Available(id));
                }
            });
        }
    }
}
