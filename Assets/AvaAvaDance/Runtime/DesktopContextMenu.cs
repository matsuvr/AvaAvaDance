using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using UnityEngine;
using AvaAvaDance.Bindings;

namespace AvaAvaDance
{
    public sealed partial class DanceApp
    {
        sealed class DesktopContext
        {
            internal WorkspaceNode element;
            internal Vector2 local;
            internal long request, document, layout;
            internal int windowId;
            internal readonly JArray entries = new();
            internal readonly List<Action> actions = new();
            readonly List<Func<bool>> guards = new();
            JArray group;
            JArray Entries => group ?? entries;

            internal void Item(string label, Action execute, bool enabled = true, bool check = false)
            {
                Entries.Add(new JObject { ["label"] = label, ["command"] = actions.Count,
                    ["enabled"] = enabled, ["checked"] = check });
                actions.Add(enabled ? execute : null);
            }
            internal void Separator() => Entries.Add(new JObject { ["separator"] = true });
            internal void Group(string label, Action build)
            {
                var parent = Entries;
                var previous = group;
                var children = new JArray();
                group = children;
                try { build(); } finally { group = previous; }
                if (children.Count > 0) parent.Add(new JObject { ["label"] = label, ["items"] = children });
            }
            internal void Guard(Func<bool> valid) => guards.Add(valid);
            internal bool Valid() => guards.TrueForAll(check => check());
        }

        DesktopContext desktopMenu;

        bool ContextAvailable => !importing && !exporting && !physicsBaking && modal == null &&
            importDialog == null && menuLayer == null;

        bool ContextIsCurrent(DesktopContext menu) => ContextAvailable &&
            menu.document == documentGeneration && menu.layout == desktopDelivery.Layout &&
            menu.element.panel != null && menu.element.enabledInHierarchy && menu.Valid();

        void OpenDesktopContext(WorkspaceNode element, Vector2 local, int windowId, long request)
        {
            desktopMenu = null;
            if (request <= 0 || !ContextAvailable) return;
            var menu = new DesktopContext { element = element, local = local, document = documentGeneration,
                layout = desktopDelivery.Layout, windowId = windowId, request = request };
            AddAnimationContext(menu);
            AddSceneContext(menu);
            AddWaveContext(menu);
            if (menu.entries.Count == 0) AddWorkspaceContext(menu);
            if (menu.entries.Count > 0 && ContextIsCurrent(menu)) desktopMenu = menu;
        }

        void ApplyDesktopContext(JObject args, bool execute)
        {
            var menu = desktopMenu;
            if (menu == null || menu.windowId != (int?)args["windowId"] ||
                !DesktopDelivery.AcceptMenu((long?)args["request"], menu.request)) return;
            desktopMenu = null;
            int command = (int?)args["command"] ?? -1;
            if (execute && command >= 0 && command < menu.actions.Count && ContextIsCurrent(menu))
                menu.actions[command]?.Invoke();
        }

        void AppendDesktopContext(JObject snapshot, int windowId)
        {
            var menu = desktopMenu;
            if (menu == null || menu.windowId != windowId) return;
            bool preview = windowId != 0 && windowId == previewWindowId;
            if ((!preview && !desktopTargets.ContainsKey(McpId(menu.element))) || !ContextIsCurrent(menu))
            {
                desktopMenu = null;
                return;
            }
            snapshot["contextMenu"] = new JObject { ["request"] = menu.request, ["items"] = menu.entries };
        }

        void PreviewContextAction(JObject args, string action)
        {
            if (action == "context.close" || action == "context.execute")
            {
                ApplyDesktopContext(args, action == "context.execute");
                return;
            }
            if (action != "context.open" || !ContextAvailable) return;
            int instance = previewWindowId;
            var menu = new DesktopContext { element = viewport, document = documentGeneration,
                layout = desktopDelivery.Layout, windowId = instance, request = (long)args["request"] };
            menu.Guard(() => previewWindowId == instance);
            AddContextCommand(menu, Command.Topmost);
            AddContextCommand(menu, Command.PlayStop);
            AddContextCommand(menu, Command.ExportImage);
            menu.Separator();
            menu.Item(englishMenus ? "Close preview" : "プレビューを閉じる", () => Execute(Command.SeparateWindow));
            desktopMenu = menu;
        }

