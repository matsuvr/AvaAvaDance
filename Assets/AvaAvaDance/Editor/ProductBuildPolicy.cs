using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;

namespace AvaAvaDance.Editor
{
    public static class ProductBuildPolicy
    {
        static readonly HashSet<string> PythonFileTypes = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        { ".py", ".pyw", ".pyi", ".pyc", ".pyo", ".pyd", ".pyx", ".pyz", ".whl", ".egg", ".ipynb" };
        static readonly HashSet<string> ScriptFileTypes = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        { ".ps1", ".psm1", ".sh", ".bash", ".cmd", ".bat", ".js", ".mjs", ".cjs", ".ts", ".lua", ".rb", ".vbs", ".wsf" };
        static readonly Regex PythonFileName = new Regex(
            @"^(?:__pycache__|site-packages|dist-packages|pyvenv\.cfg|pyproject\.toml|pipfile(?:\.lock)?|uv\.lock|.*\.(?:dist-info|egg-info)|(?:pythonnet|python\.runtime|ironpython(?:\..*)?|csnakes\.runtime)\.dll|(?:lib)?(?:python|pypy)(?:\d+(?:\.\d+)*)?[wtdm]?(?:_d)?(?:\.(?:exe|dll|zip|so(?:\.\d+)*|dylib))?|pyw?\.exe)$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        static readonly Regex PythonReference = new Regex(
            @"\b(?:com\.unity\.scripting\.python|python\.runtime|python\.included|pythonnet|ironpython|csnakes\.runtime|PythonEngine|Python\.h|Python[23]?::(?:Python|Module|SABIModule)|Py_Initialize(?:Ex)?|PyRun_SimpleString|PyGILState_Ensure)\b|\b(?:(?:lib)?(?:python|pypy)(?:\d+(?:\.\d+)*)?[wtdm]?(?:_d)?\.(?:exe|dll|so|dylib)|pyw?\.exe)\b|""(?:python(?:\d+(?:\.\d+)*)?w?|pypy\d*|pyw?)(?:\s+[^""\r\n]*)?""|\.(?:py|pyw|pyz|pyd)[""']",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        public static void CheckProject(string project)
        {
            CheckTree(Path.Combine(project, "Assets"), true);
            CheckTree(Path.Combine(project, "Packages"), true);
            CheckTree(Path.Combine(project, "Extensions"), true, dotnet: true);
            foreach (string path in Directory.EnumerateFiles(Path.Combine(project, "Native"))) CheckReferences(path);
        }

        public static void CheckDesktopSource(string directory) { CheckTree(directory, true, dotnet: true, desktop: true); }

        public static void CheckPayload(string directory) { CheckTree(directory, false); }

        public static void CheckPublishPaths(IEnumerable<string> paths)
        {
            foreach (string path in paths)
                foreach (string component in path.Split('/', '\\'))
                    CheckName(component, path, false);
        }

        static void CheckTree(string directory, bool source, bool dotnet = false, bool desktop = false)
        {
            var root = new DirectoryInfo(directory);
            var pending = new Stack<DirectoryInfo>();
            pending.Push(root);
            while (pending.Count != 0)
            {
                var folder = pending.Pop();
                foreach (var entry in folder.EnumerateFileSystemInfos())
                {
                    var child = entry as DirectoryInfo;
                    var name = entry.Name;
                    if (source && dotnet && child != null && (name == "bin" || name == "obj")) continue;
                    bool desktopScript = desktop && folder == root && (name == "build.ps1" || name == "check-product-build.ps1");
                    CheckName(name, entry.FullName, desktopScript);
                    if ((entry.Attributes & FileAttributes.ReparsePoint) != 0)
                        throw new InvalidDataException("Cannot inspect a linked product build input: " + entry.FullName);
                    if (child != null) pending.Push(child);
                    else if (source && (dotnet || !IsUnityEditorSource(root, entry))) CheckReferences(entry.FullName);
                }
            }
        }

        static void CheckName(string name, string path, bool allowBuildScript)
        {
            if (name.EndsWith(".meta", StringComparison.OrdinalIgnoreCase)) name = Path.GetFileNameWithoutExtension(name);
            string extension = Path.GetExtension(name);
            if (PythonFileTypes.Contains(extension) || PythonFileName.IsMatch(name) ||
                (!allowBuildScript && ScriptFileTypes.Contains(extension)))
                throw new InvalidDataException("Product build requires C# and in-process DLLs. Script or runtime found: " + path);
        }

        static void CheckReferences(string path)
        {
            string extension = Path.GetExtension(path).ToLowerInvariant();
            string name = Path.GetFileName(path);
            if (extension != ".cs" && extension != ".csproj" && extension != ".props" && extension != ".targets" &&
                extension != ".asmdef" && extension != ".asmref" && extension != ".cpp" && extension != ".c" &&
                extension != ".h" && extension != ".hpp" && name != "manifest.json" && name != "packages-lock.json" &&
                name != "CMakeLists.txt") return;
            int line = 0;
            foreach (string text in File.ReadLines(path))
            {
                line++;
                if (PythonReference.IsMatch(text))
                    throw new InvalidDataException("Python reference in product build input: " + path + ":" + line);
            }
        }

        static bool IsUnityEditorSource(DirectoryInfo root, FileSystemInfo file)
        {
            return root.Name == "Assets" && string.Equals(file.Extension, ".cs", StringComparison.OrdinalIgnoreCase) &&
                file.FullName.StartsWith(Path.Combine(root.FullName, "AvaAvaDance", "Editor") + Path.DirectorySeparatorChar,
                    StringComparison.OrdinalIgnoreCase);
        }
    }
}
