using System;
using System.Collections.Generic;
using System.Linq;
using Ava.Extensions;

namespace AvaAvaDance
{
    public sealed partial class DanceApp
    {
        interface ILyricKeyWriter
        {
            void Apply(List<KeyChange> edits, bool forward);
        }

        void ApplyTimelineKeyChanges(IReadOnlyList<KeyChange> changes, bool forward)
        {
            Dictionary<ILyricKeyWriter, List<KeyChange>> batches = null;
            for (int i = 0; i < changes.Count; i++)
            {
                var change = changes[i];
                if (change.IsDraft || !(change.Track is LyricMotionTrack lyric)) continue;
                batches ??= new Dictionary<ILyricKeyWriter, List<KeyChange>>();
                if (!batches.TryGetValue(lyric.Writer, out var batch)) batches.Add(lyric.Writer, batch = new List<KeyChange>());
                batch.Add(change);
            }
            if (batches != null) foreach (var batch in batches) batch.Key.Apply(batch.Value, forward);
            for (int i = 0; i < changes.Count; i++)
            {
                var change = changes[i];
                if (change.IsDraft || change.Track is LyricMotionTrack) continue;
                ApplyKeyChange(change, forward ? change.After : change.Before);
                if (!forward && change.WasMaterialGuard) change.Track.MaterialGuards.Add(change.Frame);
            }
        }

        abstract class LyricMotionTrack : MotionTrack
        {
            protected LyricMotionTrack(string name) : base(name) { }
            internal override bool ProtectFirstKey => false;
            internal abstract ILyricKeyWriter Writer { get; }
            internal abstract string CaptionAt(int keyFrame);
            internal abstract bool OpenEditor(int at);
        }

        sealed class LyricMotionTrack<T> : LyricMotionTrack where T : struct
        {
            internal ILyricTimelineLayer<T> Layer;
            readonly LyricTimelineBinding<T> binding;
            float time;
            internal LyricMotionTrack(string id, ILyricTimelineLayer<T> layer, LyricTimelineBinding<T> binding) : base(layer.Name)
            { Id = id; Layer = layer; this.binding = binding; }
            internal override ILyricKeyWriter Writer => binding;
            public override IList<int> Frames => Layer?.Frames ?? Array.Empty<int>();
            public override object KeyAt(int frame) => Layer?.KeyAt(frame);
            public override object SampleValue(float frame) => Layer?.Sample(frame);
            internal override object BaseValue(float frame) => Layer?.Sample(frame);
            public override object CurrentValue => Layer?.Current(time);
            public override void Seek(float frame) => time = frame;
            public override void Restore(object value) => Layer?.Restore(time, (T)value);
            public override void Write(int frame, object value) => binding.Write(this, frame, value);
            internal override string CaptionAt(int keyFrame) => Layer?.CaptionAt(keyFrame);
            internal override bool OpenEditor(int at) => Layer?.OpenEditor(at) == true;
        }

        bool IsLyricTimelineTrack(MotionTrack track) => track is LyricMotionTrack;
        bool EditLyricTimelineTrack(MotionTrack track, int at) => track is LyricMotionTrack lyric && lyric.OpenEditor(at);

        sealed partial class Extension : ILyricTimelineHost
        {
            public ILyricTimeline<T> AddLyricTimeline<T>(Action<IReadOnlyList<LyricTimelineEdit<T>>> write) where T : struct
            {
                if (!active) throw new InvalidOperationException();
                var binding = new LyricTimelineBinding<T>(this, write);
                services.Add(binding);
                return binding;
            }

            internal void ForgetLyricTimeline(IDisposable binding) => services.Remove(binding);
        }

        sealed class LyricTimelineBinding<T> : ILyricTimeline<T>, ILyricKeyWriter where T : struct
        {
            readonly Extension extension;
            DanceApp App => extension.app;
            readonly Action<IReadOnlyList<LyricTimelineEdit<T>>> write;
            readonly Dictionary<string, LyricMotionTrack<T>> rows = new(StringComparer.Ordinal);
            bool disposed;
            internal LyricTimelineBinding(Extension extension, Action<IReadOnlyList<LyricTimelineEdit<T>>> write)
            {
                this.extension = extension;
                this.write = write ?? throw new ArgumentNullException(nameof(write));
            }

            LyricTimelineEdit<T> Edit(LyricMotionTrack<T> row, int frame, object value)
            {
                if (disposed || row.Layer == null || !extension.active) throw new InvalidOperationException("歌詞レイヤーが変更されています。");
                return new LyricTimelineEdit<T>(row.Layer, frame, (T?)value);
            }

