"""Check planted and airborne feet in the Windows application, including recorded VMC input."""
from ctypes import byref
from ctypes.wintypes import DWORD
import math
from pathlib import Path
import socket
import sys
import time

from check_main_window import launch, user
from check_vmc_capture import bundle, message
from desktop_mcp import connect_mcp
from make_spring_bone_fixture import make_fixture


def check(application, directory):
    model = directory / "dancer.vrm"
    make_fixture(model, motion=True)
    with connect_mcp(application) as api:
        def connect(hwnd):
            pid = DWORD()
            user.GetWindowThreadProcessId(hwnd, byref(pid))
            api.call("connect", pid=pid.value)

        def wait_for(predicate):
            deadline = time.monotonic() + 40
            while time.monotonic() < deadline:
                state = api.call("state")
                if not state["importing"] and predicate(state):
                    return state
                time.sleep(.05)
            raise AssertionError(state)

        def ui(name):
            row = next(r for r in api.call("ui", query=name)["items"] if r["name"] == name)
            assert row["enabled"], row
            return row

        def control(name, value=None):
            row = ui(name)
            if value is None:
                return api.call("control", id=row["id"], action="activate")
            return api.call("control", id=row["id"], action="set", value=value)

        def samples(frames):
            ctx = api.call("motion_context", owner=owner, startFrame=min(frames), endFrame=max(frames),
                           bones=["leftFoot", "rightFoot", "root"], frames=frames, keyLimit=0)
            return {s["frame"]: ({b["role"]: b["position"] for b in s["evaluated"]},
                                 {ik["handle"]: ik["enabled"] for ik in s["ik"]}) for s in ctx["samples"]}

        def compare(actual, expected, frames):
            for f in frames:
                assert actual[f][1] == expected[f][1], (f, actual[f], expected[f])
                for role in expected[f][0]:
                    assert math.dist(actual[f][0][role], expected[f][0][role]) < .0002, (f, role)

        for source in ("edited", "vmc"):
            project = directory / (source + ".avaproject")
            with launch(application, directory, source) as hwnd:
                connect(hwnd)
                api.call("command", id="core.ImportModel", paths=[str(model)])
                owner = wait_for(lambda s: s["modelMode"])["selectedOwner"]
                ctx = api.call("motion_context", owner=owner, startFrame=0, endFrame=36, keyLimit=0)
                roles = ctx["roles"]
                chains = {c["tip"]: c["handle"] for c in ctx["ik"]}
                left, right = [chains[roles[r]] for r in ("leftFoot", "rightFoot")]
                scale = abs(ctx["model"]["rigToSceneRowMajor"][5])
                if source == "edited":
                    edits = []
                    def key(track, at, **channels):
                        snapshot = api.call("keys", owner=owner, track=track)
                        edits.append(dict(Owner=owner, Track=track, Frame=at, Revision=snapshot["revision"],
                                          Value=dict(snapshot["current"], **channels)))
                    names = {t["id"]: t["name"] for t in api.call("tracks", owner=owner, limit=256)["items"]}
                    key(ctx["ik"][0]["switchTrack"], 0, DisabledIK=[names[c["handle"]] for c in ctx["ik"]])
                    key(roles["root"], 32, Position=dict(X=.16, Y=0, Z=0))
                    for at, degrees in ((5, 0), (10, 62), (18, 62), (23, 0)):
                        angle = math.radians(degrees) / 2
                        key(roles["rightLowerLeg"], at, Rotation=dict(X=math.sin(angle), Y=0, Z=0, W=math.cos(angle)))
                    api.call("edit_keys", document=ctx["document"], edits=edits)
                    first, last = 3, 28
                else:
                    api.call("command", id="core.VmcCapture")
                    with socket.socket(socket.AF_INET, socket.SOCK_DGRAM) as port_probe:
                        port_probe.bind(("127.0.0.1", 0))
                        port = port_probe.getsockname()[1]
                    control("vmc-port", port)
                    control("vmc-record")
                    with socket.socket(socket.AF_INET, socket.SOCK_DGRAM) as udp:
                        for i in range(16):
                            udp.sendto(bundle(message("Root/Pos", "root", i * .005, 0, 0, 0, 0, 0, 1),
                                              message("Bone/Pos", "Hips", 0, 1, 0, 0, 0, 0, 1)), ("127.0.0.1", port))
                            time.sleep(.035)
                    control("vmc-stop")
                    control("vmc-insert")
                    first, last = 2, 14

                frames = list(range(first-1, last+2))
                before = samples(frames)
                history = api.call("state")["undo"]
                if source == "edited":
                    api.call("transport", action="seek", frame=8)
                    api.call("command", id="core.SelectBones")
                    api.call("command", id="core.AutoFootIK")
                    assert (ui("foot-ik-first")["value"], ui("foot-ik-last")["value"]) == (0, 32)
                    control("foot-ik-cancel")
                    api.call("command", id="core.AutoFootIK")
                    control("foot-ik-floor", -10)
                    control("foot-ik-apply")
                    assert wait_for(lambda s: not s["dialog"])["undo"] == history
                    compare(samples(frames), before, frames)
                api.call("command", id="core.AutoFootIK")
                control("foot-ik-first", first)
                control("foot-ik-last", last)
                control("foot-ik-apply")
                result = wait_for(lambda s: not s["dialog"])
                assert result["undo"] == history + 1, result
                after = samples(frames)
                compare(after, before, [first-1, last+1])
                slip = lambda data: max(math.dist(data[first][0]["leftFoot"], data[f][0]["leftFoot"])
                                        for f in range(first, last+1))
                assert slip(before) > .025 and slip(after) < .0005, (source, slip(before), slip(after), result)
                assert all(after[f][1][left] for f in range(first, last+1))
                assert all(abs(after[f][0]["leftFoot"][1] - (-1 + .085 * scale)) < .001 for f in range(first, last+1)), after[first]
                if source == "edited":
                    assert not after[14][1][right] and after[14][0]["rightFoot"][1] > after[14][0]["leftFoot"][1]+.1
                    assert after[first][1][right] and after[last][1][right]
                api.call("transport", action="undo")
                compare(samples(frames), before, frames)
                api.call("transport", action="redo")
                compare(samples(frames), after, frames)
                api.call("command", id="core.SaveAs", paths=[str(project)])
                print(f"{source}: planted foot travelled {slip(before):.4f} m before, {slip(after):.6f} m after", flush=True)
            with launch(application, directory, source+"-reopen") as hwnd:
                connect(hwnd)
                api.call("command", id="core.Open", paths=[str(project)])
                wait_for(lambda s: s["projectPath"] == str(project))
                compare(samples(frames), after, frames)
    print("PASS automatic foot IK for edited and VMC motion, floor, swing, range, undo/redo and cold reopen")


if __name__ == "__main__":
    check(*(Path(arg).resolve() for arg in sys.argv[1:]))
