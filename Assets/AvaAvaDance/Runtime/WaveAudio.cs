using Newtonsoft.Json.Linq;
using System;
using System.Collections;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.Networking;
using AvaAvaDance.Bindings;

namespace AvaAvaDance
{
    public sealed partial class DanceApp
    {
        AudioSource soundtrack;
        WorkspaceNode waveform;
        Vector2[] peaks = Array.Empty<Vector2>();
        bool loadingWave, scrubSound, muteWave;
        long audioCycle;
        int audioStartFrame;
        DropdownField waveSourceChoice;
        string selectedWaveId;
        Slider soundVolume;
        int AudioLastFrame => Mathf.Max(MixEnd, peaks.Length == 0 ? 0 : Mathf.Min(MaxFrame, audioStartFrame + peaks.Length - 1));

        void BuildWaveControls(WorkspaceNode playback)
        {
            soundtrack = gameObject.AddComponent<AudioSource>();
            soundtrack.playOnAwake = false;
            soundtrack.spatialBlend = 0;
            if (FindObjectOfType<AudioListener>() == null) gameObject.AddComponent<AudioListener>();
            var volume = soundVolume = new Slider("音量", 0, 1) { value = 1 };
            volume.AddToClassList("volume"); playback.Add(volume);
            volume.RegisterValueChangedCallback(e => soundtrack.volume = e.newValue);
        }

        void BuildWaveform(WorkspaceNode sidebar)
        {
            waveform = Box(sidebar, "waveform", "waveform");
            waveform.focusable=true;
            BindWavePlot(waveform, () => firstFrame, () => FrameWidth, false);
            void ScrubAt(float x)=>SetFrame(SnapWaveAt(x, firstFrame, FrameWidth, MainWaveGutter));
            waveform.RegisterCallback<PointerDownEvent>(e=>{
                if(e.button!=0 || e.localPosition.x<MainWaveGutter || importing || exporting || KeysCaptured())return;
                waveform.Focus();waveform.CapturePointer(e.pointerId);ScrubAt(e.localPosition.x);e.StopPropagation();
            });
            waveform.RegisterCallback<PointerMoveEvent>(e=>{if(waveform.HasPointerCapture(e.pointerId))ScrubAt(e.localPosition.x);});
            waveform.RegisterCallback<PointerUpEvent>(e=>{if(waveform.HasPointerCapture(e.pointerId))waveform.ReleasePointer(e.pointerId);});
        }

        int MainWaveGutter => ribbonProfile && audioDockTab ? 0 : NameWidth;

        (MixClip clip, AudioSource source) WaveMix()
        {
            var mix = mixTracks.Find(item => item.clip.id == selectedWaveId);
            return mix.source == null && soundtrack?.clip == null && mixTracks.Count > 0 ? mixTracks[0] : mix;
        }

        void RefreshWaveSources()
        {
            if (waveSourceChoice == null || soundtrack == null) return;
            if (selectedWaveId != null && !mixTracks.Any(item => item.clip.id == selectedWaveId)) selectedWaveId = null;
            waveSourceChoice.EnableInClassList("hidden", mixTracks.Count == 0);
            if (mixTracks.Count == 0) return;
            var labels = mixTracks.Select((item, i) => $"{i+1}. {item.clip.name}").ToList();
            bool main = soundtrack.clip != null;
            if (main) labels.Insert(0, "Main audio");
            waveSourceChoice.authoredChoiceStart = main ? 1 : 0;
            if (!labels.SequenceEqual(waveSourceChoice.choices)) waveSourceChoice.choices = labels;
            var selected = WaveMix().clip;
            int index = selected == null ? 0 : mixTracks.FindIndex(item => item.clip == selected) + (main ? 1 : 0);
            waveSourceChoice.SetValueWithoutNotify(labels[index]);
        }

