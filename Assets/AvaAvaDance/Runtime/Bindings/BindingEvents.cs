using System;
using UnityEngine;

namespace AvaAvaDance.Bindings
{
    internal enum TrickleDown { NoTrickleDown, TrickleDown }
    internal enum PickingMode { Position, Ignore }
    internal static class PointerId { public const int mousePointerId = 0; }
    [Flags] internal enum InputModifiers { None = 0, Shift = 1, Control = 2, Alt = 4 }

    // Positions are window-local DIPs. Each binding reads the position relative
    // to its most recent host measurement while an event propagates.
    internal class EventBase
    {
        public WorkspaceNode target, currentTarget;
        internal bool stopped, immediate, prevented;
        internal virtual bool Bubbles => true;
        public void StopPropagation() => stopped = true;
        public void StopImmediatePropagation() { stopped = immediate = true; }
        public void PreventDefault() => prevented = true;
    }
    internal class BindingInput : EventBase
    {
        public InputModifiers modifiers;
        public bool altKey => (modifiers & InputModifiers.Alt) != 0;
        public bool shiftKey => (modifiers & InputModifiers.Shift) != 0;
        public bool ctrlKey => (modifiers & InputModifiers.Control) != 0;
    }
    internal class KeyInput : BindingInput
    {
        public KeyCode keyCode;
        public char character;
    }
    internal class PointerInput : BindingInput
    {
        public int button, clickCount;
        public int pointerId => PointerId.mousePointerId;
        public Vector2 position, delta;
        public Vector2 localPosition => currentTarget?.WorldToLocal(position) ?? position;
        public Vector2 localMousePosition => localPosition;
    }
    internal sealed class KeyDownEvent : KeyInput { }
    internal sealed class KeyUpEvent : KeyInput { }
    internal sealed class PointerDownEvent : PointerInput { }
    internal sealed class PointerUpEvent : PointerInput { }
    internal sealed class PointerMoveEvent : PointerInput { }
    internal sealed class PointerEnterEvent : PointerInput { }
    internal sealed class PointerOverEvent : PointerInput { }
    internal sealed class PointerLeaveEvent : PointerInput { }
    internal sealed class ClickEvent : PointerInput { }
    internal sealed class WheelEvent : PointerInput { }
    internal sealed class PointerCaptureOutEvent : PointerInput { }
    internal sealed class NavigationSubmitEvent : EventBase { }
    internal sealed class NavigationCancelEvent : EventBase { }
    internal sealed class BlurEvent : EventBase { internal override bool Bubbles => false; }
    internal sealed class GeometryChangedEvent : EventBase
    {
        internal override bool Bubbles => false;
        public Rect oldRect, newRect;
    }
    internal sealed class DetachFromPanelEvent : EventBase { internal override bool Bubbles => false; }
    internal sealed class ChangeEvent<T> : EventBase { public T previousValue, newValue; }
}
