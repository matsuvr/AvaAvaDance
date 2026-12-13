using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using UnityEngine;
using AvaAvaDance.Bindings;

namespace AvaAvaDance
{
    public sealed partial class DanceApp
    {
        static string FinishProperty(int channel) => IsFinishAA(channel) ? nameof(CameraLook.antialias) : lookFields[channel].property;
        static int FinishChannel(string property) => property == nameof(CameraLook.antialias)
            ? lookFields.Length : Array.FindIndex(lookFields, field => field.property == property);
        const string FinishAALabel = "アンチエイリアス方式";
        static bool IsFinishAA(int channel) => channel == lookFields.Length;
        static float ReadFinish(CameraLook look, int channel) => IsFinishAA(channel) ? (int)look.antialias : lookFields[channel].read(look);
        static bool ValidFinishValue(int channel, float v) => IsFinishAA(channel)
            ? v >= 0 && v <= (int)FinishAntialias.TAA && v == (int)v
            : v >= lookFields[channel].min && v <= lookFields[channel].max;

        [Serializable] struct LensSettings
        {
            public float focus, blur;
            public bool disabled;
        }

        LensSettings Lens(int camera)
        {
            if (viewOptions.lenses?.Length == 3) return viewOptions.lenses[camera];
            var look = BaseCameraLook ?? neutralLook;
            return new LensSettings { focus = look.focus, blur = look.blur };
        }

        [Serializable] sealed class FinishChannelData
        {
            public string property;
            public int camera;
            public bool fromBaseline;
            public int[] frames;
            public float[] values;
            public EaseCurve[] curves;
        }
        [Serializable] struct FinishDraft
        {
            public string property;
            public int camera;
            public float value;
        }
        readonly struct FinishValue
        {
            internal readonly float Number;
            internal readonly EaseCurve Curve;
            internal FinishValue(float number, EaseCurve curve = default) { Number = number; Curve = curve; }
        }
        sealed class FinishTrack : MotionTrack
        {
            readonly DanceApp app;
            internal readonly int Channel, Camera;
            internal bool FromBaseline { get; private set; }
            internal float? Draft;
            readonly SortedList<int, FinishValue> keys = new();
            float current;
            string digest;
            internal FinishTrack(DanceApp app, int channel, int camera) : base(IsFinishAA(channel) ? FinishAALabel :
                (channel < 2 ? "ABC"[camera] + " · " : "") + lookFields[channel].label)
            {
                this.app = app;
                Channel = channel;
                Camera = camera;
                Id = "camera.finish." + FinishProperty(channel) + (camera == 0 ? "" : "." + "ABC"[camera]);
            }
            internal override bool ProtectFirstKey => false;
            public override IList<int> Frames => keys.Keys;
            float Baseline => Channel == 0 ? app.Lens(Camera).focus : Channel == 1 ? app.Lens(Camera).blur :
                ReadFinish(app.BaseCameraLook ?? neutralLook, Channel);
            internal float Number => !app.exporting && Draft.HasValue ? Draft.Value : keys.Count == 0 ? Baseline : current;
            public override object CurrentValue => new FinishValue(Number);
            public override object KeyAt(int frame) => keys.TryGetValue(frame, out var key) ? key : null;
            internal FinishValue WithNumber(int frame, float number) =>
                new FinishValue(number, keys.TryGetValue(frame, out var key) ? key.Curve : default);
            internal override object BaseValue(float time) => SampleValue(time);
            public override object SampleValue(float time) => new FinishValue(Sample(time));
            internal float Sample(float time)
            {
                if (keys.Count == 0) return Baseline;
                int right = new KeyFrames(keys.Keys).LowerBound(Mathf.CeilToInt(time));
                if (right == keys.Count) return keys.Values[right - 1].Number;
                int end = keys.Keys[right];
                var arrival = keys.Values[right];
                if (time == end || right == 0 && !FromBaseline && !IsFinishAA(Channel)) return arrival.Number;
                float from = right == 0 ? Baseline : keys.Values[right - 1].Number;
                if (IsFinishAA(Channel)) return from;
                int start = right == 0 ? 0 : keys.Keys[right - 1];
                return end == start ? arrival.Number : Mathf.Lerp(from, arrival.Number, arrival.Curve.Evaluate((time - start) / (end - start)));
            }
            public override void Seek(float time)
            {
                if (Draft.HasValue) { Draft = null; app.finishSampleDirty = true; }
                SetCurrent(Sample(time));
            }
            public override void Restore(object value)
            {
                float number = ((FinishValue)value).Number;
                Draft = number == Sample(app.frame) ? null : number;
                app.finishSampleDirty = true;
            }
            void SetCurrent(float value)
            {
                if (value == current) return;
                current = value;
                app.finishSampleDirty = true;
                if (IsFinishAA(Channel)) app.finishInspectorRefresh = true;
            }
            public override void Write(int frame, object value)
            {
                if (value is FinishValue key) keys[frame] = key;
                else if (value == null) keys.Remove(frame);
                else throw new ArgumentException("撮影仕上げのキーではありません。");
                Changed();
            }
            void Changed()
            {
                Revision++; digest = null;
                app.finishSampleDirty = app.finishInspectorRefresh = true;
                app._historyView = default;
            }
            internal void Load(FinishChannelData data)
            {
                keys.Clear();
                FromBaseline = data != null && data.fromBaseline;
                if (data != null)
                    for (int i = 0; i < data.frames.Length; i++)
                        keys.Add(data.frames[i], new FinishValue(data.values[i], data.curves?.Length > 0 ? data.curves[i] : default));
                Changed(); Seek(app.frame);
            }
            internal FinishChannelData Capture()
            {
                var data = new FinishChannelData { property = FinishProperty(Channel), camera = Camera, fromBaseline = FromBaseline, frames = new int[keys.Count], values = new float[keys.Count] };
                keys.Keys.CopyTo(data.frames, 0);
                for (int i = 0; i < keys.Count; i++)
                {
                    var key = keys.Values[i];
                    data.values[i] = key.Number;
                    if (key.Curve.custom) (data.curves ??= new EaseCurve[keys.Count])[i] = key.Curve;
                }
                return data;
            }
            internal string Fingerprint(HashAlgorithm hash) => digest ??= Convert.ToBase64String(hash.ComputeHash(Encoding.UTF8.GetBytes(JsonUtility.ToJson(Capture()))));
        }

