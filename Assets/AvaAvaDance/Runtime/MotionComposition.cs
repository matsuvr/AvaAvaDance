using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

namespace AvaAvaDance
{
    [Serializable] internal struct LayerKey
    {
        public int frame;
        public Vector3 position;
        public Quaternion rotation;
        public CurveSet curves;
        public static LayerKey Identity => new LayerKey{rotation=Quaternion.identity};
        public static LayerKey From(object value)
        {
            if(value is BonePose b) return new LayerKey{position=b.Position, rotation=b.Rotation, curves=b.Curves};
            if(value is CameraPose c) return new LayerKey{position=c.Center,rotation=Quaternion.Euler(c.Angles),curves=c.Curves};
            var a=(AccessoryPose)value; return new LayerKey{position=a.Position,rotation=Quaternion.Euler(a.Rotation)};
        }
        public object Into(object value,bool writeCurve=false)
        {
            if(value is BonePose b){b.Position=position;b.Rotation=rotation;if(writeCurve)b.Curves=curves;return b;}
            Vector3 angles=rotation.eulerAngles;
            for(int i=0;i<3;i++) angles[i]=Mathf.DeltaAngle(0,angles[i]);
            if(value is CameraPose c){c.Center=position;c.Angles=angles;if(writeCurve)c.Curves=curves;return c;}
            var a=(AccessoryPose)value;a.Position=position;a.Rotation=angles;return a;
        }
        public void Append(LayerKey other,float weight)
        {
            position+=other.position*weight;rotation*=Quaternion.SlerpUnclamped(Quaternion.identity,other.rotation,weight);
        }
    }

    [Serializable] internal struct ClipHold
    {
        public int offset, frames;
    }

    [Serializable] internal sealed class ClipPlacement
    {
        public string id=Guid.NewGuid().ToString("N"), parent, source;
        public int start,length=30,sourceStart,sourceEnd=30,cycles;
        public float rate=1,weight=1,fadeIn,fadeOut;
        public bool repeat,muted,infinite;
        public EaseCurve warp;
        public ClipHold[] holds;

        float CycleLength=>(sourceEnd-sourceStart)/rate;
        float Duration=>cycles>0?CycleLength*cycles:length;
        int LeadHold => holds?.Length > 0 && holds[0].offset == 0 ? holds[0].frames : 0;
        internal int FirstFrame => start - LeadHold;
        internal int EndFrame => (int)Math.Min(600000, FirstFrame + Math.Ceiling(infinite ? CycleLength : Duration) +
            (holds?.Sum(h => (long)h.frames) ?? 0));
        internal string RangeLabel=>FirstFrame+"～"+(infinite?"∞":EndFrame.ToString());

        float Elapsed(float parentTime)
        {
            float offset = parentTime - FirstFrame;
            if (holds != null)
                foreach (var hold in holds) offset -= Mathf.Clamp(offset - hold.offset, 0, hold.frames);
            return offset;
        }

        internal ClipPlacement InsertTime(int at, int frames)
        {
            if (!infinite && Elapsed(at) > Duration) return this;
            var next = (ClipPlacement)MemberwiseClone();
            if (at <= start) next.start = checked(start + frames);
            if (at >= FirstFrame)
            {
                int offset = Mathf.RoundToInt(Elapsed(at));
                var list = holds?.ToList() ?? new List<ClipHold>();
                int i = list.FindIndex(h => h.offset >= offset);
                if (i >= 0 && list[i].offset == offset)
                    list[i] = new ClipHold { offset = offset, frames = checked(list[i].frames + frames) };
                else list.Insert(i < 0 ? list.Count : i, new ClipHold { offset = offset, frames = frames });
                next.holds = list.ToArray();
            }
            if (!next.Valid) throw new ArgumentException("クリップを移動するとフレームの上限を超えます。");
            return next;
        }

        public bool Map(float parentTime,out float local,out float influence)
        {
            float offset=Elapsed(parentTime); local=sourceStart;influence=0;
            float duration=Duration;
            if(muted || offset<0 || (!infinite && offset>duration)) return false;
            float span=sourceEnd-sourceStart;
            if (span == 0) { influence = weight; return true; }
            float progress=offset*rate/span;
            float cycle=repeat && (infinite || progress>1) ? progress-Mathf.Floor(progress) : Mathf.Clamp01(progress);
            if(repeat && !infinite && offset==duration && progress>0 && (cycles>0 || cycle==0)) cycle=1;
            local=rate==1 && !repeat && !warp.custom
                ? sourceStart+Mathf.Min(offset,span)
                : sourceStart+span*warp.Evaluate(cycle);
            influence=weight*Mathf.Min(fadeIn>0?Mathf.Clamp01(offset/fadeIn):1,!infinite && fadeOut>0?Mathf.Clamp01((duration-offset)/fadeOut):1);
            return true;
        }
        internal bool Valid => !string.IsNullOrEmpty(id) && start>=0 && start<=600000 &&
            (sourceEnd == sourceStart ? length == 0 && cycles == 0 && !repeat && !infinite :
                sourceEnd > sourceStart && (cycles > 0 || infinite || length > 0 && (long)start + length <= 600000)) &&
            sourceStart>=0 && sourceEnd<=600000 && rate>0 && rate<=1000 &&
            cycles>=0 && cycles<=600000 && (!infinite || repeat) && (cycles<=1 || repeat) && (cycles==0 && !infinite || CycleLength<=600000) &&
            (infinite || start+Duration<=600000) && weight>=0 && weight<=1 &&
            fadeIn>=0 && (infinite || fadeIn<=Duration) && fadeOut>=0 && (infinite || fadeOut<=Duration) && warp.Valid && ValidHolds();

        bool ValidHolds()
        {
            long paused = 0;
            int prior = -1;
            if (holds == null || holds.Length == 0) return true;
            if (FirstFrame < 0) return false;
            foreach (var hold in holds)
            {
                if (hold.offset <= prior || hold.frames <= 0 || (!infinite && hold.offset > Duration)) return false;
                paused += hold.frames;
                if (FirstFrame + (long)hold.offset + paused > 600000) return false;
                prior = hold.offset;
            }
            return infinite || FirstFrame + (double)Duration + paused <= 600000;
        }
    }

