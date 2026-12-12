using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace AvaAvaDance
{
    public sealed partial class DanceApp
    {
        sealed class MotionResidual
        {
            public int frame;
            public int? contactStart;
            public string role,track,kind;
            public float weight,positionError;
            public float? rotationError,contactOffset;
            public float[] target, achieved, targetRotation, achievedRotation;
        }

        sealed class MotionPreviewMesh : IDisposable
        {
            readonly SkinnedMeshRenderer source;
            readonly bool originalHidden;
            readonly GameObject snapshot;
            readonly Mesh mesh;
            readonly MeshRenderer renderer;

            internal MotionPreviewMesh(SkinnedMeshRenderer source)
            {
                this.source=source;
                originalHidden=source.forceRenderingOff;
                snapshot=new GameObject("Motion preview mesh") { layer=source.gameObject.layer,hideFlags=HideFlags.HideAndDontSave };
                snapshot.SetActive(false);
                snapshot.transform.SetParent(source.transform,false);
                mesh=new Mesh { hideFlags=HideFlags.HideAndDontSave };
                snapshot.AddComponent<MeshFilter>().sharedMesh=mesh;
                renderer=snapshot.AddComponent<MeshRenderer>();
                renderer.sharedMaterials=source.sharedMaterials;
                renderer.sortingLayerID=source.sortingLayerID;
                renderer.sortingOrder=source.sortingOrder;
                renderer.receiveShadows=source.receiveShadows;
                var properties=new MaterialPropertyBlock();
                source.GetPropertyBlock(properties);renderer.SetPropertyBlock(properties);
            }

            internal void Bake()
            {
                bool visible=!originalHidden && source.enabled && source.gameObject.activeInHierarchy;
                snapshot.SetActive(visible);
                if(!visible) return;
                source.BakeMesh(mesh);
                source.forceRenderingOff=true;
            }

            public void Dispose()
            {
                source.forceRenderingOff=originalHidden;
                snapshot.SetActive(false);
                Destroy(snapshot);Destroy(mesh);
            }
        }

        static MotionResidual MeasureMotionCheck(Actor owner,MotionCheck check)
        {
            var joint=MotionJoint(owner,check.Bone);
            var achieved=joint.TransformPoint(check.LocalPoint);
            return new MotionResidual { frame=check.Frame,contactStart=check.ContactStart,role=MotionRole(owner,check.Bone),track=check.Bone.Track.Id,
                kind=check.Kind,weight=check.Weight,positionError=check.CheckPosition?Vector3.Distance(check.Position,achieved):0,
                rotationError=check.Rotation.HasValue?Quaternion.Angle(check.Rotation.Value,joint.rotation):null,
                contactOffset=check.ContactPosition.HasValue?Vector3.Distance(check.ContactPosition.Value,achieved):null,
                target=check.CheckPosition?MotionVector(check.Position):null,achieved=MotionVector(achieved),
                targetRotation=check.Rotation.HasValue?MotionRotation(check.Rotation.Value):null,achievedRotation=MotionRotation(joint.rotation) };
        }

        (MotionResidual[] residuals,object[] boundaries) ReadMotionDiagnostics(MotionContext context,
            Dictionary<MotionTrack,MotionKeySamples> samples,IEnumerable<MotionCheck> checks,int start,int end)
        {
            var owner=context.Owner;
            var bones=MotionLandmarks(owner,context.Bones).Concat(owner.bones.Where(b=>samples.ContainsKey(b.Track))).Distinct().ToArray();
            using var scope=new MotionEvaluationScope(this);
            var residuals=checks.GroupBy(c=>c.Frame).SelectMany(group=>{
                EvaluateMotionAt(group.Key,samples);
                return group.Select(c=>MeasureMotionCheck(owner,c)).ToArray();
            }).ToArray();
            var boundaries=new[]{start,end}.Select(at=>{
                EvaluateMotionAt(at,null);
                var reference=bones.Select(b=>{
                    var joint=MotionJoint(owner,b);return (joint.position,joint.rotation);
                }).ToArray();
                EvaluateMotionAt(at,samples);
                return (object)new { frame=at, differences=bones.Select((b,i)=>{
                    var joint=MotionJoint(owner,b);
                    return new { track=b.Track.Id,role=MotionRole(owner,b),positionMeters=Vector3.Distance(joint.position,reference[i].position),
                        rotationDegrees=Quaternion.Angle(joint.rotation,reference[i].rotation) };
                }).ToArray() };
            }).ToArray();
            return (residuals,boundaries);
        }

        MotionDraft FindMotionDraft(string id)
        {
            if(id!=null && motionDrafts.TryGetValue(id,out var draft)) return draft;
            throw new MotionRequestError("unknown_draft","Compile a motion draft before preview or apply.",new { draftId=id });
        }

        JToken ApplyMotionDraft(string id)
        {
            var draft=FindMotionDraft(id);
            VerifyMotionContext(draft.Context);
            ApplyMotionChanges(draft.Context.Document,draft.Edits);
            var tracks=draft.Context.Owner.modelTracks.ToDictionary(t=>t.Id);
            var result=Json(new { draftId=id, applied=true,document=documentGeneration, owner=draft.Context.Owner.id, appliedKeys=draft.Edits.Length,
                tracks=draft.Edits.Select(e=>e.Track).Distinct().Select(t=>new { track=t,revision=tracks[t].Revision }),undo=undo.Count });
            motionReceipts.Add(id,result);
            motionDrafts.Remove(id);
            return result.DeepClone();
        }

        JToken PreviewMotion(JObject args)
        {
            var id=(string)args["draftId"];
            var draft=id==null?null:FindMotionDraft(id);
            if(draft!=null) VerifyMotionContext(draft.Context);
            var owner=draft?.Context.Owner??MotionOwner((string)args["owner"]);
            if((string)args["owner"] is string requested && owner.id!=requested)
                throw new ArgumentException("Owner does not match the draft.");
            int[] frames=MotionFrames(args,draft==null?new[]{frame}:new[]{draft.Start,draft.End},8);
            int size=(int?)args["size"]??480;
            string view=(string)args["view"]??"current";
            CheckMotionSpace(view,"current","front","side");
            bool fit=(bool?)args["fit"]??view!="current";
            bool images=(bool?)args["images"]??true;
            if(size<96 || size>640) throw new ArgumentException("Preview size must be in 96..640.");
            if(images && previewCamera==null) throw new MotionRequestError("no_camera","Open the desktop workspace first.");
            var bones=draft?.Context.Bones??MotionBones(owner);
            var targets=MotionFilter(args,bones,MotionLandmarks(owner,bones));
            var rows=new List<object>();
            var png=new List<string>();
            var checks=(draft?.Checks??Array.Empty<MotionCheck>()).ToLookup(c=>c.Frame);
            using(new MotionEvaluationScope(this))
            {
                var camera=previewCamera;
                var savedPosition=camera==null?Vector3.zero:camera.transform.position;
                var savedRotation=camera==null?Quaternion.identity:camera.transform.rotation;
                bool savedProjection=camera!=null && camera.orthographic;
                float savedOrtho=camera==null?0:camera.orthographicSize;
                float savedAspect=camera==null?0:camera.aspect;
                float savedFar=camera==null?0:camera.farClipPlane;
                var savedTarget=camera==null?null:camera.targetTexture;
                var savedDepth=camera==null?default:camera.depthTextureMode;
                int savedScreen=screenMode;
                var meshes=new List<MotionPreviewMesh>();
                RenderTexture target=null;
                try
                {
                    if(images)
                    {
                        motionPreviewRender=true;screenMode=0;UpdateScreenMaterials();
                        foreach(var skin in drawOrder.SelectMany(a=>a.avatar.GetComponentsInChildren<SkinnedMeshRenderer>(true)))
                            if(skin.sharedMesh!=null) meshes.Add(new MotionPreviewMesh(skin));
                        var aspect=fit?1f:Mathf.Clamp(savedAspect,.25f,4);
                        int width=aspect>=1?size:Mathf.RoundToInt(size*aspect);
                        int height=aspect<=1?size:Mathf.RoundToInt(size/aspect);
                        target=RenderTexture.GetTemporary(width,height,24,RenderTextureFormat.ARGB32);
                        camera.targetTexture=target;
                        camera.aspect=width/(float)height;
                    }
                    foreach(int at in frames)
                    {
                        EvaluateMotionAt(at,draft?.Samples);
                        rows.Add(new { frame=at, modelSpace=MotionBasis(ModelMotionSpace(owner)), landmarks=MotionTransforms(owner,targets),
                            residuals=checks[at].Select(c=>MeasureMotionCheck(owner,c)).ToArray() });
                        if(!images) continue;
                        foreach(var mesh in meshes) mesh.Bake();
                        if(fit || view!="current") FrameMotionCamera(owner,view,fit);
                        PreparePostEffects();
                        camera.Render();
                        png.Add((string)McpImage(target,size));
                    }
                }
                finally
                {
                    if(images)
                    {
                        foreach(var mesh in meshes) mesh.Dispose();
                        camera.transform.SetPositionAndRotation(savedPosition,savedRotation);
                        camera.targetTexture=savedTarget;
                        camera.aspect=savedAspect;
                        camera.orthographic=savedProjection;
                        camera.orthographicSize=savedOrtho;
                        camera.farClipPlane=savedFar;
                        camera.depthTextureMode=savedDepth;
                        motionPreviewRender=false;screenMode=savedScreen;UpdateScreenMaterials();
                        PreparePostEffects();
                        if(target!=null) RenderTexture.ReleaseTemporary(target);
                    }
                }
            }
            return Json(new { draftId=id, owner=owner.id, evaluationMode=MotionEvaluation,view,fit,
                frames=rows, png, boundaries=draft?.Boundaries,
                tolerances=draft==null?null:new { positionMeters=draft.PositionTolerance,rotationDegrees=draft.RotationTolerance } });
        }

        void FrameMotionCamera(Actor owner,string view,bool fit)
        {
            var basis=ModelMotionSpace(owner);
            var camera=previewCamera;
            var bounds=new Bounds(basis.Origin,Vector3.zero);
            var renderers=owner.avatar.GetComponentsInChildren<Renderer>(true).Where(r=>r.enabled).ToArray();
            if(renderers.Length>0)
            {
                bounds=renderers[0].bounds;
                foreach(var renderer in renderers.Skip(1)) bounds.Encapsulate(renderer.bounds);
            }
            foreach(var bone in owner.bones)
                if(bone.RigJointIndex>=0) bounds.Encapsulate(bone.Joint.position);
            var rotation=view=="current"?camera.transform.rotation:
                Quaternion.LookRotation(basis.Rotation*(view=="front"?Vector3.back:Vector3.left),Vector3.up);
            var radius=Mathf.Max(.05f,bounds.extents.magnitude);
            if(!fit)
            {
                float distance=Vector3.Distance(camera.transform.position,bounds.center);
                camera.transform.SetPositionAndRotation(bounds.center-rotation*Vector3.forward*distance,rotation);
                return;
            }
            camera.transform.SetPositionAndRotation(bounds.center-rotation*Vector3.forward*(radius*2+camera.nearClipPlane),rotation);
            camera.orthographic=true;
            camera.orthographicSize=radius*1.12f/Mathf.Min(1,camera.aspect);
            camera.farClipPlane=Mathf.Max(camera.farClipPlane,radius*4+camera.nearClipPlane);
        }
    }
}
