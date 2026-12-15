using System.ComponentModel;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using WpfKey = System.Windows.Input.Key;

namespace AvaAvaDance.Desktop;

internal sealed partial class WorkspaceView
{
    private Item? activeDialog;
    private UIElement? returnFocus;

    private static Color Composite(SolidColorBrush? brush, Color background)
    {
        if (brush == null || brush.Color.A == 0) return background;
        var color = brush.Color;
        if (color.A == 255) return color;
        byte Mix(byte front, byte back) => (byte)((front * color.A + back * (255 - color.A) + 127) / 255);
        return Color.FromRgb(Mix(color.R, background.R), Mix(color.G, background.G), Mix(color.B, background.B));
    }

    private static double Luminance(Color color)
    {
        static double Linear(byte channel)
        {
            double value = channel / 255d;
            return value <= 0.04045 ? value / 12.92 : Math.Pow((value + 0.055) / 1.055, 2.4);
        }
        return 0.2126 * Linear(color.R) + 0.7152 * Linear(color.G) + 0.0722 * Linear(color.B);
    }

    internal static SolidColorBrush Readable(SolidColorBrush foreground, Color background)
    {
        double front = Luminance(Composite(foreground, background)) + 0.05;
        double back = Luminance(background) + 0.05;
        if (Math.Max(front, back) >= 4.5 * Math.Min(front, back)) return foreground;
        return back / 0.05 > 1.05 / back ? Brushes.Black : Brushes.White;
    }

    private void SetAccessibility(Item item, JsonElement row, string id, string label, string tip)
    {
        var element = item.Element;
        string automationId = id.Length == 0 ? item.Id.ToString() : id;
        AutomationProperties.SetAutomationId(element, automationId);
        string name = Locale.Message(String(row, "accessibleName"));
        if (name.Length == 0)
        {
            name = item.Kind switch
            {
                "text" or "multiline" or "number" or "integer" or "slider" or "choice" => tip,
                "button" when tip.Length > 0 && tip != label && (label.Length <= 1 || label is "L/G" or "‹ キー" or "キー ›"
                    || !label.Any(char.IsLetterOrDigit)) => label.Any(char.IsLetterOrDigit) ? $"{label} {tip}" : tip,
                "icon" => Locale.Text(String(row, "icon")),
                "image" => Locale.Text("撮影プレビュー"),
                _ => label.Length > 0 ? label : tip
            };
        }
        if (name.Length == 0)
        {
            name = Locale.Text(id switch
            {
                "workspace" => "Workspace", "outliner" => "Outliner", "right-dock" => "操作",
                "viewport-pane" => "編集ビュー", "keyframe-editor" => "アニメーション",
                "frame-row" => "フレーム", "range-slider-bar" => "再生範囲",
                "outliner-tree" => "アウトライナー", "status-line" => "操作",
                "transport" => "フレーム操作", "menu" => "メニューバー", "shelf" => "ツールバー",
                "inspector-scroll" => "操作", "shelf-scroll" => "ツールバー",
                "viewport-splitter" => "編集ビューの高さ", "inspector-splitter" => "操作パネルの幅",
                _ when element is TextBox or ComboBox or Slider => id,
                _ => ""
            });
        }
        string keyTarget = Locale.Text(String(row, "keyTarget"));
        if (keyTarget.Length != 0) name = keyTarget + "　" + Locale.Text("キーを設定");
        string status = item.Rules switch
        {
            { Invalid: true } => Locale.Text("入力エラー"),
            { Draft: true } => Locale.Text("未登録変更"),
            { Keyed: true } => Locale.Text("登録済み"),
            { Locked: true } => Locale.Text("編集不可"),
            _ when label is "●" or "○" && item.Rules?.HasClass("outliner-disclosure") == true =>
                Locale.Text(label == "●" ? "表示" : "非表示"),
            _ => ""
        };
        if (item.Rules?.Selected == true)
            status = (Locale.Text("選択中") + " " + status).TrimEnd();
        if (row.TryGetProperty("timelinePlot", out var timeline) && timeline.TryGetProperty("frame", out var frame))
        {
            if (name.Length == 0) name = Locale.Text("タイムライン");
            status = Locale.Text("フレーム") + " " + frame;
            string track = String(timeline, "track");
            if (track.Length > 0) status += "　" + Locale.Text(track);
            if (timeline.TryGetProperty("selectedKeys", out var count))
                status += "　" + Locale.Message(count + " 個のキーを選択");
        }
        bool live = id == "status";
        bool announce = live && element.IsLoaded && AutomationProperties.GetName(element) != name;
        AutomationProperties.SetName(element, name);
        AutomationProperties.SetAcceleratorKey(element, String(row, "shortcut"));
        AutomationProperties.SetItemStatus(element, status);
        AutomationProperties.SetHelpText(element, tip != name ? tip : "");
        if (live) AutomationProperties.SetLiveSetting(element, AutomationLiveSetting.Polite);
        if (announce && AutomationPeer.ListenerExists(AutomationEvents.LiveRegionChanged))
            UIElementAutomationPeer.CreatePeerForElement(element)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
        if (item.Precision is { } precision)
        {
            AutomationProperties.SetAutomationId(precision, automationId + "-value");
            AutomationProperties.SetName(precision, name);
            AutomationProperties.SetItemStatus(precision, status);
        }
    }

