using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using UnityEngine;
using AvaAvaDance.Bindings;

namespace AvaAvaDance
{
    public sealed partial class DanceApp
    {
        const string VideoDll = "AvaMp4";
        [DllImport(VideoDll, CallingConvention=CallingConvention.Cdecl, CharSet=CharSet.Unicode)]
        static extern int ava_movie_open(string path,int width,int height,int fps,int bitrate,int audio,out IntPtr handle);
        [DllImport(VideoDll, CallingConvention=CallingConvention.Cdecl)]
        static extern int ava_movie_video(IntPtr handle, byte[] rgba, int size);
        [DllImport(VideoDll, CallingConvention=CallingConvention.Cdecl)]
        static extern int ava_movie_audio(IntPtr handle, short[] pcm, int count);
        [DllImport(VideoDll, CallingConvention=CallingConvention.Cdecl)]
        static extern int ava_movie_close(IntPtr handle, int finish);

        [Serializable] class MovieSettings
        {
            public int width=640, height=360, fps=30;
            public int imageWidth, imageHeight;
            public string first="", last="";
            public bool audio=true;
            public bool Valid => OutputPreset.ValidMovieSize(width,height) && OutputPreset.ValidRate(fps) && imageWidth>=0 && imageHeight>=0;
            public int ImageWidth => imageWidth>0?imageWidth:width;
            public int ImageHeight => imageHeight>0?imageHeight:height;
        }
        MovieSettings movie=new MovieSettings();
        bool exporting,cancelExport;
        string movieError;

        sealed class MoviePreviewImage : WorkspaceNode
        {
            internal string Png;
        }

        void ShowOutputSize() => ShowOutputSize(CopyOutputSettings(movie));

        void ShowOutputSize(MovieSettings working)
        {
            ShowDialog("出力サイズ",out var body);
            AddOutputPresetFields(body,working,()=>ShowOutputSize(working));
            var message=new Label();message.style.whiteSpace=WhiteSpace.Normal; body.Add(message);
            var row=Box(body,"size-actions","row");
            Action(row,"OK",true,()=> {
                if(!working.Valid) {
                    message.text="幅・高さ（16～4096の偶数）とfps（1～120）を確認してください。"; return;
                }
                movie.width=working.width;movie.height=working.height;movie.fps=working.fps;
                movie.imageWidth=movie.imageHeight=0;ApplyView();UpdateBackdrop();CloseDialog();
            });
            Action(row,"キャンセル",true,CloseDialog);
        }

        void ChooseMovie(bool avi)
        {
            StopPlayback();
            try {
                string format=avi ? "AVI" : "MP4";
                var path=Import.PackageFileDialog.Save(format+"出力",avi ? "avi" : "mp4"); if(path==null)return;
                ShowMovieSettings(path,CopyOutputSettings(movie));
            } catch(Exception ex) { ReportActionError((avi?"AVI":"MP4")+"出力中止　",ex); }
        }

