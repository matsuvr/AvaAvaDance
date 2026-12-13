using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using AvaAvaDance.Bindings;
using AvaAvaDance.Import;
using UnityEngine;

namespace AvaAvaDance
{
    public sealed partial class DanceApp
    {
        VmcReceiver vmcReceiver;
        int vmcPort = 39539;

        sealed class VmcBindings
        {
            internal readonly List<(MotionTrack track, BoneBinding bone)> Targets = new();
            readonly Dictionary<string, int> bones = new(), expressions = new();
            readonly int root = -1;

            internal VmcBindings(Actor owner)
            {
                var joints = owner.humanBones.ToLookup(pair => pair.Value, pair => pair.Key.ToString());
                foreach (var bone in owner.bones)
                {
                    if (bone.MotionRole == "root") root = Targets.Count;
                    else if (!joints.Contains(bone.Joint)) continue;
                    foreach (string name in joints[bone.Joint]) bones.Add(name, Targets.Count);
                    Targets.Add((bone.Track, bone));
                }
                var face = owner.modelTracks.OfType<MotionTrack<float>>().ToList();
                foreach (var track in face)
                {
                    expressions[MorphName(track)] = Targets.Count;
                    Targets.Add((track, null));
                }
                foreach (var (legacy, preset) in new[] {
                    ("Joy","happy"), ("Angry","angry"), ("Sorrow","sad"), ("Fun","relaxed"),
                    ("A","aa"), ("I","ih"), ("U","ou"), ("E","ee"), ("O","oh"),
                    ("Blink","blink"), ("Blink_L","blinkLeft"), ("Blink_R","blinkRight"),
                    ("LookUp","lookUp"), ("LookDown","lookDown"), ("LookLeft","lookLeft"), ("LookRight","lookRight"),
                    ("Neutral","neutral"), ("Surprised","surprised") })
                {
                    var match = FindVrmaExpression(face, preset) ?? face.Find(t =>
                        string.Equals(MorphName(t), legacy, StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(MorphName(t), preset, StringComparison.OrdinalIgnoreCase));
                    if (match == null) continue;
                    int index = expressions[MorphName(match)];
                    expressions.TryAdd(legacy, index);
                    expressions.TryAdd(preset, index);
                }
            }

            internal VmcReceiver Listen(int port) => new VmcReceiver(port, Targets.Count, root, bones,
                expressions, TimelineFps, MaxFrame, MaxHumanoidKeys);
        }

        void ShowVmcCapture()
        {
            var owner = actor;
            long document = documentGeneration;
            var revisions = owner.modelTracks.Select(track => (track, track.Revision)).ToArray();
            var bindings = new VmcBindings(owner);
            var dialog = ShowDialog(AnimationLabel("VMCモーションを録画", "Record VMC motion"), out var body);
            body.Add(new Label(AnimationLabel("同じPCからは 127.0.0.1、同一LANの端末からはこのPCのIPアドレスを送信先に指定します。下記のUDPポートを使ってください。",
                "Send OSC motion to 127.0.0.1 from this PC, or to this PC's IP address from the same LAN. Use the UDP port below.")));
            var port = new IntegerField(AnimationLabel("UDPポート", "UDP port")) { name = "vmc-port", value = vmcPort };
            var first = new IntegerField(AnimationLabel("挿入先フレーム", "Insert at frame")) { name = "vmc-frame", value = frame };
            body.Add(port); body.Add(first);
            var placement = MotionPlacementField(body, "vmc-placement", true);
            var info = new Label { name = "vmc-status" };
            body.Add(info);
            VmcReceiver take = null;
            var buttons = Box(body, "vmc-actions", "row");
            var record = Action(buttons, AnimationLabel("録画開始", "Record"), true);
            var stop = Action(buttons, AnimationLabel("録画停止", "Stop recording"), true);
            var insert = Action(buttons, AnimationLabel("挿入", "Insert"), true);
            placement.RegisterValueChangedCallback(_ => insert.text = placement.index == 0
                ? AnimationLabel("挿入", "Insert") : AnimationLabel("適用", "Apply"));
            record.clicked += StartCapture; stop.clicked += StopCapture; insert.clicked += InsertCapture;
            stop.SetEnabled(false); insert.SetEnabled(false);
            record.name = "vmc-record"; stop.name = "vmc-stop"; insert.name = "vmc-insert";
            Action(body, AnimationLabel("キャンセル", "Cancel"), true, CloseDialog).name = "vmc-cancel";

            bool Current() => modal == dialog && modelMode && actor == owner && owner.avatar != null &&
                document == documentGeneration && owner.modelTracks.Count == revisions.Length &&
                revisions.All(pair => pair.track.Revision == pair.Revision);

            void StartCapture()
            {
                if (vmcReceiver != null || take != null) return;
                if (!Current()) { TargetChanged(); return; }
                if (port.value < 1 || port.value > 65535)
                { info.text = AnimationLabel("ポートは1～65535で指定してください。", "Enter a port from 1 to 65535."); return; }
                try { vmcReceiver = bindings.Listen(port.value); }
                catch (SocketException ex)
                { info.text = AnimationLabel("ポートを開けません。", "Could not open the port. ") + ex.Message; return; }
                catch (System.Net.NetworkInformation.NetworkInformationException ex)
                { info.text = AnimationLabel("LANの情報を取得できません。", "Could not read the local network settings. ") + ex.Message; return; }
                vmcPort = port.value;
                port.SetEnabled(false); record.SetEnabled(false); stop.SetEnabled(true);
                StartCoroutine(Monitor(vmcReceiver));
            }

            IEnumerator Monitor(VmcReceiver receiver)
            {
                while (vmcReceiver == receiver && modal == dialog)
                {
                    if (!Current())
                    {
                        TargetChanged();
                        yield break;
                    }
                    if (receiver.Finished) { StopCapture(); yield break; }
                    info.text = receiver.KeyCount == 0
                        ? AnimationLabel("VMCのボーンまたは表情を待っています。", "Waiting for VMC motion.")
                        : AnimationLabel($"録画中　{receiver.ElapsedFrames / (float)TimelineFps:F1} 秒",
                            $"Recording   {receiver.ElapsedFrames / (float)TimelineFps:F1} s");
                    yield return new WaitForSecondsRealtime(.25f);
                }
            }

            void StopCapture()
            {
                var receiver = vmcReceiver;
                if (receiver == null) return;
                receiver.Dispose();
                vmcReceiver = null;
                stop.SetEnabled(false);
                if (receiver.Error != null || receiver.KeyCount == 0)
                {
                    info.text = receiver.Error ?? AnimationLabel("モーションを受信しませんでした。送信先とポートを確認してください。",
                        "No motion received. Check the sender address and port.");
                    record.SetEnabled(true); port.SetEnabled(true); return;
                }
                take = receiver;
                info.text = (take.Limited ? AnimationLabel("上限に達したため録画を停止しました。", "Recording stopped at the limit. ") : "") +
                    AnimationLabel($"録画済み　{take.LastFrame + 1} フレーム。挿入先を指定してください。",
                        $"Recorded {take.LastFrame + 1} frames. Choose an insertion frame.");
                insert.SetEnabled(true);
            }

            void InsertCapture()
            {
                if (take == null) return;
                if (!Current()) { TargetChanged(); return; }
                int start = first.value;
                if (start < 0 || start > MaxFrame - take.LastFrame)
                { info.text = AnimationLabel("録画全体が収まる挿入先フレームを指定してください。", "Choose a frame where the entire take fits."); return; }
                (int first, int last) range;
                try { range = InsertVmcTake(bindings, take, start, PlacementOf(placement)); }
                catch (Exception ex) { info.text = ex.Message; return; }
                CloseDialog();
                if (frame != range.first) SetFrame(range.first);
                status.text = AnimationLabel("VMCモーションを配置", "Placed VMC motion") + $"　{range.first}–{range.last}";
            }

            void TargetChanged()
            {
                CloseDialog();
                status.text = AnimationLabel("対象モデルが変更されたため録画を取り消しました。", "Capture cancelled because the target changed.");
            }
        }

