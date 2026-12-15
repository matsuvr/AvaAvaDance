using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEngine;
using AvaAvaDance.Bindings;

namespace AvaAvaDance
{
    public sealed partial class DanceApp
    {
        readonly System.Runtime.CompilerServices.ConditionalWeakTable<WorkspaceNode, Func<JObject>> plotData = new();
        readonly Dictionary<int, WorkspaceNode> desktopTargets = new();
        Vector2 desktopPointer;
        int desktopButtons;
        readonly System.Runtime.CompilerServices.ConditionalWeakTable<WorkspaceNode, Action> desktopDraftGestures = new();

        internal int NextDesktopWindowId() => ++nextMcpId;

        long mainMeasuredLayout = -1;

        void ApplyDesktopGeometry(JObject message)
        {
            if (desktopDelivery == null || !desktopDelivery.AcceptMeasurement((long?)message["layout"],
                (long?)message["document"], documentGeneration) || message["rows"] is not JArray rows) return;
            string windowName = (string)message["window"];
            var window = DesktopPanels().FirstOrDefault(entry => entry.name == windowName).panel;
            var root = windowName == "main" ? MenuRoot : window?.Root;
            if (root == null || window != null && !DesktopDelivery.AcceptWindow((int?)message["windowId"], McpId(root))) return;
            float width = (float?)message["width"] ?? 0, height = (float?)message["height"] ?? 0;
            if (Math.Abs(width - (window == null ? desktopWidth : window.DesktopWidth)) > 1 ||
                Math.Abs(height - (window == null ? desktopHeight : window.DesktopHeight)) > 1) return;
            if (window == null) mainMeasuredLayout = desktopDelivery.Layout;
            foreach (var row in rows.OfType<JArray>())
            {
                if (row.Count < 5 || !desktopTargets.TryGetValue((int)row[0], out var element) || element.panel != root.panel) continue;
                var bounds = new Rect((float)row[1], (float)row[2], (float)row[3], (float)row[4]);
                if (!float.IsFinite(bounds.x + bounds.y + bounds.width + bounds.height) || bounds.width < 0 || bounds.height < 0) continue;
                element.SetBounds(bounds);
                if (row.Count >= 7 && element is ScrollView scroll) scroll.ReportScroll(new Vector2((float)row[5], (float)row[6]));
            }
        }

        WorkspaceNode DesktopActiveRoot(WorkspaceNode root)
        {
            var overlay = root.Q(className: CommandMenuBuilder.PopupClass);
            if (overlay != null) return overlay;
            foreach (var candidate in new[] { modal, importDialog, menuLayer })
                if (candidate != null && root.Contains(candidate)) return candidate;
            return root;
        }

        static Rect DesktopIntersect(Rect a, Rect b) =>
            Rect.MinMaxRect(Mathf.Max(a.xMin, b.xMin), Mathf.Max(a.yMin, b.yMin),
                Mathf.Min(a.xMax, b.xMax), Mathf.Min(a.yMax, b.yMax));

        static JArray DesktopRect(Rect r) => new JArray(r.x, r.y, r.width, r.height);

