using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace AvaAvaDance.Bindings
{
    internal class TextElement : WorkspaceNode
    {
        public string text = "";
    }
    internal sealed class Label : TextElement { public Label(string text = "") => this.text = text; }
    internal class Button : TextElement
    {
        public event Action clicked;
        bool pressed;
        public Button(Action action = null) { clicked = action; focusable = true; }
        protected override void DefaultAction(EventBase input)
        {
            if (input is NavigationSubmitEvent)
            {
                SendEvent(new ClickEvent { clickCount = 1 });
                clicked?.Invoke();
            }
            if (input is PointerDownEvent down && down.button == 0) { pressed = true; Focus(); }
            if (input is PointerUpEvent up && up.button == 0 && pressed)
            {
                pressed = false;
                SendEvent(new ClickEvent { position = up.position, modifiers = up.modifiers, clickCount = up.clickCount });
                clicked?.Invoke();
            }
        }
    }
    internal interface ILabeledBinding { float? LabelWidth { get; set; } }
    internal abstract class BaseField<T> : WorkspaceNode, ILabeledBinding
    {
        T current;
        public float? LabelWidth { get; set; }
        public string label;
        protected BaseField(string label = null)
        {
            this.label = label;
            focusable = true;
        }
        protected virtual T Validate(T input) => input;
        public T value
        {
            get => current;
            set
            {
                T updated = Validate(value);
                if (EqualityComparer<T>.Default.Equals(current, updated)) return;
                var previous = current;
                current = updated;
                SendEvent(new ChangeEvent<T> { previousValue = previous, newValue = updated });
            }
        }
        public void SetValueWithoutNotify(T value) => current = Validate(value);
        public void RegisterValueChangedCallback(Action<ChangeEvent<T>> callback) => RegisterCallback(callback);
    }
    internal sealed class TextField : BaseField<string>
    {
        public bool isDelayed, isReadOnly, multiline;
        public int maxLength = -1;
        public TextField(string label = null) : base(label) => SetValueWithoutNotify("");
        protected override string Validate(string input) => maxLength >= 0 && input?.Length > maxLength ? input.Substring(0,maxLength) : input ?? "";
    }
    internal sealed class IntegerField : BaseField<int>
    {
        public bool isDelayed, isReadOnly;
        public IntegerField(string label = null) : base(label) { }
    }
    internal sealed class FloatField : BaseField<float>
    {
        public string formatString;
        public bool isDelayed, isReadOnly;
        public FloatField(string label = null) : base(label) { }
    }
    internal sealed class Toggle : BaseField<bool>
    {
        public string text;
        public Toggle(string label = null) : base(label) { }
    }
    internal sealed class Foldout : BaseField<bool> { public string text; }
    internal sealed class RadioButton : BaseField<bool> { public string text; }
    internal sealed class RadioButtonGroup : BaseField<int>
    {
        public List<string> choices;
        public RadioButtonGroup(string label, IEnumerable<string> items) : base(label)
        { choices = items.ToList(); SetValueWithoutNotify(-1); }
    }
    internal sealed class DropdownField : BaseField<string>
    {
        public List<string> choices = new();
        public int authoredChoiceStart = -1;
        public Func<string,string> formatListItemCallback, formatSelectedValueCallback;
        public int index
        {
            get => choices.IndexOf(value);
            set => this.value = value >= 0 && value < choices.Count ? choices[value] : null;
        }
        public DropdownField() { }
        public DropdownField(List<string> choices, int index) : this(null, choices, index) { }
        public DropdownField(string label, List<string> choices, int index,
            Func<string,string> selected = null, Func<string,string> item = null) : base(label)
        {
            this.choices = choices;
            formatSelectedValueCallback = selected; formatListItemCallback = item;
            SetValueWithoutNotify(index >= 0 && index < choices.Count ? choices[index] : null);
        }
    }
    internal enum SliderDirection { Horizontal, Vertical }
    internal sealed class Slider : BaseField<float>
    {
        public float lowValue, highValue;
        public bool showInputField;
        public SliderDirection direction;
        public Slider(float low, float high) : this(null, low, high) { }
        public Slider(string label, float low, float high) : base(label)
        { lowValue = low; highValue = high; SetValueWithoutNotify(low); }
        protected override float Validate(float input) => Mathf.Clamp(input, lowValue, highValue);
    }
    internal sealed class SliderInt : BaseField<int>
    {
        public int lowValue, highValue;
        public bool showInputField;
        public SliderDirection direction;
        public SliderInt(int low, int high) : this(null, low, high) { }
        public SliderInt(string label, int low, int high) : base(label)
        { lowValue = low; highValue = high; SetValueWithoutNotify(low); }
        protected override int Validate(int input) => Mathf.Clamp(input, lowValue, highValue);
    }
    internal sealed class MinMaxSlider : BaseField<Vector2>
    {
        public float lowLimit, highLimit;
        public MinMaxSlider(float min, float max, float low, float high)
        { lowLimit = low; highLimit = high; SetValueWithoutNotify(new Vector2(min,max)); }
        protected override Vector2 Validate(Vector2 input)
        {
            float min = Mathf.Clamp(input.x, lowLimit, highLimit);
            return new Vector2(min, Mathf.Clamp(input.y, min, highLimit));
        }
    }

    internal enum ScrollViewMode { Vertical, Horizontal, VerticalAndHorizontal }
    internal sealed class ScrollView : WorkspaceNode
    {
        public ScrollViewMode Mode { get; }
        public WorkspaceNode contentViewport { get; } = new();
        public WorkspaceNode contentContainer { get; } = new();
        public long ScrollRevision { get; private set; }
        public WorkspaceNode RevealTarget { get; private set; }
        Vector2 offset;
        public Vector2 scrollOffset
        {
            get => offset;
            set { offset = value; RevealTarget = null; ScrollRevision++; }
        }
        public ScrollView(ScrollViewMode mode = ScrollViewMode.Vertical)
        {
            Mode = mode;
            contentViewport.AddToClassList("scroll-viewport");
            contentContainer.AddToClassList("scroll-content");
            base.Add(contentViewport);
            contentViewport.Add(contentContainer);
        }
        public override void Add(WorkspaceNode child) => contentContainer.Add(child);
        public override void Clear() => contentContainer.Clear();
        public void ScrollTo(WorkspaceNode child)
        {
            if (!contentContainer.Contains(child)) return;
            RevealTarget = child; ScrollRevision++;
        }
        public void ReportScroll(Vector2 position) => offset = position;
    }
    internal sealed class BindingMenuEntry : Button
    {
        public bool Checked, Separator;
    }
    internal sealed class BindingMenu : WorkspaceNode
    {
        public WorkspaceNode Anchor { get; }
        public BindingMenu(WorkspaceNode anchor) => Anchor = anchor;
        public void Close() => RemoveFromHierarchy();
    }
    internal sealed class CommandMenuBuilder
    {
        public const string PopupClass = "command-popup", LabelClass = "command-label";
        readonly List<(string title, bool selected, bool separator, Action invoke)> entries = new();
        public void AddItem(string title, bool selected, Action action) => entries.Add((title, selected, false, action));
        public void AddSeparator(string _) => entries.Add(("", false, true, null));
        public void AddDisabledItem(string title, bool selected) => entries.Add((title, selected, false, null));
        public void DropDown(Rect anchorBounds, WorkspaceNode anchor, bool anchored)
        {
            var root = anchor.panel?.visualTree;
            if (root == null) return;
            root.Q<BindingMenu>()?.Close();
            var menu = new BindingMenu(anchor);
            menu.AddToClassList(PopupClass);
            root.Add(menu);
            foreach (var entry in entries)
            {
                var button = new BindingMenuEntry { text = entry.title, Checked = entry.selected, Separator = entry.separator };
                var label = new Label(entry.title);
                label.AddToClassList(LabelClass);
                button.Add(label);
                button.SetEnabled(entry.invoke != null);
                button.clicked += () => { menu.Close(); entry.invoke?.Invoke(); };
                menu.Add(button);
            }
            menu.RegisterCallback<NavigationCancelEvent>(_ => menu.Close());
            menu.RegisterCallback<NavigationSubmitEvent>(e => {
                if (e.target is Label && e.target.parent is Button item && item.enabledInHierarchy)
                    item.SendEvent(new NavigationSubmitEvent());
            });
        }
    }
}