        readonly FinishTrack[] finishTracks = new FinishTrack[lookFields.Length + 5];
        readonly CameraLook finishSample = new CameraLook { configured = true };
        bool finishSampleDirty = true, finishInspectorRefresh;
        CameraLook sampledBase, sampledFinish;
        int sampledCamera;
        bool sampledOutput;
        static int FinishIndex(int channel, int camera) => channel < 2 && camera > 0
            ? lookFields.Length + 1 + (camera - 1) * 2 + channel : channel;
        FinishTrack InspectorFinish(int channel) => finishTracks[FinishIndex(channel, CameraIndex(EditingCamera))];
        CameraLook BaseCameraLook => viewOptions.look?.configured == true ? viewOptions.look : null;
        CameraLook CurrentCameraLook
        {
            get
            {
                var baseline = BaseCameraLook;
                int camera = CameraIndex(ViewCamera);
                if (!finishSampleDirty && sampledBase == baseline && sampledCamera == camera && sampledOutput == exporting) return sampledFinish;
                sampledOutput = exporting;
                finishSampleDirty = false; sampledBase = baseline; sampledCamera = camera;
                bool keyed = viewOptions.lenses?.Length == 3;
                for (int i = 0; i <= lookFields.Length; i++)
                {
                    var track = finishTracks[FinishIndex(i, camera)];
                    bool hasKeys = track != null && track.Frames.Count != 0;
                    keyed |= hasKeys;
                    float value = track != null ? track.Number : ReadFinish(baseline ?? neutralLook, i);
                    if (IsFinishAA(i)) finishSample.antialias = (FinishAntialias)(int)value;
                    else lookFields[i].write(finishSample, value);
                }
                if (Lens(camera).disabled) finishSample.blur = finishSample.aperture = 0;
                return sampledFinish = keyed ? finishSample : baseline;
            }
        }
        void BuildFinishTracks()
        {
            for (int channel = 0; channel <= lookFields.Length; channel++)
                for (int camera = 0; camera < (channel < 2 ? 3 : 1); camera++)
                    compositionTracks.Add(finishTracks[FinishIndex(channel, camera)] = new FinishTrack(this, channel, camera));
        }
        bool IsFinishTimelineTrack(MotionTrack track) => track is FinishTrack;
        bool EditFinishTimelineTrack(MotionTrack track, int at)
        {
            if (!(track is FinishTrack finish)) return false;
            if (finish.Channel < 2)
            {
                SelectCameraAttributes(finish.Camera, false);
                SelectTrack(finish);
            }
            else ShowCameraLook();
            var input = IsFinishAA(finish.Channel) ? (WorkspaceNode)finishAntialias : finishFields[finish.Channel];
            input.GetFirstAncestorOfType<Foldout>()?.SetValueWithoutNotify(true);
            rightDock.Q<ScrollView>("inspector-scroll").ScrollTo(input);
            input.Focus();
            return true;
        }
        static KeyChange FinishEdit(FinishTrack track, int at, float number) => new KeyChange {
            Track = track, Frame = at, DocumentFrame = at, After = track.WithNumber(at, number),
            PreviousDraft = track.Draft.HasValue ? track.CurrentValue : null
        };
        void CommitFinishKeys(IEnumerable<KeyChange> edits)
        {
            bool comparing = CompareLookInView;
            compareLook?.SetValueWithoutNotify(false);
            if (CommitKeys(edits).Count == 0 && comparing) RefreshCameraFinish();
        }
        FinishChannelData[] CaptureFinishChannels()
        {
            var data = new List<FinishChannelData>();
            foreach (var track in finishTracks) if (track.Frames.Count != 0) data.Add(track.Capture());
            return data.Count == 0 ? null : data.ToArray();
        }
        FinishDraft[] CaptureFinishDrafts()
        {
            List<FinishDraft> drafts = null;
            foreach (var track in finishTracks)
                if (track.Draft.HasValue)
                    (drafts ??= new List<FinishDraft>()).Add(new FinishDraft {
                        property = FinishProperty(track.Channel), camera = track.Camera, value = track.Draft.Value
                    });
            return drafts?.ToArray();
        }
        void RestoreFinishDrafts(FinishDraft[] drafts)
        {
            if (drafts == null) return;
            foreach (var draft in drafts)
            {
                int channel = FinishChannel(draft.property);
                if (channel < 0 || draft.camera < 0 || draft.camera > (channel < 2 ? 2 : 0) ||
                    !ValidFinishValue(channel, draft.value)) throw new InvalidDataException("撮影仕上げの未登録値が不正です。");
                finishTracks[FinishIndex(channel, draft.camera)].Restore(new FinishValue(draft.value));
            }
        }
        static void ValidateFinishChannels(FinishChannelData[] channels)
        {
            if (channels == null) return;
            var seen = new HashSet<int>();
            foreach (var channel in channels)
            {
                int index = FinishChannel(channel?.property);
                if (index < 0 || channel.camera < 0 || channel.camera > (index < 2 ? 2 : 0) ||
                    !seen.Add(FinishIndex(index, channel.camera)) || channel.frames == null || channel.values == null ||
                    channel.frames.Length == 0 || channel.frames.Length > MaxFrame + 1 || channel.values.Length != channel.frames.Length ||
                    channel.curves?.Length > 0 && (IsFinishAA(index) || channel.curves.Length != channel.frames.Length || !Array.TrueForAll(channel.curves, curve => curve.Valid)))
                    throw new InvalidDataException("撮影仕上げのトラックが不正です。");
                int prior = -1;
                for (int i = 0; i < channel.frames.Length; i++)
                {
                    int f = channel.frames[i];
                    if (f <= prior || f > MaxFrame || !ValidFinishValue(index, channel.values[i]))
                        throw new InvalidDataException("撮影仕上げのキーが不正です。");
                    prior = f;
                }
            }
        }
        void RestoreFinishChannels(FinishChannelData[] channels)
        {
            foreach (var track in finishTracks)
            {
                var data = channels == null ? null : Array.Find(channels, c => c.property == FinishProperty(track.Channel) &&
                    c.camera == track.Camera);
                track.Load(data);
            }
        }
    }
}
