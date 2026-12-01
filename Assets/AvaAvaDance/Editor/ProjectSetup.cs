using UnityEditor;
using UnityEditor.Build;
using UnityEngine;

namespace AvaAvaDance.Editor
{
    public static class ProjectSetup
    {
        const string AppIconPath = "Assets/AvaAvaDance/Icons/AvaAvaDance-1024.png";

        [MenuItem("AvaAvaDance/Configure standalone build")]
        public static void Configure()
        {
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene("Assets/Scenes/Main.unity", true) };
            PlayerSettings.productName = "AvaAvaDance";
            PlayerSettings.companyName = "matsuvr";
            PlayerSettings.defaultScreenWidth = 1280;
            PlayerSettings.defaultScreenHeight = 900;
            PlayerSettings.fullScreenMode = UnityEngine.FullScreenMode.Windowed;
            PlayerSettings.resizableWindow = true;
            var icon = AssetDatabase.LoadAssetAtPath<Texture2D>(AppIconPath);
            if (icon != null)
            {
                PlayerSettings.SetIcons(NamedBuildTarget.Unknown, new[] { icon }, IconKind.Any);
                PlayerSettings.SetIcons(NamedBuildTarget.Standalone, new[] { icon }, IconKind.Any);
            }
        }
    }
}
