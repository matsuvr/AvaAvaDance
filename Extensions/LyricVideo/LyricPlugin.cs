using System;
using System.Collections.Generic;
using System.Linq;
using Ava.Extensions;

namespace Ava.LyricVideo
{
    public sealed class LyricPlugin : IAvaPlugin, IFrameOverlay, IAsyncShutdown
    {
        const string UndoCommand = "core.UndoKeys", RedoCommand = "core.RedoKeys";
        IPluginContext host;
        IOverlayEditor editor;
        ILyricTimeline<LyricKey> timeline;
        ILyricPlacement Placement => timeline as ILyricPlacement;
        bool Placed(int index) => Placement?.IsPlaced(lyrics.Layers[index].Id) == true;
        IDisposable command, overlay, projects;
        Lyrics lyrics;
        byte[] saved, baseline, canonicalBaseline;
        LyricWindow window;
        LyricView view;
        LyricKey? draft;
        int selected;
        bool windowDirty;
        readonly List<byte[]> undo = new List<byte[]>(), redo = new List<byte[]>();
        public int LastFrame { get; private set; }

        public void Register(IPluginRegistrar registrar)
        {
            command = registrar.AddCommand("ava.lyric-video.edit", "プラグイン(&E)", "リリックビデオ…", Open,
                () => lyrics != null && CanShowEditor);
            registrar.AddShortcut("ava.lyric-video.edit", "Ctrl+Alt+Shift+L");
        }

        bool CanShowEditor => host is IDesktopFormHost forms && forms.SupportsDesktopForms;
        public void Activate(IPluginContext context)
        {
            host = context;
            editor = (IOverlayEditor)context;
            Reload();
            projects = host.ObserveProjects(_ => Reload(), _ => RememberBaseline());
            overlay = editor.AddOverlay(this);
        }

        void Reload()
        {
            window?.Dispose();
            window = null; view = null; draft = null; selected = 0;
            timeline?.Dispose(); timeline = null;
            undo.Clear(); redo.Clear();
            saved = host.ReadState();
            lyrics = null; LastFrame = 0;
            try { lyrics = Lyrics.Decode(saved, editor.FrameLimit); }
            catch (Exception ex) { host.Report("リリックビデオの読込失敗　" + ex.Message); return; }
            LastFrame = lyrics.LastFrame;
            RememberBaseline();
            timeline = (host as ILyricTimelineHost)?.AddLyricTimeline<LyricKey>(WriteKeys);
            PublishLayers();
        }

        void RememberBaseline()
        {
            baseline = saved;
            canonicalBaseline = lyrics?.Encode();
        }

        void Persist()
        {
            var bytes = lyrics.Encode();
            if (bytes.SequenceEqual(canonicalBaseline)) bytes = baseline;
            host.WriteState(bytes);
            saved = bytes; LastFrame = lyrics.LastFrame;
            draft = null; windowDirty = true;
        }

        bool CanUndo => timeline != null ? host.CanExecute(UndoCommand) : undo.Count != 0;
        bool CanRedo => timeline != null ? host.CanExecute(RedoCommand) : redo.Count != 0;
        LyricView Snapshot()
        {
            var layer = lyrics.Layers[selected];
            return new LyricView {
                Document = host.DocumentGeneration, Frame = editor.CurrentFrame, Limit = editor.FrameLimit,
                Mmm = editor.MmmMode, Editable = editor.CanEdit,
                CanPlace = Placement != null, Placed = Placed(selected),
                Layers = lyrics.Layers.Select(item => item.Name).ToArray(), Selected = selected,
                Keys = layer.Frames, Value = draft ?? layer.EditValue(editor.CurrentFrame), Undo = CanUndo, Redo = CanRedo
            };
        }

        void Open()
        {
            if (window?.IsOpen != true)
            {
                draft = null;
                view = Snapshot();
                window = new LyricWindow(host, view, Apply);
            }
            window.Open("リリックビデオ", 650, 394);
        }

        void Refresh()
        {
            if (window?.IsOpen != true) return;
            windowDirty = false;
            view = Snapshot();
            window.Present(view);
        }

        void SyncWindow()
        {
            if (window == null) return;
            if (!window.IsOpen) { window = null; view = null; draft = null; return; }
            if (view.Document != host.DocumentGeneration || view.Mmm != editor.MmmMode ||
                (editor.CanEdit && view.Frame != editor.CurrentFrame))
            {
                draft = null; windowDirty = true;
            }
            if (windowDirty || view.Editable != editor.CanEdit || view.Undo != CanUndo || view.Redo != CanRedo ||
                view.Placed != Placed(selected)) Refresh();
        }

        static LyricKey SnapshotValue(LyricKey key) { key.Frame = 0; return key; }