        void BindWavePlot(WorkspaceNode board, Func<int> firstVisible, Func<float> frameWidth, bool floating)
        {
            (Vector2[] envelope, int offset, int columns, int step) previous = default;
            var amplitudes = new JArray();
            int start = 0;
            plotData.Add(board, () =>
            {
                int first = firstVisible();
                float spacing = frameWidth();
                float gutter = floating ? 0 : MainWaveGutter;
                int columns = Mathf.Clamp(Mathf.CeilToInt(Mathf.Max(0, board.contentRect.width - gutter) / spacing), 0, MaxFrame - first + 1);
                int step = Mathf.Max(1, Mathf.CeilToInt(1 / spacing));
                var mix = WaveMix();
                var envelope = mix.clip?.envelope ?? peaks;
                int offset = first - (mix.clip?.start ?? audioStartFrame);
                if (previous != (envelope, offset, columns, step))
                {
                    previous = (envelope, offset, columns, step);
                    amplitudes = new JArray();
                    start = Mathf.Max(0, -offset);
                    for (int col = start; col < columns && offset + col < envelope.Length; col += step)
                    {
                        int stop = Mathf.Min(envelope.Length - offset, columns, col + step);
                        var peak = envelope[offset + col];
                        for (int j = col + 1; j < stop; j++)
                        {
                            peak.x = Mathf.Min(peak.x, envelope[offset+j].x);
                            peak.y = Mathf.Max(peak.y, envelope[offset+j].y);
                        }
                        amplitudes.Add(peak.x); amplitudes.Add(peak.y);
                    }
                }
                var result = new JObject { ["type"] = "wave", ["spacing"] = spacing, ["gutter"] = gutter,
                    ["start"] = start, ["step"] = step, ["peaks"] = amplitudes, ["header"] = floating ? RowHeight : 0,
                    ["first"] = first, ["playhead"] = frame - first };
                AppendBeatGrid(result, first, Math.Min(MaxFrame, first + Math.Max(0, columns - 1)), spacing, false);
                return result;
            });
        }

        sealed class WaveState
        {
            public int channels,samples,rate;
            public string name;
            public Vector2[] amplitudes;
            public float[] pcm;
            public float estimatedBpm;
            public double estimatedBeatOffset;

            public void Capture(AudioClip clip)
            {
                if(pcm!=null)return;
                var data=new float[checked(clip.samples*clip.channels)];
                if(!clip.GetData(data,0))throw new IOException("音声データを読み取れません。");
                channels=clip.channels;samples=clip.samples;rate=clip.frequency;name=clip.name;pcm=data;
            }
            public AudioClip Restore()
            {
                var clip=AudioClip.Create(name,samples,channels,rate,false);
                if(clip.SetData(pcm,0))return clip;
                Destroy(clip);throw new IOException("音声を復元できません。");
            }
        }
        readonly System.Runtime.CompilerServices.ConditionalWeakTable<AudioClip,WaveState> waves=new System.Runtime.CompilerServices.ConditionalWeakTable<AudioClip,WaveState>();
        WaveState CurrentWave=>soundtrack.clip==null?null:waves.GetValue(soundtrack.clip,_=>new WaveState{amplitudes=peaks});
        void ChangeWave(AudioClip incoming,Vector2[] amplitudes,BeatEstimate estimate=default)
        {
            var before=CurrentWave;
            int beforeStart=audioStartFrame;
            float beforeBpm=beatBpm;
            double beforeOffset=beatOffsetSeconds;
            bool beforeSnap=beatSnapEnabled;
            var after=incoming==null?null:waves.GetValue(incoming,_=>new WaveState{
                amplitudes=amplitudes,estimatedBpm=estimate.Detected?estimate.Bpm:0,estimatedBeatOffset=estimate.Detected?estimate.OffsetSeconds:0});
            float afterBpm=incoming==null?0:after.estimatedBpm>=BeatGrid.MinBpm?after.estimatedBpm:beforeBpm;
            double afterOffset=incoming==null?0:after.estimatedBpm>=BeatGrid.MinBpm?after.estimatedBeatOffset:beforeOffset;
            bool afterSnap=incoming==null?false:beforeSnap;
            void Present(WaveState next,int startFrame,float bpm,double offset,bool snap,AudioClip original=null){
                var current=CurrentWave;
                current?.Capture(soundtrack.clip);
                var clip=original;
                if(next!=null && clip==null){clip=next.Restore();waves.Add(clip,next);}
                StopPlayback();soundtrack.Stop();var old=soundtrack.clip;soundtrack.clip=clip;
                if(old!=null)Destroy(old);
                peaks=next?.amplitudes??Array.Empty<Vector2>();
                audioStartFrame=startFrame;
                RestoreBeatSettings(snap,bpm,offset,beatSubdivision);
                timelineRevision++;waveform.MarkDirtyRepaint();timeline?.MarkDirtyRepaint();SyncRibbonSeek();
            }
            Present(after,0,afterBpm,afterOffset,afterSnap,incoming);
            PushOperation(cameraTrack,(_,forward)=>Present(
                forward?after:before,forward?0:beforeStart,forward?afterBpm:beforeBpm,
                forward?afterOffset:beforeOffset,forward?afterSnap:beforeSnap));
        }
        void DeleteAudio()
        {
            if(soundtrack.clip!=null && !loadingWave)ChangeWave(null,null);
        }