    internal readonly struct KeyFrames : IReadOnlyList<int>
    {
        readonly IList<int> frames;
        readonly List<LayerKey> keys;

        public KeyFrames(IList<int> frames) { this.frames = frames; keys = null; }
        public KeyFrames(List<LayerKey> keys) { this.keys = keys; frames = null; }
        public int Count => keys != null ? keys.Count : frames.Count;
        public int this[int index] => keys != null ? keys[index].frame : frames[index];

        public IEnumerator<int> GetEnumerator()
        {
            for (int i = 0; i < Count; i++) yield return this[i];
        }
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();

        public int LowerBound(int frame)
        {
            int lo = 0, hi = Count;
            while (lo < hi) {
                int mid = lo + (hi - lo) / 2;
                if (this[mid] < frame) lo = mid + 1;
                else hi = mid;
            }
            return lo;
        }

        public IEnumerable<int> Between(int first, int last)
        {
            for (int i = LowerBound(first); i < Count; i++) {
                int frame = this[i];
                if (frame > last) yield break;
                yield return frame;
            }
        }
    }

    [Serializable] internal class LayerSource
    {
        public string id=Guid.NewGuid().ToString("N"), name;
        public List<LayerKey> keys=new List<LayerKey>();
        public int Index(int f) => new KeyFrames(keys).LowerBound(f);
        public LayerKey? At(int f){int i=Index(f);return i<keys.Count && keys[i].frame==f ? keys[i] : (LayerKey?)null;}
        public void Write(int frame,object pose)
        {
            int i=Index(frame); bool exists=i<keys.Count && keys[i].frame==frame;
            if(pose==null){if(exists)keys.RemoveAt(i);return;}
            var key=LayerKey.From(pose);key.frame=frame;
            if(exists)keys[i]=key;else keys.Insert(i,key);
        }
        internal LayerKey Sample(float time)
        {
            if(keys.Count==0)return LayerKey.Identity;
            int i=Index(Mathf.CeilToInt(time));
            if(i==0)return keys[0]; if(i==keys.Count)return keys[i-1];
            var a=keys[i-1];var b=keys[i];float t=(time-a.frame)/(b.frame-a.frame);
            return new LayerKey{position=CurveSet.Position(a.position,b.position,b.curves,t),
                rotation=Quaternion.Slerp(a.rotation,b.rotation,CurveSet.Get(b.curves,3).Evaluate(t)),curves=b.curves};
        }
        internal void ValidateKeys()
        {
            if(string.IsNullOrEmpty(id) || string.IsNullOrEmpty(name) || keys==null)throw new InvalidDataException("モーションソースが不正です。");
            int prior=-1;
            foreach(var key in keys){
                if(key.frame<=prior || key.frame>600000 || !float.IsFinite(key.position.sqrMagnitude) ||
                    !(Mathf.Abs(Quaternion.Dot(key.rotation,key.rotation)-1)<.001f) || !CurveSet.Valid(key.curves))
                    throw new InvalidDataException("モーションソースのキーが不正です。");
                prior=key.frame;
            }
        }
    }