    private void UpdateDialogFocus(Item? dialog, bool newDocument, bool hadMenu, UIElement? focused)
    {
        if (newDocument) returnFocus = null;
        if (activeDialog == dialog && hadMenu == (commandMenuId != 0)) return;
        if (!newDocument && activeDialog == null && !hadMenu) returnFocus = focused;
        activeDialog = dialog;
        if (commandMenuId != 0) return;
        if (dialog != null)
        {
            KeyboardNavigation.SetTabNavigation(dialog.Layout, KeyboardNavigationMode.Cycle);
            if (stage.IsLoaded && Window.GetWindow(stage)?.IsActive == true)
            {
                stage.UpdateLayout();
                if (!dialog.Layout.MoveFocus(new TraversalRequest(FocusNavigationDirection.First)))
                    dialog.Element.Focus();
            }
        }
        else
        {
            if (Window.GetWindow(stage)?.IsActive == true)
            {
                if (returnFocus is { IsVisible: true, IsEnabled: true, Focusable: true } && returnFocus.IsDescendantOf(stage))
                    returnFocus.Focus();
                else stage.Focus();
            }
            returnFocus = null;
        }
    }

    private void Navigate(object sender, KeyEventArgs e)
    {
        var target = Target(e.OriginalSource);
        if (target is { Composing: true } or { KeyCapture: true }) return;
        var modifiers = Keyboard.Modifiers;
        if (e.Key == WpfKey.F6 && modifiers is ModifierKeys.None or ModifierKeys.Shift && activeDialog == null)
        {
            var sections = items.Values.Where(i => i.Layout.IsVisible && i.Hit &&
                AutomationProperties.GetAutomationId(i.Element) is "menu" or "status-line" or "shelf" or "toolbox"
                    or "outliner" or "viewport-pane" or "keyframe-editor" or "transport" or "right-dock").ToList();
            int current = sections.FindLastIndex(i => i.Layout.IsKeyboardFocusWithin);
            int step = modifiers == ModifierKeys.Shift ? -1 : 1;
            if (current < 0 && step < 0) current = 0;
            for (int i = 0; i < sections.Count; i++)
            {
                current = (current + step + sections.Count) % sections.Count;
                if (!sections[current].Layout.MoveFocus(new TraversalRequest(FocusNavigationDirection.First))) continue;
                e.Handled = true;
                return;
            }
        }
        if (modifiers != ModifierKeys.None || e.OriginalSource is not UIElement source) return;
        if (source is WorkspaceBorder { Invoke: { } invoke } && e.Key is WpfKey.Return or WpfKey.Space)
        {
            e.Handled = true;
            if (!e.IsRepeat) invoke();
            return;
        }
        if (source is Button && target?.Rules?.Parent?.HasClass("menu") == true && e.Key == WpfKey.Down)
        {
            if (!e.IsRepeat) Action(target, "activate");
            e.Handled = true;
            return;
        }
        if (source is not (ButtonBase or WorkspaceBorder { Invoke: not null })) return;
        FocusNavigationDirection? direction = e.Key switch
        {
            WpfKey.Left => FocusNavigationDirection.Left,
            WpfKey.Right => FocusNavigationDirection.Right,
            WpfKey.Up => FocusNavigationDirection.Up,
            WpfKey.Down => FocusNavigationDirection.Down,
            _ => null
        };
        if (direction.HasValue)
        {
            source.MoveFocus(new TraversalRequest(direction.Value));
            e.Handled = true;
        }
    }

    private void SystemSettingsChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(SystemParameters.HighContrast)) return;
        applying = true;
        try
        {
            foreach (var item in items.Values)
            {
                using var snapshot = JsonDocument.Parse(item.Previous);
                Update(item, snapshot.RootElement);
                if (item.Rules != null) UpdateNativeItem(item, snapshot.RootElement);
            }
        }
        finally { applying = false; }
    }
}
