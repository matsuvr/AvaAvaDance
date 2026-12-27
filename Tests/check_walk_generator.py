"""Check procedural walk generation on a loaded VRM avatar, including range, preview, undo/redo and reload."""
from ctypes import byref
from ctypes.wintypes import DWORD
import math
from pathlib import Path
import sys
import time

from check_main_window import launch, user
from desktop_mcp import connect_mcp
from make_spring_bone_fixture import make_fixture


def check(application, directory):
    model = directory / "walker.vrm"
    project = directory / "walk.avaproject"
    make_fixture(model, motion=True)
    with connect_mcp(application) as api:
        def connect(hwnd):
            pid = DWORD()
            user.GetWindowThreadProcessId(hwnd, byref(pid))
            api.call("connect", pid=pid.value)

        def wait_for(predicate, timeout=40):
            deadline = time.monotonic() + timeout
            state = None
            while time.monotonic() < deadline:
                state = api.call("state")
                if not state["importing"] and predicate(state):
                    return state
                time.sleep(0.05)
            raise AssertionError(state)

        def ui(name, require_enabled=True):
            deadline = time.monotonic() + 20
            last = None
            while time.monotonic() < deadline:
                rows = [r for r in api.call("ui", query=name)["items"] if r["name"] == name]
                if rows:
                    last = rows[0]
                    if not require_enabled or last["enabled"]:
                        return last
                time.sleep(0.05)
            raise AssertionError((name, last))

        def control(name, value=None):
            row = ui(name)
            if value is None:
                return api.call("control", id=row["id"], action="activate")
            return api.call("control", id=row["id"], action="set", value=value)

        def sample_bones(owner, frames):
            result = {}
            for offset in range(0, len(frames), 32):
                chunk = frames[offset:offset + 32]
                ctx = api.call("motion_context", owner=owner, startFrame=min(chunk), endFrame=max(chunk),
                               bones=["hips", "leftFoot", "rightFoot", "leftLowerLeg", "rightLowerLeg"],
                               frames=chunk, keyLimit=0)
                for s in ctx["samples"]:
                    result[s["frame"]] = {b["role"]: b["position"] for b in s["evaluated"]}
            return result

        def compare(actual, expected, frames):
            for f in frames:
                for role in expected[f]:
                    assert math.dist(actual[f][role], expected[f][role]) < 0.0005, (f, role, actual[f][role], expected[f][role])

        with launch(application, directory, "walk") as hwnd:
            connect(hwnd)
            api.call("command", id="core.ImportModel", paths=[str(model)])
            owner = wait_for(lambda s: s["modelMode"])["selectedOwner"]

            first, last = 10, 70
            frames = list(range(first - 1, last + 2))
            before = sample_bones(owner, frames)
            history = api.call("state")["undo"]

            api.call("transport", action="seek", frame=first)
            api.call("command", id="core.GenerateWalk")
            wait_for(lambda s: s["dialog"])
            ui("walk-apply")

            control("walk-first", first)
            control("walk-last", last)
            pace_choices = ui("walk-pace")["choices"]
            control("walk-pace", pace_choices[2])
            ui("walk-apply")
            control("walk-pace", pace_choices[1])
            control("walk-stride", 1.0)
            ui("walk-apply")
            control("walk-apply")

            result = wait_for(lambda s: not s["dialog"])
            assert result["undo"] == history + 1, result
            if result["playing"]:
                api.call("transport", action="stop")

            after = sample_bones(owner, frames)
            compare(after, before, [first - 1, last + 1])

            start_hips = after[first]["hips"]
            end_hips = after[last]["hips"]
            travel = math.hypot(end_hips[0] - start_hips[0], end_hips[2] - start_hips[2])
            assert travel > 0.8, f"Expected forward walk displacement > 0.8 m, got {travel:.3f} m"

            left_ys = [after[f]["leftFoot"][1] for f in range(first, last + 1)]
            right_ys = [after[f]["rightFoot"][1] for f in range(first, last + 1)]
            assert max(left_ys) - min(left_ys) > 0.03, ("Left foot did not swing", min(left_ys), max(left_ys))
            assert max(right_ys) - min(right_ys) > 0.03, ("Right foot did not swing", min(right_ys), max(right_ys))
            assert abs(min(left_ys) - min(right_ys)) < 0.02, ("Left/right floor mismatch", min(left_ys), min(right_ys))

            api.call("transport", action="undo")
            compare(sample_bones(owner, frames), before, frames)
            api.call("transport", action="redo")
            compare(sample_bones(owner, frames), after, frames)

            in_place_frames = list(range(80, 121))
            api.call("transport", action="seek", frame=80)
            api.call("command", id="core.GenerateWalk")
            wait_for(lambda s: s["dialog"])
            control("walk-first", 80)
            control("walk-last", 120)
            control("walk-in-place", True)
            ui("walk-apply")
            control("walk-apply")
            ip_result = wait_for(lambda s: not s["dialog"])
            if ip_result["playing"]:
                api.call("transport", action="stop")

            in_place = sample_bones(owner, in_place_frames)
            ip_travel = math.hypot(in_place[120]["hips"][0] - in_place[80]["hips"][0],
                                   in_place[120]["hips"][2] - in_place[80]["hips"][2])
            assert ip_travel < 0.15, f"Expected in-place walk to stay near origin, moved {ip_travel:.3f} m"
            ip_left_ys = [in_place[f]["leftFoot"][1] for f in in_place_frames]
            assert max(ip_left_ys) - min(ip_left_ys) > 0.03, "In-place walk did not move feet"

            api.call("command", id="core.SaveAs", paths=[str(project)])
            print(f"walk-generator: travel={travel:.3f}m, inPlace={ip_travel:.3f}m, footLiftL={max(left_ys)-min(left_ys):.3f}m", flush=True)

        with launch(application, directory, "walk-reopen") as hwnd:
            connect(hwnd)
            api.call("command", id="core.Open", paths=[str(project)])
            wait_for(lambda s: s["projectPath"] == str(project))
            reopened_owner = wait_for(lambda s: s["modelMode"])["selectedOwner"]
            compare(sample_bones(reopened_owner, frames), after, frames)

    print("PASS walk generator: forward & in-place walk, floor contact, range preservation, undo/redo and cold reopen")


if __name__ == "__main__":
    check(*(Path(arg).resolve() for arg in sys.argv[1:]))
