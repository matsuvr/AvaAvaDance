using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Ava.Extensions;
using Ava.SurfaceEffects;

static class WindowChecks
{
    sealed class Lease:IDisposable
    {
        Action close;
        public Lease(Action close=null){this.close=close;}
        public void Dispose()=>Interlocked.Exchange(ref close,null)?.Invoke();
    }
    sealed class Host:IPluginContext,IPluginRegistrar,IDesktopFormHost
    {
        public string PackageDirectory {get;set;}
        public string SettingsDirectory=>PackageDirectory;
        public long DocumentGeneration=>1;
        readonly object sync=new object();byte[] state;
        public byte[] ReadState(){lock(sync)return state;}
        public void WriteState(byte[] value){lock(sync)state=value;}
        public void Report(string message){Console.WriteLine(message);}
        readonly ConcurrentQueue<Action> pending=new();
        public void Post(Action operation)=>pending.Enqueue(operation);
        public void Pump(){while(pending.TryDequeue(out var operation))operation();}
        public DesktopForm Form;
        public bool SupportsDesktopForms=>true;
        public IDisposable OpenForm(DesktopForm form){
            if(Form!=null)throw new InvalidOperationException("Duplicate assignment form");
            Form=form;
            return new Lease(()=>{Form=null;form.Closed();});
        }
        public void ConfirmForm(string title,string message,Action accept)=>throw new NotSupportedException();
        public string PickFile(string title,string extension,bool save)=>throw new NotSupportedException();
        public bool Execute(string id){if(!commands.TryGetValue(id,out var action))return false;action();return true;}
        public bool CanExecute(string id)=>commands.ContainsKey(id);
        public IDisposable KeepActive()=>new Lease();
        public IDisposable ObserveProjects(Action<string> opened,Action<string> saved)=>new Lease();
        public IDisposable AddSurfaceProvider(ISurfaceProvider provider)=>new Lease();
        public MaterialSlot[] Materials()=>new[]{new MaterialSlot{ActorName="人物",ActorId="rig",Id="rig/0",MaterialName="ボディ"}};
        internal readonly Dictionary<string,Action> commands=new();
        public IDisposable AddShortcut(string command,string chord)=>new Lease();
        public IDisposable AddCommand(string id,string menu,string caption,Action execute,Func<bool> available,Func<bool> check){commands[id]=execute;return new Lease();}
        public RigProfile[] ReadRigs(string path)=>throw new NotSupportedException();
    }

    public static void Assignments(string directory)
    {
        var host=new Host{PackageDirectory=directory};
        using var effect=new EffectPlugin();
        effect.Register(host);effect.Activate(host);
        host.Execute("ava.mme.assign");host.Execute("ava.mme.assign");
        var form=host.Form;
        void Press(string label){
            var item=form.Controls.Single(c=>c.Text==label && c.Kind=="button");
            if(!item.Enabled)throw new InvalidOperationException("Disabled: "+label);
            form.Input(item.Id,"activate","",1);
        }
        Press("サブセット展開");
        var material=form.Controls.Single(c=>c.Text.Trim()=="ボディ");
        form.Input(material.Id,"set","True",1);
        var paint=Path.Combine(directory,"paint.fx");
        File.WriteAllText(paint,"float4 Tint():COLOR{return float4(1,0,1,1);} technique Main{pass A{PixelShader=compile ps_3_0 Tint();}}");
        form.DropFile(paint);
        if(!SpinWait.SpinUntil(()=>{
            host.Pump();
            return EffectSettings.Decode(host.ReadState()).rows.Any(row=>row.slot=="rig/0" && row.source?.Contains("Tint")==true);
        },10000))throw new Exception("Dropped effect was not assigned to the material");
        form.DropFile(paint);Press("解除");
        Press("非表示/表示");Press("更新");
        var checkpoint=host.ReadState();
        var row=EffectSettings.Decode(checkpoint).rows.Single();
        if(row.visible || row.mode!="none")throw new Exception("Incorrect assignment checkpoint");
        Press("非表示/表示");Press("キャンセル");
        effect.CloseAsync().GetAwaiter().GetResult();host.Pump();
        if(host.Form!=null || !host.ReadState().SequenceEqual(checkpoint))
            throw new Exception("Closing did not cancel pending work and restore the applied checkpoint");
        effect.Deactivate();
        Console.WriteLine("PASS desktop effect assignments, file drop, cancellation and shutdown");
    }

    public static void FileBoundaries(string directory)
    {
        string root=Directory.CreateDirectory(Path.Combine(directory,"effect")).FullName;
        string child=Directory.CreateDirectory(Path.Combine(root,"child")).FullName;
        string main=Path.Combine(root,"main.fx"), shared=Path.Combine(root,"common.fx");
        File.WriteAllText(main,"/*\n#include \"comment.fx\"\n*/\n#include \"child/nested.fx\"\n");
        File.WriteAllText(Path.Combine(root,"comment.fx"),"float commentOnly = 7;");
        File.WriteAllText(Path.Combine(child,"nested.fx"),"#include \"../common.fx\"\n");
        File.WriteAllText(shared,"float sharedValue = 1;");
        string source=EffectCompiler.Source(main);
        if(!source.Contains("sharedValue") || source.Contains("commentOnly"))throw new Exception("Include parsing did not respect comments");
        foreach(string name in new[]{"../outside.fx",shared,"child/data.fx:stream"})
        {
            try {BoundedFile.ResolveRelative(root,root,name);throw new Exception("Invalid reference was accepted");}
            catch(InvalidDataException){}
        }
        using(var oversized=File.OpenWrite(shared))oversized.SetLength(16L*1024*1024+1);
        try {EffectCompiler.Source(main);throw new Exception("Oversized include was accepted");}
        catch(InvalidDataException){}
        Console.WriteLine("PASS effect include containment and bounded reads");
    }

