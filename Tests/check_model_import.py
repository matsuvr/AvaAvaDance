"""Exercise the model picker and Unity Humanoid validation in the Windows workspace."""
from ctypes import byref
from ctypes.wintypes import DWORD
from pathlib import Path
import base64
import json
import struct
import sys
import time

from check_main_window import launch, user
from desktop_mcp import connect_mcp
from make_inbetween_fixture import avatar, bones, fbx, meta, write_package
from make_spring_bone_fixture import make_fixture, write_glb


def mesh_avatar(path, broken=False, *, extra=(), shader=None, extra_material=None, body=False, collapsed=False):
    prefab = avatar[1][1].replace("SkinnedMeshRenderer:\n", """SkinnedMeshRenderer:
  m_GameObject: {fileID: 1010}
  m_BlendShapeWeights:
  - 75
  m_RootBone: {fileID: 300}
  m_Bones:
  - {fileID: 300}
  m_Materials:
  - {fileID: 2100000, guid: 33333333333333333333333333333333, type: 2}
""")
    if extra_material:
        prefab = prefab.replace("  m_Mesh:", f"  - {{fileID: 2100000, guid: {extra_material}, type: 2}}\n  m_Mesh:")
    if body:
        prefab += """--- !u!1 &8500
GameObject:
  m_Name: Triangle
  m_IsActive: 1
--- !u!4 &8501
Transform:
  m_GameObject: {fileID: 8500}
  m_Father: {fileID: 10}
  m_LocalPosition: {x: 0, y: 0, z: 0}
  m_LocalRotation: {x: 0, y: 0, z: 0, w: 1}
  m_LocalScale: {x: 1, y: 1, z: 1}
--- !u!137 &8502
SkinnedMeshRenderer:
  m_GameObject: {fileID: 8500}
  m_BlendShapeWeights:
  - 35
  m_RootBone: {fileID: 300}
  m_Bones:
  - {fileID: 300}
  m_Materials:
  - {fileID: 2100000, guid: 33333333333333333333333333333333, type: 2}
  m_Mesh: {fileID: 4300000, guid: 44444444444444444444444444444444, type: 3}
"""
        extra = [("Body.fbx", fbx, meta), *extra]
    prefab += "--- !u!95 &9101\nAnimator:\n  m_GameObject: {fileID: 1010}\n"
    channels = {0: (0, 0, 3), 1: (12, 0, 3), 4: (24, 0, 2), 12: (32, 0, 4), 13: (48, 11, 4)}
    vertices = [(0, 1)] * 3 if collapsed else [(-.5, 1), (0, 1.5), (.5, 1)]
    data = b"".join(struct.pack("<12f4i", x, y, 0, 0, 0, -1, 0, 0, 1, 0, 0, 0, 0, 0, 0, 0)
                    for x, y in vertices)
    mesh = """%YAML 1.1
--- !u!43 &4300000
Mesh:
  m_SubMeshes:
  - serializedVersion: 2
    firstByte: 0
    indexCount: 3
    topology: 0
    baseVertex: 0
  m_BindPose:
"""
    for row in range(4):
        for col in range(4):
            mesh += ("  - " if row == col == 0 else "    ") + f"e{row}{col}: {int(row == col)}\n"
    mesh += """  m_Shapes:
    vertices:
    - vertex: {x: 0.45, y: 0, z: 0}
      normal: {x: 0, y: 0, z: 0}
      tangent: {x: 0, y: 0, z: 0}
      index: 0
    shapes:
    - firstVertex: 0
      vertexCount: 1
    channels:
    - name: CoatFit
      nameHash: 123456
      frameIndex: 0
      frameCount: 1
    fullWeights:
    - 100
"""
    if collapsed:
        mesh = mesh.replace("x: 0.45", "x: 0")
    mesh += "  m_IndexBuffer: 000001000200\n  m_VertexData:\n    m_VertexCount: 3\n    m_Channels:\n"
    for i in range(14):
        offset, fmt, dimension = channels.get(i, (0, 0, 0))
        mesh += f"    - stream: 0\n      offset: {offset}\n      format: {fmt}\n      dimension: {dimension}\n"
    mesh += "    _typelessdata: " + (data[:-4] if broken else data).hex() + "\n"
    mat = """%YAML 1.1
--- !u!21 &2100000
Material:
  m_Name: Synthetic
  m_Shader: {fileID: 46, guid: 0000000000000000f000000000000000, type: 0}
"""
    if shader:
        mat = mat.replace("fileID: 46, guid: 0000000000000000f000000000000000, type: 0",
                          f"fileID: 4800000, guid: {shader}, type: 3")
    write_package(path, [("Triangle.asset", mesh, None), ("Mesh.prefab", prefab, None), ("Synthetic.asset", mat, None), *extra])


