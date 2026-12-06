using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Ava.Extensions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace AvaAvaDance
{
    public sealed partial class DanceApp
    {
        const string MotionEvaluation = "kinematicAfterIKExternalParentsVrmConstraints";
        const int MotionMaxDuration = 900;
        const int MotionMaxTracks = 64;
        const int MotionContextCount = 8;
        const int MotionDraftCount = 8;
        const int TimelineFps = 30;

        sealed class MotionRequestError : ArgumentException
        {
            internal readonly string Code;
            internal readonly object Details;
            internal MotionRequestError(string code, string message, object details = null) : base(message)
            { Code=code; Details=details; }
        }

        sealed class MotionContext
        {
            internal long Document;
            internal Actor Owner;
            internal int Start, End, Last;
            internal string[] Configuration;
            internal Dictionary<MotionTrack,long> Revisions;
            internal Dictionary<string,BoneBinding> Bones;
        }

        sealed class MotionDraft
        {
            internal MotionContext Context;
            internal KeyEdit[] Edits;
            internal Dictionary<MotionTrack,MotionKeySamples> Samples;
            internal MotionCheck[] Checks;
            internal int Start, End;
            internal object[] Boundaries;
            internal float PositionTolerance, RotationTolerance;
        }

        sealed class MotionCache<T>
        {
            readonly int limit;
            readonly Dictionary<string,T> values=new();
            readonly LinkedList<string> order=new();
            internal MotionCache(int limit) { this.limit=limit; }
            internal bool TryGetValue(string id,out T value)=>values.TryGetValue(id,out value);
            internal void Store(string id,T value)
            {
                values.Add(id,value);
                order.AddLast(id);
                if(order.Count>limit) Remove(order.First.Value);
            }
            internal void Remove(string id)
            {
                values.Remove(id);
                order.Remove(id);
            }
        }

        readonly MotionCache<MotionContext> motionContexts = new(MotionContextCount);
        readonly MotionCache<MotionDraft> motionDrafts = new(MotionDraftCount);
        readonly Dictionary<string,JToken> motionReceipts = new();
        bool motionPreviewRender;

        async Task<JToken> McpMotion(string tool, JObject args)
        {
            try
            {
                string draftId = (string)args["draftId"];
                if (tool=="motion_apply" && draftId!=null && motionReceipts.TryGetValue(draftId,out var receipt))
                    return receipt.DeepClone();
                if (!McpCanEdit || dragging || playing)
                    throw new MotionRequestError("busy","Stop playback and finish the current edit, dialog or operation.");
                switch(tool)
                {
                    case "motion_context": return ReadMotionContext(args);
                    case "motion_compile": return await CompileMotion(args);
                    case "motion_preview": return PreviewMotion(args);
                    case "motion_apply": return ApplyMotionDraft(draftId);
                    default: throw new ArgumentException("Unknown motion tool.");
                }
            }
            catch (MotionRequestError ex) { return Json(new { error=new { code=ex.Code, message=ex.Message, details=ex.Details } }); }
            catch (JsonException ex) { return Json(new { error=new { code="invalid_input", message=ex.Message } }); }
            catch (ArgumentException ex) { return Json(new { error=new { code="invalid_input", message=ex.Message } }); }
        }

        Actor MotionOwner(string id) => drawOrder.FirstOrDefault(a=>id==a.id && a.avatar!=null)
            ?? throw new MotionRequestError("unknown_model","Choose an owner from ava_state(scene).",new { owner=id });

        Dictionary<string,BoneBinding> MotionBones(Actor owner)
        {
            var bones=new Dictionary<string,BoneBinding>(StringComparer.OrdinalIgnoreCase);
            foreach(var bone in owner.bones) bones.Add(bone.Track.Id,bone);
            foreach(var group in owner.bones.GroupBy(b=>SnapshotBoneRole(owner,b),StringComparer.OrdinalIgnoreCase))
                if(group.Key!=null && group.Count()==1) bones.TryAdd(group.Key,group.Single());
            return bones;
        }

        HashSet<string> MotionDependencies(Actor owner)
        {
            var ids=new HashSet<string>{owner.id};
            bool changed;
            do
            {
                changed=false;
                foreach(var link in externalParents)
                    if(ids.Contains(link.owner)) changed|=ids.Add(link.parentOwner);
            } while(changed);
            return ids;
        }

        string[] MotionConfiguration(HashSet<string> dependencies)
        {
            return calculationOrder.Where(a=>dependencies.Contains(a.id)).Select(a=>Json(new {
                a.id, model=a.avatar.GetInstanceID(), a.ignoreVrmNodeConstraints, a.placementScale,
                position=MotionVector(a.placementPosition), angles=MotionVector(a.placementAngles),
                chains=a.ikChains.Select(c=>new { handle=c.Handle.Track.Id, upper=c.Upper.GetInstanceID(),
                    lower=c.Lower==null?0:c.Lower.GetInstanceID(), tip=c.Tip.GetInstanceID() })
            }).ToString(Formatting.None)).Concat(externalParents.Where(l=>dependencies.Contains(l.owner))
                .Select(link=>JsonUtility.ToJson(link))).ToArray();
        }

        IEnumerable<MotionTrack> MotionInputs(HashSet<string> dependencies) =>
            calculationOrder.Where(a=>dependencies.Contains(a.id)).SelectMany(a=>a.modelTracks)
                .Where(t=>t is MotionTrack<BonePose> || t is MotionTrack<SwitchPose>);

        void VerifyMotionContext(MotionContext context)
        {
            if (context.Document!=documentGeneration)
                throw new MotionRequestError("stale_document","The document changed. Request a new motion context.",new { document=documentGeneration });
            var dependencies=MotionDependencies(context.Owner);
            var tracks=MotionInputs(dependencies).ToDictionary(t=>t.Id);
            var changes=context.Revisions.Where(p=>!tracks.TryGetValue(p.Key.Id,out var track) || track!=p.Key || track.Revision!=p.Value)
                .Select(p=>new { track=p.Key.Id, before=(long?)p.Value, after=tracks.TryGetValue(p.Key.Id,out var track)?(long?)track.Revision:null })
                .Concat(tracks.Values.Where(t=>!context.Revisions.ContainsKey(t)).Select(t=>new { track=t.Id,before=(long?)null,after=(long?)t.Revision }))
                .Distinct().ToArray();
            var configuration=MotionConfiguration(dependencies);
            bool sceneChanged=!context.Configuration.SequenceEqual(configuration);
            if (sceneChanged || changes.Length>0 || context.Last!=LastFrame())
                throw new MotionRequestError("stale_context","Motion dependencies changed. Request a new motion context.",
                    new { tracks=changes, sceneChanged, removed=sceneChanged?context.Configuration.Except(configuration):null,
                        added=sceneChanged?configuration.Except(context.Configuration):null,lastFrame=LastFrame() });
        }

        static BoneBinding MotionBone(Dictionary<string,BoneBinding> bones,string reference,string input)
        {
            if (reference!=null && bones.TryGetValue(reference,out var binding)) return binding;
            throw new MotionRequestError("unknown_bone","Use a unique role or track ID from ava_motion_context.",new { input, reference });
        }

        static float[] MotionVector(Vector3 value)=>new[]{value.x,value.y,value.z};
        static float[] MotionRotation(Quaternion value)=>new[]{value.x,value.y,value.z,value.w};
        static float[] MotionMatrix(Matrix4x4 value)=>Enumerable.Range(0,16).Select(i=>value[i/4,i%4]).ToArray();
        static Transform MotionJoint(Actor owner,BoneBinding bone)=>bone.MotionRole=="root"?owner.avatar.transform:bone.Joint;
        static string MotionRole(Actor owner,BoneBinding bone)
        {
            var role=SnapshotBoneRole(owner,bone);
            return string.IsNullOrEmpty(role)?null:char.ToLowerInvariant(role[0])+role.Substring(1);
        }

        readonly struct MotionSpace
        {
            internal readonly Vector3 Origin;
            internal readonly Quaternion Rotation;
            internal MotionSpace(Vector3 origin,Quaternion rotation) { Origin=origin; Rotation=rotation; }
            internal Vector3 Point(Vector3 meters)=>Origin+Rotation*meters;
        }

        static MotionSpace ModelMotionSpace(Actor owner) =>
            new(owner.avatar.transform.position,owner.avatar.transform.rotation*owner.motionFacing);

        static object MotionBasis(MotionSpace space)=>new {
            origin=MotionVector(space.Origin), rotation=MotionRotation(space.Rotation),
            right=MotionVector(space.Rotation*Vector3.right), up=MotionVector(space.Rotation*Vector3.up),
            forward=MotionVector(space.Rotation*Vector3.forward)
        };

        static BoneBinding[] MotionLandmarks(Actor owner,Dictionary<string,BoneBinding> bones) =>
            new[]{"root","hips","head","leftHand","rightHand","leftFoot","rightFoot"}
                .Where(bones.ContainsKey).Select(role=>bones[role]).Distinct().ToArray();

        static object MotionTransforms(Actor owner,IEnumerable<BoneBinding> bones) => bones.Select(b=>{
            var joint=MotionJoint(owner,b);
            return new { track=b.Track.Id,role=MotionRole(owner,b),
                position=MotionVector(joint.position),rotation=MotionRotation(joint.rotation) };
        }).ToArray();

        static Vector3 FootPoint(Actor owner,BoneBinding bone)
        {
            string role=MotionRole(owner,bone);
            var toe=role=="leftFoot"?HumanBodyBones.LeftToes:HumanBodyBones.RightToes;
            if(owner.humanBones==null || !owner.humanBones.TryGetValue(toe,out var joint)) return Vector3.zero;
            var local=bone.Joint.InverseTransformPoint(joint.position);
            return local;
        }

        static object MotionMeasurements(Actor owner,Dictionary<string,BoneBinding> bones)
        {
            var space=ModelMotionSpace(owner);
            Vector3? At(string role)=>bones.TryGetValue(role,out var b)?MotionJoint(owner,b).position:null;
            float? Length(string a,string b,string c)=>At(a) is Vector3 x && At(b) is Vector3 y && At(c) is Vector3 z
                ? Vector3.Distance(x,y)+Vector3.Distance(y,z):null;
            var points=new[]{"head","hips","leftShoulder","rightShoulder","leftHand","rightHand","leftFoot","rightFoot"}
                .Where(r=>At(r).HasValue).ToDictionary(r=>r,r=>MotionVector(At(r).Value));
            var feet=new[]{"leftFoot","rightFoot"}.Where(bones.ContainsKey).ToDictionary(r=>r,r=>{
                var bone=bones[r];var local=FootPoint(owner,bone);
                return new { position=MotionVector(bone.Joint.TransformPoint(local)),local=MotionVector(local),
                    method=local==Vector3.zero?"ankleJointFallback":"toeJointEstimate" };
            });
            var renderers=owner.avatar.GetComponentsInChildren<Renderer>(true).Where(r=>r.enabled).ToArray();
            float? height=renderers.Length==0?null:renderers.Max(r=>r.bounds.max.y)-renderers.Min(r=>r.bounds.min.y);
            return new { height, heightMethod="rendererWorldBounds", model=MotionBasis(space), landmarks=points, soles=feet,
                leftArm=Length("leftUpperArm","leftLowerArm","leftHand"),rightArm=Length("rightUpperArm","rightLowerArm","rightHand"),
                leftLeg=Length("leftUpperLeg","leftLowerLeg","leftFoot"),rightLeg=Length("rightUpperLeg","rightLowerLeg","rightFoot") };
        }

        JToken ReadMotionContext(JObject args)
        {
            var owner=MotionOwner((string)args["owner"]);
            int start=(int?)args["startFrame"]??frame,end=(int?)args["endFrame"]??start;
            if(start<0 || end<start || end>MaxFrame) throw new ArgumentException("Invalid absolute frame range.");
            var bones=MotionBones(owner);
            var targets=MotionFilter(args,bones,MotionLandmarks(owner,bones));
            var frames=MotionFrames(args,new[]{start},32);
            int limit=(int?)args["keyLimit"]??8;
            int offset=(int?)args["keyOffset"]??0;
            if (limit<0 || limit>32 || offset<0) throw new ArgumentException("Invalid key page.");
            var dependencies=MotionDependencies(owner);
            var context=new MotionContext { Document=documentGeneration, Owner=owner, Start=start,End=end,Last=LastFrame(),
                Configuration=MotionConfiguration(dependencies), Revisions=MotionInputs(dependencies).ToDictionary(t=>t,t=>t.Revision),Bones=bones };
            var jointTracks=owner.bones.ToDictionary(b=>b.Joint,b=>b.Track.Id);
            string JointTrack(Transform joint)=>joint!=null && jointTracks.TryGetValue(joint,out var id)?id:null;
            var tracks=owner.bones.Select(b=>{
                var parent=owner.bones.FirstOrDefault(p=>p.Joint==b.Joint.parent);
                var parentJoint=b.Joint.parent;
                return new { track=b.Track.Id,role=MotionRole(owner,b),name=b.Track.Name,parentTrack=parent?.Track.Id,
                    jointIndex=b.RigJointIndex, parentJointIndex=parentJoint!=null && owner.rigJointIndices.TryGetValue(parentJoint,out int index)?index:-1,
                    restPosition=MotionVector(b.RestPosition),restRotation=MotionRotation(b.RestRotation),editingBasis=MotionRotation(b.EditingBasis),
                    localScale=MotionVector(MotionJoint(owner,b).localScale), revision=b.Track.Revision,
                    layers=b.Track.Layers.Select(l=>new { l.id,l.name,l.muted,l.group,
                        clips=l.clips.Select(c=>new { c.id,c.parent,c.source,c.start,end=c.EndFrame,c.sourceStart,c.sourceEnd,
                            c.rate,c.weight,c.muted,c.repeat,c.infinite,c.fadeIn,c.fadeOut }) }).ToArray() };
            }).ToArray();
            var keys=targets.Select(b=>{
                var fs=b.Track.Frames;
                int before=MotionPreviousKey(fs,start), last=MotionPreviousKey(fs,end+1);
                int index=(int)Math.Min(last+1,(long)before+1+offset);
                var page=Enumerable.Range(index,Math.Min(limit+1,last+1-index)).Select(i=>fs[i]).ToArray();
                var selected=(before>=0?new[]{fs[before]}:Array.Empty<int>()).Concat(page.Take(limit))
                    .Concat(last+1<fs.Count?new[]{fs[last+1]}:Array.Empty<int>());
                return new { track=b.Track.Id, nextOffset=page.Length>limit?(int?)(offset+limit):null,
                    keys=limit==0?null:selected.Select(f=>new { frame=f,value=ToKey(b.Track.KeyAt(f)) }).ToArray() };
            }).ToArray();
            object measurement;
            object[] samples;
            using (new MotionEvaluationScope(this))
            {
                EvaluateMotionAt(start,null);
                measurement=MotionMeasurements(owner,bones);
                samples=frames.Select(at=>{
                    EvaluateMotionAt(at,null);
                    return new { frame=at, modelSpace=MotionBasis(ModelMotionSpace(owner)), evaluated=MotionTransforms(owner,targets),
                        tracks=targets.Select(b=>new { track=b.Track.Id,sampled=ToKey(b.Track.Current),baseSample=ToKey(b.Track.BaseValue(at)) }).ToArray(),
                        ik=owner.ikChains.Select(c=>new { handle=c.Handle.Track.Id, enabled=owner.modelSwitch.Current.Enabled(c.Handle.Track.Name) }).ToArray() };
                }).ToArray();
            }
            string id=Guid.NewGuid().ToString("N");
            motionContexts.Store(id,context);
            return Json(new { contextId=id, schemaVersion=1, evaluationMode=MotionEvaluation, modes=new[]{"world","modelStart","modelFrame","localDelta","anatomicalDelta"},
                document=context.Document, model=new { owner.id,owner.label, placement=MotionVector(owner.placementPosition),
                    angles=MotionVector(owner.placementAngles), scale=owner.placementScale,rigToSceneRowMajor=MotionMatrix(owner.rigToScene) },
                frame,fps=TimelineFps,minFrame=0,maxFrame=MaxFrame,lastFrame=context.Last,startFrame=start,endFrame=end,
                floor=new { position=MotionVector(propFloor),normal=new[]{0,1,0},physicsEnabled=physicalFloor },
                measurements=measurement,tracks,keys,samples,
                roles=bones.Where(p=>p.Key!=p.Value.Track.Id).ToDictionary(p=>MotionRole(owner,p.Value),p=>p.Value.Track.Id),
                ik=owner.ikChains.Select(c=>new { handle=c.Handle.Track.Id,upper=JointTrack(c.Upper),
                    lower=JointTrack(c.Lower),tip=JointTrack(c.Tip),switchTrack=owner.modelSwitch.Id }),
                constraints=new { vrm=owner.vrmNodeConstraints!=null, enabled=!owner.ignoreVrmNodeConstraints,
                    tracks=owner.bones.Where(b=>owner.vrmNodeConstraints?.Joints.Contains(b.Joint)==true).Select(b=>b.Track.Id),
                    externalParents=externalParents.Where(l=>l.owner==owner.id || l.parentOwner==owner.id)
                        .Select(l=>new { l.owner,l.track,l.parentOwner,l.parentTrack }) },
                revisions=context.Revisions.Select(p=>new { track=p.Key.Id,revision=p.Value }) });
        }

        static int[] MotionFrames(JObject args,int[] defaults,int limit)
        {
            var frames=args["frames"]?.ToObject<int[]>()??defaults;
            if(frames.Length<1 || frames.Length>limit || frames.Any(at=>at<0 || at>MaxFrame))
                throw new ArgumentException($"Provide 1 to {limit} absolute frames in the timeline range.");
            return frames.Distinct().ToArray();
        }

        static BoneBinding[] MotionFilter(JObject args,Dictionary<string,BoneBinding> bones,BoneBinding[] defaults)
        {
            var names=args["bones"]?.ToObject<string[]>();
            if(names==null) return defaults;
            if(names.Length>MotionMaxTracks) throw new ArgumentException("Too many bones.");
            return names.Select(name=>MotionBone(bones,name,"bones")).Distinct().ToArray();
        }

        sealed class MotionEvaluationScope : IDisposable
        {
            readonly DanceApp app;
            readonly (MotionTrack track,object current)[] tracks;
            readonly (Transform joint,Vector3 position,Quaternion rotation,Vector3 scale)[] transforms;
            readonly (GameObject avatar,bool visible)[] avatars;

            internal MotionEvaluationScope(DanceApp app)
            {
                this.app=app;
                tracks=app.calculationOrder.SelectMany(a=>a.modelTracks).Select(t=>(t,t.CurrentValue)).ToArray();
                transforms=app.calculationOrder.SelectMany(a=>a.avatar.GetComponentsInChildren<Transform>(true))
                    .Select(t=>(t,t.localPosition,t.localRotation,t.localScale)).ToArray();
                avatars=app.calculationOrder.Select(a=>(a.avatar,a.avatar.activeSelf)).ToArray();
            }

            public void Dispose()
            {
                foreach(var entry in tracks) entry.track.Restore(entry.current);
                foreach(var owner in app.calculationOrder) EvaluateMotionVrm(owner);
                foreach(var entry in transforms)
                {
                    entry.joint.SetLocalPositionAndRotation(entry.position,entry.rotation);
                    entry.joint.localScale=entry.scale;
                }
                foreach(var entry in avatars)
                    if(entry.avatar.activeSelf!=entry.visible) entry.avatar.SetActive(entry.visible);
                app.visibilityToggle.SetValueWithoutNotify(app.actor.avatar!=null && app.actor.avatar.activeSelf);
            }
        }

        static void EvaluateMotionVrm(Actor owner)
        {
            if(owner.vrmNodeConstraints!=null) ApplyVrmNodeConstraints(owner);
            else owner.vrm?.Runtime.Process();
        }

        void EvaluateMotionAt(float at,Dictionary<MotionTrack,MotionKeySamples> overrides,Action beforeIK=null,Action afterIK=null)
        {
            ForEachActor(calculationOrder,()=>{
                foreach(var track in actor.modelTracks)
                    if(overrides!=null && overrides.TryGetValue(track,out var samples)) track.Restore(samples.At(at));
                    else track.Seek(at);
            });
            beforeIK?.Invoke();
            ForEachActor(calculationOrder,()=>SolveIK());
            afterIK?.Invoke();
            ApplyLinks();
            foreach(var owner in calculationOrder) EvaluateMotionVrm(owner);
        }
    }
}
