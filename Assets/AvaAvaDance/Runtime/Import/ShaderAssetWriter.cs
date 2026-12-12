using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using AssetsTools.NET;
using AssetsTools.NET.Extra;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace AvaAvaDance.Import
{
    /// <summary>Writes player Shader objects using the versioned type tree in ShaderAssetSchema. The schema contains no GPU programs.</summary>
    internal sealed class ShaderAssetWriter : IDisposable
    {
        readonly AssetsManager manager=new();
        readonly BundleFileInstance bundle;
        readonly AssetsFileInstance assets;
        readonly AssetFileInfo prototype;
        readonly AssetTypeTemplateField shaderType;
        readonly JArray containers=new(), preload=new(), manifest=new();
        readonly string id="CAB-"+Guid.NewGuid().ToString("N");

        public ShaderAssetWriter(byte[] schema)
        {
            bundle=manager.LoadBundleFile(new MemoryStream(schema,false),"shader-schema",true);
            assets=manager.LoadAssetsFileFromBundle(bundle,0,false);
            prototype=assets.file.GetAssetsOfType(AssetClassID.Shader).Single();
            shaderType=manager.GetTemplateBaseField(assets,prototype);
            prototype.SetRemoved();
        }
        static void Fill(AssetTypeValueField field,JToken token)
        {
            if(token is JObject obj){
                foreach(var p in obj.Properties()){
                    var child=field[p.Name];
                    if(child.IsDummy)throw new InvalidDataException("Unknown shader asset field "+p.Name);
                    Fill(child,p.Value);
                }
            } else if(token is JArray || token.Type==JTokenType.Bytes){
                if(!field.TemplateField.IsArray){Fill(field["Array"],token);return;}
                if(field.TemplateField.ValueType==AssetValueType.ByteArray){field.AsByteArray=token.Type==JTokenType.Bytes?(byte[])token:token.Select(v=>(byte)v).ToArray();return;}
                field.Children.Clear();
                foreach(var element in (JArray)token){var child=ValueBuilder.DefaultValueFieldFromArrayTemplate(field);Fill(child,element);field.Children.Add(child);}
            } else switch(field.Value.ValueType){
                case AssetValueType.String:field.AsString=(string)token;break;
                case AssetValueType.Bool:field.AsBool=(bool)token;break;
                case AssetValueType.Float:field.AsFloat=(float)token;break;
                case AssetValueType.Int8:field.AsSByte=(sbyte)(int)token;break;
                case AssetValueType.UInt8:field.AsByte=(byte)token;break;
                case AssetValueType.Int16:field.AsShort=(short)token;break;
                case AssetValueType.UInt16:field.AsUShort=(ushort)token;break;
                case AssetValueType.Int32:field.AsInt=(int)token;break;
                case AssetValueType.UInt32:field.AsUInt=(uint)token;break;
                case AssetValueType.Int64:field.AsLong=(long)token;break;
                case AssetValueType.UInt64:field.AsULong=(ulong)token;break;
                default:throw new InvalidDataException("Shader asset type "+field.TypeName);
            }
        }

        void Address(string key,long fileId)
        {
            var pointer=new JObject{["m_PathID"]=fileId};
            containers.Add(new JObject{["first"]=key.ToLowerInvariant(),["second"]=new JObject{["preloadIndex"]=preload.Count,["preloadSize"]=1,["asset"]=pointer}});
            preload.Add(pointer.DeepClone());
        }

        public void Add(ShaderLabSource shader,JArray passes,List<byte[]> blobs,int stageCount,SortedDictionary<string,bool> keywords)
        {
            using var ms=new MemoryStream();
            using(var w=new BinaryWriter(ms,Encoding.UTF8,true)){
                int offset=4+12*blobs.Count;w.Write(blobs.Count);
                foreach(var b in blobs){w.Write(offset);w.Write(b.Length);w.Write(0);offset=checked(offset+b.Length);}
                foreach(var b in blobs)w.Write(b);
            }
            var raw=ms.ToArray();var compressed=LZ4ps.LZ4Codec.Encode32(raw,0,raw.Length);
            var definition=new JObject{["m_Name"]=shader.Name,["m_ParsedForm"]=new JObject{["m_Name"]=shader.Name,
                ["m_KeywordNames"]=new JArray(keywords.Keys),["m_KeywordFlags"]=new JArray(keywords.Values.Select(local=>local?1:0)),
                ["m_PropInfo"]=new JObject{["m_Props"]=shader.Properties},["m_SubShaders"]=new JArray(new JObject{["m_Passes"]=passes,["m_Tags"]=Tags(shader.Tags)})},
                ["platforms"]=new JArray(4),["offsets"]=new JArray((object)new JArray(0)),["compressedLengths"]=new JArray((object)new JArray(compressed.Length)),
                ["decompressedLengths"]=new JArray((object)new JArray(raw.Length)),["compressedBlob"]=compressed,["stageCounts"]=new JArray(stageCount),["m_ShaderIsBaked"]=true};
            var field=ValueBuilder.DefaultValueFieldFromTemplate(shaderType);
            Fill(field,definition);
            long fileId=manifest.Count+100;
            var info=new AssetFileInfo{PathId=fileId,TypeId=prototype.TypeId,TypeIdOrIndex=prototype.TypeIdOrIndex,ScriptTypeIndex=prototype.ScriptTypeIndex};
            info.SetNewData(field);assets.file.AssetInfos.Add(info);
            Address(shader.Path,fileId);
            var entry = new JObject{["guid"]=shader.Guid,["name"]=shader.Name,["assetPath"]=shader.Path};
            if (shader.DefaultTextures != null) entry["textureDefaults"] = shader.DefaultTextures.DeepClone();
            manifest.Add(entry);
        }
        internal static JObject Tags(Dictionary<string,string> dict)=>new JObject{["tags"]=new JArray(dict.Select(pair=>new JObject{
            ["first"]=pair.Key.Equals("Queue",StringComparison.OrdinalIgnoreCase)?"QUEUE":pair.Key,["second"]=pair.Value}))};

        public byte[] Finish(string sourceDigest)
        {
            var text=assets.file.GetAssetsOfType(AssetClassID.TextAsset).Single();
            var value=manager.GetBaseField(assets,text);
            value["m_Name"].AsString="avadance-shader-manifest";
            var header=new JObject{["schema"]=1,["unity"]="2022.3.22f1",["target"]="StandaloneWindows64",["pipeline"]="BuiltIn",["graphicsApi"]="Direct3D11",["shaders"]=manifest};
            if(sourceDigest!=null)header["variantSource"]=sourceDigest;
            value["m_Script"].AsString=header.ToString(Formatting.None);text.SetNewData(value);
            Address("avadance-shader-manifest",text.PathId);
            var bundleInfo=assets.file.GetAssetsOfType(AssetClassID.AssetBundle).Single();
            var root=manager.GetBaseField(assets,bundleInfo);
            Fill(root,new JObject{["m_Name"]=id,["m_AssetBundleName"]=id,["m_Container"]=new JArray(containers.OrderBy(c=>(string)c["first"],StringComparer.Ordinal)),["m_PreloadTable"]=preload});
            bundleInfo.SetNewData(root);
            var entry=bundle.file.BlockAndDirInfo.DirectoryInfos[0];
            entry.Name=id;entry.SetNewData(assets.file);
            using var output=new MemoryStream();using var writer=new AssetsFileWriter(output);
            bundle.file.Write(writer);return output.ToArray();
        }
        public void Dispose()=>manager.UnloadAll();
    }
}
