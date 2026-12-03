"""Generate a VRM 1.0 with node constraints and a visible spring-driven mesh."""
import argparse
import json
import math
import struct
from pathlib import Path


def make_fixture(path, unconstrained=False):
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
        arm = node(side+"UpperArm", [sign*.15, .25, 0], spine, True)
        elbow = node(side+"LowerArm", [sign*.3, 0, 0], arm, True)
        node(side+"Hand", [sign*.25, 0, 0], elbow, True)
        leg = node(side+"UpperLeg", [sign*.12, -.1, 0], hips, True)
        knee = node(side+"LowerLeg", [0, -.45, 0], leg, True)
        node(side+"Foot", [0, -.45, 0], knee, True)
    cascade = node("ConstraintCascade", [0, .18, -.12], spine)
    rotation = node("ConstraintRotation", [0, .18, .12], spine)
    aim = node("ConstraintAim", [.2, .18, 0], spine)
    roll = node("ConstraintRoll", [0, .08, .08], spine)
    source = node("ConstraintSource", [-.2, .18, 0], spine)
    spring = node("HairSpring", [0, .1, 0], head)
    tip = node("HairTip", [0, .2, 0], spring)
    mesh = node("FixtureMesh", [0, 0, 0])
    nodes[mesh].update(mesh=0, skin=0)

    position = accessor([(-.3, 0, 0), (.3, 0, 0), (0, 1.9, 0)], "VEC3", min=[-.3, 0, 0], max=[.3, 1.9, 0])
    normal = accessor([(0, 0, 1)]*3, "VEC3")
    joints = accessor([(0, 0, 0, 0), (0, 0, 0, 0), (1, 0, 0, 0)], "VEC4", "H")
    weights = accessor([(1, 0, 0, 0)]*3, "VEC4")
    indices = accessor([(0,), (1,), (2,)], "SCALAR", "H")
    skinned_joints = [hips, spring, cascade, rotation, aim, roll, source]
    bind_positions = [(0, 1, 0), (0, 1.7, 0)]
    bind_positions += [(x, 1.2 + y, z) for x, y, z in (nodes[j]["translation"] for j in skinned_joints[2:])]
    inverse_bind = accessor([
        (1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, -x, -y, -z, 1) for x, y, z in bind_positions
    ], "MAT4")
    attributes = dict(POSITION=position, NORMAL=normal, JOINTS_0=joints, WEIGHTS_0=weights)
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
    encoded = json.dumps(document, separators=(",", ":")).encode()
    encoded += b" " * (-len(encoded) % 4)
    path.write_bytes(struct.pack("<4sII", b"glTF", 2, 28+len(encoded)+len(binary)) +
                     struct.pack("<I4s", len(encoded), b"JSON")+encoded +
                     struct.pack("<I4s", len(binary), b"BIN\0")+binary)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("path", type=Path)
    parser.add_argument("--unconstrained", action="store_true")
    args = parser.parse_args()
    make_fixture(args.path, args.unconstrained)
