using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AvaAvaDance.Bindings;
using UnityEngine;

namespace AvaAvaDance
{
    public sealed partial class DanceApp
    {
        void ShowMotionCleanup((int first, int last) range)
        {
            if (CanCleanMotion()) new MotionCleanupDialog(this, range.first, range.last);
        }

        sealed class MotionCleanupDialog
        {
            readonly DanceApp app;
            readonly Actor owner;
            readonly long document, selection;
            readonly WorkspaceNode dialog, markerControls, ruler;
            readonly IntegerField first, last;
            readonly Slider smooth, accent;
            readonly SliderInt cursor;
            readonly DropdownField bodyPart, marker;
            readonly Toggle original, loop;
            readonly Label info, protectedFrame;
            readonly Button add, move, remove, apply;
            readonly Dictionary<CleanupPart, SortedSet<int>> stopsByPart = new();
            readonly List<CleanupPart> parts = new();
            CleanupTake take;
            CleanupResult result;
            CancellationTokenSource preparation;
            int rangeVersion, loopStart;
            double loopTime;

            string Text(string ja, string en) => app.AnimationLabel(ja, en);
            bool Open => app != null && app.modal == dialog && dialog.panel != null;
            bool SameTarget => app.actor == owner && owner.avatar != null && app.modelMode &&
                app.documentGeneration == document && app.timeSelectionVersion == selection;
            CleanupPart? Part => bodyPart.index >= 0 ? parts[bodyPart.index] : null;
            SortedSet<int> Stops => Part is CleanupPart part ? stopsByPart[part] : null;
            int? Selected => int.TryParse(marker.value, NumberStyles.None, CultureInfo.InvariantCulture, out int at) ? at : null;

            string PartLabel(CleanupPart part) => part switch
            {
                CleanupPart.LeftArm => Text("左腕", "Left arm"),
                CleanupPart.RightArm => Text("右腕", "Right arm"),
                CleanupPart.LeftLeg => Text("左脚", "Left leg"),
                CleanupPart.RightLeg => Text("右脚", "Right leg"),
                CleanupPart.Torso => Text("体幹", "Torso"),
                _ => throw new ArgumentOutOfRangeException(nameof(part))
            };

