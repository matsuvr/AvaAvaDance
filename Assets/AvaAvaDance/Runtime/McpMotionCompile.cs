using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Ava.Extensions;
using Ava.MotionSizing;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace AvaAvaDance
{
    public sealed partial class DanceApp
    {
        sealed class MotionSpec
        {
            [JsonProperty("schemaVersion",Required=Required.Always)] public int Version;
            [JsonProperty(Required=Required.Always)] public int StartFrame;
            [JsonProperty(Required=Required.Always)] public int DurationFrames;
            [JsonProperty(Required=Required.Always)] public string Placement, EditTarget;
            [JsonProperty(Required=Required.Always)] public string[] WriteMask;
            public int[] Anchors=Array.Empty<int>();
            public PosePath[] PoseKeys=Array.Empty<PosePath>();
            public RootPath RootPath;
            public EffectorPath[] Effectors=Array.Empty<EffectorPath>();
            public FootContact[] Contacts=Array.Empty<FootContact>();
            public string Interpolation="linear";
            public MotionReduction Reduction=new();
        }
        class MotionKnot
        {
            [JsonProperty(Required=Required.Always)] public int Frame;
            public float[] Position;
            public string Interpolation;
        }
        sealed class PoseKnot : MotionKnot { public float[] Rotation; }
        sealed class RootKnot : MotionKnot { public float? YawDegrees; }
        sealed class EffectorKnot : MotionKnot
        {
            public float[] Rotation,Pole;
            public float? Weight;
        }
        sealed class PosePath
        {
            [JsonProperty(Required=Required.Always)] public string Bone;
            public string PositionSpace="localDelta", RotationSpace="localDelta";
            [JsonProperty(Required=Required.Always)] public PoseKnot[] Keys;
        }
        sealed class RootPath
        {
            public string Space="modelStart";
            [JsonProperty(Required=Required.Always)] public RootKnot[] Keys;
        }
        sealed class EffectorPath
        {
            [JsonProperty(Required=Required.Always)] public string Bone;
            public string Space="modelStart";
            [JsonProperty(Required=Required.Always)] public EffectorKnot[] Keys;
        }
        sealed class FootContact
        {
            [JsonProperty(Required=Required.Always)] public string Bone;
            [JsonProperty(Required=Required.Always)] public int Start,End;
            public int BlendIn,BlendOut;
            public bool AlignFloor;
            public float[] Position,Rotation;
        }
        sealed class MotionReduction
        {
            public bool Enabled=true;
            public float PositionMeters=.002f, RotationDegrees=.5f;
        }

        sealed class MotionLimb
        {
            internal LimbIK Solver;
            internal BoneBinding[] Bones;
        }
        sealed class MotionCheck
        {
            internal int Frame;
            internal BoneBinding Bone;
            internal string Kind;
            internal Vector3 Position, LocalPoint;
            internal Vector3? ContactPosition;
            internal int? ContactStart;
            internal Quaternion? Rotation;
            internal float Weight;
            internal bool CheckPosition=true;
        }

        sealed class MotionKeySamples
        {
            readonly MotionTrack Track;
            readonly int[] Frames;
            readonly object[] Values;
            readonly bool HasOriginalTail;
            internal MotionKeySamples(MotionTrack track,IEnumerable<KeyEdit> edits)
            {
                Track=track;
                var keys=new SortedDictionary<int,object>();
                int start=Math.Max(0,MotionPreviousKey(track.Frames,edits.Min(e=>e.Frame)));
                int last=Math.Min(track.Frames.Count-1,MotionPreviousKey(track.Frames,edits.Max(e=>e.Frame)+1)+1);
                for(int i=start;i<=last;i++) keys.Add(track.Frames[i],track.KeyAt(track.Frames[i]));
                HasOriginalTail=last<track.Frames.Count-1;
                foreach(var edit in edits)
                    if(edit.Value==null) keys.Remove(edit.Frame);
                    else keys[edit.Frame]=FromKey(edit,track);
                Frames=keys.Keys.ToArray();Values=keys.Values.ToArray();
            }
            internal object At(float time)
            {
                if(time<Frames[0] || HasOriginalTail && time>Frames[Frames.Length-1]) return Track.SampleValue(time);
                int index=Array.BinarySearch(Frames,Mathf.FloorToInt(time));
                if(index<0) index=~index-1;
                object value=Values[index];
                if(index+1<Frames.Length && time>Frames[index] && value is BonePose bone)
                    value=BonePose.Blend(bone,(BonePose)Values[index+1],(time-Frames[index])/(Frames[index+1]-Frames[index]));
                return Track.Layers.Count==0?value:Track.Compose(value,time);
            }
        }

        static Vector3 ReadMotionPosition(float[] value)
        {
            if(value?.Length!=3 || value.Any(v=>!float.IsFinite(v) || Mathf.Abs(v)>10000))
                throw new ArgumentException("Positions and poles need three finite metre coordinates in [-10000,10000].");
            return new Vector3(value[0],value[1],value[2]);
        }

        static Quaternion ReadMotionRotation(float[] value)
        {
            if(value?.Length!=4 || value.Any(v=>!float.IsFinite(v) || Mathf.Abs(v)>1.001f))
                throw new ArgumentException("Rotations need a unit quaternion [x,y,z,w].");
            var q=new Quaternion(value[0],value[1],value[2],value[3]);
            if(Mathf.Abs(Quaternion.Dot(q,q)-1)>.002f) throw new ArgumentException("Rotations need a unit quaternion [x,y,z,w].");
            return Quaternion.Normalize(q);
        }

        static void CheckMotionSpace(string value,params string[] supported)
        {
            if(!supported.Contains(value)) throw new ArgumentException("Supported spaces: "+string.Join(", ",supported));
        }

        static void CheckMotionEase(string value)
        {
            if(value!="linear" && value!="easeInOut" && value!="easeIn" && value!="easeOut" && value!="hold")
                throw new ArgumentException("Unknown interpolation: "+value);
        }

        static float MotionEase(string mode,float t)
        {
            switch(mode)
            {
                case "easeInOut": return t*t*(3-2*t);
                case "easeIn": return t*t;
                case "easeOut": return 1-(1-t)*(1-t);
                case "hold": return t<1?0:1;
                default: return t;
            }
        }

        static void CheckMotionKnots<T>(T[] keys,int duration) where T:MotionKnot
        {
            if(keys==null || keys.Length==0 || keys.Length>duration+1 || keys.Any(k=>k==null))
                throw new ArgumentException("Provide a nonempty list of motion knots.");
            int previous=-1;
            foreach(var key in keys)
            {
                if(key.Frame<=previous || key.Frame>duration) throw new ArgumentException("Knot frames must strictly increase within the relative interval.");
                previous=key.Frame;
                if(key.Position!=null) ReadMotionPosition(key.Position);
                if(key.Interpolation!=null) CheckMotionEase(key.Interpolation);
            }
        }

        static T ReadMotionLane<TKey,T>(TKey[] keys,int at,Func<TKey,bool> has,Func<TKey,T> value,T baseline,
            Func<T,T,float,T> blend,string interpolation,int[] anchors=null,Func<int,T> anchorValue=null) where TKey:MotionKnot
        {
            int previous=0,next=int.MaxValue;
            if(anchors!=null)
            {
                int index=Array.BinarySearch(anchors,at);
                if(index>=0) return baseline;
                index=~index;
                if(index>0) previous=anchors[index-1];
                if(index<anchors.Length) next=anchors[index];
            }
            TKey before=null;
            foreach(var key in keys)
            {
                if(anchors!=null && (key.Frame<=previous || key.Frame>=next)) continue;
                if(!has(key)) continue;
                if(key.Frame==at) return value(key);
                if(key.Frame>at)
                {
                    int left=before?.Frame??previous;
                    return blend(before==null?(anchorValue==null?baseline:anchorValue(previous)):value(before),value(key),
                        MotionEase(key.Interpolation??interpolation,(at-left)/(float)(key.Frame-left)));
                }
                before=key;
            }
            if(before==null) return baseline;
            return next<int.MaxValue?blend(value(before),anchorValue==null?baseline:anchorValue(next),
                MotionEase(interpolation,(at-before.Frame)/(float)(next-before.Frame))):value(before);
        }

        static MotionSpace SelectMotionSpace(Actor owner,MotionSpace initial,string name)
        {
            if(name=="world") return new MotionSpace(Vector3.zero,Quaternion.identity);
            return name=="modelStart"?initial:ModelMotionSpace(owner);
        }

        static MotionLimb BindMotionLimb(MotionContext context,BoneBinding tip)
        {
            var owner=context.Owner;
            string role=MotionRole(owner,tip);
            string suffix=role?.EndsWith("Hand",StringComparison.Ordinal)==true?"Arm":
                role?.EndsWith("Foot",StringComparison.Ordinal)==true?"Leg":null;
            if(suffix==null) throw new MotionRequestError("unsupported_effector","Use a humanoid hand or foot.",new { role,track=tip.Track.Id });
            string side=role.StartsWith("left",StringComparison.Ordinal)?"left":"right";
            var upper=MotionBone(context.Bones,side+"Upper"+suffix,"effectors");
            var lower=MotionBone(context.Bones,side+"Lower"+suffix,"effectors");
            if(!lower.Joint.IsChildOf(upper.Joint) || !tip.Joint.IsChildOf(lower.Joint))
                throw new MotionRequestError("unsupported_chain","The bound arm or leg hierarchy is incomplete.",new { role });
            var solver=owner.ikChains.FirstOrDefault(c=>c.Upper==upper.Joint && c.Lower==lower.Joint && c.Tip==tip.Joint)
                ?? new LimbIK { Upper=upper.Joint, Lower=lower.Joint, Tip=tip.Joint };
            return new MotionLimb { Bones=new[]{upper,lower,tip},Solver=solver };
        }

        static CurveSet SplitMotionCurves(CurveSet curves,float time,bool right)
        {
            if(curves?.channels==null) return null;
            return new CurveSet { channels=curves.channels.Select(c=>{
                NativeMotionSizing.SplitCurve(new BezierCurve { Custom=c.custom,
                    First=new System.Numerics.Vector2(c.a.x,c.a.y),Second=new System.Numerics.Vector2(c.b.x,c.b.y) },
                    time,out var a,out var b);
                var part=right?b:a;
                return new EaseCurve { custom=part.Custom,a=new Vector2(part.First.X,part.First.Y),b=new Vector2(part.Second.X,part.Second.Y) };
            }).ToArray() };
        }

        static BonePose MotionBoundary(MotionTrack<BonePose> track,int at,bool outgoing,out int next)
        {
            next=-1;
            if(track.KeyAt(at) is BonePose existing) return existing;
            var sample=(BonePose)track.BaseValue(at);
            int index=MotionPreviousKey(track.Frames,at);
            int before=track.Frames[index];
            if(index+1==track.Frames.Count) { sample.Curves=null;return sample; }
            next=track.Frames[index+1];
            sample.Curves=SplitMotionCurves(sample.Curves,(at-before)/(float)(next-before),outgoing);
            return sample;
        }

        static int MotionPreviousKey(IList<int> frames,int at)
        {
            int low=0,high=frames.Count;
            while(low<high)
            {
                int mid=(low+high)/2;
                if(frames[mid]<at) low=mid+1;else high=mid;
            }
            return low-1;
        }

        static CurveSet UntouchedMotionCurves(MotionTrack<BonePose> track,int at,bool position,bool rotation)
        {
            if(position && rotation) return null;
            var curves=MotionBoundary(track,at,false,out _).Curves;
            if(curves?.channels==null) return null;
            int preceding=track.Frames[MotionPreviousKey(track.Frames,at)];
            if(at-1>preceding) curves=SplitMotionCurves(curves,(at-1-preceding)/(float)(at-preceding),true);
            return new CurveSet { channels=curves.channels.Select((c,i)=>(i<3?position:rotation)?default:c).ToArray() };
        }

        static KeyEdit MotionEdit(MotionContext context,MotionTrack track,int at,object value)=>new()
        {
            Owner=context.Owner.id,Track=track.Id,Revision=context.Revisions[track],Frame=at,
            Value=value==null?null:ToKey(value),Curves=CurveAction.Replace
        };

        async Task<JToken> CompileMotion(JObject args)
        {
            string id=(string)args["contextId"];
            if(id==null || !motionContexts.TryGetValue(id,out var context))
                throw new MotionRequestError("unknown_context","Request a motion context before compiling.");
            VerifyMotionContext(context);
            var spec=args["motion"]?.ToObject<MotionSpec>(McpJson)??throw new ArgumentException("motion is required.");
            int start=spec.StartFrame, duration=spec.DurationFrames;
            if(spec.Version!=1 || spec.EditTarget!="base" || duration<1 || duration>MotionMaxDuration ||
                start<0 || start>MaxFrame-duration || start<context.Start || start+duration>context.End)
                throw new ArgumentException("Use schemaVersion 1, base edits and a duration of 1–900 frames within the context.");
            int end=start+duration;
            bool append=spec.Placement=="append";
            if(append ? start!=context.Last : spec.Placement!="replace" || end>context.Last)
                throw new MotionRequestError("invalid_placement","Append at lastFrame or replace within the existing timeline.",new { start,end,lastFrame=context.Last });
            CheckMotionEase(spec.Interpolation);
            var tolerance=spec.Reduction;
            if(tolerance==null || !(tolerance.PositionMeters>0 && tolerance.PositionMeters<=1) ||
                !(tolerance.RotationDegrees>0 && tolerance.RotationDegrees<=45))
                throw new ArgumentException("Use positive position and rotation tolerances (at most 1 m and 45 degrees).");
            if(spec.WriteMask==null || spec.WriteMask.Length<1 || spec.WriteMask.Length>MotionMaxTracks ||
                spec.PoseKeys==null || spec.Effectors==null || spec.Contacts==null || spec.Anchors==null ||
                spec.PoseKeys.Length>MotionMaxTracks || spec.Effectors.Length>4 || spec.Contacts.Length>duration*2 ||
                spec.Anchors.Length>duration+1 || spec.Anchors.Any(at=>at<0 || at>duration))
                throw new ArgumentException("Invalid writeMask, anchors or motion paths.");
            var mask=spec.WriteMask.Select(reference=>MotionBone(context.Bones,reference,"writeMask")).ToHashSet();
            var owner=context.Owner;
            var poses=new Dictionary<BoneBinding,PosePath>();
            var channels=new Dictionary<BoneBinding,(bool position,bool rotation)>();
            void Include(BoneBinding b,bool position,bool rotation)
            {
                var old=channels.TryGetValue(b,out var found)?found:default;
                channels[b]=(old.position||position,old.rotation||rotation);
            }
            foreach(var path in spec.PoseKeys)
            {
                if(path==null) throw new ArgumentException("Null pose path.");
                var bone=MotionBone(context.Bones,path.Bone,"poseKeys");
                if(bone.MotionRole=="root" || owner.ikChains.Any(c=>c.Handle==bone))
                    throw new ArgumentException("Use rootPath for root and effectors for IK targets.");
                CheckMotionSpace(path.PositionSpace,"localDelta","world","modelStart","modelFrame");
                CheckMotionSpace(path.RotationSpace,"localDelta","anatomicalDelta","world","modelStart","modelFrame");
                CheckMotionKnots(path.Keys,duration);
                foreach(var key in path.Keys)
                {
                    if(key.Position==null && key.Rotation==null) throw new ArgumentException("Pose knot needs position or rotation.");
                    if(key.Rotation!=null) ReadMotionRotation(key.Rotation);
                }
                if(!poses.TryAdd(bone,path)) throw new ArgumentException("Duplicate pose path for "+path.Bone);
                Include(bone,path.Keys.Any(k=>k.Position!=null),path.Keys.Any(k=>k.Rotation!=null));
            }
            BoneBinding root=null;
            if(spec.RootPath!=null)
            {
                root=MotionBone(context.Bones,"root","rootPath");
                CheckMotionSpace(spec.RootPath.Space,"world","modelStart");
                CheckMotionKnots(spec.RootPath.Keys,duration);
                foreach(var key in spec.RootPath.Keys)
                    if(key.Position==null && !key.YawDegrees.HasValue ||
                        key.YawDegrees.HasValue && (!float.IsFinite(key.YawDegrees.Value) || Mathf.Abs(key.YawDegrees.Value)>108000))
                        throw new ArgumentException("Root knot needs position or finite unwrapped yawDegrees.");
                float previousYaw=ReadMotionLane(spec.RootPath.Keys,0,k=>k.YawDegrees.HasValue,k=>k.YawDegrees.Value,
                    0f,Mathf.LerpUnclamped,spec.Interpolation);
                for(int f=1;f<=duration;f++)
                {
                    float yaw=ReadMotionLane(spec.RootPath.Keys,f,k=>k.YawDegrees.HasValue,k=>k.YawDegrees.Value,
                        0f,Mathf.LerpUnclamped,spec.Interpolation);
                    if(Mathf.Abs(yaw-previousYaw)>=179)
                        throw new MotionRequestError("yaw_sampling","Provide less than 179 degrees of yaw change per frame.",new { frame=start+f });
                    previousYaw=yaw;
                }
                Include(root,spec.RootPath.Keys.Any(k=>k.Position!=null),spec.RootPath.Keys.Any(k=>k.YawDegrees.HasValue));
            }

            var limbs=new Dictionary<BoneBinding,MotionLimb>();
            BoneBinding Effector(string reference,string input)
            {
                var tip=MotionBone(context.Bones,reference,input);
                if(!limbs.ContainsKey(tip))
                {
                    var limb=BindMotionLimb(context,tip);limbs.Add(tip,limb);
                    foreach(var joint in limb.Bones) Include(joint,false,true);
                }
                return tip;
            }
            var effectors=new Dictionary<BoneBinding,EffectorPath>();
            foreach(var path in spec.Effectors)
            {
                if(path==null) throw new ArgumentException("Null effector path.");
                var tip=Effector(path.Bone,"effectors");
                CheckMotionSpace(path.Space,"world","modelStart","modelFrame");
                CheckMotionKnots(path.Keys,duration);
                foreach(var key in path.Keys)
                {
                    if(key.Position==null && key.Rotation==null && key.Pole==null && !key.Weight.HasValue)
                        throw new ArgumentException("Empty effector knot.");
                    if(key.Rotation!=null) ReadMotionRotation(key.Rotation);
                    if(key.Pole!=null) ReadMotionPosition(key.Pole);
                    if(key.Weight.HasValue && !(key.Weight>=0 && key.Weight<=1)) throw new ArgumentException("Weight must be in [0,1].");
                }
                if(!effectors.TryAdd(tip,path)) throw new ArgumentException("Duplicate effector path for "+path.Bone);
            }
            var contacts=new Dictionary<FootContact,BoneBinding>();
            foreach(var contact in spec.Contacts)
            {
                if(contact==null || contact.Start<0 || contact.End<contact.Start || contact.End>duration ||
                    contact.BlendIn<0 || contact.BlendOut<0 || contact.BlendIn>contact.End-contact.Start || contact.BlendOut>contact.End-contact.Start)
                    throw new ArgumentException("Invalid relative contact interval or blend duration.");
                var tip=Effector(contact.Bone,"contacts");
                if(!MotionRole(owner,tip).EndsWith("Foot",StringComparison.Ordinal) ||
                    contacts.Any(p=>p.Value==tip && p.Key.Start<=contact.End && contact.Start<=p.Key.End))
                    throw new ArgumentException("Contacts require nonoverlapping intervals for each foot.");
                if(contact.Position!=null) ReadMotionPosition(contact.Position);
                if(contact.Rotation!=null) ReadMotionRotation(contact.Rotation);
                contacts.Add(contact,tip);
            }
            if(channels.Count==0) throw new ArgumentException("Provide at least one pose, root path, effector or contact.");
            var missing=channels.Keys.Where(b=>!mask.Contains(b)).Select(b=>new { role=MotionRole(owner,b),track=b.Track.Id }).ToArray();
            if(missing.Length>0) throw new MotionRequestError("write_mask","Add the required bones, including all IK chain joints, to writeMask.",missing);

            var ordered=owner.bones.Where(poses.ContainsKey).OrderBy(b=>{
                int depth=0; for(var parent=b.Joint.parent;parent!=null;parent=parent.parent) depth++;
                return depth;
            }).ToArray();
            var anchors=new HashSet<int>(spec.Anchors) { 0 };
            if(!append) anchors.Add(duration);
            var orderedAnchors=anchors.OrderBy(f=>f).ToArray();
            var protectedFrames=new HashSet<int>(anchors.Select(f=>start+f)) { end };
            foreach(var path in poses.Values) protectedFrames.UnionWith(path.Keys.Select(k=>start+k.Frame));
            if(spec.RootPath!=null) protectedFrames.UnionWith(spec.RootPath.Keys.Select(k=>start+k.Frame));
            foreach(var path in effectors.Values) protectedFrames.UnionWith(path.Keys.Select(k=>start+k.Frame));
            foreach(var contact in contacts.Keys) protectedFrames.UnionWith(new[]{
                start+contact.Start,start+contact.Start+contact.BlendIn,start+contact.End-contact.BlendOut,start+contact.End });
            var auxiliary=new List<object>();
            var checks=new List<MotionCheck>();
            var dense=channels.Keys.ToDictionary(b=>b,b=>new SortedDictionary<int,BonePose>());
            var switches=new List<KeyEdit>();
            var fixedFeet=new Dictionary<FootContact,(Vector3 world,Vector3 local,Quaternion? rotation)>();
            var nativeDisabled=owner.ikChains.Where(c=>channels.Keys.Any(b=>b.Joint==c.Upper || b.Joint==c.Lower || b.Joint==c.Tip)).ToArray();
            string[] lastDisabled=null;
            using(new MotionEvaluationScope(this))
            {
                EvaluateMotionAt(start,null);
                var initial=ModelMotionSpace(owner);
                var solePoints=contacts.Values.Distinct().ToDictionary(b=>b,b=>FootPoint(owner,b));
                for(int at=start;at<=end;at++)
                {
                    int relative=at-start;
                    bool anchor=anchors.Contains(relative);
                    var composed=new Dictionary<BoneBinding,BonePose>();
                    float EffectorWeight(EffectorPath path)=>ReadMotionLane(path.Keys,relative,k=>k.Weight.HasValue,
                        k=>k.Weight.Value,1f,Mathf.Lerp,spec.Interpolation);
                    float ContactWeight(FootContact contact)
                    {
                        if(relative<contact.Start || relative>contact.End) return 0;
                        return Mathf.Clamp01(Mathf.Min(contact.BlendIn==0?1:(relative-contact.Start)/(float)contact.BlendIn,
                            contact.BlendOut==0?1:(contact.End-relative)/(float)contact.BlendOut));
                    }
                    EvaluateMotionAt(at,null,()=>{
                        if(anchor) return;
                        if(root!=null)
                        {
                            var path=spec.RootPath;
                            var joint=owner.avatar.transform;
                            var space=SelectMotionSpace(owner,initial,path.Space);
                            var value=root.Track.Current;
                            if(channels[root].position)
                            {
                                var target=ReadMotionLane(path.Keys,relative,k=>k.Position!=null,k=>space.Point(ReadMotionPosition(k.Position)),
                                    joint.position,Vector3.Lerp,spec.Interpolation,orderedAnchors);
                                var parentDelta=joint.parent==null?target-joint.position:joint.parent.InverseTransformVector(target-joint.position);
                                var delta=Quaternion.Inverse(root.RestRotation)*parentDelta;
                                value.Position+=new Vector3(delta.x/joint.localScale.x,delta.y/joint.localScale.y,delta.z/joint.localScale.z);
                            }
                            if(channels[root].rotation)
                            {
                                float originalYaw=(Quaternion.Inverse(initial.Rotation)*ModelMotionSpace(owner).Rotation).eulerAngles.y;
                                float AnchorYaw(int boundary)
                                {
                                    float authored=ReadMotionLane(path.Keys,boundary,k=>k.YawDegrees.HasValue,k=>k.YawDegrees.Value,
                                        0f,Mathf.LerpUnclamped,spec.Interpolation);
                                    return originalYaw+360*Mathf.Round((authored-originalYaw)/360);
                                }
                                var yaw=ReadMotionLane(path.Keys,relative,k=>k.YawDegrees.HasValue,k=>k.YawDegrees.Value,originalYaw,
                                    Mathf.LerpUnclamped,spec.Interpolation,orderedAnchors,AnchorYaw);
                                var desired=initial.Rotation*Quaternion.AngleAxis(yaw,Vector3.up)*Quaternion.Inverse(owner.motionFacing);
                                value.Rotation=Quaternion.Inverse(root.RestRotation)*Quaternion.Inverse(joint.parent==null?Quaternion.identity:joint.parent.rotation)*desired;
                            }
                            root.Track.Preview(value);composed.Add(root,value);
                            checks.Add(new MotionCheck { Frame=at,Bone=root,Kind="rootPath",Position=joint.position,
                                Rotation=channels[root].rotation?joint.rotation:null,Weight=1,CheckPosition=channels[root].position });
                        }
                        foreach(var bone in ordered)
                        {
                            var path=poses[bone];
                            var joint=bone.Joint;
                            var value=bone.Track.Current;
                            if(channels[bone].position && path.Keys.Any(k=>k.Position!=null))
                            {
                                var space=SelectMotionSpace(owner,initial,path.PositionSpace);
                                Vector3 Translate(float[] x)
                                {
                                    var point=ReadMotionPosition(x);
                                    return path.PositionSpace=="localDelta"?
                                        joint.parent.InverseTransformVector(joint.parent.rotation*point):
                                        joint.parent.InverseTransformPoint(space.Point(point))-bone.RestPosition;
                                }
                                value.Position=ReadMotionLane(path.Keys,relative,k=>k.Position!=null,k=>Translate(k.Position),
                                    value.Position,Vector3.Lerp,spec.Interpolation,orderedAnchors);
                            }
                            if(path.Keys.Any(k=>k.Rotation!=null))
                            {
                                var basis=SelectMotionSpace(owner,initial,path.RotationSpace).Rotation;
                                var anatomical=owner.bindPose!=null && owner.bindPose.TryGetValue(joint,out var bind)
                                    ? Quaternion.Inverse(bind.WorldBasis)*owner.humanForward:bone.EditingBasis;
                                Quaternion Rotate(float[] x)
                                {
                                    var rotation=ReadMotionRotation(x);
                                    switch(path.RotationSpace)
                                    {
                                        case "localDelta": return rotation;
                                        case "anatomicalDelta": return anatomical*rotation*Quaternion.Inverse(anatomical);
                                        default: return Quaternion.Inverse(bone.RestRotation)*Quaternion.Inverse(joint.parent.rotation)*basis*rotation;
                                    }
                                }
                                value.Rotation=ReadMotionLane(path.Keys,relative,k=>k.Rotation!=null,k=>Rotate(k.Rotation),
                                    value.Rotation,Quaternion.Slerp,spec.Interpolation,orderedAnchors);
                            }
                            bone.Track.Preview(value);composed[bone]=value;
                            bool writesPosition=path.Keys.Any(k=>k.Position!=null);
                            checks.Add(new MotionCheck { Frame=at,Bone=bone,Kind="pose",Position=joint.position,Weight=1,
                                Rotation=path.Keys.Any(k=>k.Rotation!=null)?joint.rotation:null,CheckPosition=writesPosition });
                        }
                        if(nativeDisabled.Length>0)
                        {
                            var controlled=poses.Keys.Select(b=>b.Joint).ToHashSet();
                            foreach(var tip in effectors.Where(p=>EffectorWeight(p.Value)>0).Select(p=>p.Key)
                                .Concat(contacts.Where(p=>ContactWeight(p.Key)>0).Select(p=>p.Value)))
                                controlled.UnionWith(limbs[tip].Bones.Select(b=>b.Joint));
                            var disabledNow=nativeDisabled.Where(c=>controlled.Contains(c.Upper) || controlled.Contains(c.Lower) || controlled.Contains(c.Tip));
                            var state=owner.modelSwitch.Current;
                            state.DisabledIK=(state.DisabledIK??Array.Empty<string>()).Concat(disabledNow.Select(c=>c.Handle.Track.Name))
                                .Distinct().ToArray();
                            owner.modelSwitch.Preview(state);
                        }
                    },()=>{
                        void Solve(BoneBinding tip,Vector3 desired,Quaternion? rotation,Vector3? pole,Vector3 point,float weight,int? contactStart=null)
                        {
                            var joint=tip.Joint;
                            var current=joint.TransformPoint(point);
                            var target=Vector3.Lerp(current,desired,weight);
                            var turn=rotation.HasValue?Quaternion.Slerp(joint.rotation,rotation.Value,weight):joint.rotation;
                            if(weight>0)
                                checks.Add(new MotionCheck { Frame=at,Bone=tip,Kind=contactStart.HasValue?"contact":"effector",
                                    Position=target,Rotation=rotation.HasValue?turn:null,LocalPoint=point,Weight=weight,
                                    ContactPosition=contactStart.HasValue?desired:null,ContactStart=contactStart });
                            if(anchor || weight<=0) return;
                            var limb=limbs[tip];
                            if(!pole.HasValue && limb.Solver.Handle==null)
                                pole=limb.Solver.Upper.position+ModelMotionSpace(owner).Rotation*Vector3.forward;
                            SolveLimb(limb.Solver,target-(turn*Quaternion.Inverse(joint.rotation))*(current-joint.position),turn,pole);
                            foreach(var b in limb.Bones)
                            {
                                var value=b.Track.Current;
                                value.Rotation=Quaternion.Normalize(Quaternion.Inverse(b.RestRotation)*b.Joint.localRotation);
                                composed[b]=value;
                            }
                        }
                        foreach(var pair in effectors)
                        {
                            var tip=pair.Key;var path=pair.Value;var space=SelectMotionSpace(owner,initial,path.Space);
                            var laneAnchors=anchor?null:orderedAnchors;
                            var position=ReadMotionLane(path.Keys,relative,k=>k.Position!=null,k=>space.Point(ReadMotionPosition(k.Position)),
                                tip.Joint.position,Vector3.Lerp,spec.Interpolation,laneAnchors);
                            Quaternion? rotation=path.Keys.Any(k=>k.Rotation!=null)?
                                ReadMotionLane(path.Keys,relative,k=>k.Rotation!=null,k=>space.Rotation*ReadMotionRotation(k.Rotation),
                                    tip.Joint.rotation,Quaternion.Slerp,spec.Interpolation,laneAnchors):null;
                            Vector3? pole=path.Keys.Any(k=>k.Pole!=null)?
                                ReadMotionLane(path.Keys,relative,k=>k.Pole!=null,k=>space.Point(ReadMotionPosition(k.Pole)),
                                    limbs[tip].Solver.Lower.position,Vector3.Lerp,spec.Interpolation):null;
                            Solve(tip,position,rotation,pole,Vector3.zero,EffectorWeight(path));
                        }
                        foreach(var pair in contacts)
                        {
                            var contact=pair.Key;var tip=pair.Value;
                            if(relative<contact.Start || relative>contact.End) continue;
                            if(!fixedFeet.TryGetValue(contact,out var target))
                            {
                                var local=solePoints[tip];
                                var fixedPoint=contact.Position==null?tip.Joint.TransformPoint(local):ReadMotionPosition(contact.Position);
                                if(contact.AlignFloor) fixedPoint.y=propFloor.y;
                                target=(fixedPoint,local,contact.Rotation==null?null:ReadMotionRotation(contact.Rotation));
                                fixedFeet.Add(contact,target);
                            }
                            Solve(tip,target.world,target.rotation,null,target.local,ContactWeight(contact),start+contact.Start);
                        }
                    });
                    if(nativeDisabled.Length>0)
                    {
                        var track=owner.modelSwitch;
                        var state=track.Current;
                        var names=state.DisabledIK??Array.Empty<string>();
                        if(at>start && (track.KeyAt(at)!=null || !names.SequenceEqual(lastDisabled)))
                        {
                            var original=track.Sample(at);
                            if(!names.SequenceEqual(original.DisabledIK??Array.Empty<string>()) || !names.SequenceEqual(lastDisabled))
                            {
                                switches.Add(MotionEdit(context,track,at,state));
                                auxiliary.Add(new { track=track.Id,frame=at,reason="ikSwitch" });
                            }
                        }
                        lastDisabled=names;
                    }
                    foreach(var pair in dense)
                    {
                        var bone=pair.Key;var track=bone.Track;
                        var original=(BonePose)track.BaseValue(at);
                        if(at==start) original=MotionBoundary(track,at,false,out _);
                        else if(composed.TryGetValue(bone,out var value))
                        {
                            var basePose=track.BaseRegistrationValue(at,value);
                            if(channels[bone].position) original.Position=basePose.Position;
                            if(channels[bone].rotation) original.Rotation=Quaternion.Normalize(basePose.Rotation);
                            original.Curves=UntouchedMotionCurves(track,at,channels[bone].position,channels[bone].rotation);
                        }
                        else original.Curves=UntouchedMotionCurves(track,at,false,false);
                        pair.Value.Add(at,original);
                    }
                }
            }

            var denseEdits=new List<KeyEdit>();
            void AddEdits(Dictionary<BoneBinding,SortedDictionary<int,BonePose>> values,List<KeyEdit> output)
            {
                foreach(var pair in values)
                {
                    var track=pair.Key.Track;
                    output.AddRange(track.Frames.Where(f=>f>start && f<end && !pair.Value.ContainsKey(f)).Select(f=>MotionEdit(context,track,f,null)));
                    output.AddRange(pair.Value.Select(k=>MotionEdit(context,track,k.Key,k.Value)));
                }
            }
            AddEdits(dense,denseEdits);
            denseEdits.AddRange(switches);
            foreach(var pair in dense)
            {
                var track=pair.Key.Track;
                if(track.KeyAt(start)==null)
                    auxiliary.Add(new { track=track.Id, frame=start, reason="incomingSplit" });
                if(append) continue;
                var continuation=MotionBoundary(track,end,true,out int next);
                if(next>=0)
                {
                    var previous=(BonePose)track.KeyAt(next);
                    previous.Curves=continuation.Curves;
                    denseEdits.Add(MotionEdit(context,track,next,previous));
                    auxiliary.Add(new { track=track.Id,frame=next,reason="outgoingSplit" });
                }
            }
            var edits=denseEdits;
            var denseSamples=MotionSamples(context,denseEdits);
            if(tolerance.Enabled && duration>2)
            {
                var candidates=dense.Values.Select(v=>v.ToArray()).ToArray();
                var keep=await Task.Run(()=>ReduceMotionFrames(candidates,protectedFrames,tolerance));
                VerifyMotionContext(context);
                if(!McpCanEdit || playing || dragging) throw new MotionRequestError("busy","Finish the current operation and compile again.");
                if(keep.Count<duration+1)
                {
                    var trial=dense.Select((pair,i)=>(pair.Key,values:new SortedDictionary<int,BonePose>(
                        candidates[i].Where(k=>keep.Contains(k.Key)).ToDictionary(k=>k.Key,k=>k.Value)))).ToDictionary(p=>p.Key,p=>p.values);
                    var reduced=denseEdits.Where(e=>e.Frame<start || e.Frame>end || e.Value.Channel==TrackChannel.ModelSwitch).ToList();
                    AddEdits(trial,reduced);
                    if(CompareMotionSamples(context,denseSamples,MotionSamples(context,reduced),start,end,tolerance))
                        edits=reduced;
                }
            }
            var samples=ReferenceEquals(edits,denseEdits)?denseSamples:MotionSamples(context,edits);
            var diagnostic=ReadMotionDiagnostics(context,samples,checks,start,end);
            int candidateKeyCount=edits.Count(e=>e.Value!=null);
            int added=0,replaced=0,deleted=0;
            var byId=owner.modelTracks.ToDictionary(t=>t.Id);
            edits=edits.Where(e=>{
                var track=byId[e.Track];var old=track.KeyAt(e.Frame);
                if(e.Value==null) { deleted++;return true; }
                if(JToken.DeepEquals(Json(old==null?null:ToKey(old)),Json(e.Value))) return false;
                if(old==null) added++;else replaced++;
                return true;
            }).ToList();
            string draftId=Guid.NewGuid().ToString("N");
            motionDrafts.Store(draftId,new MotionDraft { Context=context,Edits=edits.ToArray(),Samples=samples,Checks=checks.ToArray(),
                Start=start,End=end,Boundaries=diagnostic.boundaries,
                PositionTolerance=tolerance.PositionMeters, RotationTolerance=tolerance.RotationDegrees });
            var unsatisfied=diagnostic.residuals.Where(r=>r.positionError>tolerance.PositionMeters || r.rotationError>tolerance.RotationDegrees).ToArray();
            var contactsSummary=diagnostic.residuals.Where(r=>r.contactStart.HasValue).GroupBy(r=>(r.track,r.contactStart)).Select(group=>{
                var pinned=group.Where(r=>r.weight>=1).ToArray();
                float travel=0;
                Vector3 Point(float[] p)=>new Vector3(p[0],p[1],p[2]);
                for(int i=1;i<pinned.Length;i++)
                    travel+=Vector3.Distance(Point(pinned[i-1].achieved),Point(pinned[i].achieved));
                return new { track=group.Key.track,startFrame=group.Key.contactStart,pinnedFrames=pinned.Length,
                    maxOffsetMeters=pinned.Length>0?pinned.Max(r=>r.contactOffset):null, travelMeters=travel };
            }).ToArray();
            return Json(new { draftId, startFrame=start,endFrame=end,editTarget="base", evaluationMode=MotionEvaluation,
                tracks=edits.GroupBy(e=>e.Track).Select(g=>new { track=g.Key, count=g.Count() }),
                chains=limbs.Select(p=>new { role=MotionRole(owner,p.Key), joints=p.Value.Bones.Select(b=>b.Track.Id) }),
                added,replaced,deleted,auxiliary, interpolation=spec.Interpolation,
                reduction=new { enabled=tolerance.Enabled,positionMeters=tolerance.PositionMeters,rotationDegrees=tolerance.RotationDegrees },
                reducedKeys=denseEdits.Count(ed=>ed.Value!=null)-candidateKeyCount,
                residuals=diagnostic.residuals.Where(r=>r.kind=="effector" || r.kind=="contact").Take(2000),
                unsatisfied=unsatisfied.Take(2000),unsatisfiedCount=unsatisfied.Length,boundaries=diagnostic.boundaries,contacts=contactsSummary,
                contactPoints=fixedFeet.Select(p=>new { role=MotionRole(owner,contacts[p.Key]),frame=start+p.Key.Start,
                    position=MotionVector(p.Value.world),alignFloor=p.Key.AlignFloor,method=p.Value.local==Vector3.zero?"ankleJointFallback":"toeJointEstimate" }),
                physics=physicsMode.ToString(),physicsMayAlter=owner.dynamicLinks.Where(d=>channels.ContainsKey(d.Bone)).Select(d=>d.Bone.Track.Id) });
        }

        static Dictionary<MotionTrack,MotionKeySamples> MotionSamples(MotionContext context,IEnumerable<KeyEdit> edits)
        {
            var tracks=context.Owner.modelTracks.ToDictionary(t=>t.Id);
            return edits.GroupBy(edit=>edit.Track).ToDictionary(g=>tracks[g.Key],g=>new MotionKeySamples(tracks[g.Key],g));
        }

        static HashSet<int> ReduceMotionFrames(KeyValuePair<int,BonePose>[][] bones,HashSet<int> protectedFrames,MotionReduction tolerance)
        {
            var keep=new HashSet<int> { bones[0][0].Key };
            int count=bones[0].Length;
            int left=0;
            while(left<count-1)
            {
                int right=left+1;
                while(right+1<count && right-left<16 && !protectedFrames.Contains(bones[0][right].Key))
                {
                    int candidate=right+1;
                    bool fits=bones.All(values=>{
                        if(Quaternion.Angle(values[left].Value.Rotation,values[candidate].Value.Rotation)>80f) return false;
                        for(int i=left+1;i<candidate;i++)
                        {
                            var actual=values[i].Value;
                            if(actual.Curves?.channels?.Any(c=>c.custom)==true || actual.PhysicsOff!=values[left].Value.PhysicsOff) return false;
                            var guess=BonePose.Blend(values[left].Value,values[candidate].Value,(i-left)/(float)(candidate-left));
                            if(Vector3.Distance(guess.Position,actual.Position)>tolerance.PositionMeters ||
                                Quaternion.Angle(guess.Rotation,actual.Rotation)>tolerance.RotationDegrees) return false;
                        }
                        return true;
                    });
                    if(!fits) break;
                    right=candidate;
                }
                keep.Add(bones[0][right].Key);left=right;
            }
            return keep;
        }

        bool CompareMotionSamples(MotionContext context,Dictionary<MotionTrack,MotionKeySamples> baseline,
            Dictionary<MotionTrack,MotionKeySamples> trial,int start,int end,MotionReduction tolerance)
        {
            var owner=context.Owner;
            var joints=MotionLandmarks(owner,context.Bones).Concat(owner.bones.Where(b=>baseline.ContainsKey(b.Track)))
                .Distinct().Select(b=>MotionJoint(owner,b)).ToArray();
            var positions=new Vector3[joints.Length];var rotations=new Quaternion[joints.Length];
            using(new MotionEvaluationScope(this))
            for(float at=start;at<=end;at+=.5f)
            {
                EvaluateMotionAt(at,baseline);
                for(int i=0;i<joints.Length;i++) joints[i].GetPositionAndRotation(out positions[i],out rotations[i]);
                EvaluateMotionAt(at,trial);
                for(int i=0;i<joints.Length;i++)
                    if(Vector3.Distance(joints[i].position,positions[i])>tolerance.PositionMeters ||
                        Quaternion.Angle(joints[i].rotation,rotations[i])>tolerance.RotationDegrees) return false;
            }
            return true;
        }
    }
}