    public static void NativeHeaders()
    {
        using var file=new MemoryStream();using var writer=new BinaryWriter(file);
        writer.Write(0x45464b53);writer.Write(0);writer.Write(1);writer.Write(2);writer.Write((ushort)'a');writer.Write((ushort)0);
        var effect=file.ToArray();
        Ava.Effekseer.EffectFile.Validate(effect);
        try {Ava.Effekseer.EffectFile.Validate(effect[..^2]);throw new Exception("Truncated Effekseer path was accepted");}
        catch(InvalidDataException){}
        var dds=new byte[144];
        void Set(int offset,uint value)=>System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(dds.AsSpan(offset),value);
        Set(0,0x20534444);Set(4,124);Set(12,4);Set(16,4);Set(76,32);
        DdsHeader.Validate(dds);
        Set(16,32768);
        try {DdsHeader.Validate(dds);throw new Exception("Out-of-range DDS dimensions were accepted");}
        catch(InvalidDataException){}
        Console.WriteLine("PASS bounded Effekseer and DDS headers");
    }

    public static void RestoredAssignments(string directory)
    {
        const string embedded="float4 Tint():COLOR{return float4(1,0,1,1);} technique Main{pass A{PixelShader=compile ps_3_0 Tint();}}";
        string file=Path.Combine(directory,"changed.fx");
        File.WriteAllText(file,embedded.Replace("1,0,1,1","0,1,0,1"));
        var saved=new EffectSettings();
        saved.rows.Add(new Assignment{slot="rig/0",mode="effect",source=embedded,path=file,dependencies=new[]{file}});
        var host=new Host{PackageDirectory=directory};
        var serializer=new System.Runtime.Serialization.Json.DataContractJsonSerializer(typeof(EffectSettings));
        using var oldFormat=new MemoryStream();serializer.WriteObject(oldFormat,saved);
        host.WriteState(oldFormat.ToArray());
        var portable=EffectSettings.Decode(saved.Encode()).rows.Single();
        if(portable.path!="changed.fx" || portable.dependencies!=null || saved.rows[0].path!=file)
            throw new Exception("Effect export leaked a path or changed the live assignment");
        using var effect=new EffectPlugin();
        effect.Register(host);effect.Activate(host);
        try
        {
            var slot=host.Materials().Single();
            var pass=effect.Resolve(slot).Passes.Single();
            host.Execute("ava.mme.reload");
            if(effect.Resolve(slot).Passes.Single()!=pass || !EffectSettings.Decode(host.ReadState()).rows.Single().source.Equals(embedded))
                throw new Exception("Restored assignment reloaded an external source");
            Console.WriteLine("PASS restored effect assignment keeps embedded source");
        }
        finally {effect.Deactivate();}
        saved.rows[0].images=new[]{new ImageAsset{resource="valid.png",bytes=Convert.FromBase64String(
            "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+jF2sAAAAASUVORK5CYII=")}};
        if(EffectSettings.Decode(saved.Encode()).rows.Single().images.Length!=1)throw new Exception("Valid PNG was not restored");
        saved.rows[0].images=new[]{new ImageAsset{resource="invalid.png",bytes=new byte[]{1,2,3}}};
        try {EffectSettings.Decode(saved.Encode());throw new Exception("Invalid embedded texture was accepted");}
        catch(InvalidDataException){}
    }

    public static void ShaderGraph()
    {
        const string code="#define COUNT 2\nint repeats=COUNT; int n=0; float4 Tint(float2 uv:TEXCOORD0, uniform float4 c):COLOR { return c+n*0.01; } "+
            "texture2D ColorA:RENDERCOLORTARGET<float2 ViewportRatio={0.5,0.5};string Format=\"A16B16G16R16F\";>; "+
            "technique A<string Script=\"RenderColorTarget=ColorA;LoopByCount=repeats;LoopGetIndex=n;Pass=Paint;LoopEnd=;RenderColorTarget=;\";>"+
            "{pass Paint{PixelShader=compile ps_3_0 Tint(float4(1,0,1,1));}}";
        var programs=EffectCompiler.Compile(code,out var plan);
        try {
            if(plan.Textures.Length!=1 || plan.Textures[0].RatioX!=.5f || plan.Steps.Count(s=>s.Operation==SurfaceOperation.Geometry)!=2 ||
                !programs.Single().Disassemble().Contains("ps_5_0"))throw new Exception("FX graph or shader stages");
        }finally{foreach(var pass in programs)pass.Dispose();}
        try {EffectCompiler.Compile(code.Replace("LoopEnd=;",""));throw new Exception("Unclosed loop accepted");}catch(FormatException){}
        const string bindingShader="float4 Tint; float4 VS(float4 p:POSITION):SV_Position{return p;} float4 PS():SV_Target{return Tint;}";
        using var legal=new SurfacePass(bindingShader,"VS","PS","Tint AVACONTROL0",false,true,0);
        foreach(string slot in new[]{"AVACONTROLx","AVACONTROL1024","AVACONTROL4294967296"})
        {
            try
            {
                using var invalid=new SurfacePass(bindingShader,"VS","PS","Tint "+slot,false,true,0);
                throw new Exception("Invalid native binding was accepted");
            }
            catch(InvalidOperationException ex) when(ex.Message.Contains("Invalid shader binding slot")){}
        }
        Console.WriteLine("PASS native shader binding validation");
    }
}
