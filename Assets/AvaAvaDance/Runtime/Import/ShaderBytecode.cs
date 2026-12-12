using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using Newtonsoft.Json.Linq;

namespace AvaAvaDance.Import
{
    internal sealed class ShaderBytecode
    {
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int OpenInclude(IntPtr self,int kind,IntPtr name,IntPtr parent,out IntPtr data,out uint bytes);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int CloseInclude(IntPtr self,IntPtr data);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate IntPtr BlobData(IntPtr self);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate UIntPtr BlobSize(IntPtr self);
        [DllImport("d3dcompiler_47",CallingConvention=CallingConvention.StdCall,CharSet=CharSet.Ansi)]
        static extern int D3DCompile(byte[] source,UIntPtr length,string name,IntPtr defines,IntPtr includes,string entry,string target,uint flags,uint flags2,out IntPtr blob,out IntPtr errors);

        static T Method<T>(IntPtr obj,int index) where T:Delegate =>
            Marshal.GetDelegateForFunctionPointer<T>(Marshal.ReadIntPtr(Marshal.ReadIntPtr(obj),IntPtr.Size*index));
        static byte[] CopyBlob(IntPtr blob)
        {
            if(blob==IntPtr.Zero)return Array.Empty<byte>();
            try {
                var bytes=new byte[checked((int)Method<BlobSize>(blob,4)(blob).ToUInt64())];
                Marshal.Copy(Method<BlobData>(blob,3)(blob),bytes,0,bytes.Length);return bytes;
            } finally { Marshal.Release(blob); }
        }

        internal static string ResolveInclude(string origin, string part, Dictionary<string,byte[]> files)
        {
            string relative = origin.Substring(0,origin.LastIndexOf('/')+1) + part;
            foreach (var candidate in new[] { relative, part, "CGIncludes/"+part })
            {
                var pieces = new List<string>();
                foreach (string piece in candidate.Split('/'))
                {
                    if (piece.Length == 0 || piece == ".") continue;
                    if (piece != "..") pieces.Add(piece);
                    else if (pieces.Count != 0) pieces.RemoveAt(pieces.Count-1);
                    else break;
                }
                string key = string.Join("/",pieces);
                if (files.ContainsKey(key)) return key;
            }
            return null;
        }

        public static ShaderBytecode Compile(string source,string path,string entry,string stage,Dictionary<string,byte[]> files)
        {
            var opened=new Dictionary<IntPtr,(string path,int depth)>();
            string failure=null;
            int Open(IntPtr self,int kind,IntPtr name,IntPtr parent,out IntPtr data,out uint size)
            {
                data=IntPtr.Zero;size=0;
                try {
                    string part=Marshal.PtrToStringAnsi(name).Replace('\\','/');
                    var origin=opened.TryGetValue(parent,out var item)?item:(path,0);
                    if(origin.Item2>=64) throw new InvalidDataException("Include depth exceeds 64.");
                    string key=ResolveInclude(origin.Item1,part,files);
                    if(key!=null){
                        var bytes=files[key];
                        data=Marshal.AllocHGlobal(bytes.Length+1);Marshal.Copy(bytes,0,data,bytes.Length);
                        Marshal.WriteByte(data,bytes.Length,0);size=(uint)bytes.Length;opened.Add(data,(key,origin.Item2+1));return 0;
                    }
                    failure=part;return -1;
                } catch(Exception ex){failure=ex.Message;return -1;}
            }
            int Close(IntPtr self,IntPtr data){if(opened.Remove(data))Marshal.FreeHGlobal(data);return 0;}
            OpenInclude open=Open; CloseInclude close=Close;
            IntPtr table=Marshal.AllocHGlobal(2*IntPtr.Size),obj=Marshal.AllocHGlobal(IntPtr.Size);
            try {
                Marshal.WriteIntPtr(table,Marshal.GetFunctionPointerForDelegate(open));Marshal.WriteIntPtr(table,IntPtr.Size,Marshal.GetFunctionPointerForDelegate(close));Marshal.WriteIntPtr(obj,table);
                var input=Encoding.UTF8.GetBytes(ShaderKeywordSet.ForCompiler(source));
                int hr=D3DCompile(input,(UIntPtr)input.Length,path,IntPtr.Zero,obj,entry,stage+"_5_0",(1u<<12)|(1u<<15),0,out var blob,out var errors);
                string message=Encoding.UTF8.GetString(CopyBlob(errors)).TrimEnd('\0');var bytes=CopyBlob(blob);
                if(hr<0)throw new InvalidDataException(path+" ("+stage+"/"+entry+") "+string.Join("\n",message.Split('\n').Where(l=>l.Contains("error")).Take(3))+" "+failure);
                return new ShaderBytecode(bytes,stage);
            } finally {
                foreach(var pointer in opened.Keys)Marshal.FreeHGlobal(pointer);
                Marshal.FreeHGlobal(obj);Marshal.FreeHGlobal(table);GC.KeepAlive(open);GC.KeepAlive(close);
            }
        }