        sealed class TimelineLayer : ILyricTimelineLayer<LyricKey>, ILyricSceneLayer
        {
            readonly LyricPlugin plugin;
            internal readonly LyricLayer layer;
            internal TimelineLayer(LyricPlugin plugin, LyricLayer layer) { this.plugin = plugin; this.layer = layer; }
            public string Name => layer.Name;
            public string Id => layer.Id;
            public IList<int> Frames => layer.Frames;
            public LyricKey? KeyAt(int frame) => layer.KeyAt(frame) is LyricKey key ? SnapshotValue(key) : (LyricKey?)null;
            public string CaptionAt(int frame) => layer.KeyAt(frame)?.Text;
            public LyricKey Sample(float frame) => SnapshotValue(layer.EditValue(frame));
            bool Selected => plugin.lyrics.Layers[plugin.selected] == layer;
            public LyricKey Current(float frame) => Selected && plugin.draft is LyricKey key && key.Frame == frame
                ? SnapshotValue(key) : Sample(frame);
            public string SampleText(float frame, bool editing, out float size, out float opacity, out int rgb, out string fontName)
            {
                var key = plugin.Sample(layer, frame, editing, out _, out _, out size, out opacity);
                rgb = key.Rgb;
                fontName = key.FontName;
                return key.Text;
            }
            public void Restore(float frame, LyricKey value)
            {
                if (!Selected || plugin.window?.IsOpen != true) return;
                value.Frame = (int)Math.Round(frame);
                plugin.draft = value.Equals(layer.EditValue(frame)) ? (LyricKey?)null : value;
                plugin.windowDirty = true;
            }
            public bool OpenEditor(int frame)
            {
                if (!plugin.editor.CanEdit || !plugin.CanShowEditor) return false;
                plugin.selected = plugin.lyrics.Layers.IndexOf(layer);
                plugin.draft = null;
                if (frame != plugin.editor.CurrentFrame) plugin.editor.Seek(frame);
                plugin.Refresh(); plugin.Open();
                return true;
            }
        }

        void PublishLayers() => timeline?.SetLayers(lyrics.Layers.Select(l => new TimelineLayer(this, l)).ToArray());

        void WriteKeys(IReadOnlyList<LyricTimelineEdit<LyricKey>> edits)
        {
            var previous = new LyricKey?[edits.Count];
            int applied = 0;
            bool changed = false;
            try
            {
                for (; applied < edits.Count; applied++)
                {
                    var edit = edits[applied];
                    var layer = ((TimelineLayer)edit.Layer).layer;
                    var prior = previous[applied] = layer.KeyAt(edit.Frame);
                    if (edit.Value is LyricKey key)
                    {
                        key.Frame = edit.Frame;
                        if (!key.Valid(editor.FrameLimit)) throw new ArgumentOutOfRangeException(nameof(edits));
                        if (prior.Equals(key)) continue;
                        layer.Put(key);
                    }
                    else if (prior.HasValue) layer.Remove(edit.Frame);
                    else continue;
                    changed = true;
                }
                if (changed) Persist();
            }
            catch
            {
                while (applied > 0)
                {
                    var edit = edits[--applied];
                    var layer = ((TimelineLayer)edit.Layer).layer;
                    if (previous[applied] is LyricKey prior) layer.Put(prior);
                    else layer.Remove(edit.Frame);
                }
                throw;
            }
        }