            internal MotionCleanupDialog(DanceApp app, int start, int end)
            {
                this.app = app;
                owner = app.actor;
                document = app.documentGeneration;
                dialog = app.ShowDialog(Text("動きを整える", "Motion cleanup"), out var body);
                app.UpdateTimeSelectionMap();
                selection = app.timeSelectionVersion;
                dialog.AddToClassList("motion-cleanup-dialog");
                first = new IntegerField(Text("開始フレーム", "First frame")) { name = "cleanup-first", value = start, isDelayed = true };
                last = new IntegerField(Text("終了フレーム", "Last frame")) { name = "cleanup-last", value = end, isDelayed = true };
                body.Add(first);
                body.Add(last);
                smooth = new Slider(Text("揺れを取る", "Reduce jitter"), 0, 1) { name = "cleanup-smooth", value = .65f, showInputField = true };
                accent = new Slider(Text("止めを効かせる", "Sharpen stops"), 0, 1) { name = "cleanup-accent", value = .65f, showInputField = true };
                body.Add(smooth);
                body.Add(accent);

                markerControls = Box(body, "cleanup-stops");
                bodyPart = new DropdownField(Text("止める部位", "Body part"), new List<string>(), -1) { name = "cleanup-arm" };
                markerControls.Add(bodyPart);
                ruler = Box(markerControls, "cleanup-ruler");
                ruler.style.height = 20;
                ruler.style.minHeight = 20;
                ruler.style.BackgroundColor = "#292D33";
                ruler.tooltip = Text("印を選ぶか、空いた位置をクリックして止めを追加します。", "Select a stop or click an empty position to add one.");
                marker = new DropdownField(Text("止めのフレーム", "Stop markers"), new List<string>(), -1) { name = "cleanup-marker" };
                markerControls.Add(marker);
                cursor = new SliderInt(Text("試写フレーム", "Preview frame"), start, Math.Max(start, end)) {
                    name = "cleanup-frame", value = Mathf.Clamp(app.frame, start, Math.Max(start, end)), showInputField = true
                };
                body.Add(cursor);
                protectedFrame = new Label(Text("足の接地や踏み替えを保つため、この位置では止めを指定できません。",
                    "This frame is protected to preserve foot contact or a weight transfer.")) { name = "cleanup-protection" };
                body.Add(protectedFrame);
                var edits = Box(body, "cleanup-marker-actions", "row");
                add = Action(edits, Text("止めを追加", "Add stop"), true, AddStop);
                move = Action(edits, Text("ここへ移動", "Move here"), true, MoveStop);
                remove = Action(edits, Text("止めを削除", "Delete stop"), true, RemoveStop);
                add.name = "cleanup-add";
                move.name = "cleanup-move";
                remove.name = "cleanup-delete";
                loop = new Toggle(Text("区間をループ再生", "Loop range")) { name = "cleanup-loop" };
                original = new Toggle(Text("元の動きを表示", "Show original motion")) { name = "cleanup-original" };
                body.Add(loop);
                body.Add(original);
                info = new Label { name = "cleanup-status" };
                body.Add(info);
                var actions = Box(body, "cleanup-actions", "row");
                apply = Action(actions, Text("適用", "Apply"), true, Commit);
                apply.name = "cleanup-apply";
                Action(actions, Text("キャンセル", "Cancel"), true, app.CloseDialog).name = "cleanup-cancel";

                first.RegisterValueChangedCallback(_ => app.RunProjectAction(Sample()));
                last.RegisterValueChangedCallback(_ => app.RunProjectAction(Sample()));
                smooth.RegisterValueChangedCallback(_ => app.RunProjectAction(Prepare()));
                accent.RegisterValueChangedCallback(_ => app.RunProjectAction(Prepare()));
                bodyPart.RegisterValueChangedCallback(_ => ListStops(null));
                marker.RegisterValueChangedCallback(_ => {
                    if (Selected is int at) Seek(at);
                    DrawStops();
                    EnableActions();
                });
                cursor.RegisterValueChangedCallback(_ => { loop.SetValueWithoutNotify(false); EnableActions(); });
                loop.RegisterValueChangedCallback(_ => {
                    loopStart = cursor.value;
                    loopTime = Time.realtimeSinceStartupAsDouble;
                    EnableActions();
                });
                ruler.RegisterCallback<PointerDownEvent>(ClickRuler);
                ruler.RegisterCallback<GeometryChangedEvent>(e => {
                    if (!Mathf.Approximately(e.oldRect.width, e.newRect.width)) DrawStops();
                });
                dialog.RegisterCallback<DetachFromPanelEvent>(_ => {
                    ++rangeVersion;
                    CancelPreparation();
                    if (app.renderMotionPreview == Render) app.renderMotionPreview = null;
                });
                app.RunProjectAction(Sample());
            }

