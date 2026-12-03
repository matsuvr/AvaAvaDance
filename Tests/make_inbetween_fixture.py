"""Create an FBX package with a Humanoid ModelImporter and an avatar prefab."""
import io
from pathlib import Path
import sys
import tarfile


root = Path(__file__).resolve().parents[1]
fbx = (root / "Native/skinned-triangle.fbx").read_text().replace("Model::TestBone", "Model::Hips")
bones = [(300, "Hips", 0, (0, 1, 0))]


def add(name, parent, position):
    index = 700 + len(bones)
    bones.append((index, name, parent, position))
    return index


spine = add("Spine", 300, (0, .17, 0))
chest = add("Chest", spine, (0, .18, 0))
neck = add("Neck", chest, (0, .14, 0))
add("Head", neck, (0, .15, 0))
for side, sign in (("Left", -1), ("Right", 1)):
    shoulder = add(side + "Shoulder", chest, (.10 * sign, .10, 0))
    arm = add(side + "UpperArm", shoulder, (.12 * sign, 0, 0))
    elbow = add(side + "LowerArm", arm, (.25 * sign, 0, 0))
    add(side + "Hand", elbow, (.24 * sign, 0, 0))
    leg = add(side + "UpperLeg", 300, (.12 * sign, -.06, 0))
    knee = add(side + "LowerLeg", leg, (0, -.41, .02))
    foot = add(side + "Foot", knee, (0, -.42, -.02))
    add(side + "Toes", foot, (0, -.04, .12))

nodes = []
edges = []
for index, name, parent, position in bones[1:]:
    xyz = ",".join(map(str, position))
    nodes.append(f''' Model: {index}, "Model::{name}", "LimbNode" {{
 Version: 232
 Properties70: {{ P: "Lcl Translation", "Lcl Translation", "", "A",{xyz} }}
 }}
''')
    edges.append(f' C: "OO",{index},{parent}')
fbx = fbx.replace(" Model: 300,", "".join(nodes) + " Model: 300,")
fbx = fbx.replace(' C: "OO",300,0', "\n".join([' C: "OO",300,0', *edges]))
meta = "fileFormatVersion: 2\nModelImporter:\n  humanDescription:\n    human:\n"
meta += "".join(f"    - boneName: {name}\n      humanName: {name}\n" for _, name, _, _ in bones)
prefab = "%YAML 1.1\n%TAG !u! tag:unity3d.com,2011:\n"
for i, name, parent, (x, y, z) in [(10, "Humanoid", 0, (0, 0, 0)), *bones]:
    if i == 300:
        parent = 10
    children = [j for j, _, p, _ in bones if p == i or (i == 10 and j == 300)]
    prefab += f"""--- !u!1 &{1000+i}
GameObject:
  m_Name: {name}
  m_IsActive: 1
--- !u!4 &{i}
Transform:
  m_GameObject: {{fileID: {1000+i}}}
  m_Father: {{fileID: {parent}}}
  m_LocalPosition: {{x: {x}, y: {y}, z: {z}}}
  m_LocalRotation: {{x: 0, y: 0, z: 0, w: 1}}
  m_LocalScale: {{x: 1, y: 1, z: 1}}
  m_Children:""" + ("".join(f"\n  - {{fileID: {j}}}" for j in children) or " []") + "\n"
prefab += """--- !u!137 &9100
SkinnedMeshRenderer:
  m_Mesh: {fileID: 4300000, guid: 11111111111111111111111111111111, type: 3}
"""

with tarfile.open(Path(sys.argv[1]), "w:gz", format=tarfile.USTAR_FORMAT) as archive:
    for guid, path, payload, asset_meta in (("1" * 32, "Humanoid.fbx", fbx, meta),
                                           ("2" * 32, "Humanoid.prefab", prefab, "fileFormatVersion: 2\n")):
        for name, value in (("pathname", "Assets/Test/" + path), ("asset", payload), ("asset.meta", asset_meta)):
            data = value.encode("utf-8")
            member = tarfile.TarInfo(guid + "/" + name)
            member.size = len(data)
            archive.addfile(member, io.BytesIO(data))
