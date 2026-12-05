using System;
using System.IO;
using System.Linq;

if(args.Length==2 && args[0]=="--compile-effect"){
    var source=Ava.SurfaceEffects.EffectCompiler.Source(Path.GetFullPath(args[1]));
    var passes=Ava.SurfaceEffects.EffectCompiler.Compile(source,out var plan);
    try{
        foreach(var pass in passes)pass.ValidateDevice();
        Console.WriteLine($"PASS compiled {passes.Length} passes, {plan.Textures.Length} textures, {plan.Steps.Length} commands");
    }finally{foreach(var pass in passes)pass.Dispose();}
    return;
}
var dir=Directory.CreateTempSubdirectory();
try {
    WindowChecks.FileBoundaries(dir.FullName);
    WindowChecks.NativeHeaders();
    if(args.Contains("--windows")) {
        WindowChecks.ShaderGraph();
        WindowChecks.RestoredAssignments(dir.FullName);
        WindowChecks.Assignments(dir.FullName);
    }
} finally { dir.Delete(true); }
