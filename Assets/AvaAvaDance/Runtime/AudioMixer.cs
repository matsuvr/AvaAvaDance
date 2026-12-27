using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEngine;
using AvaAvaDance.Bindings;

namespace AvaAvaDance
{
    public sealed partial class DanceApp
    {
        [Serializable] sealed class MixClip
        {
            public string id, name;
            public int start;
            public float gain = 1;
            [NonSerialized] public byte[] wave;
            [NonSerialized] public Vector2[] envelope;
            public MixClip Copy() => (MixClip)MemberwiseClone();
        }

        const int MaxMixTracks = 16;
        const int MaxMixWaveBytes = 128 * 1024 * 1024;
        static readonly Guid WavePcmSubtype = new("00000001-0000-0010-8000-00aa00389b71");
        static readonly Guid WaveFloatSubtype = new("00000003-0000-0010-8000-00aa00389b71");
        readonly List<(MixClip clip, AudioSource source)> mixTracks = new();
        bool HasMovieAudio => soundtrack.clip != null || mixTracks.Count > 0;
        int MixEnd => mixTracks.Count == 0 ? 0 : mixTracks.Max(t => Mathf.Min(MaxFrame,
            t.clip.start + Mathf.CeilToInt(t.source.clip.length * 30) - 1));

        static byte[] ReadMixWave(string path)
        {
            using var input = File.OpenRead(path);
            if (input.Length > MaxMixWaveBytes) throw new InvalidDataException("WAVは128 MiBまでです。");
            var bytes = new byte[(int)input.Length]; ReadFully(input, bytes, bytes.Length); return bytes;
        }

        static AudioClip DecodeMixWave(byte[] bytes, string name)
        {
            using var stream = new MemoryStream(bytes, false);
            using var reader = new BinaryReader(stream, Encoding.ASCII);
            string Tag() => Encoding.ASCII.GetString(reader.ReadBytes(4));
            if (bytes.Length < 12 || Tag() != "RIFF") throw new InvalidDataException("RIFF WAVを指定してください。");
            long end = 8L + reader.ReadUInt32();
            if (end < 12 || end > stream.Length || Tag() != "WAVE") throw new InvalidDataException("WAVヘッダーが不正です。");
            int format = 0, channels = 0, rate = 0, bits = 0, align = 0, offset = 0, size = 0;
            while (stream.Position + 8 <= end) {
                string tag = Tag(); uint length = reader.ReadUInt32(); long next = stream.Position + length;
                if (next > end) throw new InvalidDataException("WAVチャンクが不正です。");
                if (tag == "fmt " && length >= 16) {
                    format = reader.ReadUInt16(); channels = reader.ReadUInt16(); rate = reader.ReadInt32();
                    reader.ReadUInt32(); align = reader.ReadUInt16(); bits = reader.ReadUInt16();
                    if (format == 0xfffe)
                    {
                        if (length < 40) throw new InvalidDataException("WAV拡張形式のヘッダーが短すぎます。");
                        int extension = reader.ReadUInt16();
                        int validBits = reader.ReadUInt16();
                        reader.ReadUInt32();
                        var subtype = new Guid(reader.ReadBytes(16));
                        if (extension < 22 || extension > length - 18 || validBits < 1 || validBits > bits ||
                            (subtype == WaveFloatSubtype && validBits != 32))
                            throw new InvalidDataException("WAV拡張形式のサンプル情報が不正です。");
                        format = subtype == WavePcmSubtype ? 1 : subtype == WaveFloatSubtype ? 3 : 0;
                    }
                } else if (tag == "data") { offset = (int)stream.Position; size = (int)length; }
                stream.Position = next + (length & 1);
            }
            if (channels < 1 || channels > 8 || rate < 1 || rate > 384000 || size == 0 ||
                !(format == 1 && (bits == 8 || bits == 16 || bits == 24 || bits == 32) || format == 3 && bits == 32) ||
                align != channels * (bits / 8) || size % align != 0)
                throw new InvalidDataException("PCM 8/16/24/32 bit または float32 WAV を指定してください。");
            int samples = size / align;
            var clip = AudioClip.Create(name, samples, channels, rate, false);
            try {
                int block = Math.Min(samples, 8192);
                float[] buffer = new float[block * channels];
                for (int at = 0; at < samples; at += block) {
                    int count = Math.Min(block, samples - at) * channels;
                    if (buffer.Length != count) buffer = new float[count];
                    for (int i = 0; i < count; i++, offset += bits / 8) {
                        float value = format == 3 ? BitConverter.ToSingle(bytes, offset) : bits switch {
                            8 => (bytes[offset]-128) / 128f,
                            16 => BitConverter.ToInt16(bytes, offset) / 32768f,
                            24 => ((bytes[offset] << 8) | (bytes[offset+1] << 16) | (bytes[offset+2] << 24)) / 2147483648f,
                            _ => BitConverter.ToInt32(bytes, offset) / 2147483648f
                        };
                        if (!float.IsFinite(value)) throw new InvalidDataException("音声に無効なサンプルがあります。");
                        buffer[i] = Mathf.Clamp(value, -1, 1);
                    }
                    if (!clip.SetData(buffer, at)) throw new IOException("音声を復元できません。");
                }
                return clip;
            } catch { Destroy(clip); throw; }
        }

