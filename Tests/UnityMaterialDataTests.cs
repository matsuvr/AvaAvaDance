using System;
using System.IO;
using System.Linq;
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
        var mixed = UnityMaterialData.Parse(Head+"    m_TexEnvs:\n    - _A:\n        m_Texture: {fileID: 0}\n    m_Floats:\n    - _A: 1\n    m_Colors:\n    - _A: {r: 1, g: 0, b: 0, a: 1}\n");
        Check(mixed.Textures.ContainsKey("_A") && mixed.Floats["_A"] == 1 && mixed.Colors["_A"].R == 1, "same name with distinct shader property types");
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
        CheckPackageTexturePixels();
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
        CheckPrefabVariants(fbx, unused, prefabText);
        Console.WriteLine("PASS "+tests+" material checks");
    }

    static void CheckPrefabVariants(UnityPackageReader.PackageAsset body, UnityPackageReader.PackageAsset outfit, string text)
    {
        UnityPackageReader.PackageAsset Prefab(char id, string yaml) =>
            new(new string(id,32), $"Assets/{id}.prefab", Encoding.UTF8.GetBytes(yaml), null);
        string Instance(int id, string guid, int parent, string changes = "") =>
            $"--- !u!1001 &{id}\nPrefabInstance:\n  m_Modification:\n    m_TransformParent: {{fileID: {parent}}}\n" +
            $"    m_Modifications:\n{changes}  m_SourcePrefab: {{fileID: 100100000, guid: {guid}, type: 3}}\n";
        string Change(long id, string guid, string property, string value, string reference = "fileID: 0") =>
            $"    - target: {{fileID: {id}, guid: {guid},\n        type: 3}}\n      propertyPath: {property}\n" +
            $"      value: {value}\n      objectReference: {{{reference}}}\n";
        var original = Prefab('c', text);
        var accessory = Prefab('d', Instance(211, outfit.Guid, 0));
        var combined = Prefab('3', Instance(100, original.Guid, 0,
            Change(2, original.Guid, "m_Materials.Array.data[0]", "", "fileID: 2100000, guid: " + body.Guid + ", type: 2")) +
            Instance(200, accessory.Guid, 17));
        var variant = Prefab('4', Instance(300, combined.Guid, 0,
            Change(100 ^ 2, combined.Guid, "m_Materials.Array.size", "1")));
        var assets = new[] { body, outfit, original, accessory, combined, variant };
        var choices = PackageAvatar.Choices(assets, new[] { body, outfit });
        Check(choices[0].Model == body && choices[0].Prefab == combined && choices.TrueForAll(c => c.Model != outfit),
            "nested source model preferred, component FBX not offered alone");
        Check(PackageAvatar.ReadParts(assets.ToList(), body, variant).Parts.Single().Model == outfit &&
            PackageAvatar.ProjectPrefab(assets, body, variant.Guid) == variant &&
            PackageAvatar.ProjectPrefab(assets, body, null) == null, "nested parts and explicit saved prefab selection");
        var slots = AvatarMaterialBindings.Read(body, variant, assets).Resolve("Static", 2);
        Check(slots.Materials.Length == 1 && slots.Materials[0] == body.Guid, "chained array and material overrides");
        Check(AvatarMaterialBindings.Read(body, original).Resolve("Static", 2).Materials[0] == null, "source unchanged");
        var source = Prefab('5', Instance(44, body.Guid, 0,
            Change(1630794972795428178, body.Guid, "m_BlendShapeWeights.Array.data[2]", "67.5") +
            Change(1630794972795428178, body.Guid, "m_Materials.Array.data[1]", "", "fileID: 2100000, guid: " + outfit.Guid + ", type: 2") +
            Change(ModelFileId.Hash("Type:GameObject->//RootNode/root/Group0"), body.Guid, "m_IsActive", "0")));
        var bindings = AvatarMaterialBindings.Read(body, source);
        Check(bindings.Resolve("Body", 2).Materials.SequenceEqual(new[] { "", outfit.Guid }), "FBX slot override preserves untouched slot");
        Check(bindings.Resolve("Body", 2).Weights.Single() == (2, 67.5f), "FBX prefab shape weight override");
        Check(!bindings.Resolve("Body", 2, "Group/Body").Visible, "hidden FBX ancestor");
        long transformId = ModelFileId.Hash("Type:Transform->//RootNode/root/Transform0");
        string position = Change(transformId, outfit.Guid, "m_LocalPosition.z", "0.5");
        string attachment = "--- !u!1 &21\nGameObject:\n  m_Name: Hand\n--- !u!4 &22\nTransform:\n  m_GameObject: {fileID: 21}\n";
        var placed = Prefab('6', attachment + Instance(45, outfit.Guid, 22, position));
        var placement = PackageAvatar.ReadParts(assets.ToList(), body, placed).Parts.Single().Placement;
        Check(placement is { } local && local.Parent == "Hand" && local.Position[2] == 0.5f &&
            local.Scale[0] == 1 && local.Rotation[3] == 1, "accessory placement on parent bone");
        string hide = Change(ModelFileId.Hash("Type:GameObject->//RootNode/root0"), outfit.Guid, "m_IsActive", "0");
        var disabled = Prefab('7', attachment + Instance(45, outfit.Guid, 22, position + hide));
        Check(PackageAvatar.ReadParts(assets.ToList(), body, disabled).Parts.Count == 0, "inactive accessory is not attached");
        string Accessory(int id, int parent, string z, string material) => Instance(id, outfit.Guid, parent,
            Change(transformId, outfit.Guid, "m_LocalPosition.z", z) +
            Change(1630794972795428178, outfit.Guid, "m_Materials.Array.data[0]", "", "fileID: 2100000, guid: " + material + ", type: 2"));
        var pair = Prefab('8', (Instance(40, body.Guid, 0) + attachment +
            attachment.Replace("Hand", "OtherHand").Replace("21", "23").Replace("22", "24") +
            Accessory(45, 22, "0.5", original.Guid) + Accessory(450, 24, "-0.5", variant.Guid)).Replace("\n", "\r\n"));
        var assembly = PackageAvatar.ReadParts(assets.ToList(), body, pair);
        Check(assembly.PrimaryInstance == 40 && assembly.Parts.Count == 2 &&
            assembly.Parts[0].Placement is { } left && left.Parent == "Hand" && left.Position[2] == 0.5f &&
            assembly.Parts[1].Placement is { } right && right.Parent == "OtherHand" && right.Position[2] == -0.5f,
            "two instances of one FBX keep their own parent and position");
        Check(assembly.Parts.Select(part => AvatarMaterialBindings.Read(part.Model, assembly.Expanded, instanceId: part.InstanceId)
            .Resolve("Body", 1).Materials.Single()).SequenceEqual(new[] { original.Guid, variant.Guid }),
            "FBX material overrides are scoped to each instance");
        long hand = ModelFileId.Hash("Type:Transform->//RootNode/root/Hand/Transform0");
        var stripped = Prefab('9', Instance(40, body.Guid, 0) +
            $"--- !u!4 &22 stripped\nTransform:\n  m_CorrespondingSourceObject: {{fileID: {hand}, guid: {body.Guid}, type: 3}}\n" +
            "  m_PrefabInstance: {fileID: 40}\n" + Accessory(45, 22, "0.5", original.Guid));
        Check(PackageAvatar.ReadParts(assets.ToList(), body, stripped).Parts.Single().Placement?.ParentSource == hand,
            "stripped attachment retains the FBX transform fileID without skeleton metadata");
        long rootRenderer = ModelFileId.Hash("Type:MeshRenderer->//RootNode/root/MeshRenderer0");
        var flattened = Prefab('a', Instance(46, outfit.Guid, 22, Change(rootRenderer, outfit.Guid,
            "m_Materials.Array.data[0]", "", "fileID: 2100000, guid: " + original.Guid + ", type: 2")));
        Check(AvatarMaterialBindings.Read(outfit, flattened, instanceId: 46).Resolve("Triangle", 1, "").Materials[0] == original.Guid,
            "flattened single-object FBX renderer uses the imported root ID");
        var direct = Prefab('9', text + attachment + Instance(47, body.Guid, 22, Change(1630794972795428178,
            body.Guid, "m_Materials.Array.data[0]", "", "fileID: 2100000, guid: " + original.Guid + ", type: 2")));
        var repeated = PackageAvatar.ReadParts(assets.ToList(), body, direct);
        var directBindings = AvatarMaterialBindings.Read(body, repeated.Expanded, instanceId: repeated.PrimaryInstance);
        Check(repeated.PrimaryInstance == 0 && repeated.Parts.Single().InstanceId == 47 &&
            directBindings.Resolve("Static", 2).Materials[0] == null && directBindings.Resolve("Body", 1) == null,
            "explicit mesh references stay independent of a child instance of the same FBX");
        var mesh = new UnityPackageReader.PackageAsset(new string('b', 32), "Assets/Face.asset", Array.Empty<byte>(), null);
        var linked = new UnityPackageReader.PackageAsset(outfit.Guid, outfit.Path, outfit.Data, "ModelImporter:\n  animationType: 2\n");
        string Skin(int id, string guid) => $"--- !u!137 &{id}\nSkinnedMeshRenderer:\n" +
            $"  m_Mesh: {{fileID: 4300000, guid: {guid}, type: 2}}\n  m_RootBone: {{fileID: 22}}\n";
        var mixed = Prefab('c', attachment + Skin(30, mesh.Guid) + Skin(31, linked.Guid));
        var mixedAssets = new[] { mixed, mesh, linked }.ToList();
        Check(PackageAvatar.ReadParts(mixedAssets, mixed, mixed).Parts.Single().Model == linked,
            "FBX sharing the skin root with a Unity asset mesh belongs to the same avatar");
    }

    static void CheckPackageTexturePixels()
    {
        var rgba = new byte[16];
        bool Decode(string path, byte[] data)
        {
            var asset = new UnityPackageReader.PackageAsset("texture", path, data, null);
            return PackageTexturePixels.TryRead(asset, out var source) && source.Decode(rgba);
        }
        byte[] psd =
        {
            56, 66, 80, 83, 0, 1, 0, 0, 0, 0, 0, 0, 0, 3, 0, 0, 0, 2, 0, 0, 0, 2, 0, 8, 0, 3,
            0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 1,
            0, 2, 0, 3, 0, 2, 0, 3, 0, 2, 0, 3,
            255, 1, 1, 2, 3, 255, 4, 1, 5, 6, 255, 7, 1, 8, 9
        };
        Check(Decode("A.psd", psd) && rgba.AsSpan().SequenceEqual(new byte[]
            { 2, 5, 8, 255, 3, 6, 9, 255, 1, 4, 7, 255, 1, 4, 7, 255 }), "PSD PackBits composite and bottom-up RGBA");
        psd[52] = 254;
        Check(!Decode("A.psd", psd), "PSD PackBits run past row");
        psd[26] = 255;
        Check(!Decode("A.psd", psd), "PSD section length overflow");
        psd[26] = 0;
        psd[13] = 4;
        psd[39] = 0;
        for (int i = 0; i < 16; i++) psd[40 + i] = (byte)i;
        Check(Decode("A.psd", psd) && rgba.AsSpan(0, 4).SequenceEqual(new byte[] { 2, 6, 10, 14 }),
            "PSD uncompressed channels with alpha");
        byte[] tga = { 0, 0, 2, 0, 0, 0, 0, 0, 0, 0, 0, 0, 1, 0, 2, 0, 32, 40, 3, 2, 1, 4, 7, 6, 5, 8 };
        Check(Decode("A.tga", tga) && rgba.AsSpan(0, 8).SequenceEqual(new byte[] { 5, 6, 7, 8, 1, 2, 3, 4 }),
            "TGA top origin BGRA");
        tga[16] = 24;
        tga[17] = 0;
        Check(Decode("A.tga", tga) && rgba.AsSpan(0, 8).SequenceEqual(new byte[] { 1, 2, 3, 255, 6, 7, 4, 255 }),
            "TGA bottom origin BGR");
        tga[12] = 2;
        Check(!Decode("A.tga", tga), "truncated TGA");
        byte[] rle = { 1, 0, 10, 0, 0, 0, 0, 0, 0, 0, 0, 0, 2, 0, 2, 0, 32, 56, 42,
            129, 3, 2, 1, 4, 1, 7, 6, 5, 8, 11, 10, 9, 12 };
        Check(Decode("A.tga", rle) && rgba.AsSpan().SequenceEqual(new byte[]
            { 9, 10, 11, 12, 5, 6, 7, 8, 1, 2, 3, 4, 1, 2, 3, 4 }), "TGA RLE and raw packets with top-right origin and ID");
        Check(!Decode("A.tga", rle[..^1]), "truncated TGA raw packet");
        rle[19] = 131;
        Check(Decode("A.tga", rle[..24]) && rgba.AsSpan(0, 4).SequenceEqual(new byte[] { 1, 2, 3, 4 }),
            "TGA RLE packet across rows");
        rle[19] = 132;
        Check(!Decode("A.tga", rle), "TGA run past image");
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