def gltf_models(folder):
    folder.mkdir()
    document, binary = make_fixture(folder / "vrm.glb", unconstrained=True, motion=True)
    human = document.pop("extensions")["VRMC_vrm"]["humanoid"]["humanBones"]
    del document["extensionsUsed"]
    document["meshes"][0]["extras"]["targetNames"] = ["UniqueSmile"]
    document["nodes"][human["leftUpperArm"]["node"]]["name"] = "mixamorig:LeftArm"
    document["nodes"][human["rightUpperArm"]["node"]]["name"] = "mixamorigRightArm"
    write_glb(folder / "named.glb", document, binary)

    for value in human.values():
        document["nodes"][value["node"]]["name"] = "Joint" + str(value["node"])
    write_glb(folder / "prop.glb", document, binary)
    document["extensions"] = dict(KHR_character={}, KHR_character_skeleton_mapping=dict(
        skeletalRigMappings=dict(vrm1_humanoid=human)))
    document["extensionsUsed"] = document["extensionsRequired"] = list(document["extensions"])
    head = human["head"]["node"]
    human["head"] = dict(node=len(document["nodes"]))
    write_glb(folder / "invalid.glb", document, binary)
    human["head"] = dict(node=head, name="NotTheNodeName")
    document["nodes"][head]["children"] = [human["hips"]["node"]]
    write_glb(folder / "cycle.glb", document, binary)
    del document["nodes"][head]["children"]
    write_glb(folder / "mapped.glb", document, binary)
    document["nodes"][human.pop("leftHand")["node"]]["name"] = "LeftHand"

    primitive = document["meshes"][0]["primitives"][0]
    vertices = document["accessors"][primitive["attributes"]["POSITION"]]["count"]
    primitive["attributes"]["TEXCOORD_0"] = len(document["accessors"])
    document["accessors"].append(dict(bufferView=len(document["bufferViews"]), componentType=5126, count=vertices, type="VEC2"))
    document["bufferViews"].append(dict(byteOffset=len(binary), byteLength=vertices*8))
    binary.extend(bytes(vertices*8))
    split = document["bufferViews"][1]["byteOffset"]
    for view in document["bufferViews"][1:]:
        view["buffer"] = 1
        view["byteOffset"] -= split
    document["buffers"] = [
        dict(uri="data:application/octet-stream;base64," + base64.b64encode(binary[:split]).decode(), byteLength=split),
        dict(uri="body%20mesh.bin", byteLength=len(binary)-split)]
    (folder / "body mesh.bin").write_bytes(binary[split:])
    (folder / "color.png").write_bytes(base64.b64decode(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAAC0lEQVR4nGP4DwQACfsD/fteaysAAAAASUVORK5CYII="))
    document["images"] = [dict(uri="color.png")]
    document["textures"] = [dict(source=0)]
    document["materials"][0]["pbrMetallicRoughness"]["baseColorTexture"] = dict(index=0)
    (folder / "mapped.gltf").write_text(json.dumps(document), encoding="utf-8")
    document["buffers"][1]["uri"] = "%2e%2e/outside.bin"
    (folder.parent / "outside.bin").write_bytes(binary[split:])
    (folder / "outside.gltf").write_text(json.dumps(document), encoding="utf-8")
    return "Joint" + str(head)


def check(application, directory):
    excluded = [("Generic.fbx", fbx, meta.replace("animationType: 3", "animationType: 2")),
                ("NoAvatar.fbx", fbx, meta.replace("avatarSetup: 1", "avatarSetup: 0")),
                ("NoMeta.fbx", fbx, None)]
    mixed = directory / "mixed.unitypackage"
    props = directory / "props.unitypackage"
    broken = directory / "broken.unitypackage"
    same_name = fbx.replace("Model::Triangle", "Model::Head")
    numbered = meta.replace("boneName: Head\n", "boneName: Head 1\n").replace("\n", "\r\n")
    write_package(mixed, [("Humanoid.fbx", same_name, numbered), avatar[1], *excluded])
    write_package(props, excluded)
    hand, _, elbow, _ = next(b for b in bones if b[1] == "LeftHand")
    invalid = fbx.replace(f' C: "OO",{hand},{elbow}', f' C: "OO",{hand},300')
    write_package(broken, [("Broken.fbx", invalid, meta)])

    with connect_mcp(application) as api, launch(application, directory, "model-import") as hwnd:
        pid = DWORD()
        user.GetWindowThreadProcessId(hwnd, byref(pid))
        api.call("connect", pid=pid.value)

        def wait():
            deadline = time.monotonic() + 40
            while time.monotonic() < deadline:
                state = api.call("state")
                if not state["importing"]:
                    return state
                time.sleep(.05)
            raise AssertionError(state)

        def pick(path):
            api.call("command", id="core.ImportModel", paths=[str(path)])
            return wait()

        def activate(label):
            row = next(r for r in api.call("ui", query=label)["items"] if r["label"] == label)
            api.call("control", id=row["id"], action="activate")

        assert pick(mixed)["dialog"]
        choices = api.call("ui", query="RadioButtonGroup")["items"][0]["choices"]
        assert len(choices) == 1 and "Humanoid.prefab" in choices[0], choices
        activate("このアプリで利用できるアバターです")
        activate("読み込む")
        before = wait()
        assert before["modelMode"] and not before["dialog"], before
        rig = api.call("state", section="rig", owner=before["selectedOwner"])
        assert next(j["name"] for j in rig["joints"] if j.get("role") == "Head") == "Head 1"
        api.call("command", id="core.SaveAs", paths=[str(directory / "avatar.avaproject")])
        state = pick(props)
        assert not state["dialog"] and "Humanoid" in state["status"], state
        assert pick(broken)["dialog"]
        activate("このアプリで利用できるアバターです")
        try:
            activate("読み込む")
        except RuntimeError as error:
            assert "Humanoid" in str(error), error
        state = wait()
        assert state["dialog"] and "Humanoid" in state["status"], state
        assert all(state[key] == before[key] for key in ("selectedOwner", "undo", "redo")), state
        activate("キャンセル")

        def check_initial_weight(owner, combined=False):
            tracks = api.call("tracks", owner=owner, limit=256)["items"]
            track = next(t for t in tracks if "CoatFit" in t["name"])
            value = api.call("keys", owner=owner, track=track["id"])["current"]
            assert value["Weight"] == .75, value
            if combined:
                blink = next(t for t in tracks if "Blink" in t["name"])
                weight = api.call("keys", owner=owner, track=blink["id"])["current"]["Weight"]
                assert abs(weight - .35) < .0001, weight

        for bad in (True, False):
            mesh = directory / "Mesh.unitypackage"
            mesh_avatar(mesh, bad, extra=[
                ("Assets/com.anatawa12.vpm-package-auto-installer/config.json", '{"vpmDependencies":{}}', None),
                ("Unused.shader", 'Shader "Unused/URP" { SubShader { Tags { "RenderPipeline"="UniversalPipeline" } } }', None),
                ("Unused.mat", "%YAML 1.1\n--- !u!21 &2100000\nMaterial:\n  m_Name: Unused\n"
                 "  m_Shader: {fileID: 4800000, guid: " + "5" * 32 + ", type: 3}\n", None)])
            picked = pick(mesh)
            assert picked["dialog"], picked["status"]
            activate("このアプリで利用できるアバターです")
            try:
                activate("読み込む")
            except RuntimeError as error:
                assert bad and "頂点データ" in str(error), error
            state = wait()
            if bad:
                assert state["dialog"] and "頂点データ" in state["status"], state
                assert state["selectedOwner"] == before["selectedOwner"]
                activate("キャンセル")
            else:
                assert not state["dialog"] and "shader適用 1 / 未対応・材質不明 0" in state["status"], state
                assert state["selectedOwner"] != before["selectedOwner"]
                before = state

        mesh_owner = before["selectedOwner"]
        check_initial_weight(mesh_owner)
        combined = directory / "combined.unitypackage"
        mesh_avatar(combined, body=True)
        assert pick(combined)["dialog"]
        assert len(api.call("ui", query="RadioButtonGroup")["items"][0]["choices"]) == 1
        activate("このアプリで利用できるアバターです")
        activate("読み込む")
        state = wait()
        assert not state["dialog"] and "2 renderer" in state["status"], state
        combined_owner = state["selectedOwner"]
        check_initial_weight(combined_owner, True)

        hands = [i for i, name, *_ in bones if name.endswith("Hand")]
        both = directory / "both-hands.unitypackage"
        instances = "".join(f"""--- !u!1001 &{9200 + index}
PrefabInstance:
  m_Modification:
    m_TransformParent: {{fileID: {hand}}}
    m_Modifications: []
  m_SourcePrefab: {{fileID: 100100000, guid: {'3' * 32}, type: 3}}
""" for index, hand in enumerate(hands))
        gem = (Path(__file__).resolve().parents[1] / "Native/skinned-triangle.fbx").read_text()
        write_package(both, [avatar[0], ("BothHands.prefab", avatar[1][1] + instances, None),
                             ("Gem.fbx", gem, meta.replace("animationType: 3", "animationType: 2"))])
        assert pick(both)["dialog"]
        activate("このアプリで利用できるアバターです")
        activate("読み込む")
        before = wait()
        assert not before["dialog"] and "3 renderer" in before["status"], before

        def check_gems():
            joints = api.call("state", section="rig", owner=before["selectedOwner"])["joints"]
            gems = [joint for joint in joints if joint["name"] == "Gem"]
            assert len(gems) == 2 and len({j["parent"] for j in gems}) == 2, gems

        check_gems()
        folder = directory / "glTF"
        head = gltf_models(folder)
        for name, reason in [("prop.glb", "Humanoid"), ("invalid.glb", "Humanoid"), ("cycle.glb", "循環"),
                             ("outside.gltf", "フォルダー")]:
            try:
                state = pick(folder / name)
            except RuntimeError as error:
                assert reason in str(error), error
                state = wait()
            assert not state["dialog"] and reason in state["status"], state
            assert all(state[key] == before[key] for key in ("selectedOwner", "undo", "redo")), state

        def check_head(owner, expected, plain):
            rig = api.call("state", section="rig", owner=owner)
            if plain:
                assert "UniqueSmile" in rig["morphs"], rig["morphs"]
            joints = rig["joints"]
            assert next(j["name"] for j in joints if j.get("role") == "Head") == expected, joints

        imported = {}
        for name, expected in [("vrm.glb", "head"), ("named.glb", "head"), ("mapped.glb", head), ("mapped.gltf", head)]:
            state = pick(folder / name)
            owner = state["selectedOwner"]
            assert not state["dialog"] and owner != before["selectedOwner"] and owner not in imported, (name, state)
            imported[owner] = expected, name != "vrm.glb"
            check_head(owner, *imported[owner])
        project = directory / "glTF.avaproject"
        api.call("command", id="core.SaveAs", paths=[str(project)])
        saved = project.read_bytes()
        for file in folder.glob("*.glb"):
            assert (file.read_bytes() in saved) == (file.stem in {"vrm", "named", "mapped"}), file
        assert (folder / "color.png").read_bytes() in saved
        api.call("command", id="core.New")
        for file in folder.iterdir():
            file.unlink()
        api.call("command", id="core.Open", paths=[str(project)])
        state = wait()
        assert state["projectPath"] == str(project), state
        check_initial_weight(mesh_owner)
        check_initial_weight(combined_owner, True)
        check_gems()
        for owner, expected in imported.items():
            check_head(owner, *expected)


if __name__ == "__main__":
    check(*(Path(arg).resolve() for arg in sys.argv[1:]))
