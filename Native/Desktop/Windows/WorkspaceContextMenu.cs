using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;

namespace AvaAvaDance.Desktop;

internal sealed partial class WorkspaceView
{
    private static long nextContextRequest;
    private long contextRequest;
    private Item? contextTarget, rightPress, keyboardTarget;
    private Point contextPosition, rightOrigin, rightLocal;
    private bool rightMoved;
    private long? pressedTimeHitMap;
    private ContextMenu? popup;

    private void CancelContext()
    {
        if (contextRequest == 0) return;
        bridge.Send(new { document, window, windowId, id = contextTarget!.Id, action = "context.close", request = contextRequest });
        contextRequest = 0;
        contextTarget = null;
        var open = popup;
        popup = null;
        if (open != null) open.IsOpen = false;
    }

    private void RequestContext(Item item, Point position, Point? pressedLocal = null)
    {
        CancelContext();
        if (item.Document != document || !item.Layout.IsHitTestVisible || !item.Element.IsEnabled) return;
        CommitPendingEdits();
        contextTarget = item;
        keyboardTarget = item;
        contextPosition = position;
        contextRequest = Interlocked.Increment(ref nextContextRequest);
        var local = pressedLocal ?? stage.TranslatePoint(position, item.Layout);
        bridge.Send(new { document, window, windowId, id = item.Id, request = contextRequest, action = "context.open", timeHitMap = item.TimeHitMap,
            x = local.X, y = local.Y });
    }

    private void ApplyContext(JsonElement snapshot)
    {
        if (contextRequest == 0) return;
        if (!snapshot.TryGetProperty("contextMenu", out var model) || model.GetProperty("request").GetInt64() != contextRequest)
        {
            if (popup != null) CancelContext();
            return;
        }
        if (popup != null || contextTarget == null) return;
        long request = contextRequest;
        var target = contextTarget;
        var menu = new ContextMenu { PlacementTarget = stage, Placement = PlacementMode.RelativePoint,
            Language = Locale.Language, FlowDirection = Locale.Direction,
            HorizontalOffset = contextPosition.X, VerticalOffset = contextPosition.Y };
        AutomationProperties.SetAutomationId(menu, "WorkspaceContextMenu");
        AutomationProperties.SetName(menu, AutomationProperties.GetName(target.Element));
        void Populate(ItemsControl owner, JsonElement rows)
        {
            foreach (var row in rows.EnumerateArray())
            {
                if (Flag(row, "separator")) { owner.Items.Add(new Separator()); continue; }
                string label = Locale.Message(String(row, "label"));
                var entry = new MenuItem { Header = label.Replace("_", "__"), IsEnabled = Flag(row, "enabled", true),
                    IsChecked = Flag(row, "checked") };
                AutomationProperties.SetName(entry, label);
                owner.Items.Add(entry);
                if (row.TryGetProperty("items", out var nested)) { Populate(entry, nested); continue; }
                int command = row.GetProperty("command").GetInt32();
                entry.Click += (_, _) =>
                {
                    if (contextRequest != request || target.Document != document) return;
                    bridge.Send(new { document, window, windowId, id = target.Id, request, command, action = "context.execute" });
                    CancelContext();
                };
            }
        }
        Populate(menu, model.GetProperty("items"));
        if (target.Element is TextBox field)
        {
            menu.Items.Add(new Separator());
            foreach (var cmd in new[] { ApplicationCommands.Undo, ApplicationCommands.Redo, ApplicationCommands.Cut,
                         ApplicationCommands.Copy, ApplicationCommands.Paste, ApplicationCommands.SelectAll })
                menu.Items.Add(new MenuItem { Header = Locale.Text(cmd.Name), Command = cmd, CommandTarget = field });
        }
        popup = menu;
        menu.Closed += (_, _) => stage.Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            if (contextRequest == request) CancelContext();
        });
        menu.IsOpen = true;
    }

    private bool BeginRightPress(Item item, Point position)
    {
        if (!stage.CaptureMouse()) return false;
        rightPress = item;
        pressedTimeHitMap = item.TimeHitMap;
        rightLocal = stage.TranslatePoint(position, item.Layout);
        rightOrigin = position;
        rightMoved = false;
        return true;
    }

    private void MoveRightPress(Point position)
    {
        if (rightPress == null || rightMoved) return;
        if (Math.Abs(position.X - rightOrigin.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(position.Y - rightOrigin.Y) < SystemParameters.MinimumVerticalDragDistance) return;
        rightMoved = true;
        var item = rightPress;
        if (!item.ViewportInput) return;
        rightPress = null;
        Pointer("down", item.Element, rightOrigin, 1, startDrag: true);
        Pointer("move", item.Element, position);
    }

    private void EndRightPress(Point position)
    {
        MoveRightPress(position);
        var item = rightPress;
        if (item == null)
        {
            Pointer("up", stage, position, 1);
            return;
        }
        rightPress = null;
        stage.ReleaseMouseCapture();
        if (!rightMoved && item.TimeHitMap == pressedTimeHitMap) RequestContext(item, rightOrigin, rightLocal);
    }
}