        JObject NativeDesktopSnapshot(float width, float height)
        {
            var root = MenuRoot.panel.visualTree;
            var active = DesktopActiveRoot(root);
            var nodes = new JArray();
            desktopTargets.Clear();
            UpdateTimeSelectionMap();
            AppendDesktopElement(root, 0, active, false, nodes);
            var windows = new JArray();
            AppendDesktopForms(windows, active == root);
            foreach (var (name, window) in DesktopPanels())
            {
                if (window?.Root?.panel == null) continue;
                var panelRoot = window.Root.panel.visualTree;
                var panelNodes = new JArray();
                var inputRoot = active == root ? DesktopActiveRoot(panelRoot) : active;
                AppendDesktopElement(panelRoot, 0, inputRoot, false, panelNodes);
                var panelState = new JObject {
                    ["name"] = name, ["id"] = McpId(window.Root), ["title"] = window.DesktopTitle, ["top"] = false,
                    ["language"] = workspaceLanguage,
                    ["width"] = window.DesktopWidth, ["height"] = window.DesktopHeight, ["layout"] = desktopDelivery.Layout, ["nodes"] = panelNodes
                };
                AppendCommandMenu(panelState, panelRoot, inputRoot);
                AppendDesktopContext(panelState, McpId(window.Root));
                windows.Add(panelState);
            }
            if (previewWindowId != 0)
            {
                var size = previewWindowSize;
                var bounds = DesktopRect(new Rect(0, 0, size.x, size.y));
                var preview = new JObject {
                    ["name"] = "preview", ["id"] = previewWindowId, ["title"] = "AvaAvaDance プレビュー", ["language"] = workspaceLanguage,
                    ["width"] = size.x, ["height"] = size.y, ["top"] = previewTop,
                    ["nodes"] = new JArray(new JObject {
                        ["id"] = previewWindowId, ["kind"] = "viewport", ["bounds"] = bounds, ["clip"] = bounds, ["accessibleName"] = "撮影プレビュー",
                        ["enabled"] = active == root, ["hit"] = active == root, ["background"] = "#FF24272B", ["color"] = "#FFFFFFFF"
                    })
                };
                AppendDesktopContext(preview, previewWindowId);
                windows.Add(preview);
            }
            var viewBounds = viewport.worldBound;
            var snapshot = new JObject {
                ["title"] = DesktopDocumentTitle(), ["untitled"] = projectPath == null, ["language"] = workspaceLanguage,
                ["width"] = width, ["height"] = height,
                ["viewport"] = DesktopRect(float.IsFinite(viewBounds.x + viewBounds.y + viewBounds.width + viewBounds.height) ? viewBounds : Rect.zero),
                ["viewportId"] = McpId(viewport), ["fullscreen"] = fullPreview, ["nodes"] = nodes, ["windows"] = windows
            };
            AppendCommandMenu(snapshot, root, active);
            AppendDesktopContext(snapshot, 0);
            return snapshot;
        }

        void AppendDesktopElement(WorkspaceNode element, int parent, WorkspaceNode active, bool wheel, JArray nodes)
        {
            if (element.style.display == DisplayStyle.None || element.ClassListContains("hidden") ||
                element is BindingMenu || element == menuLayer) return;
            int id = McpId(element);
            bool acceptsInput = element == active || active.Contains(element);
            wheel |= element.HasCallback<WheelEvent>();
            var kind = DesktopKind(element);
            var style = new JObject();
            foreach (var declaration in element.style.CssValues)
                style[declaration.Key] = declaration.Value;
            var node = new JObject {
                ["id"] = id, ["parent"] = parent, ["type"] = element.AutomationType, ["kind"] = kind,
                ["name"] = element.name ?? "", ["classes"] = new JArray(element.GetClasses()),
                ["style"] = style,
                ["enabled"] = element.enabledInHierarchy, ["active"] = acceptsInput,
                ["focusable"] = element.focusable, ["hit"] = element.pickingMode == PickingMode.Position, ["wheel"] = wheel,
                ["text"] = element switch {
                    Foldout foldout => foldout.text, Toggle toggle => string.IsNullOrEmpty(toggle.label) ? toggle.text : toggle.label,
                    RadioButton radio => string.IsNullOrEmpty(radio.label) ? radio.text : radio.label,
                    TextElement text => text.text, _ => ""
                },
                ["tip"] = element.tooltip ?? ""
            };
            if (element.authoredText) node["authoredText"] = true;
            if (acceptsInput && element.enabledInHierarchy && AcceptsMotionDrop(element)) node["fileDrop"] = true;
            if (!element.enabledInHierarchy && acceptsInput && !string.IsNullOrEmpty(element.tooltip)) node["disabledTip"] = true;
            AppendControlState(element, node);
            desktopTargets[id] = element;
            if (acceptsInput && element.enabledInHierarchy && TimeHitMapVersion(element, Vector2.zero) is long map) node["timeHitMap"] = map;
            nodes.Add(node);
            foreach (var child in element.Children()) AppendDesktopElement(child, id, active, wheel, nodes);
        }

        string DesktopKind(WorkspaceNode e)
        {
            if (e == viewport) return "viewport";
            if (plotData.TryGetValue(e, out _)) return "plot";
            if (timelinePlots.TryGetValue(e, out _)) return "canvas";
            return e switch {
                RibbonGlyph => "icon", MoviePreviewImage => "image", ScrollView => "scroll", Foldout => "foldout", MinMaxSlider => "range", RadioButtonGroup => "radioGroup",
                Button => "button", Toggle => "toggle", RadioButton => "toggle", DropdownField => "choice",
                Slider => "slider", SliderInt => "slider", IntegerField => "integer", FloatField => "number",
                TextField field => field.multiline ? "multiline" : "text", TextElement => "label", _ => "panel"
            };
        }

