using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace UnityEngine
{
    [Serializable] struct Vector3
    {
        public float x, y, z;
        public float sqrMagnitude => x*x+y*y+z*z;
        public static Vector3 operator -(Vector3 a, Vector3 b) => new() { x=a.x-b.x, y=a.y-b.y, z=a.z-b.z };
        public static Vector3 operator *(Vector3 p, float k) => new() { x=p.x*k, y=p.y*k, z=p.z*k };
        public static Vector3 operator /(Vector3 p, float k) => p*(1/k);
    }
    [Serializable] struct Quaternion
    {
        public float x, y, z, w;
        System.Numerics.Quaternion Value => new(x,y,z,w);
        static Quaternion From(System.Numerics.Quaternion q) => new() { x=q.X, y=q.Y, z=q.Z, w=q.W };
        public static Quaternion identity => new Quaternion { w = 1 };
        public static float Dot(Quaternion a, Quaternion b) => System.Numerics.Quaternion.Dot(a.Value,b.Value);
        public Quaternion normalized => From(System.Numerics.Quaternion.Normalize(Value));
        public static Quaternion Inverse(Quaternion q) => From(System.Numerics.Quaternion.Inverse(q.Value));
        public static Quaternion operator *(Quaternion a, Quaternion b) => From(a.Value*b.Value);
        public static Vector3 operator *(Quaternion q, Vector3 p)
        {
            var v=System.Numerics.Vector3.Transform(new System.Numerics.Vector3(p.x,p.y,p.z),q.Value);
            return new Vector3 { x=v.X, y=v.Y, z=v.Z };
        }
    }
    sealed class Transform
    {
        public string name;
        public Transform parent;
        public Vector3 position;
        public Quaternion rotation = Quaternion.identity;
        public static implicit operator bool(Transform t) => t != null;
        public bool IsChildOf(Transform other) => this == other || parent != null && parent.IsChildOf(other);
        public Vector3 TransformPoint(Vector3 p) => p;
        public Vector3 InverseTransformPoint(Vector3 p) => p;
    }
    sealed class GameObject { public Transform transform; }
    enum HumanBodyBones { Hips, LeftHand, RightHand, LastBone }
    static class JsonUtility
    {
        static JsonSerializerOptions Options(bool pretty = false) => new JsonSerializerOptions
            { IncludeFields = true, IgnoreReadOnlyProperties = true, WriteIndented = pretty };
        public static string ToJson(object value, bool pretty = false) => JsonSerializer.Serialize(value, value.GetType(), Options(pretty));
        public static T FromJson<T>(string source) => JsonSerializer.Deserialize<T>(source, Options());
    }
}
namespace AvaAvaDance.Bindings
{
    enum TrickleDown { NoTrickleDown, TrickleDown }
    static class PointerId { public const int mousePointerId = 0; }
    class PointerDownEvent { public int button => 0; public int pointerId => 0; }
    sealed class PointerUpEvent : PointerDownEvent { }
    sealed class PointerCaptureOutEvent : PointerDownEvent { }
    sealed class DetachFromPanelEvent { }
    sealed class WorkspaceNode
    {
        public void RegisterCallback<T>(Action<T> callback, TrickleDown phase = default) => throw new NotSupportedException();
        public WorkspaceNode schedule => throw new NotSupportedException();
        public void Execute(Action callback) => throw new NotSupportedException();
    }
}
namespace AvaAvaDance
{
    using UnityEngine;
    [Serializable] struct BonePose
    {
        public Vector3 Position;
        public Quaternion Rotation;
        public bool PhysicsOff;
        public object Curves;
        public static BonePose Rest => new() { Rotation = Quaternion.identity };
    }
    class AccessoryPose { }
    struct SwitchPose { public bool Hidden; public string[] DisabledIK; }
    class MotionTrack
    {
        public long Revision => 0;
        public string ActiveLayer => null;
        public string ActiveClip => null;
        public int DraftFrame = -1;
        public bool HasDraft(int at) => at == DraftFrame;
        public string Name;
        public object CurrentValue;
        public virtual void Restore(object value) { CurrentValue = value; }
    }
    sealed class MotionTrack<T> : MotionTrack
    {
        public T Current => (T)CurrentValue;
        public T Sample(int at) => Current;
    }
    public sealed partial class DanceApp
    {
        sealed class BoneBinding { public Transform Joint; public MotionTrack<BonePose> Track; public Quaternion RestRotation = Quaternion.identity; }
        sealed class RigProfile { public string sourceHash; }
        sealed class HumanoidBindRotation
        {
            public Quaternion WorldBasis=Quaternion.identity, Local=Quaternion.identity;
            public static Quaternion RotationBasis(Transform t) => t.rotation;
        }
        struct Matrix { public Vector3 MultiplyVector(Vector3 p) => p; }
        static byte[] ReadMmdFile(string path) => System.IO.File.ReadAllBytes(path);
        sealed class Actor
        {
            public GameObject avatar = new GameObject { transform = new Transform { name = "Avatar" } };
            public List<BoneBinding> bones = new List<BoneBinding>();
            public List<(Transform Tip, BoneBinding Handle)> ikChains = new();
            public List<MotionTrack> modelTracks = new List<MotionTrack>();
            public MotionTrack<SwitchPose> modelSwitch;
            public Dictionary<HumanBodyBones, Transform> humanBones;
            public BoneBinding selectedBone;
            public RigProfile rigProfile;
            public Transform placementRoot;
            public Quaternion humanForward=Quaternion.identity;
            public float hipsHeight=1;
            public Dictionary<Transform,HumanoidBindRotation> bindPose=new();
            public Dictionary<Transform,Vector3> bindPositions=new();
            public Matrix hipsParentInverse;
        }
        sealed class Prop { }
        sealed class KeyChange { public MotionTrack Track; public int Frame, DocumentFrame; public object Before, After, PreviousDraft; public bool IsDraft; public Action<MotionTrack, bool> Replay; public Prop Placement; }
        sealed class Label { public string text; }
        Actor actor = new Actor();
        readonly List<MotionTrack> compositionTracks = new();
        IEnumerable<(string owner, MotionTrack track)> EditableTracks()
        {
            foreach (var track in actor.modelTracks) yield return ("model", track);
        }
        readonly List<BoneBinding> boneSelection = new List<BoneBinding>();
        readonly Stack<KeyChange[]> undo = new Stack<KeyChange[]>(), redo = new Stack<KeyChange[]>();
        readonly Label status = new Label();
        bool modelMode = true;
        int frame = 42;
        long documentGeneration => 1;
        bool importing => false;
        bool exporting => false;
        bool physicsBaking => false;
        bool NativeDesktopActive => false;
        bool CanEditChannels => true;
        Dictionary<Bindings.WorkspaceNode, Action> desktopDraftGestures => throw new NotSupportedException();
        bool CanRegisterAt(MotionTrack track, int at) => throw new NotSupportedException();
        KeyChange[] RegistrationEdits(MotionTrack track) => throw new NotSupportedException();
        void CommitKeys(List<KeyChange> edits, List<KeyChange> drafts) => throw new NotSupportedException();
        MotionTrack selectedTrack, cameraTrack;
        MotionTrack EditingCamera => cameraTrack;
        static string MorphName(MotionTrack<float> t) => t.Name.StartsWith("表情：", StringComparison.Ordinal) ? t.Name.Substring(3) : t.Name;
        static void WriteFile(string path, byte[] bytes) => System.IO.File.WriteAllBytes(path, bytes);
        static bool ValidPose(object value)
        {
            var p = (BonePose)value;
            return float.IsFinite(p.Position.sqrMagnitude) && p.Position.sqrMagnitude <= 1e12f && Math.Abs(Quaternion.Dot(p.Rotation, p.Rotation)-1) < .001f;
        }
        void StopPlayback() { }
        void RefreshKeyButtons() { }
        void InvalidateDynamics() { }
        void RefreshRigPreview() { }
        void SyncControls() { }
        void RedrawOverlay() { }
    }
}
