using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Newtonsoft.Json.Linq;

namespace AvaAvaDance.Import
{
    internal sealed class ShaderLabCompiler
    {
        readonly Dictionary<string,byte[]> files;
        readonly Dictionary<string,byte[]> compilerFiles;
        readonly Dictionary<string,ShaderLabSource.Pass> named=new(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<ShaderLabSource.Pass,ShaderKeywordSet> declarations=new();
        readonly Dictionary<(ShaderLabSource.Pass,string,string),ShaderBytecode> compiled=new();
        readonly Dictionary<string,ShaderLabSource> shaders=new(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string,ShaderLabSource> unavailable = new(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, InvalidDataException> parseFailures = new(StringComparer.OrdinalIgnoreCase);
        internal string[] UnsupportedSurfaceShaders(ISet<string> targets) => unavailable.Values
            .Where(s => s.UsesSurfaceProgram && (targets == null || targets.Contains(s.Guid))).Select(s => s.Name).ToArray();
        static readonly (string pragma,string stage,string field,int bit)[] Stages={
            ("vertex","vs","progVertex",2),("fragment","ps","progFragment",4),("geometry","gs","progGeometry",8),
            ("hull","hs","progHull",16),("domain","ds","progDomain",32)};
        public ShaderLabCompiler(Dictionary<string,byte[]> files,Dictionary<string,string> sources)
        {
            this.files=files;
            compilerFiles = new Dictionary<string,byte[]>(files,StringComparer.OrdinalIgnoreCase);
            foreach (var file in files)
            {
                var text = Encoding.UTF8.GetString(file.Value);
                if (text.StartsWith("\uFEFF", StringComparison.Ordinal) || text.Contains("include_with_pragmas"))
                    compilerFiles[file.Key] = Encoding.UTF8.GetBytes(ShaderKeywordSet.ForCompiler(text.TrimStart('\uFEFF')));
            }
            foreach(var item in sources){
                ShaderLabSource shader;
                try
                {
                    shader = ShaderLabSource.Parse(item.Key, item.Value, Encoding.UTF8.GetString(files[item.Key]));
                    if (files.TryGetValue(item.Key+".meta",out var meta)) shader.ReadTextureDefaults(Encoding.UTF8.GetString(meta));
                }
                catch (Exception ex) when (ex is InvalidDataException or ArgumentException or FormatException or OverflowException)
                {
                    parseFailures.Add(item.Value, new InvalidDataException(item.Key + ": " + ex.Message, ex));
                    continue;
                }
                if(!shader.Passes.Any())
                {
                    unavailable.Add(shader.Guid,shader);
                    continue;
                }
                shaders.Add(shader.Guid,shader);
                foreach(var pass in shader.Passes.Where(p=>p.Name!=null))named[shader.Name+"/"+pass.Name]=pass;
            }
        }

        public byte[] Build(byte[] schema,CancellationToken token,string sourceDigest,string onlyGuid=null,IReadOnlyList<string> keywords=null,ISet<string> targetGuids=null)
        {
            var requested=new HashSet<string>(keywords??Array.Empty<string>(),StringComparer.Ordinal);
            bool IsTarget(string id) => (onlyGuid == null || string.Equals(onlyGuid, id, StringComparison.OrdinalIgnoreCase)) &&
                (targetGuids == null || targetGuids.Contains(id));
            foreach (var failure in parseFailures)
                if (IsTarget(failure.Key)) throw failure.Value;
            foreach (var shader in unavailable.Values)
            {
                if (!IsTarget(shader.Guid)) continue;
                if (!string.IsNullOrEmpty(shader.RequiredPipeline))
                    throw new NotSupportedException(shader.Name+" は "+shader.RequiredPipeline+" 用です。AvaAvaDance には Built-in Render Pipeline 版のパッケージを読み込んでください。");
                if (targetGuids != null || onlyGuid != null)
                    throw new NotSupportedException(shader.Name+" の描画パスを生成できません。");
            }
            int count=0;
            using var writer=new ShaderAssetWriter(schema);
            foreach(var shader in onlyGuid==null ? shaders.Values.AsEnumerable() : new[]{shaders[onlyGuid]}){
                if (targetGuids != null && !targetGuids.Contains(shader.Guid)) continue;
                var shaderKeywords=new SortedDictionary<string,bool>(StringComparer.Ordinal);
                var passes=new JArray();var blobs=new List<byte[]>();int maxStages=0;
                foreach(var declared in shader.Passes){
                    token.ThrowIfCancellationRequested();
                    var pass=declared;
                    if(pass.Use!=null && !named.TryGetValue(pass.Use,out pass))throw new InvalidDataException(shader.Name+" needs UsePass "+declared.Use);
                    if(pass.Grab!=null){passes.Add(new JObject{["m_Type"]=2,["m_TextureName"]=pass.Grab});continue;}
                    if(string.Equals(pass.Mode,"Never",StringComparison.OrdinalIgnoreCase))continue;
                    if(pass.Code==null)throw new InvalidDataException(shader.Name+" contains a fixed-function Pass without HLSL.");
                    if(!declarations.TryGetValue(pass,out var groups)){
                        groups=new ShaderKeywordSet(ShaderKeywordSet.WithPragmas(pass.Code,pass.Path,files));
                        declarations.Add(pass,groups);
                    }
                    foreach(var k in groups.Local)
                        shaderKeywords[k.Key]=k.Value && (!shaderKeywords.TryGetValue(k.Key,out bool local) || local);
                    var ids=new Dictionary<string,int>(StringComparer.Ordinal);
                    int Index(string s){if(!ids.TryGetValue(s,out int i))ids.Add(s,i=ids.Count);return i;}
                    var definition=new JObject{["m_State"]=State(pass,shader.Tags),["m_Tags"]=ShaderAssetWriter.Tags(pass.Tags),["m_Platforms"]=new JArray(4)};
                    int mask=0,num=0;
                    foreach(var stage in Stages){
                        var pragma=Regex.Match(pass.Code,@"(?m)^\s*#\s*pragma\s+"+stage.pragma+@"\s+(\w+)");
                        if(!pragma.Success)continue;
                        var selected=groups.Select(stage.pragma,requested,"DIRECTIONAL");
                        var key=(pass,stage.stage,string.Join(" ",selected));
                        if(!compiled.TryGetValue(key,out var code)){
                            string mode=(pass.Mode??"").ToUpperInvariant();
                            var target=Regex.Match(pass.Code,@"(?m)^\s*#\s*pragma\s+target\s+(\d)\.(\d)\b");
                            string level=target.Success?target.Groups[1].Value+target.Groups[2].Value:"25";
                            string defines="#define UNITY_PBS_USE_BRDF1 1\n#define SHADER_API_D3D11 1\n#define SHADER_API_DESKTOP 1\n#define UNITY_VERSION 202239\n#define SHADER_TARGET "+level+"\n#define SHADER_STAGE_"+stage.pragma.ToUpperInvariant()+" 1\n";
                            if(!groups.Local.ContainsKey("DIRECTIONAL"))defines+="#define DIRECTIONAL 1\n";
                            defines+=groups.Declarations(selected);
                            if(mode.Length>0)defines+="#define UNITY_PASS_"+mode+" 1\n";
                            if(mode=="SHADOWCASTER")defines+="#define SHADOWS_DEPTH 1\n";
                            string source=defines+"#include \"HLSLSupport.cginc\"\n#include \"UnityShaderVariables.cginc\"\n#include \"UnityShaderUtilities.cginc\"\n"+pass.Code;
                            code=ShaderBytecode.Compile(source,pass.Path,pragma.Groups[1].Value,stage.stage,compilerFiles);
                            compiled.Add(key,code);
                        }
                        definition[stage.field]=code.Serialize(blobs,Index);mask|=stage.bit;num++;
                    }
                    if((mask&6)!=6)throw new InvalidDataException(shader.Name+" needs explicit vertex and fragment programs.");
                    definition["m_ProgramMask"]=mask;
                    definition["m_NameIndices"]=new JArray(ids.OrderBy(i=>i.Key,StringComparer.Ordinal).Select(i=>new JObject{["first"]=i.Key,["second"]=i.Value}));
                    passes.Add(definition);maxStages=Math.Max(maxStages,num);
                }
                if(maxStages==0)continue;
                writer.Add(shader,passes,blobs,maxStages,shaderKeywords);count++;
            }
            if(count==0)throw new InvalidDataException("対応する Built-in ShaderLab パスがありません。");
            return writer.Finish(sourceDigest);
        }

        static JObject State(ShaderLabSource.Pass p,Dictionary<string,string> subTags)
        {
            var tags=new Dictionary<string,string>(subTags,StringComparer.OrdinalIgnoreCase);
            foreach(var tag in p.Tags)tags[tag.Key]=tag.Value;
            var state=new JObject{["m_Name"]=p.Name??"",["m_Tags"]=ShaderAssetWriter.Tags(tags),["fogMode"]=-1};
            JObject Value(string key,int fallback,string choices="",int i=0)
            {
                if(!p.States.TryGetValue(key,out var values))return new JObject{["val"]=fallback};
                string val=values[Math.Min(i,values.Length-1)];
                if(val.StartsWith("["))return new JObject{["name"]=val.Trim('[',']')};
                if(float.TryParse(val,NumberStyles.Float,CultureInfo.InvariantCulture,out float number))return new JObject{["val"]=number};
                if(key=="ColorMask")return new JObject{["val"]=(val.IndexOf("R",StringComparison.OrdinalIgnoreCase)>=0?8:0)|(val.IndexOf("G",StringComparison.OrdinalIgnoreCase)>=0?4:0)|(val.IndexOf("B",StringComparison.OrdinalIgnoreCase)>=0?2:0)|(val.IndexOf("A",StringComparison.OrdinalIgnoreCase)>=0?1:0)};
                int value=Array.FindIndex(choices.Split(' '),s=>s.Equals(val,StringComparison.OrdinalIgnoreCase));
                if(value<0)throw new InvalidDataException("Unsupported ShaderLab state "+key+" "+val);
                return new JObject{["val"]=value};
            }
            const string onOff="Off On",cmp="Off Never Less Equal LEqual Greater NotEqual GEqual Always";
            state["culling"]=Value("Cull",2,"Off Front Back");state["zClip"]=Value("ZClip",1,onOff);
            state["zTest"]=Value("ZTest",4,cmp);state["zWrite"]=Value("ZWrite",1,onOff);state["alphaToMask"]=Value("AlphaToMask",0,onOff);
            state["offsetFactor"]=Value("Offset",0);state["offsetUnits"]=Value("Offset",0,"",1);
            const string blend="Zero One DstColor SrcColor OneMinusDstColor SrcAlpha OneMinusSrcColor DstAlpha OneMinusDstAlpha SrcAlphaSaturate OneMinusSrcAlpha";
            bool enabled=p.States.TryGetValue("Blend",out var blendArgs) && !blendArgs[0].Equals("Off",StringComparison.OrdinalIgnoreCase);
            JObject Blend(int i)=>enabled?Value("Blend",0,blend,blendArgs.Length==2?i%2:i):new JObject{["val"]=i%2==0?1:0};
            var rt=new JObject{["srcBlend"]=Blend(0),["destBlend"]=Blend(1),["srcBlendAlpha"]=Blend(2),["destBlendAlpha"]=Blend(3),
                ["blendOp"]=Value("BlendOp",0,"Add Sub RevSub Min Max"),["blendOpAlpha"]=Value("BlendOp",0,"Add Sub RevSub Min Max",1),["colMask"]=Value("ColorMask",15)};
            for(int i=0;i<8;i++)state["rtBlend"+i]=rt.DeepClone();
            state["stencilRef"]=Value("StencilRef",0);state["stencilReadMask"]=Value("StencilReadMask",255);state["stencilWriteMask"]=Value("StencilWriteMask",255);
            foreach(string face in new[]{"","Front","Back"}){
                var ops=new JObject();
                foreach(string op in new[]{"Comp","Pass","Fail","ZFail"}){
                    string key="Stencil"+op;
                    if(p.States.ContainsKey(key+face))key+=face;
                    ops[op=="ZFail"?"zFail":op.ToLowerInvariant()]=op=="Comp"?Value(key,8,cmp):Value(key,0,"Keep Zero Replace IncrSat DecrSat Invert IncrWrap DecrWrap");
                }
                state["stencilOp"+face]=ops;
            }
            foreach(var value in state.Descendants().OfType<JObject>().Where(v=>v["val"]!=null && v["name"]==null).ToArray())value["name"]="<noninit>";
            return state;
        }
    }
}