        IEnumerator LoadWave(string path)
        {
            loadingWave = true;
            try
            {
                if (new FileInfo(path).Length > 128 * 1024 * 1024)
                { status.text = "WAV読込中止　ファイルサイズの上限は128 MiBです。"; yield break; }
                using var request = UnityWebRequestMultimedia.GetAudioClip(new Uri(Path.GetFullPath(path)).AbsoluteUri, AudioType.WAV);
                yield return request.SendWebRequest();
                AudioClip clip = null;
                try
                {
                    clip = request.result == UnityWebRequest.Result.Success ? DownloadHandlerAudioClip.GetContent(request) :
                        DecodeMixWave(ReadMixWave(path), Path.GetFileName(path));
                    if (clip != null) clip.name=Path.GetFileName(path);
                    if (clip == null || clip.samples < 1 || clip.frequency < 1 || clip.channels < 1 || clip.channels > 8)
                        throw new InvalidDataException("WAVの音声データを読み取れません。");
                    var amplitudes = ReadWaveform(clip);
                    var estimate = EstimateClipTempo(clip);
                    ChangeWave(clip,amplitudes,estimate);clip=null;
                    string tempoText = estimate.Detected ? "　BPM " + estimate.Bpm.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) : "";
                    status.text = Path.GetFileName(path) + "　" + soundtrack.clip.length.ToString("0.00") + " 秒" + tempoText;
                }
                catch (Exception ex) { status.text = "WAV読込中止　" + ex.Message; }
                finally { if (clip != null) Destroy(clip); }
            }
            finally { loadingWave = false; }
        }

        static Vector2[] ReadWaveform(AudioClip clip)
        {
            int count = Mathf.Min(MaxFrame + 1, (int)Math.Ceiling(clip.samples * 30.0 / clip.frequency));
            var result = new Vector2[count];
            int block = Mathf.Min(8192, clip.samples);
            var buffer = new float[block * clip.channels];
            long lastSample = Math.Min(clip.samples, (long)Math.Ceiling(count * clip.frequency / 30.0));
            for (int start = 0; start < lastSample; start += block)
            {
                if (!clip.GetData(buffer, start)) throw new InvalidDataException("波形の取得に失敗しました。");
                int size = (int)Math.Min(block, lastSample - start);
                for (int i = 0; i < size; i++)
                {
                    int f = (int)((long)(start + i) * 30 / clip.frequency);
                    if (f >= count) break;
                    for (int channel = 0; channel < clip.channels; channel++)
                    {
                        float sample = buffer[i * clip.channels + channel];
                        result[f].x = Mathf.Min(result[f].x, sample);
                        result[f].y = Mathf.Max(result[f].y, sample);
                    }
                }
            }
            return result;
        }

        void ShowAudioPlacement()
        {
            ShowDialog("音声クリップの開始位置", out var body);
            var start = new IntegerField("開始フレーム") { value = audioStartFrame };
            body.Add(start);
            body.Add(new Label("0〜600000 フレーム。開始前は無音です。波形・再生・動画出力に適用します。"));
            Action(body, "適用", true, () => {
                if (start.value < 0 || start.value > MaxFrame) { status.text = "開始フレームは0〜600000で指定してください。"; return; }
                SetAudioStartFrame(start.value); CloseDialog();
            });
            Action(body, "キャンセル", true, CloseDialog);
        }
        void SetAudioStartFrame(int next)
        {
            next = Mathf.Clamp(next, 0, MaxFrame);
            int before = audioStartFrame;
            if (before == next) return;
            void Present(int value) {
                StopPlayback(); soundtrack.Stop(); audioStartFrame = value;
                timelineRevision++; waveform?.MarkDirtyRepaint(); timeline?.MarkDirtyRepaint(); SyncRibbonSeek();
            }
            Present(next);
            PushOperation(cameraTrack, (_, forward) => Present(forward ? next : before));
        }

        void PlayAudioAt(int atFrame, bool scrub = false)
        {
            if (muteWave) return;
            foreach (var t in mixTracks) PlayClipAt(t.source, atFrame, t.clip.start, scrub);
            PlayClipAt(soundtrack, atFrame, audioStartFrame, scrub);
        }

        void StopAllAudio()
        {
            soundtrack.Stop();
            foreach (var t in mixTracks) t.source.Stop();
        }

        static void PlayClipAt(AudioSource source, int atFrame, int start, bool scrub)
        {
            if (source.clip == null) return;
            long sample = AudioPlacement.SampleAtFrame(atFrame, start, source.clip.frequency);
            source.Stop();
            if (atFrame < start) {
                if (!scrub) { source.timeSamples = 0; source.PlayScheduled(AudioSettings.dspTime + (start - atFrame) / 30.0); }
                return;
            }
            if (sample >= source.clip.samples) return;
            source.timeSamples = (int)sample;
            source.Play();
            if (scrub) source.SetScheduledEndTime(AudioSettings.dspTime + 1.0/30);
        }
    }
}
