using System;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;

namespace AvaAvaDance
{
    internal static class AvatarShaderComparison
    {
        internal static void Capture(GameObject avatar, Vector3 front, string output,string modelMeta=null)
        {
            const int layer = 29, size = 512;
            var renderers = avatar.GetComponentsInChildren<Renderer>().Where(r => r.enabled).ToArray();
            if (renderers.Length == 0) throw new InvalidDataException("No avatar renderers.");
            var bounds = renderers[0].bounds;
            foreach (var renderer in renderers)
            {
                renderer.gameObject.layer = layer;
                bounds.Encapsulate(renderer.bounds);
            }
            foreach (var light in UnityEngine.Object.FindObjectsOfType<Light>()) light.cullingMask &= ~(1 << layer);
            var setup = new GameObject("Shader comparison");
            var target = new RenderTexture(size,size,24,RenderTextureFormat.ARGB32,RenderTextureReadWrite.sRGB);
            var pixels = new Texture2D(size,size,TextureFormat.RGB24,false);
            var previous = RenderTexture.active;
            try
            {
                RenderSettings.fog=false;
                RenderSettings.ambientMode=AmbientMode.Flat;
                RenderSettings.ambientLight=new Color(.42f,.42f,.42f);
                RenderSettings.reflectionIntensity=0;
                var camera = setup.AddComponent<Camera>();
                camera.enabled=false;
                camera.renderingPath=RenderingPath.Forward;
                camera.clearFlags=CameraClearFlags.SolidColor;
                camera.backgroundColor=new Color(.24f,.29f,.36f);
                camera.cullingMask=1 << layer;
                camera.orthographic=true;
                camera.allowHDR=false;
                camera.allowMSAA=false;
                float span=Mathf.Max(bounds.size.y,bounds.size.x);
                var center=bounds.center;
                var mapping=Import.HumanoidPreview.BoneMap(modelMeta);
                var bones=avatar.GetComponentsInChildren<Transform>();
                Transform Bone(string role) => mapping.TryGetValue(role,out var name) ? bones.FirstOrDefault(b => b.name==name) : null;
                var head=Bone("Head");
                var foot=Bone("LeftFoot");
                var other=Bone("RightFoot");
                if (head && foot && other)
                {
                    var feet=(foot.position+other.position)*.5f;
                    float height=head.position.y-feet.y;
                    if (height>.001f)
                    {
                        center=(feet+head.position)*.5f+Vector3.up*(height*.12f);
                        span=height*1.65f;
                    }
                }
                camera.orthographicSize=.55f*span;
                camera.transform.position=center+front.normalized*(2*span);
                camera.transform.rotation=Quaternion.LookRotation(-front,Vector3.up);
                camera.nearClipPlane=.01f*span;
                camera.farClipPlane=5*span;
                var lamp = new GameObject("Comparison light").AddComponent<Light>();
                lamp.transform.SetParent(setup.transform,false);
                lamp.transform.localRotation=Quaternion.LookRotation(front,Vector3.up)*Quaternion.Euler(28,-25,0);
                lamp.type=LightType.Directional;
                lamp.shadows=LightShadows.None;
                lamp.intensity=1;
                lamp.cullingMask=1 << layer;
                camera.targetTexture=target;
                camera.Render();
                RenderTexture.active=target;
                pixels.ReadPixels(new Rect(0,0,size,size),0,0);
                pixels.Apply();
                File.WriteAllBytes(output,pixels.EncodeToPNG());
                Debug.Log("AVA_SHADER_COMPARISON " + string.Join(" | ",renderers.Select(r => r.name+"="+string.Join(",",r.sharedMaterials.Select(m=>m==null?"(empty)":m.name+"/"+m.shader.name+"["+string.Join(" ",m.shaderKeywords)+"]"))))+" front="+front);
            }
            finally
            {
                RenderTexture.active=previous;
                UnityEngine.Object.DestroyImmediate(setup);
                UnityEngine.Object.DestroyImmediate(pixels);
                UnityEngine.Object.DestroyImmediate(target);
            }
        }
    }
}