        void InsertMixClip(MixClip data, int index)
        {
            var clip = DecodeMixWave(data.wave, data.name);
            try { data.envelope ??= ReadWaveform(clip); }
            catch { Destroy(clip); throw; }
            var source = gameObject.AddComponent<AudioSource>();
            source.playOnAwake = false; source.spatialBlend = 0; source.clip = clip;
            source.volume = data.gain;
            mixTracks.Insert(Math.Min(index, mixTracks.Count), (data, source));
        }

        void RemoveMixClip(string id)
        {
            int index = mixTracks.FindIndex(t => t.clip.id == id);
            if (index < 0) return;
            var source = mixTracks[index].source;
            source.Stop(); Destroy(source.clip); Destroy(source); mixTracks.RemoveAt(index);
        }

        void ClearMix()
        {
            while (mixTracks.Count > 0) RemoveMixClip(mixTracks[mixTracks.Count-1].clip.id);
        }

        void ChangeMixClip(MixClip data, int index, bool add)
        {
            void Present(bool present) {
                StopPlayback();
                if (present) InsertMixClip(data.Copy(), index); else RemoveMixClip(data.id);
                SyncBeatControls();
                SyncRibbonSeek();
            }
            Present(add); PushOperation(cameraTrack, (_, forward) => Present(forward == add));
        }

        void ShowAudioMixer()
        {
            StopPlayback(); ShowDialog("音声ミキサー", out var body);
            body.Add(new Label("主音声は再生パネルで調整できます。追加した音声はそれぞれの位置・音量で再生、書き出しします。"));
            var choices = mixTracks.Select((t,i) => (i+1) + "　" + t.clip.name).ToList();
            if (choices.Count > 0) {
                var choice = new DropdownField { choices = choices, value = choices[0], tooltip = "オーディオ" }; body.Add(choice);
                var start = new IntegerField("開始フレーム"); body.Add(start);
                var gain = new Slider("トラック音量", 0, 1) { showInputField = true }; body.Add(gain);
                int Index() => choices.IndexOf(choice.value);
                void Refresh() { var t = mixTracks[Index()].clip; start.value = t.start; gain.value = t.gain; }
                Refresh(); choice.RegisterValueChangedCallback(_ => Refresh());
                Action(body, "位置・音量を適用", true, () => {
                    if (start.value < 0 || start.value > MaxFrame || !float.IsFinite(gain.value)) { status.text = "開始位置または音量が範囲外です。"; return; }
                    var data = mixTracks[Index()].clip; string id = data.id;
                    int before = data.start, after = start.value; float oldGain = data.gain, newGain = Mathf.Clamp01(gain.value);
                    void Present(int f, float g) {
                        var t = mixTracks.Find(t => t.clip.id == id);
                        if (t.source == null) return;
                        StopPlayback(); t.clip.start = f; t.clip.gain = g; t.source.volume = g; timelineRevision++; SyncRibbonSeek();
                    }
                    Present(after,newGain); PushOperation(cameraTrack, (_, forward) => Present(forward ? after : before, forward ? newGain : oldGain));
                    CloseDialog();
                });
                Action(body, "選んだトラックを削除", true, () => { int i = Index(); ChangeMixClip(mixTracks[i].clip.Copy(), i, false); ShowAudioMixer(); });
            }
            Action(body, "WAVトラックを追加", true, () => FileAction("音声を追加", "wav", false, p => {
                var data = new MixClip { id = Guid.NewGuid().ToString("N"), name = Path.GetFileName(p), wave = ReadMixWave(p), start = frame };
                ChangeMixClip(data, mixTracks.Count, true); ShowAudioMixer();
            })).SetEnabled(mixTracks.Count < MaxMixTracks);
            Action(body, "閉じる", true, CloseDialog);
        }

