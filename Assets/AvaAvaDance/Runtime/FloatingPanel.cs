using AvaAvaDance.Bindings;

namespace AvaAvaDance
{
    public sealed partial class DanceApp
    {
        abstract class FloatingPanel : System.IDisposable
        {
            protected readonly DanceApp app;
            protected WorkspaceNode root;
            WorkspacePanel panel;
            internal int DesktopWidth { get; private set; }
            internal int DesktopHeight { get; private set; }
            bool dispatching,dead;
            long shownDocument;
            internal WorkspaceNode Root=>root;
            internal bool IsOpen => !dead && root != null;
            internal string DesktopTitle { get; private set; }
            internal void OpenDesktop(string title, int width, int height)
            {
                DesktopTitle = title;
                Resize(width, height);
                root?.Focus();
            }
            internal void ResizeDesktop(int width, int height) => Resize(width, height);
            internal void CloseDesktop()
            {
                Dispose();
                if (Current) UserClosed();
            }
            internal void DispatchMcp(System.Action send)
            {
                bool previous = dispatching;
                dispatching = true;
                try { send(); }
                finally { dispatching = previous; }
            }
            protected bool CanEdit=>Current && app.modal==null && app.importDialog==null && !app.importing && !app.exporting;
            protected abstract bool Current {get;}
            protected abstract void Populate(WorkspaceNode content);
            protected abstract void Refresh();
            protected abstract void UserClosed();
            protected FloatingPanel(DanceApp app){this.app=app;shownDocument=app.documentGeneration;}
            void Initialize(int width, int height)
            {
                panel = new WorkspacePanel(width, height);
                root = panel.visualTree;
                root.focusable = true;
                root.AddToClassList("floating-editor");
                var scroll=new ScrollView(ScrollViewMode.Vertical);
                scroll.style.flexGrow=1;
                root.Add(scroll);
                var content=scroll.contentContainer;
                scroll.RegisterCallback<GeometryChangedEvent>(e=>content.style.minHeight=e.newRect.height);
                Populate(content);
                void LocalOnly(EventBase e){if(!dispatching){e.StopImmediatePropagation();e.PreventDefault();}}
                root.RegisterCallback<PointerDownEvent>(LocalOnly,TrickleDown.TrickleDown);
                root.RegisterCallback<PointerMoveEvent>(LocalOnly,TrickleDown.TrickleDown);
                root.RegisterCallback<PointerUpEvent>(LocalOnly,TrickleDown.TrickleDown);
                root.RegisterCallback<WheelEvent>(LocalOnly,TrickleDown.TrickleDown);
                root.RegisterCallback<KeyDownEvent>(e=>{LocalOnly(e);if(dispatching && CanEdit)app.MainMenuKey(e);},TrickleDown.TrickleDown);
            }
            void Resize(int width, int height)
            {
                if (width < 1 || height < 1 || width > 8192 || height > 8192) return;
                if (panel == null) Initialize(width, height);
                else if (width != DesktopWidth || height != DesktopHeight) panel.Resize(width, height);
                DesktopWidth = width;
                DesktopHeight = height;
            }
            public void Synchronize(){
                if(dead || !Current)return;
                if(shownDocument!=app.documentGeneration){
                    shownDocument=app.documentGeneration;
                    ReleaseInput();
                }
                panel?.Update();
                if(root!=null)Refresh();
            }
            void ReleaseInput(){
                if(root?.panel?.GetCapturingElement(PointerId.mousePointerId) is WorkspaceNode captured)
                    captured.ReleasePointer(PointerId.mousePointerId);
                (root?.focusController?.focusedElement as WorkspaceNode)?.Blur();
            }
            public virtual void Dispose(){
                if(dead)return;
                dead=true;
                if (root != null && app.desktopMenu?.windowId == app.McpId(root)) app.desktopMenu = null;
                ReleaseInput();
                panel?.Dispose();
                panel = null;
                root = null;
            }
        }
    }
}
