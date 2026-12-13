using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;

namespace AvaAvaDance.Import
{
    internal sealed class ShaderLabSource
    {
        internal sealed class Pass
        {
            public string Name, Mode, Code, Use, Grab, Path;
            public readonly Dictionary<string,string[]> States = new(StringComparer.OrdinalIgnoreCase);
            public readonly Dictionary<string,string> Tags = new(StringComparer.OrdinalIgnoreCase);
        }

        public string Name, Guid, Path, RequiredPipeline;
        public bool UsesSurfaceProgram;
        public readonly JArray Properties = new();
        public JArray DefaultTextures { get; private set; }

        public void ReadTextureDefaults(string meta)
        {
            var values = new Dictionary<string,JObject>(StringComparer.Ordinal);
            bool active = false, locked = false;
            using var reader = new StringReader(meta);
            for (string line; (line = reader.ReadLine()) != null;)
            {
                if (line.StartsWith("  - ",StringComparison.Ordinal))
                {
                    if (!active) continue;
                    var match = Regex.Match(line,@"^  - ([A-Za-z_]\w{0,127}):\s*\{fileID:\s*2800000,\s*guid:\s*([0-9a-fA-F]{32}),");
                    if (match.Success)
                    {
                        string name = match.Groups[1].Value;
                        values[name] = new JObject{["property"]=name,["guid"]=match.Groups[2].Value,["locked"]=locked};
                    }
                }
                else
                {
                    locked = line.TrimEnd() == "  nonModifiableTextures:";
                    active = locked || line.TrimEnd() == "  defaultTextures:";
                }
            }
            if (values.Count > 256) throw new InvalidDataException("Too many shader texture defaults.");
            if (values.Count > 0) DefaultTextures = new JArray(values.Values);
        }
        public readonly List<Pass> Passes = new();
        public readonly Dictionary<string,string> Tags = new(StringComparer.OrdinalIgnoreCase);
        static readonly Regex Tokens = new Regex(@"""(?:\\.|[^""\\])*""|//[^\r\n]*|/\*[\s\S]*?\*/|\b(?:CG|HLSL)(?:INCLUDE|PROGRAM)\b[\s\S]*?\bEND(?:CG|HLSL)\b|\[[^\]\r\n]+\]|[^\s{}(),=""\[\]]+|[{}(),=]", RegexOptions.CultureInvariant);
        static string Unquote(string s) => s.Trim('"');
        static float Number(string s) => float.Parse(s, NumberStyles.Float, CultureInfo.InvariantCulture);

        sealed class Reader
        {
            readonly string[] tokens;
            int pos;
            public Reader(string text)
            {
                tokens = Tokens.Matches(text).Cast<Match>().Select(m=>m.Value)
                    .Where(t=>!t.StartsWith("//") && !t.StartsWith("/*")).ToArray();
            }
            public string Peek => pos < tokens.Length ? tokens[pos] : null;
            public string Read() => pos < tokens.Length ? tokens[pos++] : throw new InvalidDataException("Unexpected end of ShaderLab.");
            public bool Eat(string t) { if (!string.Equals(Peek,t,StringComparison.OrdinalIgnoreCase)) return false; pos++; return true; }
            public void Need(string t) { if (!Eat(t)) throw new InvalidDataException("Expected " + t + " near " + Peek); }
            public void SkipBlock() { int depth=1; while (depth>0) { var t=Read(); if(t=="{") depth++; if(t=="}") depth--; } }
        }

        public static ShaderLabSource Parse(string path, string guid, string text)
        {
            var s = new ShaderLabSource { Path=path, Guid=guid };
            var r = new Reader(text.TrimStart('\uFEFF'));
            r.Need("Shader"); s.Name=Unquote(r.Read()); r.Need("{");
            string includes="";
            bool hasSub=false;
            while(!r.Eat("}"))
            {
                string t=r.Read();
                if(t.Equals("Properties",StringComparison.OrdinalIgnoreCase)) s.ReadProperties(r);
                else if(t.StartsWith("HLSLINCLUDE") || t.StartsWith("CGINCLUDE")) includes+="\n"+Program(t);
                else if(t=="SubShader")
                {
                    r.Need("{");
                    if(hasSub) { r.SkipBlock(); continue; }
                    bool surface = s.ReadSub(r,includes);
                    if (s.Tags.TryGetValue("RenderPipeline",out var pipeline) && !string.IsNullOrEmpty(pipeline))
                        s.RequiredPipeline = pipeline;
                    else if (!surface)
                    {
                        s.RequiredPipeline = null;
                        hasSub = true;
                        continue;
                    }
                    else s.UsesSurfaceProgram = true;
                    s.Tags.Clear();
                    s.Passes.Clear();
                }
                else if(t.Equals("Fallback",StringComparison.OrdinalIgnoreCase)) r.Read();
                else if(t=="{") r.SkipBlock();
            }
            return s;
        }

        static string Program(string t)
        {
            int start=t.IndexOfAny(new[]{' ','\r','\n','\t'});
            return t.Substring(start,t.LastIndexOf("END",StringComparison.Ordinal)-start);
        }

        static void ReadTags(Reader r, Dictionary<string,string> tags)
        {
            r.Need("{");
            while(!r.Eat("}")) { string name=Unquote(r.Read()); r.Need("="); tags[name]=Unquote(r.Read()); }
        }

        bool ReadSub(Reader r, string includes)
        {
            bool surface = false;
            var state=new Pass();
            while(!r.Eat("}"))
            {
                string t=r.Read();
                if(t=="Tags") ReadTags(r,Tags);
                else if(t.StartsWith("HLSLINCLUDE") || t.StartsWith("CGINCLUDE")) includes+="\n"+Program(t);
                else if(t.StartsWith("CGPROGRAM") || t.StartsWith("HLSLPROGRAM"))
                {
                    if (!Regex.IsMatch(t,@"(?m)^\s*#\s*pragma\s+surface\b"))
                        throw new InvalidDataException("SubShader needs explicit GPU passes: "+Path);
                    surface = true;
                }
                else if(t=="UsePass") Passes.Add(new Pass { Use=Unquote(r.Read()) });
                else if(t=="GrabPass")
                {
                    r.Need("{"); string name=r.Peek?.StartsWith("\"") == true ? Unquote(r.Read()) : ""; r.SkipBlock();
                    Passes.Add(new Pass { Grab=name });
                }
                else if(t=="Pass")
                {
                    r.Need("{"); var pass=new Pass { Path=Path };
                    foreach(var pair in state.States) pass.States.Add(pair.Key,pair.Value);
                    while(!r.Eat("}"))
                    {
                        string key=r.Read();
                        if(key=="Name") pass.Name=Unquote(r.Read());
                        else if(key=="Tags") ReadTags(r,pass.Tags);
                        else if(key.StartsWith("CGPROGRAM") || key.StartsWith("HLSLPROGRAM")) pass.Code=includes+"\n"+Program(key);
                        else ReadState(r,key,pass);
                    }
                    pass.Tags.TryGetValue("LightMode",out pass.Mode);
                    if (pass.Code == null && pass.States.TryGetValue("ColorMask", out var mask) && mask[0] == "0")
                        pass.Code = "#pragma vertex vert\n#pragma fragment frag\n#include \"UnityCG.cginc\"\n" +
                            "float4 vert(float4 vertex : POSITION) : SV_POSITION { return UnityObjectToClipPos(vertex); }\n" +
                            "float4 frag() : SV_Target { return 0; }\n";
                    Passes.Add(pass);
                }
                else ReadState(r,t,state);
            }
            return surface;
        }

        static void ReadState(Reader r,string key,Pass pass)
        {
            switch(key.ToLowerInvariant())
            {
                case "cull": case "zwrite": case "zclip": case "ztest": case "alphatomask": case "colormask":
                    pass.States[key]=new[]{r.Read()}; break;
                case "offset": case "blend": case "blendop":
                    var args=new List<string>{r.Read()};
                    if(key.Equals("Offset",StringComparison.OrdinalIgnoreCase)) { r.Need(","); args.Add(r.Read()); }
                    else if(!args[0].Equals("Off",StringComparison.OrdinalIgnoreCase)) {
                        bool blend=key.Equals("Blend",StringComparison.OrdinalIgnoreCase);
                        if(blend) args.Add(r.Read());
                        if(r.Eat(",")) { args.Add(r.Read()); if(blend) args.Add(r.Read()); }
                    }
                    pass.States[key]=args.ToArray(); break;
                case "stencil":
                    r.Need("{"); while(!r.Eat("}")) { var name=r.Read(); pass.States["Stencil"+name]=new[]{r.Read()}; } break;
                case "{": r.SkipBlock(); break;
            }
        }

        void ReadProperties(Reader r)
        {
            r.Need("{"); var names=new HashSet<string>();
            while(!r.Eat("}"))
            {
                var attrs=new JArray();
                while(r.Peek?.StartsWith("[")==true) attrs.Add(r.Read().Trim('[',']'));
                string name=r.Read(); r.Need("("); string label=Unquote(r.Read()); r.Need(",");
                string type=r.Read().ToLowerInvariant();
                float[] values=new float[4]; string texture="";
                if(type=="range"){r.Need("(");values[1]=Number(r.Read());r.Need(",");values[2]=Number(r.Read());r.Need(")");}
                r.Need(")"); r.Need("=");
                if(r.Eat("(")){ int n=0;do { float value=Number(r.Read()); if(n<4) values[n++]=value; }while(r.Eat(","));r.Need(")"); }
                else if(r.Peek?.StartsWith("\"") == true) {texture=Unquote(r.Read());if(r.Eat("{")) r.SkipBlock();}
                else values[0]=Number(r.Read());
                if(!names.Add(name))continue;
                int dim=type switch {"2d"=>2,"3d"=>3,"cube"=>4,"2darray"=>5,"cubearray"=>6,_=>1};
                int kind=type switch {"color"=>0,"vector"=>1,"range"=>3,"integer"=>5,_=>dim==1?2:4};
                int flags=0;
                foreach(string attr in attrs) flags|=attr.ToLowerInvariant() switch {"hideininspector"=>1,"perrendererdata"=>2,"noscaleoffset"=>4,"normal"=>8,"hdr"=>16,"gamma"=>32,"maintexture"=>128,"maincolor"=>256,_=>0};
                var prop=new JObject { ["m_Name"]=name,["m_Description"]=label,["m_Attributes"]=attrs,["m_Type"]=kind,["m_Flags"]=flags,
                    ["m_DefTexture"]=new JObject { ["m_DefaultName"]=texture,["m_TexDim"]=dim }};
                for(int i=0;i<4;i++)prop["m_DefValue["+i+"]"]=values[i];
                Properties.Add(prop);
            }
        }
    }
}