        readonly byte[] code;
        readonly int type;
        readonly List<(int channel,int semantic)> channels=new();
        readonly List<(string name,int slot,int size,JArray vectors,JArray matrices)> buffers=new();
        readonly List<(string name,int slot,int dim)> textures=new();
        readonly Dictionary<string,int> samplers=new(StringComparer.OrdinalIgnoreCase);
        int U(int offset)=>BitConverter.ToInt32(code,offset);
        int H(int offset)=>BitConverter.ToUInt16(code,offset);
        string Str(int at)=>Encoding.ASCII.GetString(code,at,Array.IndexOf(code,(byte)0,at)-at);

        ShaderBytecode(byte[] bytes,string stage)
        {
            code=bytes; type=stage switch {"vs"=>16,"ps"=>18,"gs"=>20,"hs"=>21,"ds"=>22,_=>throw new InvalidDataException(stage)};
            int reflection=0;
            for(int i=0;i<U(28);i++){
                int chunk=U(32+i*4);string tag=Encoding.ASCII.GetString(code,chunk,4);int pos=chunk+8;
                if(tag=="RDEF")reflection=pos;
                if(stage!="vs" || tag!="ISGN")continue;
                for(int j=0;j<U(pos);j++){
                    int s=pos+8+24*j; string name=Str(pos+U(s)).ToUpperInvariant();int index=U(s+4);
                    int channel=name switch {"POSITION"=>0,"NORMAL"=>1,"TANGENT"=>2,"COLOR"=>3,"TEXCOORD" when index<8=>4+index,_=>-1};
                    if(channel>=0)channels.Add((channel,channel<4?channel:channel+1));
                }
            }
            var slots=new Dictionary<string,int>();
            for(int i=0;i<U(reflection+8);i++){
                int s=reflection+U(reflection+12)+32*i;
                string name=Str(reflection+U(s));int kind=U(s+4),slot=U(s+20);
                if(kind==0)slots[name]=slot;
                else if(kind==3)samplers[name]=slot;
                else if(kind==2)textures.Add((name,slot,U(s+12) switch {4=>2,5=>5,8=>3,9=>4,10=>6,_=>2}));
            }
            for(int i=0;i<U(reflection);i++){
                int b=reflection+U(reflection+4)+24*i;string name=Str(reflection+U(b));if(!slots.TryGetValue(name,out int slot))continue;
                var vectors=new JArray();var matrices=new JArray();
                for(int j=0;j<U(b+4);j++){
                    int v=reflection+U(b+8)+40*j;
                    if((U(v+12)&2)==0)continue;
                    int t=reflection+U(v+16), cls=H(t),dtype=H(t+2);
                    if(cls>3)continue;
                    var param=new JObject{["name"]=Str(reflection+U(v)),["m_Index"]=U(v+4),["m_ArraySize"]=H(t+8),
                        ["m_Type"]=dtype switch {1=>4,2=>2,19=>3,_=>0}};
                    if(cls==2 || cls==3){param["m_RowCount"]=H(t+4);matrices.Add(param);}
                    else {param["m_Dim"]=H(t+6);vectors.Add(param);}
                }
                buffers.Add((name,slot,U(b+12),vectors,matrices));
            }
        }

