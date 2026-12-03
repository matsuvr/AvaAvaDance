using System;
using System.Diagnostics;
using System.Text;
using AvaAvaDance.Import;

static class MaterialPerformance
{
    internal static void Run()
    {
        const string meta="TextureImporter:\n  mipmaps:\n    enableMipMap: 1\n    sRGBTexture: 1\n  textureSettings:\n    wrapU: 1\n    wrapV: 0\n    filterMode: 2\n  maxTextureSize: 2048\n  platformSettings:\n  - serializedVersion: 3\n    buildTarget: DefaultTexturePlatform\n    maxTextureSize: 4096\n  - serializedVersion: 3\n    buildTarget: Standalone\n    maxTextureSize: 512\n    overridden: 0\n";
        var assets=new UnityPackageReader.PackageAsset[32];
        for(int i=0;i<assets.Length;i++) assets[i]=new UnityPackageReader.PackageAsset(i.ToString(),"Assets/texture.png",Array.Empty<byte>(),meta);
        Measure("texture metadata, 32 images / 4096 references / 100 applications",()=> {
            int sum=0;
            for(int application=0;application<100;application++) {
                var cache=new PackageTextureSettings.Cache();
                for(int i=0;i<4096;i++) sum+=cache.Read(assets[i%assets.Length],(i&1)==0).MaxSize;
            }
            return sum;
        });
        Measure("texture metadata, uncached equivalent",()=> {
            int sum=0;
            for(int application=0;application<100;application++)
                for(int i=0;i<4096;i++) sum+=PackageTextureSettings.Read(assets[i%assets.Length].Meta,(i&1)==0).MaxSize;
            return sum;
        });
        const string guid="11111111111111111111111111111111";
        var model=new UnityPackageReader.PackageAsset(guid,"Assets/model.fbx",Array.Empty<byte>(),null);
        var text=new StringBuilder();
        for(int i=0;i<100;i++) {
            int owner=i*4+1;
            text.Append($"--- !u!1 &{owner}\nGameObject:\n  m_Name: Mesh{i}\n--- !u!4 &{owner+1}\nTransform:\n  m_GameObject: {{fileID: {owner}}}\n  m_Father: {{fileID: 0}}\n--- !u!137 &{owner+2}\nSkinnedMeshRenderer:\n  m_GameObject: {{fileID: {owner}}}\n  m_Mesh: {{fileID: 4300000, guid: {guid}, type: 3}}\n  m_CastShadows: 1\n  m_ReceiveShadows: 1\n  m_Materials:\n  - {{fileID: 0}}\n");
        }
        var prefab=new UnityPackageReader.PackageAsset("prefab","Assets/model.prefab",Encoding.UTF8.GetBytes(text.ToString()),null);
        Measure("prefab material bindings, 100 renderers / 100 applications",()=> {
            int sum=0;
            for(int i=0;i<100;i++) sum+=AvatarMaterialBindings.Read(model,prefab).Renderers.Count;
            return sum;
        });
    }

    static void Measure(string name,Func<int> operation)
    {
        operation();
        GC.Collect();GC.WaitForPendingFinalizers();GC.Collect();
        long before=GC.GetAllocatedBytesForCurrentThread();
        var time=Stopwatch.StartNew();int result=operation();time.Stop();
        long bytes=GC.GetAllocatedBytesForCurrentThread()-before;
        Console.WriteLine($"{name}: {time.Elapsed.TotalMilliseconds:F2} ms, {bytes:N0} bytes, checksum={result}");
    }
}
