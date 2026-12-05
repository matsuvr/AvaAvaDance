using System.IO;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace AvaAvaDance.Editor
{
    sealed class ProductBuildCheck : IPreprocessBuildWithReport
    {
        public int callbackOrder => int.MinValue;

        internal static void CheckProject()
        {
            string root = Path.GetDirectoryName(Application.dataPath);
            ProductBuildPolicy.CheckProject(root);
            ProductBuildPolicy.CheckDesktopSource(Path.Combine(root, "Native", "Desktop", "Windows"));
        }

        public void OnPreprocessBuild(BuildReport report)
        {
            try { CheckProject(); }
            catch (InvalidDataException e) { throw new BuildFailedException(e.Message); }
        }
    }
}