        void AppendControlState(WorkspaceNode e, JObject node)
        {
            if (plotData.TryGetValue(e, out var readPlot)) node["plot"] = readPlot();
            if (e is RibbonGlyph glyph) node["icon"] = glyph.Key;
            if (e is MoviePreviewImage image) node["png"] = image.Png;
            object value = ControlValue(e);
            string fieldLabel = e switch {
                FloatField n => n.label, IntegerField i => i.label, TextField s => s.label,
                DropdownField d => d.label, Slider s => s.label, SliderInt i => i.label, _ => null
            };
            if (!string.IsNullOrEmpty(fieldLabel)) node["fieldLabel"] = node["accessibleName"] = fieldLabel;
            if (e == viewport) node["accessibleName"] = "編集ビュー";
            if (e == modal) node["accessibleName"] = e.Q<Label>("dialog-title")?.text;
            if (e == importDialog || e is RadioButtonGroup) node["accessibleName"] = "読み込むアバターを選択";
            if (e is Button && e.Children().FirstOrDefault() is RibbonGlyph icon) node["accessibleName"] = icon.Key;
            if (e == timeline || e.name == "floating-timeline") node["accessibleName"] = "タイムライン";
            if (e == waveform || e.name == "floating-wave") node["accessibleName"] = "オーディオ";
            if (e.ClassListContains("attribute-key"))
                node["keyTarget"] = e.parent[0] is FloatField attribute ? attribute.label : "画角";
            if (e == transportPlayButton) node["shortcut"] = ActiveShortcut(McpCommandId(Command.PlayStop), mainKeyArea);
            if (e == undoButton) node["shortcut"] = ActiveShortcut(McpCommandId(Command.UndoKeys), mainKeyArea);
            if (e == redoButton) node["shortcut"] = ActiveShortcut(McpCommandId(Command.RedoKeys), mainKeyArea);
            if (e is ILabeledBinding labeled && labeled.LabelWidth is float labelWidth) node["labelWidth"] = labelWidth;
            if (e is ScrollView scroll)
            {
                node["scrollMode"] = scroll.Mode.ToString();
                node["scrollRevision"] = scroll.ScrollRevision;
                node["scrollX"] = scroll.scrollOffset.x;
                node["scrollY"] = scroll.scrollOffset.y;
                if (scroll.RevealTarget != null) node["reveal"] = McpId(scroll.RevealTarget);
            }
            if (e is Foldout foldout) node["value"] = foldout.value;
            if (e is MinMaxSlider range)
            {
                node["min"] = range.lowLimit; node["max"] = range.highLimit;
                node["value"] = new JArray(range.value.x, range.value.y);
            }
            if (e is RadioButtonGroup radios) node["choices"] = new JArray(radios.choices);
            if (value != null) node["value"] = JToken.FromObject(value);
            if (e is DropdownField choice)
            {
                node["choices"] = new JArray(choice.choices);
                if (choice.authoredChoiceStart >= 0) node["authoredChoiceStart"] = choice.authoredChoiceStart;
                if (choice.formatListItemCallback != null)
                    node["choiceLabels"] = new JArray(choice.choices.Select(choice.formatListItemCallback));
                if (choice.formatSelectedValueCallback != null)
                    node["selectedLabel"] = choice.formatSelectedValueCallback(choice.value);
            }
            if (e == captureShortcut) node["keyCapture"] = true;
            if (e == viewport || viewport.Contains(e)) node["viewportInput"] = true;
            if ((e is FloatField || e is IntegerField) && ContextAvailable && CanEditChannels && HasSceneFieldContext(e))
                node["channelMenu"] = true;
            if (e is Slider slider)
            {
                node["min"] = slider.lowValue; node["max"] = slider.highValue;
                node["showInputField"] = slider.showInputField;
                node["vertical"] = slider.direction == SliderDirection.Vertical;
            }
            if (e is SliderInt ints)
            {
                node["min"] = ints.lowValue; node["max"] = ints.highValue; node["integer"] = true;
                node["showInputField"] = ints.showInputField;
                node["vertical"] = ints.direction == SliderDirection.Vertical;
            }
            if (e is TextField str) { node["delayed"] = str.isDelayed; node["readOnly"] = str.isReadOnly; node["maxLength"] = Math.Max(0, str.maxLength); }
            if (e is IntegerField integer) { node["delayed"] = integer.isDelayed; node["readOnly"] = integer.isReadOnly; }
            if (e is FloatField number) { node["delayed"] = number.isDelayed; node["readOnly"] = number.isReadOnly;
                if (!string.IsNullOrEmpty(number.formatString)) node["format"] = number.formatString; }
            if (timelinePlots.TryGetValue(e, out var plot)) node["timelinePlot"] = plot();
        }