        void AddContextCommand(DesktopContext ctx, Command command) =>
            ctx.Item(MenuEntryName(command), () => Execute(command), Available(command),
                commands.TryGetValue(command, out var binding) && binding.Checked?.Invoke() == true);

        void AddWaveContext(DesktopContext ctx)
        {
            var board = floatingWave?.Board;
            bool floating = board != null && (ctx.element == board || board.Contains(ctx.element));
            if (!floating) board = waveform;
            if (board == null || ctx.element != board && !board.Contains(ctx.element)) return;
            float x = ctx.element.ChangeCoordinatesTo(board, ctx.local).x;
            int first = floating ? floatingWave.First : firstFrame;
            float offset = floating || ribbonProfile && audioDockTab ? 0 : NameWidth;
            int at = Mathf.Clamp(first + Mathf.FloorToInt((x - offset) / (floating ? floatingWave.Spacing : FrameWidth)), 0, MaxFrame);
            var clip = soundtrack.clip;
            int start = audioStartFrame;
            ctx.Guard(() => ReferenceEquals(soundtrack.clip, clip) && start == audioStartFrame && !loadingWave);
            string Label(string ja, string en) => englishMenus ? en : ja;
            ctx.Item(Label($"{at} フレームに移動", $"Go to frame {at}"), () => SetFrame(at));
            if (WaveMix().clip is MixClip mix)
            {
                ctx.Guard(() => WaveMix().clip == mix);
                AddContextCommand(ctx, Command.EstimateBpm);
                AddContextCommand(ctx, Command.BeatSettings);
                AddContextCommand(ctx, Command.ToggleBeatSnap);
                ctx.Separator();
                AddContextCommand(ctx, Command.AudioMixer);
                return;
            }
            ctx.Item(Label("ここを音声の開始位置にする", "Start audio here"), () => SetAudioStartFrame(at), clip != null && at != start);
            AddContextCommand(ctx, Command.AudioPlacement);
            AddContextCommand(ctx, Command.EstimateBpm);
            AddContextCommand(ctx, Command.BeatSettings);
            AddContextCommand(ctx, Command.ToggleBeatSnap);
            ctx.Separator();
            AddContextCommand(ctx, Command.ScrubWave);
            AddContextCommand(ctx, Command.MuteWave);
            ctx.Separator();
            AddContextCommand(ctx, Command.LoadWave);
            ctx.Item(Label("音声を削除", "Delete audio"), DeleteAudio, clip != null);
        }

        void AddWorkspaceContext(DesktopContext ctx)
        {
            for (var hit = ctx.element; hit != null; hit = hit.parent)
            {
                if (hit == ribbon)
                {
                    ctx.Item(englishMenus ? "Collapse shelf" : "シェルフを折りたたむ", ToggleShelf, true, ribbonCollapsed);
                    AddContextCommand(ctx, Command.ShortcutPreferences);
                    return;
                }
                if (hit == transport || hit.name == "range-slider-bar")
                {
                    AddContextCommand(ctx, Command.PlayStop);
                    AddContextCommand(ctx, Command.PlayBeginning);
                    AddContextCommand(ctx, Command.PlayBookmarks);
                    ctx.Item(englishMenus ? "Loop playback" : "ループ再生", () => repeat.value = !repeat.value, true, repeat.value);
                    ctx.Separator();
                    ctx.Item(SceneLabel("コマンドバー設定…", "Configure transport…"), () => Execute(Command.ConfigureToolbar));
                    return;
                }
                if (hit.name == "keyframe-header")
                {
                    ctx.Item("Dope Sheet", () => SetKeyframeTab(0), true, !audioDockTab && !graphDockTab);
                    ctx.Item("Interpolation Curves", () => SetKeyframeTab(1), true, keyframeTab == 1);
                    ctx.Item("Value Graph", () => SetKeyframeTab(3), true, valueGraphTab);
                    ctx.Item("Audio", () => SetKeyframeTab(2), true, audioDockTab);
                    ctx.Separator();
                    AddContextCommand(ctx, Command.TimelineWindow);
                    AddContextCommand(ctx, Command.AudioWindow);
                    return;
                }
            }
        }
    }
}
