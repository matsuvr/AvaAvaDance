using System;
using System.IO;
using System.Text;
using AvaAvaDance.Import;
class UnityMaterialDataTests
{
    static int tests;
    const string Head="%YAML 1.1\n%TAG !u! tag:unity3d.com,2011:\n--- !u!21 &2100000\nMaterial:\n  serializedVersion: 8\n  m_Name: \"Face \\u65e5\"\n  m_Shader: {fileID: 4800000, guid: 0123456789abcdef0123456789abcdef, type: 3}\n  m_CustomRenderQueue: 2450\n  m_SavedProperties:\n    serializedVersion: 3\n";
    static void Check(bool ok,string name){if(!ok)throw new Exception(name);tests++;}
    static void Reject(string data,string name){try{UnityMaterialData.Parse(data);throw new Exception("Accepted "+name);}catch(InvalidDataException){tests++;}}
    static void Main(string[] args)
    {
        if (Array.IndexOf(args,"--benchmark")>=0) { MaterialPerformance.Run(); return; }
        var m=UnityMaterialData.Parse(Head+"    m_TexEnvs:\n    - _MainTex:\n        m_Texture: {fileID: 2800000, guid: ABCDEF0123456789ABCDEF0123456789, type: 3}\n        m_Scale: {x: 2, y: 3}\n        m_Offset: {x: -0.5, y: 1e-2}\n    m_Ints:\n    - _Mode: 2\n    m_Floats:\n    - _Cutoff: 0.5\n    m_Colors:\n    - _Color: {r: 1, g: 0.5, b: 0, a: 0.75}\n  m_BuildTextureStacks: []\n");
        Check(m.Name=="Face 日","name");Check(m.ShaderFileId==4800000&&m.ShaderGuid=="0123456789abcdef0123456789abcdef","shader");
        Check(m.CustomRenderQueue==2450,"queue");Check(m.Floats["_Cutoff"]==0.5f,"float");Check(m.Ints["_Mode"]==2,"int");
        Check(m.Colors["_Color"].A==0.75f&&m.Colors["_Color"].G==0.5f,"color");
        Check(m.Textures["_MainTex"].Scale.X==2&&m.Textures["_MainTex"].Offset.Y==0.01f,"tex transform");
        Check(m.Textures["_MainTex"].Guid=="abcdef0123456789abcdef0123456789","tex guid");
        var builtin=UnityMaterialData.Parse("Material:\n  m_Name: 'Bob''s material'\n  m_Shader: {fileID: 46}\n  m_SavedProperties:\n    m_Floats: []\n    m_Ints: []\n    m_Colors: []\n    m_TexEnvs:\n    - _MainTex:\n        m_Texture: {fileID: 0}\n");
        Check(builtin.ShaderGuid==null&&builtin.CustomRenderQueue==-1,"builtin");Check(builtin.Name=="Bob's material","single quoted");
        Check(builtin.Textures["_MainTex"].Scale.Y==1&&builtin.Textures["_MainTex"].Offset.X==0,"tex defaults");
        Check(UnityMaterialData.ResolveByName(new[]{m,builtin},"Material::Face 日")==m,"resolve prefix");
        Check(UnityMaterialData.ResolveByName(new[]{m,m},m.Name)==null,"ambiguous resolve");
        Reject(Head+"    m_Floats:\n    - _A: NaN\n","NaN");
        Reject(Head+"    m_Floats:\n    - _A: Infinity\n","infinity");
        var particles=UnityMaterialData.Parse(Head+"    m_Colors:\n    - _CameraFadeParams: {r: 0, g: Infinity, b: 0, a: 0}\n");
        Check(float.IsPositiveInfinity(particles.Colors["_CameraFadeParams"].G),"serialized particle fade reciprocal");
        Reject(Head+"    m_Floats:\n    - _A: 1e999\n","overflow");
        Reject(Head+"    m_Ints:\n    - _A: 1.5\n","fraction int");
        Reject(Head+"    m_Ints:\n    - _A: 2147483648\n","int overflow");
        Reject(Head+"    m_Floats:\n    - _A: 1\n    - _A: 2\n","duplicate property");
        Reject(Head+"    m_Floats:\n    - _A: 1\n    m_Ints:\n    - _A: 1\n","cross-section duplicate");
        Reject(Head+"    m_Floats: []\n    m_Floats: []\n","duplicate section");
        Reject(Head+"    m_Colors:\n    - _C: {r: 1, g: 1, b: 1}\n","missing alpha");
        Reject(Head+"    m_Colors:\n    - _C: {r: 1, g: 1, b: 1, a: 1, r: 0}\n","duplicate inline");
        Reject(Head+"    m_TexEnvs:\n    - _T:\n        m_Texture: {fileID: 1, guid: ../../x}\n","bad guid");
        Reject(Head+"    m_TexEnvs:\n    - _T:\n        m_Scale: {x: 1, y: 1}\n        m_Scale: {x: 2, y: 2}\n","duplicate tex field");
        Reject(Head+"    m_Floats:\n    - _A: !!float 1\n","tag");
        Reject(Head+"    m_Floats:\n    - _A: *alias\n","alias");
        Reject("Material:\n  m_Name: !!custom object\n  m_Shader: {fileID: 0}\n","custom object");
        Reject("%TAG !evil! tag:example.com\nMaterial:\n  m_Shader: {fileID: 0}\n","custom directive");
        Reject(Head+"--- !u!21 &2\nMaterial:\n","multiple docs");
        Reject("Material:\n  m_Name: no shader\n","no shader");
        Reject(Head+"    m_Floats:\n\t- _A: 1\n","tab");
        Reject(new string('a',UnityMaterialData.MaxUtf8Bytes+1),"length bound");
        Reject(new string('日',UnityMaterialData.MaxUtf8Bytes/2),"UTF8 bound");
        var lots=new StringBuilder(Head+"    m_Floats:\n");for(int i=0;i<UnityMaterialData.MaxProperties;i++)lots.Append("    - _P"+i+": 1\n");
        Check(UnityMaterialData.Parse(lots.ToString()).Floats.Count==UnityMaterialData.MaxProperties,"lilToon property budget");
        lots.Append("    - _Overflow: 1\n");Reject(lots.ToString(),"property budget exceeded");
        const string keywordHead="Material:\n  m_Name: keywords\n  m_Shader: {fileID: 46}\n";
        var oldKeywords=UnityMaterialData.Parse(keywordHead+"  m_ShaderKeywords: _NORMALMAP  _ALPHATEST_ON _NORMALMAP\n");
        Check(oldKeywords.Keywords.Count==2&&oldKeywords.Keywords[0]=="_NORMALMAP"&&oldKeywords.Keywords[1]=="_ALPHATEST_ON","old keywords deduplicated");
        var wrapped=UnityMaterialData.Parse(keywordHead+"  m_ShaderKeywords: FIRST SECOND\n    THIRD FOURTH\n  m_CustomRenderQueue: 2450\n");
        Check(wrapped.Keywords.Count==4 && wrapped.Keywords[3]=="FOURTH" && wrapped.CustomRenderQueue==2450,"wrapped legacy shader keywords");
        var newKeywords=UnityMaterialData.Parse(keywordHead+"  m_ValidKeywords:\n  - _NORMALMAP\n  - _ALPHATEST_ON\n  - _NORMALMAP\n  m_InvalidKeywords:\n  - _OBSOLETE\n  m_CustomRenderQueue: 2000\n");
        Check(newKeywords.Keywords.Count==2&&newKeywords.Keywords[1]=="_ALPHATEST_ON"&&newKeywords.CustomRenderQueue==2000,"new keywords and ignored invalid");
        Check(UnityMaterialData.Parse(keywordHead+"  m_ValidKeywords: []\n  m_InvalidKeywords: []\n").Keywords.Count==0,"empty keywords");
        Check(UnityMaterialData.Parse(keywordHead+"  m_ShaderKeywords: \"_NORMALMAP\"\n  m_ValidKeywords:\n  - _NORMALMAP\n").Keywords.Count==1,"combined keyword dedup");
        Reject(keywordHead+"  m_ShaderKeywords: bad-key\n","keyword punctuation");
        Reject(keywordHead+"  m_ValidKeywords:\n  - 日本語\n","keyword non-ascii");
        Reject(keywordHead+"  m_ValidKeywords:\n  - *alias\n","keyword alias");
        Reject(keywordHead+"  m_ValidKeywords:\n  - !tag VALUE\n","keyword tag");
        Reject(keywordHead+"  m_ValidKeywords:\n  - "+new string('A',129)+"\n","keyword length");
        Reject(keywordHead+"  m_ValidKeywords: [_NORMALMAP]\n","unsupported inline keyword list");
        var keywordLimit=new StringBuilder(keywordHead+"  m_ValidKeywords:\n");
        for(int i=0;i<64;i++)keywordLimit.Append("  - _K"+i+"\n");
        Check(UnityMaterialData.Parse(keywordLimit.ToString()).Keywords.Count==64,"64 keyword limit accepted");
        keywordLimit.Append("  - _K64\n");Reject(keywordLimit.ToString(),"65 keywords rejected");
        var zeroTexture=UnityMaterialData.Parse(Head+"    m_TexEnvs:\n    - _Empty:\n        m_Texture: {fileID: 0, guid: 00000000000000000000000000000000, type: 3}\n");
        Check(zeroTexture.Textures["_Empty"].FileId==0&&zeroTexture.Textures["_Empty"].Guid=="00000000000000000000000000000000","zero texture reference");
        var renderState=UnityMaterialData.Parse(keywordHead+"  stringTagMap:\n    RenderType: TransparentCutout\n  disabledShaderPasses:\n  - SHADOWCASTER\n");
        Check(renderState.Tags["RenderType"]=="TransparentCutout" && renderState.DisabledPasses[0]=="SHADOWCASTER","serialized pass and tag overrides");
        const string meta="TextureImporter:\n  mipmaps:\n    enableMipMap: 1\n    sRGBTexture: 1\n  textureSettings:\n    wrapU: 1\n    wrapV: 0\n    filterMode: 2\n  maxTextureSize: 2048\n  platformSettings:\n  - serializedVersion: 3\n    buildTarget: DefaultTexturePlatform\n    maxTextureSize: 4096\n  - serializedVersion: 3\n    buildTarget: Standalone\n    maxTextureSize: 512\n    overridden: 0\n";
        var mask=PackageTextureSettings.Read(meta,true);
        Check(!mask.Linear && mask.Mipmaps && mask.MaxSize==4096 && mask.WrapU==1 && mask.WrapV==0 && mask.Filter==2,"sRGB mask and inherited platform settings");
        var normal=PackageTextureSettings.Read(meta.Replace("overridden: 0","overridden: 1")+"  textureType: 1\n  bumpmap:\n    flipGreenChannel: 1\n",false);
        Check(normal.Linear && normal.NormalMap && normal.FlipGreen && normal.MaxSize==512,"standalone normal map override");
        CheckTextureSettingsCache(meta);
        const string modelGuid="11111111111111111111111111111111", matGuid="22222222222222222222222222222222";
        var shaderNames=PackageDependency.ReadNames(modelGuid+"\tliltoon\tHidden/lilToonCutout\n");
        var known=PackageDependency.Shader(modelGuid,"Face",null,shaderNames);
        Check(known.OfficialPack=="liltoon" && !known.Included && known.SearchUrl.EndsWith("Hidden%2FlilToonCutout"),"missing known shader can be searched by ShaderLab name");
        var source=new UnityPackageReader.PackageAsset(matGuid,"Assets/Other.shader",Encoding.UTF8.GetBytes("Shader \"作品/Test & #1\" {}"),null);
        var included=PackageDependency.Shader(matGuid,"Face",source,shaderNames);
        Check(included.Included && included.Name=="作品/Test & #1" && included.SearchUrl.EndsWith("%E4%BD%9C%E5%93%81%2FTest%20%26%20%231"),"included shader source and escaped search name");
        var unknown=PackageDependency.Shader(matGuid,"Face",null,shaderNames);
        Check(unknown.Name==null && unknown.SearchUrl.EndsWith(matGuid),"unknown shader search preserves only the referenced GUID");
        Check(!PackageDependency.External("0000000000000000f000000000000000") && PackageDependency.External(matGuid),"built-in texture references are not external dependencies");
        Check(ModelFileId.Hash("Type:GameObject->//RootNode/root0")==919132149155446097L,"model root GameObject fileID");
        Check(ModelFileId.Hash("Type:Transform->//RootNode/root/HipsBone/Spine1/Spine2/Neck/Head/Eye.L/Transform0")==-1036740104161375914L,"nested FBX Transform fileID");
        string remap="ModelImporter:\n  externalObjects:\n  - first:\n      type: UnityEngine:Material\n      name: \"\\u65E5\\u672C\\u8A9E\"\n    second: {fileID: 2100000, guid: "+matGuid+", type: 2}\n";
        var model=new UnityPackageReader.PackageAsset(modelGuid,"Assets/Model.fbx",null,remap);
        Check(AvatarMaterialBindings.Read(model,null).Remaps["日本語"]==matGuid,"Unicode model material remap");
        var fbx=new UnityPackageReader.PackageAsset(modelGuid,"Assets/Avatar.fbx",Array.Empty<byte>(),null);
        var unused=new UnityPackageReader.PackageAsset(matGuid,"Assets/Other.fbx",Array.Empty<byte>(),null);
        string reference="{fileID: 100100000, guid: "+modelGuid+", type: 3}";
        var variant=new UnityPackageReader.PackageAsset("","Assets/Avatar.prefab",
            Encoding.UTF8.GetBytes("PrefabInstance:\n  m_SourcePrefab: "+reference+"\n"),null);
        var choices=PackageAvatar.Choices(new[]{fbx,unused,variant},new[]{fbx,unused});
        Check(choices.Count==2 && choices[0].Prefab==variant && choices[0].Model==fbx && choices[1].Prefab==null,
            "prefab references its source FBX without a local renderer; unreferenced FBX stays selectable");
        string prefabText="--- !u!1 &1\nGameObject:\n  m_Name: Static\n--- !u!23 &2\nMeshRenderer:\n  m_GameObject: {fileID: 1}\n  m_CastShadows: 0\n  m_ReceiveShadows: 0\n  m_Materials:\n  - {fileID: 0}\n  - {fileID: 2100000, guid: "+matGuid+", type: 2}\n--- !u!33 &3\nMeshFilter:\n  m_GameObject: {fileID: 1}\n  m_Mesh: {fileID: 4300000, guid: "+modelGuid+", type: 3}\n";
        AvatarMaterialBindings ReadPrefab(string doc)=>AvatarMaterialBindings.Read(model,new UnityPackageReader.PackageAsset("","Assets/Test.prefab",Encoding.UTF8.GetBytes(doc),null));
        var staticSlots=ReadPrefab(prefabText).Renderers["Static"];
        Check(staticSlots.Visible && staticSlots.CastShadows==0 && !staticSlots.ReceiveShadows && staticSlots.Materials.Length==2 && staticSlots.Materials[0]==null && staticSlots.Materials[1]==matGuid,"matching mesh filter, cast/receive off and ordered material slots");
        Check(ReadPrefab(prefabText.Replace(modelGuid,matGuid)).Renderers.Count==0,"ignore renderer on a different FBX");
        foreach (string newline in new[]{"\n","\r\n"})
        {
            string parent="--- !u!1 &10\nGameObject:\n  m_Name: Parent\n  m_IsActive: 0\n--- !u!4 &11\nTransform:\n  m_GameObject: {fileID: 10}\n  m_Father: {fileID: 0}\n--- !u!4 &12\nTransform:\n  m_GameObject: {fileID: 1}\n  m_Father: {fileID: 11}\n";
            Check(!ReadPrefab((prefabText+parent).Replace("\n",newline)).Renderers["Static"].Visible,"inactive ancestor "+newline.Length);
            Check(!ReadPrefab(prefabText.Replace("  m_CastShadows: 0","  m_Enabled: 0\n  m_CastShadows: 0").Replace("\n",newline)).Renderers["Static"].Visible,"disabled renderer "+newline.Length);
            Check(ReadPrefab((prefabText+prefabText.Replace("fileID: 1}","fileID: 4}").Replace("&1\n","&4\n")).Replace("\n",newline)).Renderers["Static"]==null,"duplicate renderer name "+newline.Length);
            int start=prefabText.IndexOf("  m_Materials:",StringComparison.Ordinal),end=prefabText.IndexOf("--- !u!33",StringComparison.Ordinal);
            string WithSlots(string slots)=>(prefabText.Substring(0,start)+slots+prefabText.Substring(end)).Replace("\n",newline);
            Check(ReadPrefab(WithSlots("  m_Materials: []\n")).Renderers["Static"].Materials.Length==0,"empty slots "+newline.Length);
            var slotList=new StringBuilder("  m_Materials:\n");
            for(int i=0;i<256;i++)slotList.Append("  - {fileID: 0}\n");
            Check(ReadPrefab(WithSlots(slotList.ToString())).Renderers["Static"].Materials.Length==256,"256 slots "+newline.Length);
            slotList.Append("  - {fileID: 0}\n");
            Check(ReadPrefab(WithSlots(slotList.ToString())).Renderers.Count==0,"257 slots refused "+newline.Length);
        }
        Console.WriteLine("PASS "+tests+" material checks");
    }

    static void CheckTextureSettingsCache(string meta)
    {
        var cache=new PackageTextureSettings.Cache();
        var asset=new UnityPackageReader.PackageAsset("texture","Assets/texture.png",Array.Empty<byte>(),meta);
        var first=cache.Read(asset,true);
        Check(ReferenceEquals(first,cache.Read(asset,true)),"texture settings reuse within application");
        Check(!cache.Read(asset,false).Linear,"declared color space overrides both fallback values");
        var unspecified=new UnityPackageReader.PackageAsset("texture","Assets/texture.png",Array.Empty<byte>(),null);
        Check(cache.Read(unspecified,true).Linear && !cache.Read(unspecified,false).Linear,"fallback color spaces stay independent");
        var replacement=new UnityPackageReader.PackageAsset(asset.Guid,asset.Path,Array.Empty<byte>(),meta.Replace("overridden: 0","overridden: 1"));
        Check(cache.Read(replacement,true).MaxSize==512 && cache.Read(asset,true).MaxSize==4096,"replacement metadata with same GUID is not stale");
        Check(!ReferenceEquals(first,new PackageTextureSettings.Cache().Read(asset,true)),"texture settings cache ends with application pass");
    }
}