        void Apply(LyricView from, LyricAction action, int argument, LyricKey value)
        {
            SyncWindow();
            if (view == null || !editor.CanEdit || from.Document != host.DocumentGeneration) return;
            bool confirmedLayer = action == LyricAction.DeleteLayer && from.Selected == view.Selected &&
                from.Keys.Length > 0 && from.Keys == view.Keys;
            if (from != view && !confirmedLayer) return;
            switch (action)
            {
                case LyricAction.Draft: draft = value; return;
                case LyricAction.Place:
                    Placement?.Place(lyrics.Layers[selected].Id);
                    Refresh();
                    return;
                case LyricAction.Seek: draft = null; editor.Seek(argument); Refresh(); return;
                case LyricAction.Layer:
                    selected = argument; draft = null; timeline?.SelectLayer(lyrics.Layers[selected].Id); Refresh(); return;
                case LyricAction.Undo:
                case LyricAction.Redo:
                    if (timeline != null) { host.Execute(action == LyricAction.Undo ? UndoCommand : RedoCommand); Refresh(); }
                    else if (action == LyricAction.Undo) Restore(undo, redo); else Restore(redo, undo);
                    return;
            }

            var before = saved;
            var layer = lyrics.Layers[selected];
            if (action == LyricAction.Put || action == LyricAction.Delete)
            {
                LyricKey? next = null;
                if (action == LyricAction.Put)
                {
                    if (argument != view.Frame && !draft.HasValue) value = layer.EditValue(argument);
                    value.Frame = argument;
                    if (!value.Valid(editor.FrameLimit)) return;
                    next = SnapshotValue(value);
                }
                if (timeline == null) WriteKeys(new[] { new LyricTimelineEdit<LyricKey>(new TimelineLayer(this, layer), argument, next) });
                else timeline.CommitKey(layer.Id, argument, next);
                if (action == LyricAction.Put && editor.CurrentFrame != argument) editor.Seek(argument);
            }
            else if (action == LyricAction.AddLayer || action == LyricAction.DeleteLayer)
            {
                var oldLayers = lyrics.Layers;
                var newLayers = new List<LyricLayer>(oldLayers);
                int oldSelected = selected, newSelected;
                if (action == LyricAction.AddLayer)
                {
                    int number = newLayers.Count + 1;
                    while (newLayers.Any(l => l.Name == "歌詞 " + number)) number++;
                    newSelected = newLayers.Count;
                    newLayers.Add(new LyricLayer { Name = "歌詞 " + number });
                }
                else
                {
                    newLayers.RemoveAt(selected);
                    if (newLayers.Count == 0) newLayers.Add(new LyricLayer { Name = "歌詞 1" });
                    newSelected = Math.Min(selected, newLayers.Count - 1);
                }
                void SetLayout(bool forward)
                {
                    var prior = lyrics.Layers;
                    lyrics.Layers = forward ? newLayers : oldLayers;
                    try { Persist(); } catch { lyrics.Layers = prior; throw; }
                    selected = forward ? newSelected : oldSelected;
                    PublishLayers(); timeline?.SelectLayer(lyrics.Layers[selected].Id); Refresh();
                }
                if (timeline != null) timeline.ChangeLayers(layer.Id, SetLayout); else SetLayout(true);
            }
            else return;
            if (timeline == null && saved != before) { Remember(undo, before); redo.Clear(); }
            draft = null; Refresh();
        }

        static void Remember(List<byte[]> history, byte[] state)
        {
            if (history.Count == 40) history.RemoveAt(0);
            history.Add(state);
        }

        void Restore(List<byte[]> source, List<byte[]> destination)
        {
            if (source.Count == 0) return;
            var bytes = source[source.Count - 1];
            var next = Lyrics.Decode(bytes, editor.FrameLimit);
            host.WriteState(bytes);
            Remember(destination, saved); source.RemoveAt(source.Count - 1);
            lyrics = next; saved = bytes; LastFrame = lyrics.LastFrame;
            selected = Math.Min(selected, lyrics.Layers.Count - 1);
            draft = null; Refresh();
        }

        LyricKey Sample(LyricLayer layer, float frame, bool editing, out float x, out float y, out float size, out float opacity)
        {
            if (editing && draft is LyricKey key && layer == lyrics.Layers[selected] && key.Frame == frame)
            {
                x = key.X; y = key.Y; size = key.Size; opacity = key.Opacity;
                return key;
            }
            return layer.Sample(frame, out x, out y, out size, out opacity);
        }

        public void Draw(IOverlayCanvas canvas, float frame, bool editing)
        {
            if (lyrics == null) return;
            if (editing) SyncWindow();
            for (int i = 0; i < lyrics.Layers.Count; i++)
            {
                if (Placed(i)) continue;
                var key = Sample(lyrics.Layers[i], frame, editing, out float x, out float y, out float size, out float opacity);
                if (key.Text.Length == 0 || opacity <= 0) continue;
                uint alpha = (uint)Math.Round(opacity * 2.55);
                void DrawText(float top, uint color)
                {
                    if (canvas is IFontOverlayCanvas fonts)
                        fonts.Text(key.Text, x / 100f, top / 100f, size / 100f, color, key.FontName);
                    else canvas.Text(key.Text, x / 100f, top / 100f, size / 100f, color);
                }
                DrawText(y + size * .055f, alpha * 3 / 4);
                DrawText(y, ((uint)key.Rgb << 8) | alpha);
            }
        }

        public void Deactivate()
        {
            overlay?.Dispose(); projects?.Dispose(); window?.Dispose(); timeline?.Dispose();
            overlay = projects = null; timeline = null; window = null; view = null; lyrics = null;
            draft = null; undo.Clear(); redo.Clear(); saved = baseline = canonicalBaseline = null; LastFrame = 0;
        }
        public System.Threading.Tasks.Task CloseAsync() => window?.CloseAsync() ?? System.Threading.Tasks.Task.CompletedTask;
        public void Dispose() => command?.Dispose();
    }
}
