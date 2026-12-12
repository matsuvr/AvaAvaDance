using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace AvaAvaDance
{
    public static class AvatarShaderReference
    {
        public static void Render()
        {
            var args = Environment.GetCommandLineArgs();
            string Arg(string name) => args[Array.IndexOf(args,name)+1];
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(Arg("-avatarPrefab"));
            if (prefab == null) throw new FileNotFoundException(Arg("-avatarPrefab"));
            var avatar = UnityEngine.Object.Instantiate(prefab);
            var front = Vector3.forward;
            string meta = args.Contains("-fbxMeta") ? File.ReadAllText(Arg("-fbxMeta")) : null;
            if (meta != null) Import.HumanoidPreview.TryPose(avatar,meta,out front);
            AvatarShaderComparison.Capture(avatar,front,Arg("-picture"),meta);
        }
    }
}
