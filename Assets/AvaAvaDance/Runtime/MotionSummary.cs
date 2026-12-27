using System;
using System.Linq;
using AvaAvaDance.Bindings;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace AvaAvaDance
{
    public sealed partial class DanceApp
    {
        ScrollView materialSummary;
        Button suggestFirstMotion;
        Actor[] summaryOwners = Array.Empty<Actor>();

        bool AcceptsMotionDrop(WorkspaceNode node) => node == viewport || node == timeline && !graphDockTab && !audioDockTab ||
            node == floatingTime?.Board || node.name == "material-summary-row";

        void BuildMotionSummary(WorkspaceNode parent)
        {
            suggestFirstMotion = Action(parent, AnimationLabel("最初のモーションを提案…", "Suggest the first motion…"),
                true, ShowMotionSuggestion);
            suggestFirstMotion.name = "suggest-first-motion";
            materialSummary = new ScrollView(ScrollViewMode.Vertical) { name = "material-summary" };
            parent.Add(materialSummary);
        }

        void RefreshMotionSummary()
        {
            if (materialSummary == null) return;
            bool sheet = !graphDockTab && !audioDockTab;
            RefreshMotionStarter();
            materialSummary.EnableInClassList("hidden", !sheet || drawOrder.Count == 0);
            if (!sheet) return;
            if (!summaryOwners.SequenceEqual(drawOrder))
            {
                summaryOwners = drawOrder.ToArray();
                materialSummary.Clear();
                foreach (var owner in summaryOwners)
                {
                    var row = Box(materialSummary, "material-summary-row", "row");
                    row.userData = owner;
                    row.style.height = RowHeight;
                    row.style.minHeight = RowHeight;
                    var label = new Label { authoredText = true, pickingMode = PickingMode.Ignore };
                    row.Add(label);
                    row.tooltip = AnimationLabel("名前をクリックして編集対象を選択。空き区間をクリックしてつなぎ方を選択。",
                        "Click a name to select the avatar. Click a gap to choose a transition.");
                    timelinePlots.Add(row, () => SummaryRowState(owner));
                    row.RegisterCallback<PointerDownEvent>(e => {
                        if (e.button != 0 || importing || exporting || modal != null || !drawOrder.Contains(owner)) return;
                        ChooseMode(owner.label);
                        if (e.localPosition.x >= NameWidth)
                        {
                            int at = TimeAt(e.localPosition.x, null);
                            SetFrame(at);
                            if (MotionGap(owner, at) is { } gap) ShowGapActions(gap);
                        }
                        e.StopPropagation();
                    });
                }
                materialSummary.style.height = Math.Min(4, summaryOwners.Length) * RowHeight;
            }
            foreach (var row in materialSummary.contentContainer.Children())
            {
                var owner = (Actor)row.userData;
                var label = (Label)row[0];
                label.text = owner.label;
                label.style.width = NameWidth;
                row.MarkDirtyRepaint();
            }
        }

        void RefreshMotionStarter()
        {
            if (suggestFirstMotion == null) return;
            bool empty = !graphDockTab && !audioDockTab && modelMode && actor.avatar != null &&
                actor.materialSpans.Length == 0 && actor.modelTracks.All(t => t.LastFrame == 0);
            suggestFirstMotion.EnableInClassList("hidden", !empty || !CanSuggestMotion());
        }

        JObject SummaryRowState(Actor owner)
        {
            int last = Math.Min(MaxFrame, firstFrame + VisibleColumns - 1);
            var spans = new JArray();
            foreach (var span in OccupiedFrames(owner))
            {
                if (span.first > last) break;
                if (span.last < firstFrame) continue;
                spans.Add(Math.Max(firstFrame, span.first)); spans.Add(Math.Min(last, span.last));
            }
            return new JObject { ["kind"] = "materials", ["first"] = firstFrame, ["frame"] = frame,
                ["spacing"] = FrameWidth, ["nameWidth"] = NameWidth, ["selected"] = modelMode && owner == actor, ["spans"] = spans };
        }

        void ShowGapActions((int first, int last) gap)
        {
            var owner = actor;
            int at = frame;
            ShowDialog(AnimationLabel($"つなぎを作る　{gap.first}～{gap.last} F", $"Connect frames {gap.first}–{gap.last}"), out var body);
            void Select(Action run)
            {
                CloseDialog();
                if (actor == owner && modelMode && MotionGap(owner, at) == gap) run();
            }
            Action(body, AnimationLabel("カーブでつなぐ", "Connect with curves"), ModelBones(), () => Select(() => OpenConnectionCurve(gap)));
            Action(body, AnimationLabel("AI中割りでつなぐ", "Connect with AI inbetweening"), CanInbetween() && gap.last - gap.first >= 4,
                () => Select(() => ShowInbetween(gap.first, gap.last)));
            Action(body, AnimationLabel("モーション提案で間を埋める", "Fill gap with suggested motion"), CanSuggestMotion(),
                () => Select(() => ShowMotionSuggestion(gap.first, gap.last)));
            Action(body, AnimationLabel("歩行モーションで間を埋める", "Fill gap with walk motion"), CanGenerateWalk(),
                () => Select(() => ShowWalkGenerator(gap.first, gap.last, true)));
            Action(body, AnimationLabel("閉じる", "Close"), true, CloseDialog);
        }
    }
}
