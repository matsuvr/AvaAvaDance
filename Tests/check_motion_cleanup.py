"""Exercise motion cleanup on a turning dancer in the packaged Windows editor."""
from base64 import b64decode
from ctypes import byref
from ctypes.wintypes import DWORD
from io import BytesIO
import math
from pathlib import Path
import sys
import time
from PIL import Image, ImageChops, ImageStat

from check_main_window import launch, user
from desktop_mcp import connect_mcp
from make_spring_bone_fixture import make_fixture


def angle(a, b):
    dot = abs(sum(x*y for x, y in zip(a, b))) / (math.hypot(*a)*math.hypot(*b))
    return math.degrees(2 * math.acos(min(1, dot)))


def author_dance_step(api, owner, ctx, write):
    """Raise the left foot with IK, then turn on its toe while the right leg kicks in FK."""
    def ramp(at, start, end):
        return min(1, max(0, (at - start) / (end - start)))

    def rotation(axis, degrees):
        half = math.radians(degrees) / 2
        quat = dict(X=0, Y=0, Z=0, W=math.cos(half))
        quat[axis] = math.sin(half)
        return quat

    roles = ctx["roles"]
    handles = {c["tip"]: c["handle"] for c in ctx["ik"]}
    left_ik = handles[roles["leftFoot"]]
    names = {t["id"]: t["name"] for t in api.call("tracks", owner=owner, limit=256)["items"]}
    write(ctx["ik"][0]["switchTrack"], [(0, {"DisabledIK": [names[h] for h in handles.values() if h != left_ik]})])
    feet, pelvis, knees, spine = [], [], [], []
    for at in range(73):
        lift = .38*ramp(at, 3, 15) + .016*ramp(at, 15, 23) - .396*ramp(at, 23, 31)
        turn = 66*ramp(at, 38, 58)
        cos, sin = math.cos(math.radians(turn)), math.sin(math.radians(turn))
        feet.append((at, {"Position": dict(X=-.1*sin, Y=lift, Z=.1*(1-cos)), "Rotation": rotation("Y", turn)}))
        pelvis.append((at, {"Position": dict(X=.12*(cos-1)-.1*sin, Y=0, Z=.1*(1-cos)-.12*sin),
                            "Rotation": rotation("Y", turn)}))
        bend = 83*ramp(at, 34, 48) + 1.6*ramp(at, 48, 56) - 84.6*ramp(at, 56, 66)
        knees.append((at, {"Rotation": rotation("X", bend)}))
        lean = 49*ramp(at, 6, 16) + 2*ramp(at, 16, 26)
        spine.append((at, {"Rotation": rotation("Z", lean)}))
    write(left_ik, feet)
    write(roles["hips"], pelvis)
    write(roles["rightLowerLeg"], knees)
    write(roles["spine"], spine)


