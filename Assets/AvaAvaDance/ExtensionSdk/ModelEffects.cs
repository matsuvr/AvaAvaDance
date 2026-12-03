using System;
using System.Collections.Generic;

namespace Ava.Extensions
{
    public interface IModelEffectEditor
    {
        IDisposable AddModelEffect(IModelEffectFormat format);
        void PickModelEffect(IModelEffectFormat format);
        bool CanImportEffect { get; }
    }

    public interface IModelEffectFormat
    {
        string[] Extensions { get; }
        byte[] ControllerDescription(string sourcePath);
        string CompanionModel(string sourcePath);
        string[] Dependencies(byte[] source);
        IModelEffectInstance Open(byte[] source, IReadOnlyDictionary<string, byte[]> resources);
    }

    public interface IModelEffectInstance : IDisposable
    {
        int Prepare(ModelEffectFrame frame, out IntPtr renderEvent);
    }

    public sealed class ModelEffectFrame
    {
        public float Timeline, PreviewDelta;
        public bool Exporting;
        public IntPtr TargetTexture;
        public float[] View, Projection;
        public Func<string, float[]> Bone;
        public Func<string, float> Morph;
    }
}