    [Serializable] internal sealed class MotionLayer : LayerSource
    {
        public string group, groupId;
        public bool muted;
        public List<ClipPlacement> clips=new List<ClipPlacement>();
        public List<LayerSource> sources=new List<LayerSource>();
        internal LayerSource Source(string sourceId)=>string.IsNullOrEmpty(sourceId) || sourceId==id?this:sources?.Find(s=>s.id==sourceId);
        internal LayerSource SourceFor(string clipId)=>Source(clips.Find(c=>c.id==clipId)?.source);
        internal LayerSource DuplicateSource(ClipPlacement placement){
            var prior=Source(placement.source);
            sources??=new List<LayerSource>();
            var copy=new LayerSource{name=prior.name+" のコピー",keys=new List<LayerKey>(prior.keys)};
            sources.Add(copy);placement.source=copy.id;return copy;
        }
        public bool Map(ClipPlacement clip,float time,out float local,out float weight)
        {
            float parentWeight=1;local=time; weight=0;
            if(!string.IsNullOrEmpty(clip.parent))
            {
                var parent=clips.Find(c=>c.id==clip.parent);
                if(parent==null || !Map(parent,time,out time,out parentWeight))return false;
            }
            if(!clip.Map(time,out local,out weight))return false;
            weight*=parentWeight; return true;
        }
        public LayerKey Contribution(float time,LayerSource editing=null,LayerSource trial=null)
        {
            if(muted)return LayerKey.Identity;
            if(clips.Count==0)return Sample(time);
            var result=LayerKey.Identity;
            foreach(var clip in clips){
                if(!Map(clip,time,out float local,out float weight))continue;
                var source=Source(clip.source);
                result.Append((source==editing?trial:source).Sample(local),weight);
            }
            return result;
        }

        public bool Solve(float time,int local,LayerKey goal,out LayerKey key,LayerSource source=null)
        {
            source??=this;
            var trial=new LayerSource{keys=new List<LayerKey>(source.keys)};
            int at=trial.Index(local);key=trial.At(local)??trial.Sample(local);
            key.frame=local;
            if(!trial.At(local).HasValue)trial.keys.Insert(at,key);
            LayerKey Evaluate(LayerKey v){trial.keys[at]=v;return Contribution(time,source,trial);}
            var value=Evaluate(key);
            var varied=key;varied.position+=Vector3.one;
            var gain=Evaluate(varied).position-value.position;
            for(int axis=0;axis<3;axis++){
                float error=goal.position[axis]-value.position[axis];
                if(Mathf.Abs(gain[axis])>1e-6f)key.position[axis]+=error/gain[axis];
                else if(Mathf.Abs(error)>1e-5f)return false;
            }
            Vector3 Log(Quaternion q){
                if(q.w<0)q=new Quaternion(-q.x,-q.y,-q.z,-q.w);
                var v=new Vector3(q.x,q.y,q.z);float len=v.magnitude;
                return len>1e-8f?v*(2*Mathf.Atan2(len,q.w)/len):2*v;
            }
            Quaternion Rotate(Vector3 d)=>d.sqrMagnitude>1e-14f?Quaternion.AngleAxis(d.magnitude*Mathf.Rad2Deg,d.normalized):Quaternion.identity;
            for(int n=0;n<10;n++){
                var q=Evaluate(key).rotation;
                var error=Log(Quaternion.Inverse(q)*goal.rotation);
                if(error.sqrMagnitude<1e-10f)return true;
                var jacobian=Matrix4x4.identity;
                for(int axis=0;axis<3;axis++){
                    Vector3 offset=Vector3.zero;offset[axis]=.002f;
                    var perturbed=key;perturbed.rotation*=Rotate(offset);
                    var derivative=Log(Quaternion.Inverse(q)*Evaluate(perturbed).rotation)/.002f;
                    jacobian.SetColumn(axis,new Vector4(derivative.x,derivative.y,derivative.z,0));
                }
                if(Mathf.Abs(jacobian.determinant)<1e-9f)return false;
                key.rotation*=Rotate(Vector3.ClampMagnitude(jacobian.inverse.MultiplyVector(error),Mathf.PI));
            }
            return Quaternion.Angle(Evaluate(key).rotation,goal.rotation)<.01f;
        }

        public void Validate()
        {
            ValidateKeys();
            if (string.IsNullOrEmpty(group) != string.IsNullOrEmpty(groupId))
                throw new InvalidDataException("レイヤーのグループ名と識別子が一致しません。");
            if(clips==null || clips.Count>256 || sources==null || sources.Count>256)throw new InvalidDataException("レイヤー情報が不正です。");
            var ids=new HashSet<string>{id};
            foreach(var source in sources){
                if(source==null || !ids.Add(source.id))throw new InvalidDataException("モーションソースの識別子が重複しています。");
                source.ValidateKeys();
            }
            var seen=new HashSet<string>();
            foreach(var c in clips) {
                if(c==null || !c.Valid || Source(c.source)==null || (!string.IsNullOrEmpty(c.parent) && !seen.Contains(c.parent)) || !seen.Add(c.id))
                    throw new InvalidDataException("クリップの配置が不正です。");
            }
        }
    }