        (int first, int last) InsertVmcTake(VmcBindings bindings, VmcReceiver take, int start, MotionPlacement placement)
        {
            int end = start + take.LastFrame;
            var changes = new List<KeyChange>(take.KeyCount);
            var driven = new HashSet<Transform>();
            var authoredRoot = actor.rigProfile.joints[0];
            var rootPosition = new Vector3((float)authoredRoot.x, (float)authoredRoot.y, (float)authoredRoot.z);
            var rootRotation = new Quaternion(authoredRoot.qx, authoredRoot.qy, authoredRoot.qz, authoredRoot.qw);
            for (int i = 0; i < take.Tracks.Length; i++)
            {
                var keys = take.Tracks[i];
                if (keys == null || keys.Count == 0) continue;
                var (track, bone) = bindings.Targets[i];
                int first = start + keys[0].Frame;
                var frames = new SortedSet<int>(keys.Select(key => start + key.Frame)) { end };
                if (first > start) changes.Add(new KeyChange { Track = track, Frame = first - 1, After = track.SampleValue(start) });
                bool root = bone?.MotionRole == "root";
                if (bone != null && !root) driven.Add(bone.Joint);
                int index = 0;
                foreach (int f in frames)
                {
                    int local = f - start;
                    while (index + 1 < keys.Count && keys[index + 1].Frame <= local) index++;
                    var left = keys[index];
                    var right = keys[Math.Min(index + 1, keys.Count - 1)];
                    float t = right.Frame == left.Frame ? 0 : (float)(local - left.Frame) / (right.Frame - left.Frame);
                    object value;
                    if (bone == null) value = Mathf.Clamp01(Mathf.Lerp(left.Value.Weight, right.Value.Weight, t));
                    else
                    {
                        var position = Vector3.Lerp(left.Value.Position, right.Value.Position, t);
                        var rotation = Quaternion.Slerp(left.Value.Rotation, right.Value.Rotation, t);
                        var pose = (BonePose)track.SampleValue(start);
                        if (root)
                        {
                            var p = Quaternion.Inverse(rootRotation) * (position - rootPosition);
                            pose.Position = new Vector3(p.x / authoredRoot.scaleX, p.y / authoredRoot.scaleY, p.z / authoredRoot.scaleZ);
                            pose.Rotation = Quaternion.Inverse(rootRotation) * rotation;
                        }
                        else
                        {
                            pose.Position = position - bone.RestPosition;
                            pose.Rotation = Quaternion.Inverse(bone.RestRotation) * rotation;
                        }
                        pose.Curves = null;
                        value = pose;
                    }
                    if (!ValidPose(value)) throw new InvalidDataException(AnimationLabel("受信した姿勢が編集範囲外です。", "A captured pose is outside the editable range."));
                    changes.Add(new KeyChange { Track = track, Frame = f, After = value });
                }
            }
            var material = new PreparedMotion("VMC", end - start + 1, changes, driven);
            PrepareInsertedIk(actor, start, material);
            return PlaceMotion(placement, start, material.Duration, material.Keys);
        }
    }
}