            async Task Sample()
            {
                int version = ++rangeVersion;
                CancelPreparation();
                take = null;
                result = null;
                loop.SetValueWithoutNotify(false);
                if (app.renderMotionPreview == Render) app.renderMotionPreview = null;
                var previousPart = Part;
                bodyPart.SetValueWithoutNotify(null);
                bodyPart.choices.Clear();
                parts.Clear();
                stopsByPart.Clear();
                ListStops(null);
                int start = first.value, end = last.value;
                if (start < 0 || end <= start || end > MaxFrame)
                {
                    info.text = Text("2フレーム以上の区間を指定してください。", "Choose a range of at least two frames.");
                    return;
                }
                info.text = Text("動きを読み取り中…", "Sampling motion…");
                bool Current() => Open && version == rangeVersion && SameTarget;
                try
                {
                    var sampled = await app.SampleCleanup(start, end, Current);
                    if (!Current()) return;
                    take = sampled;
                    foreach (var entry in take.Stops.OrderBy(pair => pair.Key))
                    {
                        parts.Add(entry.Key);
                        bodyPart.choices.Add(PartLabel(entry.Key));
                        stopsByPart.Add(entry.Key, new SortedSet<int>(entry.Value));
                    }
                    bodyPart.SetValueWithoutNotify(previousPart.HasValue && stopsByPart.ContainsKey(previousPart.Value)
                        ? PartLabel(previousPart.Value) : bodyPart.choices.FirstOrDefault());
                    cursor.lowValue = start;
                    cursor.highValue = end;
                    Seek(cursor.value);
                    ListStops(null);
                    app.renderMotionPreview = Render;
                    await Prepare();
                }
                catch (Exception error)
                {
                    if (Open && version == rangeVersion) Fail(error);
                }
                finally
                {
                    if (Open && version == rangeVersion && !SameTarget) app.CloseDialog();
                }
            }

            async Task Prepare()
            {
                CancelPreparation();
                result = null;
                EnableActions();
                if (take == null || !Open) return;
                var request = preparation = new CancellationTokenSource();
                try
                {
                    info.text = Text("補正を計算中…", "Preparing correction…");
                    var stops = stopsByPart.ToDictionary(pair => pair.Key, pair => pair.Value.ToArray());
                    var candidate = await app.PrepareCleanup(take, smooth.value, accent.value, stops, request.Token);
                    if (!Open || request.IsCancellationRequested) return;
                    app.VerifyCleanup(take);
                    result = candidate;
                    info.text = "";
                    EnableActions();
                }
                catch (Exception error)
                {
                    if (Open && !request.IsCancellationRequested) Fail(error);
                }
                finally
                {
                    if (preparation == request) preparation = null;
                    request.Dispose();
                }
            }

            void CancelPreparation()
            {
                preparation?.Cancel();
                preparation = null;
            }

            void Fail(Exception error)
            {
                CancelPreparation();
                if (app.renderMotionPreview == Render) app.renderMotionPreview = null;
                result = null;
                take = null;
                loop.SetValueWithoutNotify(false);
                info.text = error.Message;
                EnableActions();
            }

            void Render()
            {
                if (!Open || !SameTarget)
                {
                    if (Open) app.CloseDialog();
                    app.previewCamera.Render();
                    return;
                }
                if (result == null)
                {
                    app.previewCamera.Render();
                    return;
                }
                if (loop.value)
                {
                    int length = take.Last - take.First + 1;
                    int elapsed = (int)(((Time.realtimeSinceStartupAsDouble - loopTime) * TimelineFps) % length);
                    cursor.SetValueWithoutNotify(take.First + (loopStart - take.First + elapsed) % length);
                }
                try
                {
                    var shadowPass = UnityEngine.Rendering.CameraEvent.BeforeForwardOpaque;
                    app.depthCommands.Clear();
                    app.previewCamera.AddCommandBuffer(shadowPass, app.depthCommands);
                    app.cameraDrawsPreviewShadowDepth = true;
                    try { app.PreviewCleanup(take, original.value ? null : result, cursor.value); }
                    finally
                    {
                        app.cameraDrawsPreviewShadowDepth = false;
                        app.previewCamera.RemoveCommandBuffer(shadowPass, app.depthCommands);
                    }
                }
                catch (Exception error)
                {
                    Fail(error);
                    app.previewCamera.Render();
                }
            }

            void Commit()
            {
                if (take == null || result == null) return;
                app.UpdateTimeSelectionMap();
                if (!SameTarget) { app.CloseDialog(); return; }
                try
                {
                    int count = app.ApplyCleanup(take, result);
                    app.CloseDialog();
                    if (count == 0) app.status.text = Text("補正する動きはありません。", "No motion changes to apply.");
                    else app.status.text = Text("動きの補正を適用しました。", "Motion cleanup applied.");
                }
                catch (Exception error) { Fail(error); }
            }