    internal abstract partial class MotionTrack
    {
        internal string Id=Guid.NewGuid().ToString("N");
        internal readonly List<MotionLayer> Layers=new List<MotionLayer>();
        internal string ActiveLayer,ActiveClip;
        internal MotionLayer Target => ActiveLayer==null?null:Layers.Find(l=>l.id==ActiveLayer);
        internal MotionLayer GroupedLayer => Layers.Find(l=>!string.IsNullOrEmpty(l.group));
        internal bool SupportsLayers => this is MotionTrack<BonePose> || this is MotionTrack<AccessoryPose> || this is MotionTrack<CameraPose>;
        internal abstract object BaseValue(float time);
        internal LayerSource EditSource=>Target?.SourceFor(ActiveClip);
        internal KeyFrames EditFrames => EditSource is LayerSource source ? new KeyFrames(source.keys) : new KeyFrames(Frames);
        internal object EditKey(int f) => EditSource is LayerSource source?source.At(f)?.Into(CurrentValue,true):SnapshotKey(f);
        internal bool LocalTime(int frame,out int local)
        {
            local=frame;
            var target=Target;
            if(target==null || target.clips.Count==0)return true;
            var clip=target.clips.Find(c=>c.id==ActiveClip);
            if(clip==null || !target.Map(clip,frame,out float mapped,out _))return false;
            local=Mathf.RoundToInt(mapped);return true;
        }
        internal object Compose(object baseValue,float time)
        {
            var result=LayerKey.From(baseValue);
            foreach(var layer in Layers)result.Append(layer.Contribution(time),1);
            return result.Into(baseValue);
        }
        internal object RegistrationValue(int frame, object draft = null)
        {
            draft ??= CurrentValue;
            if(Layers.Count==0) return draft;
            var desired=LayerKey.From(draft);
            var baseValue=BaseValue(frame);
            var before=Target==null ? LayerKey.Identity : LayerKey.From(baseValue);
            var after=LayerKey.Identity;
            bool found=Target==null;
            foreach(var layer in Layers)
            {
                if(layer==Target){found=true;continue;}
                var delta=layer.Contribution(frame);
                if(found)after.Append(delta,1);else before.Append(delta,1);
            }
            desired.position-=before.position+after.position;
            desired.rotation=Quaternion.Inverse(before.rotation)*desired.rotation*Quaternion.Inverse(after.rotation);
            if(Target!=null && Target.clips.Count>0)
            {
                if(!LocalTime(frame,out int local) || !Target.Solve(frame,local,desired,out var solved,EditSource))return null;
                desired=solved;
            }
            return desired.Into(draft);
        }
        internal LayerKey LayerContribution(float frame)
        {
            var delta=LayerKey.Identity;
            foreach(var layer in Layers)delta.Append(layer.Contribution(frame),1);
            return delta;
        }
        internal BonePose BaseRegistrationValue(float frame, BonePose composed) =>
            BaseRegistrationValue(LayerContribution(frame), composed);
        internal static BonePose BaseRegistrationValue(LayerKey delta, BonePose composed)
        {
            composed.Position-=delta.position;
            composed.Rotation=Quaternion.Normalize(composed.Rotation*Quaternion.Inverse(delta.rotation));
            return composed;
        }
        internal int CompositionEnd
        {
            get
            {
                int end = Frames[Frames.Count - 1];
                foreach (var layer in Layers) {
                    if (layer.clips.Count == 0) {
                        if (layer.keys.Count > 0) end = Math.Max(end, layer.keys[layer.keys.Count - 1].frame);
                    } else {
                        foreach (var clip in layer.clips)
                            if (string.IsNullOrEmpty(clip.parent)) end = Math.Max(end, clip.EndFrame);
                    }
                }
                return end;
            }
        }
    }
}