            internal void Write(LyricMotionTrack<T> row, int frame, object value)
            {
                write(new[] { Edit(row, frame, value) });
                row.Revision++;
            }

            public void Apply(List<KeyChange> edits, bool forward)
            {
                var batch = new LyricTimelineEdit<T>[edits.Count];
                for (int i = 0; i < batch.Length; i++)
                {
                    var edit = edits[i];
                    batch[i] = Edit((LyricMotionTrack<T>)edit.Track, edit.Frame, forward ? edit.After : edit.Before);
                }
                write(batch);
                foreach (var edit in edits) edit.Track.Revision++;
            }

            public void SetLayers(IReadOnlyList<ILyricTimelineLayer<T>> layers)
            {
                if (disposed) throw new ObjectDisposedException(nameof(ILyricTimeline<T>));
                var published = new List<MotionTrack>(layers.Count);
                foreach (var layer in layers)
                {
                    if (!rows.TryGetValue(layer.Id, out var row))
                        rows.Add(layer.Id, row = new LyricMotionTrack<T>(extension.manifest.id + "/" + layer.Id, layer, this));
                    row.Name = layer.Name; row.Layer = layer; row.Seek(App.frame);
                    published.Add(row);
                }
                var own = new HashSet<MotionTrack>(rows.Values);
                int index = App.compositionTracks.FindIndex(own.Contains);
                App.compositionTracks.RemoveAll(own.Contains);
                App.compositionTracks.InsertRange(index < 0 ? App.compositionTracks.Count : index, published);
                own.ExceptWith(published);
                foreach (LyricMotionTrack<T> row in own) row.Layer = null;
                RemoveSelection(own);
                if (App.timeline != null) App.RefreshTimelineLabels();
            }

            void RemoveSelection(HashSet<MotionTrack> removed)
            {
                if (removed.Count == 0) return;
                App.selectedRows.ExceptWith(removed);
                App.selectedKeys.RemoveWhere(k => removed.Contains(k.track));
                App.keyClipboard.RemoveAll(k => removed.Contains(k.Track));
                if (removed.Contains(App.sceneSelection)) App.sceneSelection = App.cameraTrack;
                foreach (var model in App.drawOrder)
                    if (removed.Contains(model.modelSelection)) model.modelSelection = model.modelTracks.FirstOrDefault();
                if (removed.Contains(App.selectedTrack))
                    App.SelectTrack(App.modelMode ? App.actor.modelTracks.FirstOrDefault() : App.cameraTrack);
            }

            public void SelectLayer(string layer)
            {
                if (!disposed && extension.CanEdit && rows.TryGetValue(layer, out var row) && row.Layer != null &&
                    App.selectedTrack != row) App.SelectTrack(row);
            }

            public void CommitKey(string layer, int frame, T? value)
            {
                if (!extension.CanEdit || disposed || !rows.TryGetValue(layer, out var row) || row.Layer == null) return;
                if (frame < 0 || frame > extension.FrameLimit) throw new ArgumentOutOfRangeException(nameof(frame));
                App.CommitKeys(new[] { new KeyChange { Track = row, Frame = frame, DocumentFrame = frame, After = value } });
                SelectLayer(layer);
            }

            public void ChangeLayers(string historyOwner, Action<bool> apply)
            {
                if (!extension.CanEdit || disposed || !rows.TryGetValue(historyOwner, out var owner) || owner.Layer == null) return;
                apply(true);
                App.PushOperation(owner, (_, forward) => apply(forward));
            }

            public void Dispose()
            {
                if (disposed) return;
                disposed = true;
                if (extension.active) extension.ForgetLyricTimeline(this);
                var removed = new HashSet<MotionTrack>(rows.Values);
                App.compositionTracks.RemoveAll(removed.Contains);
                foreach (var row in rows.Values) row.Layer = null;
                void Forget(Stack<KeyChange[]> history)
                {
                    if (!history.Any(group => group.Any(c => removed.Contains(c.Track)))) return;
                    var groups = history.ToArray(); history.Clear();
                    for (int i = groups.Length - 1; i >= 0; i--)
                    {
                        var group = groups[i];
                        if (group.Any(c => removed.Contains(c.Track))) group = group.Where(c => !removed.Contains(c.Track)).ToArray();
                        if (group.Length > 0) history.Push(group);
                    }
                }
                Forget(App.undo); Forget(App.redo); RemoveSelection(removed);
                rows.Clear();
                if (App.timeline != null) { App.RefreshKeyButtons(); App.RefreshTimelineLabels(); }
            }
        }
    }
}
