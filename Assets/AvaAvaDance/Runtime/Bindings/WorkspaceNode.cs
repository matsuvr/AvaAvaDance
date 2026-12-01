using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace AvaAvaDance.Bindings
{
    // Command bindings are ordinary managed objects. WPF supplies client-space
    // measurements after arranging the controls, including scroll offsets.
    internal class WorkspaceNode
    {
        readonly List<WorkspaceNode> children = new();
        readonly HashSet<string> classes = new();
        readonly Dictionary<(Type, TrickleDown), List<Action<EventBase>>> handlers = new();
        public string name, tooltip;
        public object userData;
        public bool focusable;
        public PickingMode pickingMode;
        public WorkspaceNode parent { get; private set; }
        public WorkspacePanel panel { get; private set; }
        public WorkspacePanel focusController => panel;
        public bool enabledSelf { get; private set; } = true;
        public bool enabledInHierarchy => enabledSelf && (parent?.enabledInHierarchy ?? true);
        // Preserve the type name exposed by the original automation protocol for containers.
        public string AutomationType => GetType() == typeof(WorkspaceNode) ? "VisualElement" : GetType().Name;
        public bool Hidden => ClassListContains("hidden") || style.display == DisplayStyle.None ||
            style.visibility == Visibility.Hidden;
        public int childCount => children.Count;
        public WorkspaceNode this[int index] => children[index];
        public readonly BindingStyle style = new();
        BindingScheduler scheduler;
        public BindingScheduler schedule => scheduler ??= new BindingScheduler(this);
        public Rect worldBound { get; private set; }
        public Rect contentRect => new Rect(Vector2.zero, worldBound.size);
        public Rect layout => new Rect(worldBound.position - (parent?.worldBound.position ?? Vector2.zero), worldBound.size);

        public void SetBounds(Rect bounds)
        {
            var previous = worldBound;
            if (previous == bounds) return;
            worldBound = bounds;
            SendEvent(new GeometryChangedEvent { oldRect = previous, newRect = bounds });
        }
        public Vector2 WorldToLocal(Vector2 position) => position - worldBound.position;
        public Vector2 LocalToWorld(Vector2 position) => position + worldBound.position;
        public Rect LocalToWorld(Rect rect) => new Rect(LocalToWorld(rect.position), rect.size);
        public Vector2 ChangeCoordinatesTo(WorkspaceNode other, Vector2 point) => other.WorldToLocal(LocalToWorld(point));
        public void SetEnabled(bool enabled) => enabledSelf = enabled;
        public void AddToClassList(string value) => classes.Add(value);
        public void RemoveFromClassList(string value) => classes.Remove(value);
        public void EnableInClassList(string value, bool enabled)
        {
            if (enabled) classes.Add(value);
            else classes.Remove(value);
        }
        public void ToggleInClassList(string value) => EnableInClassList(value, !classes.Contains(value));
        public bool ClassListContains(string value) => classes.Contains(value);
        public IEnumerable<string> GetClasses() => classes;
        public IEnumerable<WorkspaceNode> Children() => children;
        public virtual void Add(WorkspaceNode child) => Insert(children.Count, child);
        public void Insert(int index, WorkspaceNode child)
        {
            if (child == null || child.Contains(this)) throw new ArgumentException("Invalid binding parent.");
            child.RemoveFromHierarchy();
            children.Insert(Math.Min(index, children.Count), child);
            child.parent = this;
            child.Attach(panel);
        }
        public int IndexOf(WorkspaceNode child) => children.IndexOf(child);
        public bool Contains(WorkspaceNode child)
        {
            for (var ancestor = child; ancestor != null; ancestor = ancestor.parent)
                if (ancestor == this) return true;
            return false;
        }
        public void Remove(WorkspaceNode child)
        {
            if (child.parent == this) child.RemoveFromHierarchy();
        }
        public void RemoveFromHierarchy()
        {
            if (parent == null) return;
            var oldParent = parent;
            Attach(null);
            oldParent.children.Remove(this);
            parent = null;
        }
        public virtual void Clear()
        {
            foreach (var child in children.ToArray()) child.RemoveFromHierarchy();
        }
        internal void Attach(WorkspacePanel owner)
        {
            if (panel == owner) return;
            if (panel != null)
            {
                panel.Forget(this);
                SendEvent(new DetachFromPanelEvent());
                scheduler?.Detach();
            }
            panel = owner;
            scheduler?.Attach();
            foreach (var child in children.ToArray()) child.Attach(owner);
        }

        public T GetFirstAncestorOfType<T>() where T : WorkspaceNode
        {
            for (var ancestor = parent; ancestor != null; ancestor = ancestor.parent)
                if (ancestor is T typed) return typed;
            return null;
        }
        public IEnumerable<T> Query<T>(string name = null, string className = null) where T : WorkspaceNode
        {
            if (this is T typed && (name == null || this.name == name) && (className == null || classes.Contains(className)))
                yield return typed;
            foreach (var child in children)
                foreach (var result in child.Query<T>(name, className)) yield return result;
        }
        public IEnumerable<WorkspaceNode> Query(string name = null, string className = null) => Query<WorkspaceNode>(name, className);
        public T Q<T>(string name = null, string className = null) where T : WorkspaceNode => Query<T>(name, className).FirstOrDefault();
        public WorkspaceNode Q(string name = null, string className = null) => Q<WorkspaceNode>(name, className);
        public void Focus() => panel?.SetFocus(this);
        public void Blur()
        {
            if (panel?.focusedElement == this) panel.SetFocus(null);
        }
        public void CapturePointer(int id) => panel?.SetCapture(this);
        public bool HasPointerCapture(int id) => panel?.GetCapturingElement(id) == this;
        public void ReleasePointer(int id)
        {
            if (HasPointerCapture(id)) panel.SetCapture(null);
        }
        public void MarkDirtyRepaint() { /* Vector drawings are sampled on each host update. */ }

        public bool HasCallback<T>() where T : EventBase => handlers.ContainsKey((typeof(T), TrickleDown.TrickleDown)) || handlers.ContainsKey((typeof(T), TrickleDown.NoTrickleDown));
        public void RegisterCallback<T>(Action<T> callback, TrickleDown phase = TrickleDown.NoTrickleDown) where T : EventBase
        {
            var key = (typeof(T), phase);
            if (!handlers.TryGetValue(key, out var list)) handlers.Add(key, list = new());
            list.Add(e => callback((T)e));
        }
        void Invoke(EventBase e, TrickleDown phase)
        {
            e.currentTarget = this;
            if (!handlers.TryGetValue((e.GetType(), phase), out var callbacks)) return;
            foreach (var callback in callbacks.ToArray())
            {
                callback(e);
                if (e.immediate) break;
            }
        }
        public void SendEvent(EventBase e)
        {
            e.target ??= this;
            var target = e.target;
            var route = new List<WorkspaceNode>();
            for (var p = target; p != null; p = e.Bubbles ? p.parent : null) route.Add(p);
            for (int i = route.Count - 1; i >= 0 && !e.stopped; --i) route[i].Invoke(e, TrickleDown.TrickleDown);
            foreach (var p in route)
            {
                if (e.stopped) break;
                p.Invoke(e, TrickleDown.NoTrickleDown);
            }
            if (!e.prevented && target.enabledInHierarchy) target.DefaultAction(e);
        }
        protected virtual void DefaultAction(EventBase e) { }
    }

    internal sealed class WorkspacePanel : IDisposable
    {
        public WorkspaceNode visualTree { get; } = new();
        public long FocusRevision { get; private set; }
        public WorkspaceNode focusedElement { get; private set; }
        WorkspaceNode captured;
        internal readonly HashSet<BindingSchedule> Pending = new();
        public WorkspacePanel(int width, int height)
        {
            visualTree.Attach(this);
            Resize(width, height);
        }
        public void Resize(int width, int height) => visualTree.SetBounds(new Rect(0, 0, width, height));
        public void Update()
        {
            long now = BindingSchedule.Now;
            foreach (var item in Pending.ToArray()) item.Run(now);
        }
        public void Dispose() => visualTree.Attach(null);
        internal void Forget(WorkspaceNode item)
        {
            if (focusedElement == item) SetFocus(null);
            if (captured == item) SetCapture(null);
        }
        internal void SetFocus(WorkspaceNode item)
        {
            if (focusedElement == item) return;
            var old = focusedElement;
            focusedElement = item;
            FocusRevision++;
            old?.SendEvent(new BlurEvent());
        }
        internal void SetCapture(WorkspaceNode item)
        {
            if (captured == item) return;
            var old = captured;
            captured = item;
            old?.SendEvent(new PointerCaptureOutEvent());
        }
        public WorkspaceNode GetCapturingElement(int id) => captured;
        public WorkspaceNode Pick(Vector2 point) => Pick(visualTree, point);
        static WorkspaceNode Pick(WorkspaceNode node, Vector2 point)
        {
            if (node.Hidden || node is ScrollView && !node.worldBound.Contains(point)) return null;
            if (node is not Foldout { value: false })
                for (int i = node.childCount - 1; i >= 0; --i)
                    if (Pick(node[i], point) is WorkspaceNode hit) return hit;
            return node.pickingMode == PickingMode.Position && node.worldBound.Contains(point) ? node : null;
        }
    }

    internal sealed class BindingScheduler
    {
        readonly WorkspaceNode owner;
        readonly HashSet<BindingSchedule> items = new();
        internal BindingScheduler(WorkspaceNode owner) => this.owner = owner;
        public BindingSchedule Execute(Action callback)
        {
            var item = new BindingSchedule(owner, callback, items);
            item.ExecuteLater(0);
            return item;
        }
        internal void Attach()
        {
            foreach (var item in items) item.Attach();
        }
        internal void Detach()
        {
            foreach (var item in items) owner.panel?.Pending.Remove(item);
        }
    }

    internal sealed class BindingSchedule
    {
        readonly WorkspaceNode owner;
        readonly Action callback;
        readonly HashSet<BindingSchedule> schedules;
        long due, period;
        bool active;
        internal static long Now => (long)(System.Diagnostics.Stopwatch.GetTimestamp() * (1000.0 / System.Diagnostics.Stopwatch.Frequency));
        internal BindingSchedule(WorkspaceNode owner, Action callback, HashSet<BindingSchedule> schedules)
        { this.owner = owner; this.callback = callback; this.schedules = schedules; }
        internal void Attach() { if (active) owner.panel?.Pending.Add(this); }
        public void Pause()
        {
            active = false;
            schedules.Remove(this);
            owner.panel?.Pending.Remove(this);
        }
        public void ExecuteLater(long milliseconds)
        {
            active = true;
            due = Now + milliseconds;
            schedules.Add(this);
            Attach();
        }
        public BindingSchedule Every(long milliseconds) { period = milliseconds; return this; }
        internal void Run(long now)
        {
            if (!active || owner.panel == null || now < due) return;
            if (period == 0) Pause(); else due = now + period;
            callback();
        }
    }
}
