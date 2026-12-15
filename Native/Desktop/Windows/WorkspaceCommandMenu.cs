using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;

namespace AvaAvaDance.Desktop;

internal sealed partial class WorkspaceView
{
    private ContextMenu? commandMenu;
    private int commandMenuId;
    private long commandDocument;

    private void ApplyCommandMenu(JsonElement snapshot, bool languageChanged)
    {
        bool visible = snapshot.TryGetProperty("commandMenu", out var model);
        int id = visible ? model.GetProperty("id").GetInt32() : 0;
        if (id == commandMenuId && commandDocument == document && !languageChanged) return;
        var previous = commandMenu;
        commandMenu = null;
        commandMenuId = id;
        commandDocument = document;
        if (previous != null) previous.IsOpen = false;
        if (!visible || !items.TryGetValue(model.GetProperty("anchor").GetInt32(), out var anchor)) return;

        long generation = document;
        var menu = new ContextMenu { PlacementTarget = anchor.Layout, Placement = PlacementMode.Bottom,
            Language = Locale.Language, FlowDirection = Locale.Direction };
        AutomationProperties.SetAutomationId(menu, "WorkspaceCommandMenu");
        AutomationProperties.SetName(menu, AutomationProperties.GetName(anchor.Element));
        MenuItem? expanded = null;
        void Populate(ItemsControl parent, JsonElement rows)
        {
            foreach (var row in rows.EnumerateArray())
            {
                if (Flag(row, "separator")) { parent.Items.Add(new Separator()); continue; }
                string label = Locale.Message(String(row, "label"));
                string header = label.Replace("_", "__");
                string access = String(row, "access");
                if (access.Length == 1)
                {
                    int at = header.LastIndexOf("(" + access + ")", StringComparison.OrdinalIgnoreCase);
                    at = at >= 0 ? at + 1 : header.IndexOf(access, StringComparison.OrdinalIgnoreCase);
                    if (at >= 0) header = header.Insert(at, "_");
                }
                var entry = new MenuItem { Header = header, IsEnabled = Flag(row, "enabled", true),
                    IsCheckable = Flag(row, "checkable"), IsChecked = Flag(row, "checked"), InputGestureText = String(row, "shortcut") };
                AutomationProperties.SetName(entry, label);
                AutomationProperties.SetAcceleratorKey(entry, entry.InputGestureText);
                AutomationProperties.SetAccessKey(entry, access);
                AutomationProperties.SetAutomationId(entry, String(row, "name"));
                var tip = Locale.Message(String(row, "tip"));
                if (tip.Length > 0)
                {
                    AutomationProperties.SetHelpText(entry, tip);
                    entry.ToolTip = tip;
                    ToolTipService.SetShowOnDisabled(entry, true);
                }
                parent.Items.Add(entry);
                if (row.TryGetProperty("items", out var children))
                {
                    Populate(entry, children);
                    if (Flag(row, "expanded")) expanded = entry;
                }
                else
                {
                    int command = row.GetProperty("command").GetInt32();
                    entry.Click += (_, e) =>
                    {
                        if (!ReferenceEquals(commandMenu, menu) || document != generation) return;
                        bridge.Send(new { document, window, windowId, id, command, action = "command.execute" });
                        e.Handled = true;
                    };
                }
            }
        }
        Populate(menu, model.GetProperty("items"));
        commandMenu = menu;
        menu.Closed += (_, _) => stage.Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            if (!ReferenceEquals(commandMenu, menu) || document != generation) return;
            bridge.Send(new { document, window, windowId, id, action = "command.close" });
            commandMenu = null;
        });
        menu.IsOpen = true;
        if (expanded != null) expanded.IsSubmenuOpen = true;
    }
}