        void ShowMovieSettings(string path, MovieSettings working)
        {
            bool avi=path.EndsWith(".avi",StringComparison.OrdinalIgnoreCase);
            ShowDialog((avi?"AVI":"MP4")+"出力設定",out var body);
            const string previewLabel = "出力プレビュー（現在のフレーム）";
            var preview = new MoviePreviewImage { name = "movie-preview-image", tooltip = previewLabel, pickingMode = PickingMode.Ignore };
            preview.style.height = 180;
            var previewError = new Label();
            previewError.style.whiteSpace = WhiteSpace.Normal;
            void RefreshPreview()
            {
                preview.Png = null;
                previewError.text = "";
                if (working.Valid)
                {
                    try { preview.Png = RenderMoviePreview(working); }
                    catch (Exception ex) { previewError.text = "出力プレビュー失敗　" + ex.Message; }
                }
                preview.style.display = preview.Png == null ? DisplayStyle.None : DisplayStyle.Flex;
                previewError.style.display = previewError.text.Length == 0 ? DisplayStyle.None : DisplayStyle.Flex;
            }
            AddOutputPresetFields(body,working,()=>ShowMovieSettings(path,working), changed: RefreshPreview);
            var range=Box(body,"movie-range","row");range.Add(new Label("録画フレーム"));
            var from=new TextField{name="movie-first",tooltip="録画開始フレーム",value=working.first};
            var to=new TextField{name="movie-last",tooltip="録画終了フレーム",value=working.last};
            range.Add(from);range.Add(new Label("～"));range.Add(to);
            from.RegisterValueChangedCallback(e=>working.first=e.newValue);
            to.RegisterValueChangedCallback(e=>working.last=e.newValue);
            var audio=new Toggle("WAVEも出力する"){value=working.audio && HasMovieAudio};
            audio.SetEnabled(HasMovieAudio);body.Add(audio);
            audio.RegisterValueChangedCallback(e=>working.audio=e.newValue);
            body.Add(new Label(avi?"ビデオ形式　非圧縮RGB":"ビデオ圧縮コーデック　H.264"));
            body.Add(new Label(previewLabel));
            body.Add(preview);
            body.Add(previewError);
            RefreshPreview();
            var error=new Label{name="output-error"};error.style.whiteSpace=WhiteSpace.Normal;body.Add(error);
            var row=Box(body,"movie-actions","row");
            Action(row,"OK",true,()=>{
                foreach (var field in body.Query(className:"invalid-output-field").ToList())
                    field.RemoveFromClassList("invalid-output-field");
                if(!MovieRange(working,out _,out _)) {
                    WorkspaceNode invalid;
                    if (!OutputPreset.ValidMovieSize(working.width,working.height)) {
                        bool widthOk=OutputPreset.ValidMovieSize(working.width,16);
                        invalid=body.Q(widthOk?"output-height":"output-width");
                        error.text=(widthOk?"高さ":"幅")+"には16～4096の偶数を入力してください。";
                    } else if (!OutputPreset.ValidRate(working.fps)) {
                        invalid=body.Q("output-fps");error.text="フレームレートには1～120を入力してください。";
                    } else if (!Limit(working.first,0,out _)) {
                        invalid=from;error.text=$"開始フレームには0～{MaxFrame}の整数を入力してください。";
                    } else if (!Limit(working.last,PlaybackLastFrame,out _)) {
                        invalid=to;error.text=$"終了フレームには0～{MaxFrame}の整数を入力してください。";
                    } else {
                        invalid=to;error.text="終了フレームは開始フレーム以降にしてください。";
                    }
                    invalid?.AddToClassList("invalid-output-field");
                    invalid?.Focus();
                    return;
                }
                movie=CopyOutputSettings(working);StartCoroutine(ExportMovie(path,movie));
            });
            Action(row,"キャンセル",true,CloseDialog);
        }

        bool MovieRange(MovieSettings s,out int first,out int last)
        {
            first=0; last=0;
            return s.Valid && Limit(s.first,0,out first) && Limit(s.last,PlaybackLastFrame,out last) && first<=last;
        }
        static bool Limit(string text,int fallback,out int n)
        {
            n=fallback; return string.IsNullOrWhiteSpace(text) || int.TryParse(text,out n) && n>=0 && n<=MaxFrame;
        }
        static void CheckEncoder(int hr)
        {
            if(hr<0) throw new IOException("MP4エンコーダー　0x"+hr.ToString("X8")+"　"+Marshal.GetExceptionForHR(hr)?.Message);
        }

        void ApplyMovieOutputView(RenderTexture target, MovieSettings settings)
        {
            previewCamera.targetTexture = target;
            previewCamera.aspect = MovieOutputView.Aspect(settings.width, settings.height);
            floor.SetActive(MovieOutputView.GridVisible(exporting, floor.activeSelf));
            UpdateBackdrop();
        }

        string RenderMoviePreview(MovieSettings settings)
        {
            var (width, height) = MovieOutputView.ThumbnailSize(settings.width, settings.height);
            Texture2D pixels = null;
            try { return RenderMoviePreview(settings, width, height, ref pixels); }
            finally { if (pixels != null) Destroy(pixels); }
        }

        void RenderOutputFrame()
        {
            var drafts = props.Where(p => p.Track.HasDraft(evaluationTime))
                .Select(p => (p.Track, p.Track.Current)).ToArray();
            try
            {
                foreach (var draft in drafts) draft.Track.Seek(evaluationTime);
                ApplyView();
                previewCamera.Render();
            }
            finally
            {
                foreach (var draft in drafts) draft.Track.Preview(draft.Current);
            }
        }

        string RenderMoviePreview(MovieSettings settings, int width, int height, ref Texture2D image)
        {
            if (exporting) throw new InvalidOperationException("出力中です。");
            var oldTarget = previewCamera.targetTexture;
            float oldAspect = previewCamera.aspect;
            bool oldGrid = floor.activeSelf;
            var oldActive = RenderTexture.active;
            var oldClock = (previousClock, previousSample, renderSeconds, renderDelta, syncedSeconds, syncedDelta, outputDelta);
            RenderTexture target = null;
            exporting = true;
            outputDelta = 1f / settings.fps;
            try
            {
                target = RenderTexture.GetTemporary(width, height, 24, RenderTextureFormat.ARGB32);
                if (image == null || image.width != width || image.height != height)
                {
                    if (image != null) Destroy(image);
                    image = new Texture2D(width, height, TextureFormat.RGB24, false);
                }
                ApplyMovieOutputView(target, settings);
                RenderOutputFrame();
                RenderTexture.active = target;
                image.ReadPixels(new Rect(0, 0, width, height), 0, 0, false);
                return Convert.ToBase64String(image.EncodeToPNG());
            }
            finally
            {
                previewCamera.targetTexture = oldTarget;
                previewCamera.aspect = oldAspect;
                RenderTexture.active = oldActive;
                if (target != null) RenderTexture.ReleaseTemporary(target);
                floor.SetActive(oldGrid);
                exporting = false;
                movieHistory.Dispose();
                UpdateScreenMaterials();
                (previousClock, previousSample, renderSeconds, renderDelta, syncedSeconds, syncedDelta, outputDelta) = oldClock;
                UpdateBackdrop();
                ApplyView();
            }
        }

