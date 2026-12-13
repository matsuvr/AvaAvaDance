using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using Ava.Extensions;

namespace AvaAvaDance
{
    public sealed partial class DanceApp
    {
        static bool LocalAsset(string path,string root)
        {
            if(root==null || !Path.GetFullPath(path).StartsWith(root,StringComparison.OrdinalIgnoreCase))return false;
            try{return File.Exists(BoundedFile.LocalFile(path));}
            catch(FileNotFoundException){return false;}
            catch(DirectoryNotFoundException){return false;}
        }
        static byte[] ReadLocalAsset(string path,string root,int limit)
        {
            if(root==null || !Path.GetFullPath(path).StartsWith(root,StringComparison.OrdinalIgnoreCase))throw new FileNotFoundException(path);
            return BoundedFile.Read(BoundedFile.LocalFile(path),limit);
        }
        SceneSnapshot SceneState()
        {
            var materials=EnumerateMaterials().ToLookup(entry=>entry.slot.ActorId,entry=>entry.slot.Id);
            var models=drawOrder.Select(a=>new SceneObject{Kind=OwnerKind.Model,Id=a.id,Name=a.label,Source=a.modelGuid,
                Visible=a.avatar.activeSelf,Selected=modelMode && actor==a,Tracks=a.modelTracks.Select(t=>t.Id).ToArray(),Materials=materials[a.id].ToArray()});
            var accessories=props.Select(p=>new SceneObject{Kind=OwnerKind.Accessory,Id=p.Data.id,Name=p.Data.name,Source=p.Data.name,
                Visible=p.Object.activeSelf && !p.Track.Current.Hidden,Selected=!modelMode && selectedTrack==p.Track,Tracks=new[]{p.Track.Id},Materials=materials[p.Data.id].ToArray()});
            return new SceneSnapshot{Document=documentGeneration,Assets=sourceRevision,ActiveTrack=selectedTrack?.Id,Objects=models.Concat(accessories).ToArray(),
                DrawOrder=drawOrder.Select(a=>a.id).ToArray(),CalculationOrder=calculationOrder.Select(a=>a.id).ToArray()};
        }
        void SelectSceneItem(string owner,string id)
        {
            var model=drawOrder.FirstOrDefault(a=>a.id==owner);
            var selected=id==null?null:EditableTracks().First(e=>e.owner==owner && e.track.Id==id).track;
            if(model!=null){ChooseMode(model.label);if(selected!=null)SelectTrack(selected);return;}
            if(owner!="scene")selected=props.First(p=>p.Data.id==owner).Track;
            ChangeMode(false);SelectTrack(selected??cameraTrack);
        }
        void EditSceneOrder(long document,string[] order,bool physics)
        {
            if(document!=documentGeneration || order==null)throw new InvalidOperationException("対象の作品が変更されています。");
            var list=physics?calculationOrder:drawOrder;var incoming=(string[])order.Clone();var previous=list.Select(a=>a.id).ToArray();
            if(previous.SequenceEqual(incoming))return;
            if(incoming.Length!=list.Count || !new HashSet<string>(incoming).SetEquals(previous))throw new InvalidDataException("モデルの順序が不正です。");
            void Apply(MotionTrack _,bool forward){
                var desired=forward?incoming:previous;
                var live=desired.Where(id=>list.Any(a=>a.id==id)).Concat(list.Where(a=>!desired.Contains(a.id)).Select(a=>a.id)).ToArray();
                RestoreOrder(list,live);
                if(physics){foreach(var model in calculationOrder)ClearSimulation(model);}else ApplyDrawOrder();
                RefreshActorUI();
            }
            Apply(cameraTrack,true);PushOperation(cameraTrack,Apply);
        }
        IEnumerable<SourceFiles> SourceFiles()
        {
            const int defaultLimit=64*1024*1024;
            string Prefix(string folder)=>folder.TrimEnd(Path.DirectorySeparatorChar)+Path.DirectorySeparatorChar;
            foreach(var owner in drawOrder){
                var asset=owner.modelAssets.FirstOrDefault(m=>m.Guid==owner.modelGuid);
                if(asset==null)continue;
                string container=asset.ContainerPath;
                string folder=!string.IsNullOrEmpty(container) && (Import.GltfAvatar.Supports(container) || IsController(container))
                    ?Path.GetDirectoryName(container):null;
                string root=folder??Path.Combine(Path.GetTempPath(),"ava-project-assets");
                string diskRoot=folder==null?null:Prefix(folder);
                var files=new Dictionary<string,byte[]>(StringComparer.OrdinalIgnoreCase);
                string modelPath=null;
                foreach(var entry in owner.modelAssets.Where(a=>a.HasAsset))
                {
                    string path;
                    try{path=BoundedFile.ResolveRelative(root,root,entry.Path);}
                    catch(ArgumentException){continue;}
                    catch(InvalidDataException){continue;}
                    files.TryAdd(path,entry.Data);
                    if(entry==asset)modelPath=path;
                }
                if(modelPath==null)continue;
                byte[] Read(string path,int limit)
                {
                    if(!files.TryGetValue(path,out var entry))return ReadLocalAsset(path,diskRoot,limit);
                    if(entry.Length>limit)throw new InvalidDataException("参照ファイルが大きすぎます。");
                    return (byte[])entry.Clone();
                }
                yield return new SourceFiles{Owner=owner.id,Name=owner.controller?.alias??owner.label,Asset=modelPath,Folder=root,
                    Exists=p=>files.ContainsKey(p) || LocalAsset(p,diskRoot),Read=p=>Read(p,defaultLimit),ReadBounded=Read};
            }
            foreach(var prop in props){
                string path=prop.Data.sourcePath;
                if(path==null)continue;
                string folder=Path.GetDirectoryName(path),diskRoot=Prefix(folder);
                yield return new SourceFiles{Owner=prop.Data.id,Name=prop.Data.name,Asset=path,Folder=folder,
                    Exists=p=>LocalAsset(p,diskRoot),Read=p=>ReadLocalAsset(p,diskRoot,defaultLimit),
                    ReadBounded=(p,limit)=>ReadLocalAsset(p,diskRoot,limit)};
            }
        }
    }
}
