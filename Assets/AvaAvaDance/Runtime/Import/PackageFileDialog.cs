using System;
using System.IO;
using System.Runtime.InteropServices;
using UnityEngine;
namespace AvaAvaDance.Import
{
    public static class PackageFileDialog
    {
        [UnmanagedFunctionPointer(CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
        delegate int ChooseFile(string title, string extensions, string initialDirectory, int saving, IntPtr result, int capacity);

        internal static bool RememberFolder
        {
            get => WorkspacePreferences.GetInt("RememberFileFolder", 1) != 0;
            set => WorkspacePreferences.SetInt("RememberFileFolder", value ? 1 : 0);
        }
        public static string Open(string title = null, string extension = "unitypackage") => Choose(title, extension, false);
        static readonly System.Threading.AsyncLocal<Func<string,string,bool,string>> chooser = new();
        internal static Func<string,string,bool,string> AutomationChooser
        {
            get => chooser.Value;
            set => chooser.Value = value;
        }
        public static string Save(string title, string extension) => Choose(title, extension, true);
        private static string Choose(string title, string extension, bool saving)
        {
            if (AutomationChooser != null) return AutomationChooser(title, extension, saving);
            if (!DesktopCallbacks.Hosted) return null;
            string first = extension.Split(';')[0];
            string key = "FileFolder." + first;
            string previous = WorkspacePreferences.GetString(key, "");
            string folder = first switch {
                "x" => "Accessory", "vrma" => "Motion", "avamotion" => "Motion", "avapose" => "Pose", "vsq" => "Vsq", "wav" => "Wave",
                "bmp" => "BackGround", "unitypackage" => "Model", _ => ""
            };
            string baseDir = Path.GetDirectoryName(Application.dataPath);
            string standard = Path.Combine(baseDir, "UserFile", folder);
            string initial = RememberFolder && Directory.Exists(previous) ? previous : Directory.Exists(standard) ? standard : baseDir;
            const int capacity = 32768;
            var buffer = Marshal.AllocHGlobal(capacity * sizeof(char));
            try
            {
                var choose = DesktopCallbacks.Bind<ChooseFile>("AVA_DESKTOP_CHOOSE_FILE");
                int count = choose(title ?? "アバターの unitypackage を選択", extension, initial, saving ? 1 : 0, buffer, capacity);
                if (count == 0) return null;
                if (count < 0 || count >= capacity) throw new IOException("ファイル選択画面を開けませんでした。");
                string path = Marshal.PtrToStringUni(buffer, count);
                if (RememberFolder) WorkspacePreferences.SetString(key, Path.GetDirectoryName(path));
                return path;
            }
            finally { Marshal.FreeHGlobal(buffer); }
        }
    }
}