        sealed class MovieAudio
        {
            readonly AudioClip clip;
            readonly float volume;
            float[] buffer;
            readonly int start, audioStart;
            public MovieAudio(AudioClip clip,int first,float volume,int audioStartFrame)
            {
                this.clip=clip;this.volume=volume;start=first;audioStart=audioStartFrame;
            }
            public void Accumulate(float[] mix,int index,int fps)
            {
                long low=(long)index*48000/fps, high=(long)(index+1)*48000/fps;
                int count=(int)(high-low);
                double origin=AudioPlacement.ExportSampleOrigin(start,audioStart,low,clip.frequency);
                int offset=(int)Math.Min(clip.samples,Math.Max(0,Math.Floor(origin)));
                int needed=Math.Min(clip.samples,(int)Math.Ceiling(count*clip.frequency/48000.0)+2);
                if(buffer==null || buffer.Length!=needed*clip.channels) buffer=new float[needed*clip.channels];
                if(origin+count*clip.frequency/48000.0>0 && offset<clip.samples) {
                    if(!clip.GetData(buffer,offset)) throw new IOException("WAVサンプルの取得に失敗しました。");
                    for(int i=0;i<count;i++) {
                        double pos=origin-offset+i*clip.frequency/48000.0;
                        if(pos<0)continue;
                        int a=(int)pos;
                        if(offset+a>=clip.samples)break;
                        int b=offset+a+1<clip.samples?a+1:a;
                        for(int ch=0;ch<2;ch++) {
                            int c=clip.channels==1?0:ch;
                            float v=Mathf.Lerp(buffer[a*clip.channels+c],buffer[b*clip.channels+c],(float)(pos-a));
                            mix[i*2+ch] += v*volume;
                        }
                    }
                }

            }
        }

        sealed class MovieMix
        {
            readonly MovieAudio[] inputs;
            readonly float[] mix;
            readonly short[] output;

            public MovieMix(DanceApp app, int first, int fps)
            {
                var sources = app.mixTracks.Select(t => new MovieAudio(t.source.clip, first, t.clip.gain, t.clip.start)).ToList();
                if (app.soundtrack.clip != null) sources.Add(new MovieAudio(app.soundtrack.clip, first, app.soundtrack.volume, app.audioStartFrame));
                inputs = sources.ToArray();
                mix = new float[(48000/fps+2)*2]; output = new short[mix.Length];
            }
            public short[] Samples(int index, int fps, out int count)
            {
                count = (int)(((long)index+1)*48000/fps - (long)index*48000/fps);
                Array.Clear(mix, 0, count*2);
                foreach (var input in inputs) input.Accumulate(mix, index, fps);
                for (int i=0; i<count*2; i++) output[i] = (short)Mathf.RoundToInt(Mathf.Clamp(mix[i],-1,1)*32767);
                return output;
            }

            public void Write(IntPtr handle, AviWriter avi, int index, int fps)
            {
                Samples(index, fps, out int count);
                if (avi != null) avi.Audio(output, count); else CheckEncoder(ava_movie_audio(handle, output, count));
            }
        }