def check(application, directory):
    model = directory / "dancer.vrm"
    project = directory / "cleanup.avaproject"
    make_fixture(model, motion=True)
    first, last = 2, 33
    frames = list(range(first - 1, last + 2))
    bones = ["leftHand", "rightHand", "leftUpperArm", "leftLowerArm", "spine",
             "leftLowerLeg", "rightLowerLeg", "leftFoot", "rightFoot"]
    with connect_mcp(application) as api:
        def connect(hwnd):
            pid = DWORD()
            user.GetWindowThreadProcessId(hwnd, byref(pid))
            api.call("connect", pid=pid.value)

        def wait(description, get):
            deadline = time.monotonic() + 40
            while time.monotonic() < deadline:
                value = get()
                if value:
                    return value
                time.sleep(.05)
            raise AssertionError((description, api.call("state"), api.call("ui", query="cleanup-status")))

        def control(name):
            return next(row for row in api.call("ui", query="cleanup-" + name)["items"]
                        if row["name"] == "cleanup-" + name)

        def set_field(name, value):
            row = control(name)
            assert row["enabled"], row
            api.call("control", id=row["id"], action="set", value=value)

        def click(name):
            row = control(name)
            assert row["enabled"], row
            api.call("control", id=row["id"], action="activate")

        def ready():
            wait("latest correction", lambda: control("apply")["enabled"])

        def start(smooth, accent, frame_range=None):
            start_frame, end_frame = frame_range or (first, last)
            api.call("command", id="core.MotionCleanup")
            set_field("first", start_frame)
            set_field("last", end_frame)
            ready()
            set_field("smooth", smooth)
            set_field("accent", accent)
            ready()

        def markers():
            return [int(value) for value in control("marker")["choices"] if value.isdecimal()]

        def part(index):
            set_field("arm", control("arm")["choices"][index])

        def close(button, history):
            click(button)
            wait("dialog closed", lambda: not api.call("state")["dialog"])
            state = api.call("state")
            assert state["undo"] == history, state

        def sample(owner):
            output = {}
            for offset in range(0, len(frames), 20):
                chunk = frames[offset:offset + 20]
                ctx = api.call("motion_context", owner=owner, startFrame=chunk[0], endFrame=chunk[-1],
                               bones=bones, frames=chunk, keyLimit=0)
                roles = {v: k for k, v in ctx["roles"].items()}
                for row in ctx["samples"]:
                    local = {roles[t["track"]]: t for t in row["tracks"]}
                    pose = {}
                    for b in row["evaluated"]:
                        track = local[b["role"]]
                        rotation = track["sampled"]["Rotation"]
                        pose[b["role"]] = (b["position"], b["rotation"], track["baseSample"],
                                           tuple(rotation[axis] for axis in "XYZW"))
                    output[row["frame"]] = pose
            return output

        def same_pose(actual, expected, at_frames, roles=None):
            if roles is None:
                roles = bones
            for at in at_frames:
                for role in roles:
                    a, b = actual[at][role], expected[at][role]
                    assert math.dist(a[0], b[0]) < .0001 and angle(a[1], b[1]) < .01, (at, role, a, b)

        def measure_jitter(samples):
            hold = [angle(samples[f]["leftLowerArm"][3], (0, 0, 0, 1)) for f in range(20, 30)]
            return math.sqrt(sum(degrees**2 for degrees in hold) / len(hold))

        def camera():
            return api.call("preview", surface="camera", size=640)

        def image(encoded):
            with Image.open(BytesIO(b64decode(encoded))) as shot:
                return shot.convert("RGB")

        def distance(a, b):
            return sum(ImageStat.Stat(ImageChops.difference(a, b)).mean)

        def preview_change(at):
            set_field("frame", at)
            set_field("original", True)
            time.sleep(.2)
            original = image(camera())
            set_field("original", False)

            def changed():
                shot = image(camera())
                return shot if distance(shot, original) > .01 else None

            return original, wait("corrected frame differs from original", changed)

        def compare_committed_preview(at, original, corrected, exact=False):
            api.call("transport", action="seek", frame=at)

            def matches():
                shot = image(camera())
                if exact:
                    return ImageChops.difference(shot, corrected).getbbox() is None
                return distance(shot, corrected) < distance(shot, original) * .5

            wait("saved frame matches corrected preview", matches)

        edits = []

        def write(track, points):
            snapshot = api.call("keys", owner=owner, track=track)
            for at, value in points:
                edits.append(dict(Owner=owner, Track=track, Frame=at, Revision=snapshot["revision"],
                                  Value={**snapshot["current"], **value}))

        with launch(application, directory, "motion-cleanup") as hwnd:
            connect(hwnd)
            api.call("command", id="core.ImportModel", paths=[str(model)])
            wait("model import", lambda: api.call("state")["modelMode"])
            owner = api.call("state")["selectedOwner"]
            ctx = api.call("motion_context", owner=owner, startFrame=0, endFrame=35, keyLimit=0)
            roles = ctx["roles"]
            names = {t["id"]: t["name"] for t in api.call("tracks", owner=owner, limit=256)["items"]}
            write(ctx["ik"][0]["switchTrack"], [(0, {"DisabledIK": [names[c["handle"]] for c in ctx["ik"]]})])
            swing = lambda f: min(70, max(0, f - 4) * 7) + (.10 * (f-14) + (-1)**f * .3 if f > 14 else 0)
            for role, axis, degrees in (
                    ("leftUpperArm", "Z", swing), ("leftLowerArm", "Z", lambda f: (-1)**f if f > 15 else 0),
                    ("rightUpperArm", "Z", lambda f: 1.2 * f), ("spine", "Y", lambda f: .55 * f),
                    ("leftLowerLeg", "X", lambda f: .4 * (-1)**f),
                    ("rightLowerLeg", "X", lambda f: min(65, max(0, f - 3) * 8) + .4 * (-1)**f)):
                points = []
                for at in range(36):
                    radians = math.radians(degrees(at)) / 2
                    quat = dict(X=0, Y=0, Z=0, W=math.cos(radians))
                    quat[axis] = math.sin(radians)
                    points.append((at, {"Rotation": quat}))
                write(roles[role], points)
            api.call("edit_keys", document=ctx["document"], edits=edits)
            api.call("transport", action="seek", frame=1)
            history = api.call("state")["undo"]
            before = sample(owner)
            assert abs(measure_jitter(before) - 1) < .01
            assert before[20]["rightFoot"][0][1] - before[20]["leftFoot"][0][1] > .1

            start(1, 1)
            part(0)
            auto = markers()
            assert len(auto) == 1 and 12 <= auto[0] <= 18, auto
            part(1)
            assert not markers(), markers()
            part(0)
            set_field("frame", 8)
            click("add")
            ready()
            assert 8 in markers(), markers()
            set_field("marker", "8")
            set_field("frame", 9)
            click("move")
            ready()
            assert 9 in markers() and 8 not in markers(), markers()
            set_field("marker", "9")
            click("delete")
            ready()
            assert markers() == auto, markers()
            set_field("loop", True)
            original_frame = api.call("state")["frame"]
            previous_image = camera()
            wait("animated loop", lambda: camera() != previous_image)
            set_field("loop", False)
            assert api.call("state")["frame"] == original_frame == 1
            close("cancel", history)
            same_pose(sample(owner), before, frames)

            start(0, 0)
            close("apply", history)
            same_pose(sample(owner), before, frames)

            start(1, 0)
            close("apply", history + 1)
            smooth = sample(owner)
            jitter_before, jitter_after = measure_jitter(before), measure_jitter(smooth)
            assert jitter_after < jitter_before * .5, (jitter_before, jitter_after)
            assert angle(smooth[9]["leftUpperArm"][1], before[9]["leftUpperArm"][1]) < 1
            same_pose(smooth, before, range(16, 28), ["leftLowerLeg", "leftFoot"])
            for at in range(16, 28):
                raw_step = angle(before[at]["rightLowerLeg"][3], before[at + 1]["rightLowerLeg"][3])
                smooth_step = angle(smooth[at]["rightLowerLeg"][3], smooth[at + 1]["rightLowerLeg"][3])
                assert raw_step > .7 and smooth_step < .2, (at, raw_step, smooth_step)
            same_pose(smooth, before, [first - 1, first, last, last + 1])
            api.call("transport", action="undo")
            same_pose(sample(owner), before, frames)

            start(0, 1)
            for index in range(1, len(control("arm")["choices"])):
                part(index)
                for at in markers():
                    set_field("marker", str(at))
                    click("delete")
                    ready()
            part(0)
            set_field("marker", str(auto[0]))
            set_field("frame", 9)
            click("move")
            ready()
            preview = preview_change(10)
            close("apply", history + 1)
            compare_committed_preview(10, *preview)
            stopped = sample(owner)
            same_pose(stopped, before, frames, ["rightHand", "spine", "leftFoot", "rightFoot"])
            same_pose(stopped, before, [first - 1, first, last, last + 1])
            anchor = before[9]["leftUpperArm"][3]
            assert angle(anchor, before[11]["leftUpperArm"][3]) > 10
            for at in (9, 10, 11):
                assert angle(anchor, stopped[at]["leftUpperArm"][3]) < .1, (at, anchor, stopped[at])
            api.call("transport", action="undo")
            start(1, 1)
            close("apply", history + 1)
            after = sample(owner)
            assert measure_jitter(after) < jitter_before * .5
            assert any(angle(smooth[f]["leftUpperArm"][1], after[f]["leftUpperArm"][1]) > .2 for f in range(10, 20))
            for f in frames:
                for role in bones:
                    assert after[f][role][2] == before[f][role][2], (f, role, "base motion changed")
            same_pose(after, before, [first - 1, first, last, last + 1])
            api.call("transport", action="undo")
            same_pose(sample(owner), before, frames)
            api.call("transport", action="redo")
            same_pose(sample(owner), after, frames)
            api.call("command", id="core.SaveAs", paths=[str(project)])
            print(f"Forearm RMS angular error during hold: {jitter_before:.2f} to {jitter_after:.2f} degrees")

        with launch(application, directory, "motion-cleanup-reopen") as hwnd:
            connect(hwnd)
            api.call("command", id="core.Open", paths=[str(project)])
            wait("cold reopen", lambda: api.call("state")["projectPath"] == str(project))
            same_pose(sample(api.call("state")["selectedOwner"]), after, frames)

            amplitudes = []
            for units in (1, 100):
                scaled = directory / f"dancer-{units}-units-per-meter.vrm"
                make_fixture(scaled, motion=True, skeleton_units_per_meter=units)
                previous_owner = api.call("state")["selectedOwner"]
                api.call("command", id="core.ImportModel", paths=[str(scaled)])
                owner = wait("scaled model", lambda: (current := api.call("state")["selectedOwner"]) != previous_owner and current)
                ctx = api.call("motion_context", owner=owner, startFrame=first, endFrame=last, keyLimit=0)
                edits.clear()
                write(ctx["roles"]["leftHand"], [(f, {"Position": dict(X=units * .005 if f == 12 else 0, Y=0, Z=0)})
                                                 for f in (11, 12, 13)])
                write(ctx["roles"]["root"], [(0, {"Position": dict(X=0, Y=.75, Z=0)})])
                knee_keys = []
                for at in range(first, last + 1):
                    radians = math.radians((-1)**at) / 2
                    knee_keys.append((at, {"Rotation": dict(X=math.sin(radians), Y=0, Z=0, W=math.cos(radians))}))
                write(ctx["roles"]["leftLowerLeg"], knee_keys)
                api.call("edit_keys", document=ctx["document"], edits=edits)
                raw = sample(owner)
                foot_ik = next(chain["handle"] for chain in ctx["ik"] if chain["tip"] == ctx["roles"]["leftFoot"])
                assert any(ik["handle"] == foot_ik and ik["enabled"] for ik in ctx["samples"][0]["ik"])
                assert raw[first]["leftFoot"][0][1] - ctx["floor"]["position"][1] > .3
                start(1, 0)
                click("apply")
                wait("scale correction applied", lambda: not api.call("state")["dialog"])
                corrected = sample(owner)
                same_pose(corrected, raw, frames, ["leftFoot"])
                for at in range(16, 26):
                    assert angle(raw[at]["leftLowerLeg"][3], corrected[at]["leftLowerLeg"][3]) < .01
                excursion = lambda rows: math.dist(rows[12]["leftHand"][0], rows[first]["leftHand"][0])
                before_spike, after_spike = excursion(raw), excursion(corrected)
                assert .001 < before_spike < .02 and 0 < after_spike < before_spike / 2, (units, before_spike, after_spike)
                amplitudes.append((before_spike, after_spike))
            assert math.dist(*amplitudes) < .00005, amplitudes
            print("World-space wrist impulse before/after for m and cm skeletons:", amplitudes)
            api.call("command", id="core.SaveAs", paths=[str(directory / "scaled.avaproject")])

        with launch(application, directory, "motion-cleanup-dance") as hwnd:
            connect(hwnd)
            api.call("command", id="core.ImportModel", paths=[str(model)])
            wait("dance rig", lambda: api.call("state")["modelMode"])
            assert api.call("state", section="render")["groundShadow"]
            owner = api.call("state")["selectedOwner"]
            first, last = 2, 70
            frames = list(range(first - 1, last + 2))
            bones = ["root", "hips", "spine", "leftUpperLeg", "leftLowerLeg", "leftFoot", "leftToes",
                     "rightUpperLeg", "rightLowerLeg", "rightFoot", "rightToes", "leftFootIK"]
            ctx = api.call("motion_context", owner=owner, startFrame=first, endFrame=last, keyLimit=0)
            edits.clear()
            author_dance_step(api, owner, ctx, write)
            api.call("edit_keys", document=ctx["document"], edits=edits)
            history = api.call("state")["undo"]
            raw = sample(owner)
            left = ["leftUpperLeg", "leftLowerLeg", "leftFoot", "leftToes", "leftFootIK"]
            right = ["rightUpperLeg", "rightLowerLeg", "rightFoot", "rightToes"]
            for role, at in (("leftFoot", 15), ("rightFoot", 48)):
                assert raw[at][role][0][1] > raw[33][role][0][1] + .25, (role, at)
            assert math.dist(raw[38]["leftFoot"][0], raw[58]["leftFoot"][0]) > .09
            assert angle(raw[38]["hips"][1], raw[58]["hips"][1]) > 60
            assert angle(raw[38]["leftFoot"][1], raw[58]["leftFoot"][1]) > 60
            for f in range(38, 59):
                assert math.dist(raw[f]["leftToes"][0], raw[38]["leftToes"][0]) < .0001, f

            def preserve_step(corrected, original):
                same_pose(corrected, original, range(31, last + 1), left)
                same_pose(corrected, original, range(first, 35), right)
                same_pose(corrected, original, range(66, last + 1), right)
                same_pose(corrected, original, [3, 4, 30, 31, 32, 33, 34, 35, 65, 66], left + right)
                same_pose(corrected, original, frames, ["root", "hips"])
                same_pose(corrected, original, [first - 1, first, last, last + 1], bones)

            api.call("transport", action="seek", frame=47)
            time.sleep(.2)
            original_turn = image(camera())
            api.call("transport", action="seek", frame=0)
            start(0, 1)
            assert len(control("arm")["choices"]) == 5, control("arm")
            for index, arrival, manual, planted in ((2, 15, 11, 46), (3, 48, 45, 12), (4, 16, 12, None)):
                part(index)
                detected = markers()
                candidates = [f for f in detected if abs(f - arrival) <= 3]
                assert len(candidates) == 1, (index, arrival, detected)
                if index == 2:
                    assert all(4 < f < 30 for f in detected), detected
                if index == 3:
                    assert all(35 < f < 65 for f in detected), detected
                if index == 4:
                    assert all(f < 30 for f in detected), detected
                set_field("marker", str(candidates[0]))
                if planted is not None:
                    for at in (planted, 30, 31, 34, 35):
                        set_field("frame", at)
                        assert not control("add")["enabled"] and not control("move")["enabled"], (index, at)
                set_field("frame", manual)
                click("move")
                ready()
                assert manual in markers() and candidates[0] not in markers(), (index, markers())
                set_field("marker", str(manual))
                click("delete")
                ready()
                assert manual not in markers(), (index, markers())
                set_field("frame", manual)
                click("add")
                ready()
                assert manual in markers(), (index, markers())

            part(2)
            for at in range(30, 22, -1):
                set_field("frame", at)
                if control("add")["enabled"]:
                    click("add")
                    ready()
                    break
            else:
                raise AssertionError("No editable swing frame on the approach to left touchdown")
            preview = preview_change(47)
            assert ImageChops.difference(original_turn, preview[0]).getbbox() is None
            close("apply", history + 1)
            compare_committed_preview(47, *preview, exact=True)
            stopped = sample(owner)
            for f in (12, 13):
                assert math.dist(raw[11]["leftFoot"][0], raw[f]["leftFoot"][0]) > .02
                assert math.dist(raw[11]["leftFoot"][0], stopped[f]["leftFoot"][0]) < .001, f
            for role, anchor in (("rightLowerLeg", 45), ("spine", 12)):
                for f in (anchor+1, anchor+2):
                    assert angle(raw[anchor][role][3], raw[f][role][3]) > 4
                    assert angle(raw[anchor][role][3], stopped[f][role][3]) < .1, (role, f)
            preserve_step(stopped, raw)
            api.call("transport", action="undo")
            same_pose(sample(owner), raw, frames, bones)
            api.call("transport", action="redo")
            same_pose(sample(owner), stopped, frames, bones)
            api.call("transport", action="undo")
            start(.65, .65)
            close("apply", history + 1)
            automatic = sample(owner)
            preserve_step(automatic, raw)
            turn = angle(automatic[38]["leftFoot"][1], automatic[58]["leftFoot"][1])
            toe_drift = max(math.dist(automatic[f]["leftToes"][0], raw[38]["leftToes"][0])
                            for f in range(38, 59))
            print(f"Planted toe moved {toe_drift*1000:.3f} mm through a {turn:.1f}-degree turn at default strengths")
            for role, arrival in (("leftFoot", 15), ("rightFoot", 48)):
                assert any(math.dist(automatic[f][role][0], raw[f][role][0]) > .001
                           for f in range(arrival - 4, arrival + 4)), (role, arrival)
            assert any(angle(automatic[f]["spine"][1], raw[f]["spine"][1]) > .1 for f in range(12, 20))
            dance_project = directory / "dance.avaproject"
            api.call("command", id="core.SaveAs", paths=[str(dance_project)])

            api.call("transport", action="undo")
            grounded = raw
            edits.clear()
            scale_y = ctx["model"]["rigToSceneRowMajor"][5]
            write(ctx["roles"]["root"], [(0, {"Position": dict(X=0, Y=1.3/scale_y, Z=0)})])
            api.call("edit_keys", document=ctx["document"], edits=edits)
            raw = sample(owner)
            clearance = raw[33]["leftToes"][0][1] - ctx["floor"]["position"][1]
            assert clearance > 1.25, clearance
            for f in frames:
                for role in bones:
                    p, rotation = grounded[f][role][:2]
                    current, current_rotation = raw[f][role][:2]
                    assert math.dist(current, (p[0], p[1]+1.3, p[2])) < .0001, (f, role, p, current)
                    assert angle(rotation, current_rotation) < .01, (f, role)
            history = api.call("state")["undo"]
            start(.65, .65)
            for index, arrival, planted in ((2, 15, 46), (3, 48, 12)):
                part(index)
                assert any(abs(at - arrival) <= 3 for at in markers()), (index, markers())
                for at in (planted, 30, 31, 34, 35):
                    set_field("frame", at)
                    assert not control("add")["enabled"], ("raised motion", index, at)
            close("apply", history + 1)
            raised = sample(owner)
            preserve_step(raised, raw)
            for role, arrival in (("leftFoot", 15), ("rightFoot", 48)):
                assert any(math.dist(raised[f][role][0], raw[f][role][0]) > .001
                           for f in range(arrival - 4, arrival + 4)), ("raised motion", role)
            api.call("transport", action="undo")
            start(0, 1, (45, 49))
            part(2)
            set_field("frame", 47)
            assert not control("add")["enabled"], "A five-frame selection must preserve its turning support foot"
            close("cancel", history)
            api.call("transport", action="redo")
            api.call("command", id="core.SaveAs", paths=[str(directory / "dance-raised.avaproject")])

        with launch(application, directory, "motion-cleanup-dance-reopen") as hwnd:
            connect(hwnd)
            api.call("command", id="core.Open", paths=[str(dance_project)])
            wait("reopen corrected dance", lambda: api.call("state")["projectPath"] == str(dance_project))
            same_pose(sample(api.call("state")["selectedOwner"]), automatic, frames, bones)
    print("PASS motion cleanup: denoising, arm/leg/torso stops, toe pivot, weight transfer, animated IK, preview, history, reopen, rig scale")


if __name__ == "__main__":
    check(*(Path(arg).resolve() for arg in sys.argv[1:]))
