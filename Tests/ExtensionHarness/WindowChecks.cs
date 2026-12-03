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
    }
}