        void ChooseWaveLip()
        {
            var tracks = morphGroups[1].Tracks.ToArray();
            if (tracks.Length == 0) return;
            ShowDialog("WAVから口の開閉を生成", out var body);
            var names = tracks.Select(MorphName).ToList();
            var preferred = names.Find(n => new[] { "あ", "aa", "a", "vrc.v_aa" }.Contains(n, StringComparer.OrdinalIgnoreCase));
            var mouth = new DropdownField { choices = names, value = preferred ?? names[0], tooltip = "表情" };
            var level = new Slider("感度", 1, 12) { value = 5, showInputField = true };
            body.Add(mouth); body.Add(level);
            body.Add(new Label("話し声や歌声だけのWAVを選んでください。現在フレームから、声の強さを選んだ口形のキーにします。"));
            Action(body, "WAVを選んで生成", true, () => FileAction("声のWAV", "wav", false, path => {
                var clip = DecodeMixWave(ReadMixWave(path), Path.GetFileName(path));
                try {
                    var track = tracks[names.IndexOf(mouth.value)];
                    GenerateWaveLip(clip, track, level.value); CloseDialog();
                } finally { Destroy(clip); }
            }));
            Action(body, "キャンセル", true, CloseDialog);
        }

        void GenerateWaveLip(AudioClip clip, MotionTrack track, float sensitivity)
        {
            int count = checked((int)Math.Ceiling(clip.samples * 30.0 / clip.frequency));
            if (count > MaxFrame - frame) throw new InvalidDataException("音声がフレーム上限を超えます。");
            var energy = new double[count];
            int block = Math.Min(8192, clip.samples);
            var buffer = new float[block * clip.channels];
            for (int at = 0; at < clip.samples; at += block) {
                if (!clip.GetData(buffer, at)) throw new IOException("音声の解析に失敗しました。");
                for (int i = 0; i < Math.Min(block, clip.samples-at); i++) {
                    int f = (int)((long)(at+i)*30/clip.frequency);
                    for (int ch = 0; ch < clip.channels; ch++) {
                        double v = buffer[i*clip.channels+ch]; energy[f] += v*v;
                    }
                }
            }
            var keys = new List<KeyChange>();
            if (frame > 0) keys.Add(new KeyChange { Track = track, Frame = frame-1, After = track.SampleValue(frame-1) });
            for (int f=0; f<count; f++) {
                long begin = ((long)f*clip.frequency+29)/30;
                long end = Math.Min(clip.samples, ((long)(f+1)*clip.frequency+29)/30);
                float rms = (float)Math.Sqrt(energy[f]/Math.Max(1,(end-begin)*clip.channels));
                keys.Add(new KeyChange { Track = track, Frame = frame+f, After = Mathf.Clamp01((rms-.012f)*sensitivity) });
            }
            keys.Add(new KeyChange { Track = track, Frame = frame+count, After = 0f });
            CommitKeys(keys);
        }
    }
}
