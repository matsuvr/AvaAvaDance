using System;
using System.IO;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;
namespace AvaAvaDance.Editor
{
    public static class BuildApp
    {
        [Serializable] sealed class PackageManifest
        {
            public string id;
            public bool developmentOnly;
            public Entry entry;
        }
        [Serializable] sealed class Entry { public string assembly; }
        static void BuildExtensions(string output, bool development)
        {
            foreach(var folder in Directory.GetDirectories("Extensions"))
            {
                string manifest=Path.Combine(folder,"plugin.json");
                if(!File.Exists(manifest))continue;
                var package=JsonUtility.FromJson<PackageManifest>(File.ReadAllText(manifest));
                var target=Path.GetFullPath(Path.Combine(output,"Extensions",package.id));
                if(package.developmentOnly && !development)
                {
                    var root=Path.GetFullPath(Path.Combine(output,"Extensions"))+Path.DirectorySeparatorChar;
                    if(!target.StartsWith(root,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("拡張の出力先が不正です。");
                    if(Directory.Exists(target))Directory.Delete(target,true);
                    continue;
                }
                var project=Directory.GetFiles(folder,"*.csproj")[0];
                var start=new System.Diagnostics.ProcessStartInfo("dotnet","build \""+Path.GetFullPath(project)+"\" -c Release --nologo")
                    {UseShellExecute=false,CreateNoWindow=true};
                using(var process=System.Diagnostics.Process.Start(start))
                {
                    process.WaitForExit(); if(process.ExitCode!=0)throw new Exception("拡張ビルド失敗 "+package.id);
                }
                var assembly=Path.Combine(target,package.entry.assembly);
                Directory.CreateDirectory(Path.GetDirectoryName(assembly));
                string artifacts=Path.Combine(folder,"bin","Release","netstandard2.1");
                foreach(var dll in Directory.GetFiles(artifacts,"*.dll"))
                    if(Path.GetFileName(dll)!="Ava.ExtensionSdk.dll")
                        File.Copy(dll,Path.Combine(Path.GetDirectoryName(assembly),Path.GetFileName(dll)),true);
                File.Copy(manifest,Path.Combine(target,"plugin.json"),true);
            }
        }

        public static void Windows() => PackageWindows(false);
        public static void WindowsDevelopment() => PackageWindows(true);

        static string WindowsEngineDirectory => Path.GetFullPath(
            Environment.GetEnvironmentVariable("AVA_WINDOWS_ENGINE_DIR") ?? "Builds/WindowsEngine");
        public static void WindowsEngine() => BuildWindows(WindowsEngineDirectory, false);
        public static void WindowsEngineDevelopment() => BuildWindows(WindowsEngineDirectory, true);

        static void PackageWindows(bool development)
        {
            string engine = WindowsEngineDirectory;
            string output = Path.GetFullPath(Environment.GetEnvironmentVariable("AVA_WINDOWS_BUILD_DIR") ?? "Builds/Windows");
            if (string.Equals(engine, output, StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("Use separate directories for the Unity runtime and desktop application.");
            BuildWindows(engine, development);
            var script = Path.GetFullPath("Native/Desktop/Windows/build.ps1");
            var start = new System.Diagnostics.ProcessStartInfo("powershell.exe",
                $"-NoProfile -NonInteractive -ExecutionPolicy Bypass -File \"{script}\" -PlayerDirectory \"{engine}\" -OutputDirectory \"{output}\"")
                { UseShellExecute = false, CreateNoWindow = true };
            using var packaging = System.Diagnostics.Process.Start(start);
            packaging.WaitForExit();
            if (packaging.ExitCode != 0) throw new Exception("WPF package build failed: " + packaging.ExitCode);
        }

        static void BuildWindows(string outputDirectory, bool development)
        {
            ProductBuildCheck.CheckProject();
            if (Directory.Exists(outputDirectory)) ProductBuildPolicy.CheckPayload(outputDirectory);
            OfficialShaderBuild.Stage();
            foreach (var input in new[] { "Assets/AvaAvaDance/Resources/MPLUS1p-Regular.ttf", "Assets/Plugins/x86_64/AvaFbx.dll",
                "Assets/Plugins/x86_64/AvaRenderBridge.dll", "Assets/Plugins/x86_64/AvaWindows.dll", "Assets/Plugins/x86_64/AvaMp4.dll", "Assets/Plugins/x86_64/AvaEffekseer.dll",
                "Assets/Plugins/x86_64/onnxruntime.dll", "Assets/Plugins/x86_64/onnxruntime_providers_shared.dll", "Assets/Plugins/x86_64/DirectML.dll",
                "Assets/StreamingAssets/VideoPose/person_detection_mediapipe_2023mar.onnx",
                "Assets/StreamingAssets/VideoPose/pose_estimation_mediapipe_2023mar.onnx" })
                if (!File.Exists(input)) throw new FileNotFoundException("Run python Tools/restore_inputs.py and Native/build.ps1 before building.", input);
            ProjectSetup.Configure();
            PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.StandaloneWindows64, false);
            PlayerSettings.SetGraphicsAPIs(BuildTarget.StandaloneWindows64, new[] { UnityEngine.Rendering.GraphicsDeviceType.Direct3D11 });
            PlayerSettings.SetScriptingBackend(BuildTargetGroup.Standalone, ScriptingImplementation.Mono2x);
            var settings = new SerializedObject(AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/GraphicsSettings.asset")[0]);
            var shaders = settings.FindProperty("m_AlwaysIncludedShaders");
            foreach (var name in new[] { "Standard", "UI/Default", "VRM10/MToon10", "UniGLTF/UniUnlit", "Hidden/UniGLTF/StandardMapImporter" })
            {
                var shader = Shader.Find(name);
                if (shader == null) throw new Exception("Shader not found: " + name);
                bool found=false;
                for(int i=0;i<shaders.arraySize;i++) if(shaders.GetArrayElementAtIndex(i).objectReferenceValue==shader) found=true;
                if (!found) { int n=shaders.arraySize; shaders.InsertArrayElementAtIndex(n); shaders.GetArrayElementAtIndex(n).objectReferenceValue=shader; }
            }
            settings.ApplyModifiedProperties();
            const string catalogPath = "Assets/AvaAvaDance/Resources/BundledShaderCatalog.asset";
            var catalog = AssetDatabase.LoadAssetAtPath<Import.BundledShaderCatalog>(catalogPath);
            if (catalog == null)
            {
                catalog = ScriptableObject.CreateInstance<Import.BundledShaderCatalog>();
                AssetDatabase.CreateAsset(catalog, catalogPath);
            }
            var entries = new System.Collections.Generic.List<Import.BundledShaderCatalog.Entry>();
            for (int i = 0; i < shaders.arraySize; i++)
            {
                var shader = shaders.GetArrayElementAtIndex(i).objectReferenceValue as Shader;
                if (shader != null && AssetDatabase.TryGetGUIDAndLocalFileIdentifier(shader, out string guid, out long id))
                    entries.Add(new Import.BundledShaderCatalog.Entry { shader=shader, guid=guid, fileId=id });
            }
            foreach (var info in ShaderUtil.GetAllShaderInfo())
            {
                var shader = Shader.Find(info.name);
                if (shader == null || !AssetDatabase.TryGetGUIDAndLocalFileIdentifier(shader, out string guid, out long id) ||
                    guid != "0000000000000000f000000000000000" || id != 211 && id != 10755) continue;
                if (!entries.Exists(e => e.shader == shader))
                    entries.Add(new Import.BundledShaderCatalog.Entry { shader = shader, guid = guid, fileId = id });
            }
            catalog.entries = entries.ToArray();
            EditorUtility.SetDirty(catalog);
            AssetDatabase.SaveAssets();
            var report=BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes=new[]{"Assets/Scenes/Main.unity"}, locationPathName=Path.Combine(outputDirectory,"AvaAvaDance.exe"),
                target=BuildTarget.StandaloneWindows64, options=development ? BuildOptions.Development : BuildOptions.None
            });
            if(report.summary.result != BuildResult.Succeeded) throw new Exception("Build failed: " + report.summary.result);
            var notices = Directory.CreateDirectory(Path.Combine(outputDirectory,"ThirdPartyNotices")).FullName;
            File.Copy("LICENSE", Path.Combine(outputDirectory, "LICENSE"), true);
            foreach (var source in Directory.GetFiles("ThirdPartyNotices", "*.txt"))
                File.Copy(source, Path.Combine(notices, Path.GetFileName(source)), true);
            OfficialShaderBuild.CopyTo(outputDirectory);
            BuildExtensions(outputDirectory,development);
            ProductBuildPolicy.CheckPayload(outputDirectory);
            Debug.Log("AVA_BUILD_OK " + report.summary.totalSize);
        }
    }
}