        IEnumerator ExportMovie(string path, MovieSettings config)
        {
            if(exporting) yield break;
            if(!MovieRange(config,out int first,out int last)) throw new ArgumentException("録画設定が不正です。");
            bool isAvi=path.EndsWith(".avi",StringComparison.OrdinalIgnoreCase);
            string format=isAvi?"AVI":"MP4";
            ShowDialog(format+"出力",out var body);
            var progress=new Label(); body.Add(progress); cancelExport=false;
            Action(body,"キャンセル",true,()=>cancelExport=true);
            var priorClock=(previousClock,previousSample,renderSeconds,renderDelta,syncedSeconds,syncedDelta,outputDelta);
            CancelCutDrag();
            var finishDrafts = CaptureFinishDrafts();
            movieHistory.Dispose();exporting=true; movieError=null;
            int count=(int)Math.Ceiling((last-first+1)*config.fps/30.0);
            string temp=Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path)),Guid.NewGuid()+Path.GetExtension(path));
            var tracks=sceneTracks.Concat(drawOrder.SelectMany(a=>a.modelTracks)).ToArray();
            var drafts=tracks.Select(t=>t.CurrentValue).ToArray();
            var oldTexture=previewCamera.targetTexture;
            var oldAspect=previewCamera.aspect;
            bool oldGrid=floor.activeSelf;
            bool edgeTest=Environment.GetCommandLineArgs().Contains("-avaMovieEdgeSmoke");
            RenderTexture rt=null; Texture2D image=null; IntPtr writer=IntPtr.Zero; AviWriter avi=null;
            try {
                byte[] pixels=null; MovieMix source=null;
                try {
                    rt=new RenderTexture(config.width,config.height,24,RenderTextureFormat.ARGB32);
                    if(!rt.Create())throw new IOException("録画用RenderTextureを作成できません。");
                    pixels=new byte[checked(config.width*config.height*4)];
                    image=new Texture2D(config.width,config.height,TextureFormat.RGBA32,false);
                    ApplyMovieOutputView(rt, config); InvalidateDynamics();
                    if(config.audio && HasMovieAudio)source=new MovieMix(this, first, config.fps);
                    int bitrate=Mathf.Clamp((int)((long)config.width*config.height*config.fps/5),1500000,48000000);
                    if(isAvi)avi=new AviWriter(temp,config.width,config.height,config.fps,count,source!=null);
                    else CheckEncoder(ava_movie_open(temp,config.width,config.height,config.fps,bitrate,source!=null?1:0,out writer));
                } catch(Exception ex) { movieError=ex.Message; }
                _renderingMovieFrames = true;
                outputDelta=1f/config.fps;
                for(int i=0;i<count && movieError==null && !cancelExport;i++) {
                    try { EvaluateAnimation(first+i*30f/config.fps,true); }
                    catch(Exception ex) { movieError=ex.Message; break; }
                    var backdrop = WaitForBackdropAsync(evaluationTime);
                    yield return null;
                    while (!backdrop.IsCompleted) yield return null;
                    try { backdrop.GetAwaiter().GetResult(); }
                    catch (Exception ex) { movieError = ex.Message; break; }
                    yield return new WaitForEndOfFrame();
                    if(cancelExport)break;
                    try {
                        previewCamera.Render();
                        var prior=RenderTexture.active;
                        try { RenderTexture.active=rt; image.ReadPixels(new Rect(0,0,rt.width,rt.height),0,0,false); }
                        finally {RenderTexture.active=prior;}
                        image.GetRawTextureData<byte>().CopyTo(pixels);
                        if(avi!=null)avi.Video(pixels); else CheckEncoder(ava_movie_video(writer,pixels,pixels.Length));
                        if(i==0 && edgeTest) File.WriteAllBytes(path+".first.png",image.EncodeToPNG());
                        source?.Write(writer,avi,i,config.fps);
                        progress.text="録画中　"+(i+1)+" / "+count;
                    } catch(Exception ex) {movieError=ex.Message;}

                }
                try {
                    avi?.Dispose(); avi=null;
                    if(writer!=IntPtr.Zero) {
                        int hr=ava_movie_close(writer,!cancelExport && movieError==null?1:0);writer=IntPtr.Zero;CheckEncoder(hr);
                    }
                    if(!cancelExport && movieError==null) PublishFile(temp,path);
                } catch(Exception ex) {movieError=ex.Message;}
            } finally {
                _renderingMovieFrames = false;
                avi?.Dispose();
                if(writer!=IntPtr.Zero)ava_movie_close(writer,0);
                if(File.Exists(temp))File.Delete(temp);
                previewCamera.targetTexture=oldTexture; previewCamera.aspect=oldAspect;
                if(rt!=null){rt.Release();Destroy(rt);} if(image!=null)Destroy(image);
                floor.SetActive(oldGrid); exporting=false;movieHistory.Dispose();UpdateScreenMaterials();
                (previousClock,previousSample,renderSeconds,renderDelta,syncedSeconds,syncedDelta,outputDelta)=priorClock;
                ResizePreview(); UpdateBackdrop(); ForEachActor(calculationOrder,InvalidateDynamics);
                Seek(frame);
                RestoreFinishDrafts(finishDrafts);
                for(int i=0;i<tracks.Length;i++)tracks[i].Restore(drafts[i]);
                RefreshRigPreview(); RestoreSolvedPose(); ApplyView(); SyncControls(); CloseDialog();
            }
            status.text=format+(movieError!=null?"出力失敗　"+movieError:cancelExport?"出力をキャンセルしました。":"出力　"+Path.GetFileName(path));
        }

        static void PublishFile(string temp,string path)
        {
            if(File.Exists(path))File.Replace(temp,path,null);
            else File.Move(temp,path);
        }
    }
}