        static byte[] Write(Action<BinaryWriter> action){using var ms=new MemoryStream();using var w=new BinaryWriter(ms);action(w);return ms.ToArray();}
        static void Pad(BinaryWriter w){while(w.BaseStream.Position%4!=0)w.Write((byte)0);}
        /// <summary>Unity 2022 stores program bindings in the serialized pass and bytecode in an indexed LZ4 segment. DX11 program data starts with a 38-byte resource header and ends with the vertex channel map.</summary>
        internal JObject Serialize(List<byte[]> blobs,Func<string,int> index)
        {
            var cbs=new JArray();var bindings=new JArray();var tex=new JArray();var inline=new JArray();var used=new HashSet<int>();
            foreach(var b in buffers){
                JArray Params(JArray array){var copy=(JArray)array.DeepClone();foreach(JObject p in copy){p["m_NameIndex"]=index((string)p["name"]);p.Remove("name");}return copy;}
                cbs.Add(new JObject{["m_NameIndex"]=index(b.name),["m_Size"]=b.size,["m_VectorParams"]=Params(b.vectors),["m_MatrixParams"]=Params(b.matrices),["m_IsPartialCB"]=true});
                bindings.Add(new JObject{["m_NameIndex"]=index(b.name),["m_Index"]=b.slot,["m_ArraySize"]=1});
            }
            foreach(var t in textures){
                bool found=samplers.TryGetValue("sampler"+t.name,out int slot) || samplers.TryGetValue(t.name,out slot);
                if(found)used.Add(slot);
                tex.Add(new JObject{["m_NameIndex"]=index(t.name),["m_Index"]=t.slot,["m_SamplerIndex"]=found?slot:-1,["m_Dim"]=t.dim});
            }
            foreach(var s in samplers.Where(s=>!used.Contains(s.Value))){
                string n=s.Key.ToLowerInvariant();int filter=n.Contains("point")?0:n.Contains("trilinear")?2:1;
                int wrap=n.Contains("clamp")?1:n.Contains("mirror")?2:0;
                inline.Add(new JObject{["bindPoint"]=s.Value,["sampler"]=filter|(wrap<<2)|(wrap<<4)|(wrap<<6)});
            }
            int par=blobs.Count;
            blobs.Add(Write(w=>{
                w.Write(202012090);w.Write(buffers.Count+1);w.Write(0);w.Write(0);w.Write(0);w.Write(0);
                foreach(var b in buffers){var key=Encoding.UTF8.GetBytes(b.name);w.Write(key.Length);w.Write(key);Pad(w);w.Write(b.size);w.Write(0);w.Write(0);}
                w.Write(0);
            }));
            int program=blobs.Count;
            blobs.Add(Write(w=>{
                w.Write(202012090);w.Write(type);w.Write(0);w.Write(0);w.Write(0);w.Write(0);w.Write(0);
                w.Write(code.Length+38);w.Write((byte)2);
                w.Write((byte)(textures.Count==0?0:textures.Max(t=>t.slot)+1));w.Write((byte)(buffers.Count==0?0:buffers.Max(b=>b.slot)+1));
                w.Write((byte)(samplers.Count==0?0:samplers.Values.Max()+1));w.Write(new byte[34]);w.Write(code);Pad(w);
                w.Write(channels.Aggregate(0,(mask,c)=>mask|(1<<c.channel)));w.Write(channels.Count);
                foreach(var c in channels){w.Write(c.channel);w.Write(c.semantic);}
            }));
            var sub=new JObject{["m_BlobIndex"]=program,["m_ShaderRequirements"]=33,["m_GpuProgramType"]=type};
            return new JObject{["m_CommonParameters"]=new JObject{["m_ConstantBuffers"]=cbs,["m_ConstantBufferBindings"]=bindings,["m_TextureParams"]=tex,["m_Samplers"]=inline},
                ["m_PlayerSubPrograms"]=new JArray(new JArray(),new JArray(),new JArray(),new JArray(sub)),
                ["m_ParameterBlobIndices"]=new JArray(new JArray(),new JArray(),new JArray(),new JArray(par))};
        }
    }
}
