using System;
using System.Collections.Generic;

namespace Ava.Extensions
{
    public interface IOverlayCanvas
    {
        void Text(string text, float x, float y, float size, uint color);
    }

    public interface ISystemFontHost
    {
        IReadOnlyList<string> InstalledFonts { get; }
    }

    public interface IFontOverlayCanvas : IOverlayCanvas
    {
        void Text(string text, float x, float y, float size, uint color, string fontName);
    }

    public interface IFrameOverlay
    {
        int LastFrame { get; }
        void Draw(IOverlayCanvas canvas, float frame, bool editing);
    }

    /// <summary>Optional host service for overlay-owned lyrics. Values are immutable snapshots without a frame number.</summary>
    public interface ILyricTimelineHost
    {
        ILyricTimeline<T> AddLyricTimeline<T>(Action<IReadOnlyList<LyricTimelineEdit<T>>> write) where T : struct;
    }

    public readonly struct LyricTimelineEdit<T> where T : struct
    {
        public readonly ILyricTimelineLayer<T> Layer;
        public readonly int Frame;
        public readonly T? Value;
        public LyricTimelineEdit(ILyricTimelineLayer<T> layer, int frame, T? value)
        { Layer = layer; Frame = frame; Value = value; }
    }

    public interface ILyricTimeline<T> : IDisposable where T : struct
    {
        void SetLayers(IReadOnlyList<ILyricTimelineLayer<T>> layers);
        void SelectLayer(string layer);
        void CommitKey(string layer, int frame, T? value);
        void ChangeLayers(string historyOwner, Action<bool> apply);
    }

    public interface ILyricTimelineLayer<T> where T : struct
    {
        string Id { get; }
        string Name { get; }
        IList<int> Frames { get; }
        T? KeyAt(int frame);
        string CaptionAt(int frame);
        T Sample(float frame);
        T Current(float frame);
        void Restore(float frame, T value);
        bool OpenEditor(int frame);
    }

    public interface ILyricPlacement
    {
        bool IsPlaced(string layer);
        void Place(string layer);
    }

    public interface ILyricSceneLayer
    {
        string SampleText(float frame, bool editing, out float size, out float opacity, out int rgb, out string fontName);
    }

    public interface IOverlayEditor
    {
        int CurrentFrame { get; }
        int FrameLimit { get; }
        bool MmmMode { get; }
        bool CanEdit { get; }
        void Seek(int frame);
        IDisposable AddOverlay(IFrameOverlay overlay);
    }
}
