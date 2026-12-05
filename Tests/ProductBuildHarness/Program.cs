using AvaAvaDance.Editor;

var root = Directory.CreateTempSubdirectory();
try
{
    string Create(string path, string content = "")
    {
        string full = Path.Combine(root.FullName, path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, content);
        return full;
    }

    void VerifyRejected(string value, Action check)
    {
        try { check(); }
        catch (InvalidDataException error) when (error.Message.Contains(value, StringComparison.OrdinalIgnoreCase)) { return; }
        throw new InvalidOperationException("The build accepted " + value);
    }

    void RejectFixture(string path, string content, Action check)
    {
        string fixture = Create(path, content);
        try { VerifyRejected(Path.GetFileName(path), check); }
        finally { File.Delete(fixture); }
    }

    void CheckProject() => ProductBuildPolicy.CheckProject(root.FullName);
    string desktop = Path.Combine(root.FullName, "Native/Desktop/Windows");
    string payload = Path.Combine(root.FullName, "Payload");
    Create("Tools/verify.py");
    Create("Tests/input.py");
    Create("Assets/Game/Runtime.cs", "class Runtime {}");
    Create("Assets/AvaAvaDance/Editor/Build.cs", "class Build { string command = \"python\"; }");
    Create("Assets/StreamingAssets/Model.onnx");
    Create("Packages/manifest.json", "{\"dependencies\":{}}");
    Create("Extensions/Sample/Plugin.cs", "class Plugin {}");
    Create("Extensions/Sample/obj/metadata.py");
    Create("Native/Desktop/Windows/build.ps1");
    Create("Native/Desktop/Windows/App.cs", "class App {}");
    Create("Payload/AvaAvaDance.exe");
    Create("Payload/Extensions/Motion/NativeCode.dll");
    CheckProject();
    ProductBuildPolicy.CheckDesktopSource(desktop);
    ProductBuildPolicy.CheckPayload(payload);

    RejectFixture("Assets/StreamingAssets/bin/helper.PY", "", CheckProject);
    RejectFixture("Extensions/Sample/dependency.whl", "", CheckProject);
    RejectFixture("Extensions/Sample/Extra.cs", "using Python.Runtime;", CheckProject);
    RejectFixture("Extensions/Sample/Editor/StillCompiled.cs", "using Python.Runtime;", CheckProject);
    RejectFixture("Assets/Game/Launch.cs", "var start = new ProcessStartInfo(\"python3\");", CheckProject);
    RejectFixture("Assets/Game/Launcher.cs", "Process.Start(\"py.exe\", \"-V\");", CheckProject);
    RejectFixture("Packages/packages-lock.json", "{\"com.unity.scripting.python\":{}}", CheckProject);
    RejectFixture("Native/Binding.cpp", "#include <Python.h>", CheckProject);
    RejectFixture("Native/CMakeLists.txt", "target_link_libraries(Bridge PRIVATE Python3::Python)", CheckProject);
    RejectFixture("Native/Desktop/Windows/Content/helper.pyw", "", () => ProductBuildPolicy.CheckDesktopSource(desktop));
    RejectFixture("Payload/Extensions/Motion/python311.dll", "", () => ProductBuildPolicy.CheckPayload(payload));
    RejectFixture("Payload/Extensions/Motion/task.lua", "", () => ProductBuildPolicy.CheckPayload(payload));
    VerifyRejected("Python.Runtime.dll", () => ProductBuildPolicy.CheckPublishPaths(new[] { "lib/Python.Runtime.dll" }));
    VerifyRejected("__pycache__", () => ProductBuildPolicy.CheckPublishPaths(new[] { "lib/__pycache__/entry" }));
    ProductBuildPolicy.CheckPublishPaths(new[] { "AvaAvaDance.exe", "DirectML.dll", "data/pose.onnx" });
    Console.WriteLine("PASS product language checks for Unity, extensions, native and WPF inputs, publish files and staged payloads");
}
finally { root.Delete(true); }
