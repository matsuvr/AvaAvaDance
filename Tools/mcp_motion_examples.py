"""Build version 1 motion requests from the landmarks and roles returned by ava_motion_context."""

from math import cos, radians, sin


RIGHT_ARM = ("rightUpperArm", "rightLowerArm", "rightHand")
LEGS = tuple(side + joint for side in ("left", "right") for joint in ("UpperLeg", "LowerLeg", "Foot"))


def axis_angle(axis, degrees):
    half = radians(degrees) / 2
    return [*(component * sin(half) for component in axis), cos(half)]


def landmark(context, role):
    return next(item for item in context["samples"][0]["evaluated"] if item["role"] == role)


def in_model_start(context, point):
    basis = context["measurements"]["model"]
    offset = [a - b for a, b in zip(point, basis["origin"])]
    return [sum(a * b for a, b in zip(offset, basis[axis])) for axis in ("right", "up", "forward")]


def request(context, start, duration, placement, roles, **paths):
    return dict(schemaVersion=1, startFrame=start, durationFrames=duration, placement=placement, editTarget="base",
                writeMask=[context["roles"][role] for role in roles], **paths)


def wave(context, start, duration, anchors=()):
    shoulder = in_model_start(context, landmark(context, "rightShoulder")["position"])
    rest = in_model_start(context, landmark(context, "rightHand")["position"])
    length = context["measurements"]["rightArm"]
    outward = 1 if shoulder[0] >= 0 else -1
    keys = [dict(frame=0, position=rest)]
    for i in range(7):
        frame = round(duration * (.22 + .09 * i))
        keys.append(dict(frame=frame, position=[shoulder[0] + outward * length * (.40 + .18 * (i % 2)),
                                                shoulder[1] + length * .54, shoulder[2] + length * .20]))
    keys.append(dict(frame=duration, position=rest, interpolation="easeOut"))
    return request(context, start, duration, "replace", RIGHT_ARM, anchors=list(anchors),
                   effectors=[dict(bone="rightHand", space="modelStart", keys=keys)])


def bow(context, start, duration):
    still = axis_angle((1, 0, 0), 0)
    inclined = axis_angle((1, 0, 0), 28)
    return request(context, start, duration, "replace", (*LEGS, "spine"),
                   poseKeys=[dict(bone="spine", rotationSpace="anatomicalDelta",
                                  keys=[dict(frame=0, rotation=still),
                                        dict(frame=duration // 3, rotation=inclined, interpolation="easeInOut"),
                                        dict(frame=2 * duration // 3, rotation=inclined, interpolation="hold"),
                                        dict(frame=duration, rotation=still, interpolation="easeInOut")])],
                   contacts=[dict(bone=side + "Foot", start=0, end=duration,
                                  rotation=landmark(context, side + "Foot")["rotation"])
                             for side in ("left", "right")])


def walk(context, start, duration):
    leg = min(context["measurements"]["leftLeg"], context["measurements"]["rightLeg"])
    travel = .32 * leg
    lift = .10 * leg
    tracks = []
    for side, begin, finish in (("right", 0, duration // 2), ("left", duration // 2, duration)):
        role = side + "Foot"
        x, y, z = in_model_start(context, landmark(context, role)["position"])
        keys = [dict(frame=begin, position=[x, y, z]),
                dict(frame=(begin + finish) // 2, position=[x, y + lift, z + travel / 2]),
                dict(frame=finish, position=[x, y, z + travel], interpolation="easeOut")]
        tracks.append(dict(bone=role, space="modelStart", keys=keys))
    hip = in_model_start(context, landmark(context, "hips")["position"])
    lowered = [hip[0], hip[1] - .06 * leg, hip[2]]
    return request(context, start, duration, "append", (*LEGS, "root", "hips"),
                   rootPath=dict(keys=[dict(frame=0, position=[0, 0, 0]),
                                       dict(frame=duration, position=[0, 0, travel], interpolation="easeInOut")]),
                   poseKeys=[dict(bone="hips", positionSpace="modelFrame",
                                  keys=[dict(frame=duration // 6, position=lowered, interpolation="easeInOut"),
                                        dict(frame=5 * duration // 6, position=lowered),
                                        dict(frame=duration, position=hip, interpolation="easeInOut")])],
                   effectors=tracks, contacts=[dict(bone="leftFoot", start=0, end=duration // 2 - 1),
                                              dict(bone="rightFoot", start=duration // 2, end=duration)])


def through_poses(context, start, duration):
    return wave(context, start, duration, anchors=[duration // 2])


def placed_model_reach(context, start, duration):
    return wave(context, start, duration)
