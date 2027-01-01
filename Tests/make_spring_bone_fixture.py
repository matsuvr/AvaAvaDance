"""Generate a VRM 1.0 with node constraints and a visible spring-driven mesh."""
import argparse
import json
import math
import struct
from pathlib import Path


def make_fixture(path, unconstrained=False, motion=False, forearm_scale=1, skeleton_units_per_meter=1):
    nodes, human, views, accessors = [], {}, [], []
    binary = bytearray()

    def node(name, position, parent=None, humanoid=False):
        index = len(nodes)
        nodes.append(dict(name=name, translation=position))
        if parent is not None:
            nodes[parent].setdefault("children", []).append(index)
        if humanoid:
            human[name] = dict(node=index)
        return index

    def accessor(rows, shape, fmt="f", **bounds):
        binary.extend(b"\0" * (-len(binary) % 4))
        values = [value for row in rows for value in row]
        raw = struct.pack(f"<{len(values)}{fmt}", *values)
        views.append(dict(buffer=0, byteOffset=len(binary), byteLength=len(raw)))
        binary.extend(raw)
        accessors.append(dict(bufferView=len(views)-1, componentType=5126 if fmt == "f" else 5123,
                              count=len(rows), type=shape, **bounds))
        return len(accessors)-1

    hips = node("hips", [0, 1, 0], humanoid=True)
    spine = node("spine", [0, .2, 0], hips, True)
    head = node("head", [0, .4, 0], spine, True)
    for side, sign in [("left", 1), ("right", -1)]:
        shoulder = node(side+"Shoulder", [sign*.10, .22, 0], spine, True) if motion else spine
        arm = node(side+"UpperArm", [sign*.09, .03, 0] if motion else [sign*.15, .25, 0], shoulder, True)
        elbow = node(side+"LowerArm", [sign*.3, 0, 0], arm, True)
        node(side+"Hand", [sign*.25*forearm_scale, 0, 0], elbow, True)
        leg = node(side+"UpperLeg", [sign*.12, -.1, 0], hips, True)
        knee = node(side+"LowerLeg", [0, -.45, 0], leg, True)
        foot = node(side+"Foot", [0, -.45, 0], knee, True)
        if motion:
            node(side+"Toes", [0, -.04, .1], foot, True)
    cascade = node("ConstraintCascade", [0, .18, -.12], spine)
    rotation = node("ConstraintRotation", [0, .18, .12], spine)
    aim = node("ConstraintAim", [.2, .18, 0], spine)
    roll = node("ConstraintRoll", [0, .08, .08], spine)
    source = node("ConstraintSource", [-.2, .18, 0], spine)
    spring = node("HairSpring", [0, .1, 0], head)
    tip = node("HairTip", [0, .2, 0], spring)
    mesh = node("FixtureMesh", [0, 0, 0])
    nodes[mesh].update(mesh=0, skin=0)

    skinned_joints = [hips, spring, cascade, rotation, aim, roll, source]
    human_nodes = [data["node"] for data in human.values()]
    if motion:
        skinned_joints += [joint for joint in human_nodes if joint != hips]
    parents = {child: parent for parent, data in enumerate(nodes) for child in data.get("children", [])}

    def world(index):
        p = nodes[index]["translation"]
        return [a + b for a, b in zip(p, world(parents[index]))] if index in parents else p

    bind_positions = [world(j) for j in skinned_joints]
    vertices = [(-.3, 0, 0), (.3, 0, 0), (0, 1.9, 0)]
    joint_rows = [(0, 0, 0, 0)]*2 + [(1, 0, 0, 0)]
    triangles = [(0,), (1,), (2,)]
    if motion:
        vertices, joint_rows, triangles = [], [], []
        for index, joint in enumerate(skinned_joints):
            if joint not in human_nodes:
                continue
            x, y, z = world(joint)
            child = next((world(c) for c in nodes[joint].get("children", []) if c in human_nodes), (x, y+.12, z))
            width = .10 if nodes[joint]["name"] in {"hips", "spine", "head"} else .045
            bounds = [(min(a,b)-width,max(a,b)+width) for a,b in zip((x,y,z),child)]
            offset = len(vertices)
            for i in range(8):
                vertices.append(tuple(bounds[axis][(i>>axis)&1] for axis in range(3)))
                joint_rows.append((index, 0, 0, 0))
            for i in (0,2,1,1,2,3, 4,5,6,5,7,6, 0,1,4,1,5,4, 2,6,3,3,6,7, 0,4,2,2,4,6, 1,3,5,3,7,5):
                triangles.append((offset+i,))
    position = accessor(vertices, "VEC3", min=list(map(min, zip(*vertices))), max=list(map(max, zip(*vertices))))
    normal = accessor([(0, 0, 1)]*len(vertices), "VEC3")
    joints = accessor(joint_rows, "VEC4", "H")
    weights = accessor([(1, 0, 0, 0)]*len(vertices), "VEC4")
    indices = accessor(triangles, "SCALAR", "H")
    units = skeleton_units_per_meter
    if units != 1:
        nodes[hips]["scale"] = [1 / units] * 3
        for joint in parents:
            nodes[joint]["translation"] = [v * units for v in nodes[joint]["translation"]]
    inverse_bind = accessor([
        (units, 0, 0, 0, 0, units, 0, 0, 0, 0, units, 0, -x*units, -y*units, -z*units, 1)
        for x, y, z in bind_positions
    ], "MAT4")
    attributes = dict(POSITION=position, NORMAL=normal, JOINTS_0=joints, WEIGHTS_0=weights)
    blink = accessor([(0, -.025 if motion and y > 1.55 else 0, 0) for _, y, _ in vertices], "VEC3") if motion else None
    spring_settings = dict(node=spring, stiffness=0, dragForce=1, gravityDir=[1, 0, 0], gravityPower=10)
    extensions = ["VRMC_vrm", "VRMC_springBone"]
    if not unconstrained:
        def constraint(target, kind, **values):
            nodes[target]["extensions"] = dict(
                VRMC_node_constraint=dict(specVersion="1.0", constraint={kind: values}))

        constraint(cascade, "rotation", source=rotation, weight=.5)
        constraint(rotation, "rotation", source=source, weight=.5)
        constraint(aim, "aim", source=source, aimAxis="PositiveY", weight=1)
        constraint(roll, "roll", source=source, rollAxis="Y", weight=.5)
        spring_settings["extensions"] = dict(
            VRMC_springBone_limit=dict(specVersion="1.0", limit=dict(cone=dict(angle=math.radians(25)))))
        extensions += ["VRMC_node_constraint", "VRMC_springBone_limit"]

    spring_chain = dict(name="Hair", center=head, joints=[spring_settings, dict(node=tip)])
    meta = dict(name="Constraint sample", authors=["AvaAvaDance"], licenseUrl="https://vrm.dev/licenses/1.0/")
    document = dict(asset=dict(version="2.0"), scene=0, scenes=[dict(nodes=[hips, mesh])], nodes=nodes,
                    extensionsUsed=extensions,
                    extensions=dict(VRMC_vrm=dict(specVersion="1.0", meta=meta, humanoid=dict(humanBones=human)),
                                    VRMC_springBone=dict(specVersion="1.0", springs=[spring_chain])),
                    meshes=[dict(primitives=[dict(attributes=attributes, indices=indices)])],
                    skins=[dict(joints=skinned_joints, inverseBindMatrices=inverse_bind)],
                    accessors=accessors, bufferViews=views, buffers=[dict(byteLength=len(binary))])
    if motion:
        document["materials"] = [dict(doubleSided=True, pbrMetallicRoughness=dict(baseColorFactor=[.25,.62,.86,1], metallicFactor=0, roughnessFactor=.85))]
        primitive = document["meshes"][0]["primitives"][0]
        primitive.update(material=0, targets=[dict(POSITION=blink)])
        document["meshes"][0].update(weights=[0], extras=dict(targetNames=["Blink"]))
        document["extensions"]["VRMC_vrm"]["expressions"] = dict(
            preset=dict(blink=dict(morphTargetBinds=[dict(node=mesh, index=0, weight=1)])))
    write_glb(path, document, binary)
    return document, binary


def write_glb(path, document, binary):
    encoded = json.dumps(document, separators=(",", ":")).encode()
    encoded += b" " * (-len(encoded) % 4)
    path.write_bytes(struct.pack("<4sII", b"glTF", 2, 28+len(encoded)+len(binary)) +
                     struct.pack("<I4s", len(encoded), b"JSON")+encoded +
                     struct.pack("<I4s", len(binary), b"BIN\0")+binary)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("path", type=Path)
    parser.add_argument("--unconstrained", action="store_true")
    parser.add_argument("--motion", action="store_true")
    args = parser.parse_args()
    make_fixture(args.path, args.unconstrained, motion=args.motion)