            void ListStops(int? selected)
            {
                string empty = Text("止めを選択", "Select a stop");
                marker.choices = new List<string> { empty };
                if (Stops != null) marker.choices.AddRange(Stops.Select(f => f.ToString(CultureInfo.InvariantCulture)));
                marker.SetValueWithoutNotify(selected?.ToString(CultureInfo.InvariantCulture) ?? empty);
                DrawStops();
                EnableActions();
            }

            void DrawStops()
            {
                ruler.Clear();
                if (take == null || Stops == null) return;
                int lastPixel = -2;
                int? selected = Selected;
                foreach (int at in Stops)
                {
                    float fraction = (float)(at - take.First) / (take.Last - take.First);
                    int pixel = Mathf.RoundToInt(fraction * Mathf.Max(1, ruler.contentRect.width));
                    if (pixel == lastPixel && at != selected) continue;
                    lastPixel = pixel;
                    var tick = new WorkspaceNode { pickingMode = PickingMode.Ignore };
                    tick.style.position = Position.Absolute;
                    tick.style.left = new Length(fraction * 100, LengthUnit.Percent);
                    tick.style.top = at == selected ? 0 : 4;
                    tick.style.bottom = 0;
                    tick.style.width = at == selected ? 3 : 2;
                    tick.style.BackgroundColor = at == selected ? "#F3C578" : "#89B6D9";
                    ruler.Add(tick);
                }
            }

            void EnableActions()
            {
                bool ready = take != null;
                var part = Part;
                bool hasPart = ready && part.HasValue;
                markerControls.SetEnabled(hasPart);
                bodyPart.SetEnabled(hasPart && parts.Count > 1);
                bool editable = hasPart && !loop.value;
                bool interior = editable && cursor.value > take.First && cursor.value < take.Last;
                bool allowed = interior && take.CanAccentAt(part.Value, cursor.value);
                protectedFrame.style.display = interior && !allowed ? DisplayStyle.Flex : DisplayStyle.None;
                bool free = allowed && !Stops.Contains(cursor.value);
                add.SetEnabled(free);
                move.SetEnabled(free && Selected.HasValue);
                remove.SetEnabled(editable && Selected.HasValue);
                cursor.SetEnabled(ready);
                loop.SetEnabled(ready);
                original.SetEnabled(ready);
                accent.SetEnabled(hasPart);
                apply.SetEnabled(result != null);
            }

            void Seek(int at)
            {
                loop.SetValueWithoutNotify(false);
                cursor.SetValueWithoutNotify(at);
                EnableActions();
            }

            void ClickRuler(PointerDownEvent input)
            {
                if (input.button != 0 || take == null || Stops == null || ruler.contentRect.width < 1) return;
                float perPixel = (take.Last - take.First) / ruler.contentRect.width;
                int at = Mathf.Clamp(take.First + Mathf.RoundToInt(input.localPosition.x * perPixel), take.First, take.Last);
                int radius = Mathf.Max(0, Mathf.FloorToInt(5 * perPixel));
                var nearby = Stops.GetViewBetween(at - radius, at + radius);
                if (nearby.Count > 0)
                {
                    int closest = nearby.OrderBy(f => Math.Abs(f - at)).First();
                    Seek(closest);
                    ListStops(closest);
                }
                else
                {
                    Seek(at);
                    if (add.enabledSelf) AddStop();
                }
                input.StopPropagation();
            }

            void AddStop()
            {
                if (!add.enabledSelf) return;
                Stops.Add(cursor.value);
                ListStops(cursor.value);
                app.RunProjectAction(Prepare());
            }

            void MoveStop()
            {
                if (!move.enabledSelf || Selected is not int at) return;
                Stops.Remove(at);
                AddStop();
            }

            void RemoveStop()
            {
                if (!remove.enabledSelf || Selected is not int at) return;
                Stops.Remove(at);
                ListStops(null);
                app.RunProjectAction(Prepare());
            }
        }
    }
}