        void AppendCommandMenu(JObject state, WorkspaceNode root, WorkspaceNode active)
        {
            if (active == null || active == root || active.panel != root.panel) return;
            WorkspaceNode anchor;
            JArray items;
            if (active is BindingMenu popup)
            {
                anchor = popup.Anchor;
                items = new JArray(popup.Children().OfType<BindingMenuEntry>().Select(entry => entry.Separator
                    ? new JObject { ["separator"] = true }
                    : new JObject { ["label"] = entry.text, ["name"] = entry.name, ["command"] = McpId(entry),
                        ["enabled"] = entry.enabledInHierarchy, ["checked"] = entry.Checked }));
            }
            else if (active == menuLayer && menuGroup != null)
            {
                anchor = menuButtons[menuGroup.Id];
                items = new JArray(menuGroup.Children.Select(CommandMenuEntry));
            }
            else return;
            if (anchor == null || anchor.panel != root.panel) return;
            state["commandMenu"] = new JObject { ["id"] = McpId(active), ["anchor"] = McpId(anchor), ["items"] = items };
        }

        JObject CommandMenuEntry(MmdMenu.Entry entry)
        {
            if (entry.Id == Command.Separator) return new JObject { ["separator"] = true };
            var row = new JObject { ["label"] = entry.Label(englishMenus), ["name"] = entry.Id.ToString() };
            char access = entry.Access(englishMenus);
            if (access != '\0') row["access"] = access.ToString();
            if (entry.Children.Length != 0)
            {
                row["items"] = new JArray(entry.Children.Select(CommandMenuEntry));
                if (submenu == entry) row["expanded"] = true;
            }
            else
            {
                row["command"] = (int)entry.Id;
                row["enabled"] = Available(entry.Id);
                row["checkable"] = commands.TryGetValue(entry.Id, out var binding) && binding.Checked != null;
                row["checked"] = binding?.Checked?.Invoke() == true;
                row["shortcut"] = ActiveShortcut(McpCommandId(entry.Id), mainKeyArea);
                row["tip"] = Available(entry.Id) ? MenuKeyHint(entry) : CommandRequirement(entry.Id);
            }
            return row;
        }

        void DispatchCommandMenu(WorkspaceNode root, int id, JObject args)
        {
            var active = DesktopActiveRoot(root);
            if (active == root || McpId(active) != id || (root != MenuRoot && DesktopActiveRoot(MenuRoot) != MenuRoot)) return;
            bool execute = (string)args["action"] == "command.execute";
            int command = (int?)args["command"] ?? -1;
            if (active is BindingMenu popup)
            {
                var entry = popup.Children().OfType<BindingMenuEntry>().FirstOrDefault(e => McpId(e) == command);
                if (execute && entry != null && entry.enabledInHierarchy && !entry.Separator)
                    McpSend(entry, new NavigationSubmitEvent());
                else popup.Close();
            }
            else if (active == menuLayer && menuGroup != null)
            {
                bool valid = execute && MenuDescendants(menuGroup).Any(e => (int)e.Id == command && e.Children.Length == 0);
                CloseMenu();
                if (valid) Execute((Command)command);
            }
        }

        IEnumerable<(string name, FloatingPanel panel)> DesktopPanels()
        {
            yield return ("timeline", floatingTime);
            yield return ("audio", floatingWave);
            yield return ("operations", operations);
        }

        void DesktopWindowAction(string name, int id, FloatingPanel window, JObject args)
        {
            bool preview = name == "preview";
            int current = preview ? previewWindowId : window?.Root == null ? 0 : McpId(window.Root);
            if (!DesktopDelivery.AcceptWindow(id, current)) return;
            if ((string)args["action"] == "window.close")
            {
                if (preview) previewWindowId=0; else window.CloseDesktop();
                return;
            }
            int width = Mathf.Clamp(Mathf.RoundToInt((float)args["width"]), 1, 8192);
            int height = Mathf.Clamp(Mathf.RoundToInt((float)args["height"]), 1, 8192);
            if (preview) previewWindowSize = new Vector2Int(width, height);
            else if (width != window.DesktopWidth || height != window.DesktopHeight)
            {
                desktopDelivery.Resize();
                window.ResizeDesktop(width, height);
            }
        }

        void NativeDesktopAction(JObject args)
        {
            if (HandleDesktopFormAction(args)) return;
            var main = MenuRoot.panel.visualTree;
            var name = (string)args["window"];
            var floating = string.IsNullOrEmpty(name) || name == "main" ? null : DesktopPanels().FirstOrDefault(entry => entry.name == name).panel;
            int id = (int)args["id"];
            string action = (string)args["action"];
            if (action == "window.close" || action == "window.resize")
            {
                DesktopWindowAction(name, id, floating, args);
                return;
            }
            if (name == "preview")
            {
                if (DesktopDelivery.AcceptWindow((int?)args["windowId"], previewWindowId))
                    PreviewContextAction(args, action);
                return;
            }
            if (!string.IsNullOrEmpty(name) && name != "main" &&
                (floating?.Root?.panel == null || !DesktopDelivery.AcceptWindow((int?)args["windowId"], McpId(floating.Root)))) return;
            var root = floating?.Root?.panel?.visualTree ?? main;
            if (action == "command.close" || action == "command.execute")
            {
                DispatchCommandMenu(root, id, args);
                return;
            }
            if (action == "context.close")
            {
                ApplyDesktopContext(args, false);
                return;
            }
            if (action == "blur")
            {
                if (desktopMenu?.windowId == (int?)args["windowId"]) desktopMenu = null;
                if (root.panel.GetCapturingElement(PointerId.mousePointerId) is WorkspaceNode captured)
                    captured.ReleasePointer(PointerId.mousePointerId);
                desktopButtons = 0;
                ReleaseWorkspaceInput(false);
                return;
            }
            var active = DesktopActiveRoot(root);
            if (root != main && DesktopActiveRoot(main) != main)
                return;
            var kind = (string)args["kind"];
            bool key = action == "input" && (kind == "keyDown" || kind == "keyUp");
            WorkspaceNode e;
            if ((action == "drop" || action == "package.drop") && args["paths"] is JArray { Count: > 1 })
            {
                status.text = AnimationLabel("ファイルは1件ずつドロップしてください。", "Drop one file at a time.");
                return;
            }
            if (action == "package.drop" && name == "main" && root == main && active == main && id == 0)
            {
                string path = (string)args["path"];
                if (!exporting && !physicsBaking && importDialog == null && System.IO.Path.IsPathRooted(path) &&
                    string.Equals(System.IO.Path.GetExtension(path), ".unitypackage", StringComparison.OrdinalIgnoreCase))
                    ImportPickedPackage(path, windowDrop: true);
                return;
            }
            if (key && (id == 0 || active != root))
            {
                e = root.focusController?.focusedElement as WorkspaceNode;
                if (e == null || !active.Contains(e) && active != e)
                    e = active == root && root == main ? MenuRoot.Q("workspace") : active;
            }
            else
            {
                if (!desktopTargets.TryGetValue(id, out e)) return;
                if (e.panel != root.panel || !e.enabledInHierarchy || active != e && !active.Contains(e))
                    return;
                for (var item = e; item != null; item = item.parent)
                    if (item.Hidden || item != e && item is Foldout { value: false })
                        return;
            }
            if (action == "context.open" || action == "context.execute")
            {
                if (active != root) return;
                if (action == "context.execute")
                {
                    if (desktopMenu?.element == e) ApplyDesktopContext(args, true);
                }
                else if (AcceptTimeHitMap(e, Vector2.zero, (long?)args["timeHitMap"]))
                    OpenDesktopContext(e, new Vector2((float)args["x"], (float)args["y"]),
                    (int)args["windowId"], (long)args["request"]);
                return;
            }
            if (action == "begin" || action == "end")
            {
                if (action == "begin" && desktopDraftGestures.TryGetValue(e, out var begin)) begin();
                if (action == "end" && draftSlider == e) FinishDraftSlider();
                return;
            }
            if (action == "unfocus")
            {
                var focused = root.focusController?.focusedElement as WorkspaceNode;
                if (focused != null && (focused == e || e.Contains(focused))) focused.Blur();
                return;
            }
            if (action == "drop")
            {
                if (!AcceptsMotionDrop(e) || importing || shaderInstalling || exporting || physicsBaking || importDialog != null || active != root) return;
                var point = new Vector2((float?)args["x"] ?? 0, (float?)args["y"] ?? 0);
                int dropFrame = e == viewport || point.x < NameWidth ? frame : TimeAt(point.x, e == floatingTime?.Board ? floatingTime : null);
                string path = args["paths"]?.Values<string>().FirstOrDefault();
                if (string.IsNullOrEmpty(path) || !System.IO.Path.IsPathRooted(path)) return;
                if (UnsupportedMmdFile(path))
                {
                    status.text = UnsupportedMmdMessage;
                    return;
                }
                Actor dropOwner = e.userData as Actor;
                if (e == viewport && args["x"] != null && IsMotionMaterialPath(path))
                    PickSceneTrack(point, out dropOwner, out _, includeRig: false);
                if (path.EndsWith(".unitypackage", StringComparison.OrdinalIgnoreCase))
                    ImportPickedPackage(path, e, windowDrop: true, drop: (dropOwner, dropFrame));
                else if (e == viewport && IsSceneModelPath(path))
                    DropSceneModel(path, dropOwner);
                else if (IsMotionMaterialPath(path))
                    OpenMotionMaterial(path, null, (dropOwner, dropFrame));
                else if (e != viewport)
                    status.text = AnimationLabel("ここにはモーションまたはポーズをドロップしてください。モデルや小物はビューポートで読み込めます。",
                        "Drop a motion or pose here. Drop avatars and props on the viewport.");
                else if (path.EndsWith(".x", StringComparison.OrdinalIgnoreCase))
                {
                    StopPlayback();
                    try { ImportAccessoryFile(path); }
                    catch (Exception error) { ReportActionError("読込中止: ", error); }
                }
                else if (FindModelEffect(path) != null || Import.GltfAvatar.Supports(path) || IsController(path))
                    ImportPickedPackage(path);
                else status.text = AnimationLabel("このファイルはビューポートに読み込めません。", "This file cannot be opened in the viewport.");
                return;
            }
            if (action == "input")
            {
                if (!key)
                {
                    args["button"] ??= 0; args["clicks"] ??= 1;
                    args["dx"] ??= 0; args["dy"] ??= 0;
                    int button = (int)args["button"];
                    if (button >= 0 && button < 3)
                    {
                        if (kind == "down") desktopButtons |= 1 << button;
                        if (kind == "up") desktopButtons &= ~(1 << button);
                    }
                    desktopPointer = e.LocalToWorld(new Vector2((float)args["x"], (float)args["y"]));
                }
                if (floating != null)
                {
                    floating.DispatchMcp(() => McpInput(e, args, active));
                    if (kind == "keyUp" && Enum.TryParse<KeyCode>((string)args["key"], true, out var released))
                    {
                        pressedKeys.Remove(released); suppressedKeys.Remove(released);
                        if (transformKey != KeyCode.None && transformKey == released) FinishHeldTransform();
                    }
                }
                else McpInput(e, args, active);
                return;
            }
            if (action == "set" && (e is IntegerField i && i.isReadOnly || e is FloatField f && f.isReadOnly))
                throw new InvalidOperationException("The desktop field is read only.");
            if (action == "set" && e is SliderInt && args["value"]?.Type == JTokenType.Float)
                args["value"] = Mathf.RoundToInt((float)args["value"]);
            if (action == "activate" || action == "set")
                mainKeyArea = KeyArea(e) ?? "全体";
            if (action == "focus" && e is FloatField) SelectChannel(ContextChannel(e));
            ApplyControl(e, args);
        }
    }
}
