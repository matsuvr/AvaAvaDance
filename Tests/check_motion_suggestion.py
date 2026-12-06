"""Apply a Japanese motion suggestion in the packaged Windows editor."""
from ctypes import byref
from ctypes.wintypes import DWORD
from pathlib import Path
import sys
import time

from check_main_window import launch, user
from desktop_mcp import connect_mcp
from make_spring_bone_fixture import make_fixture


def check(application, directory):
    model = directory / "dancer.vrm"
    project = directory / "suggestion.avaproject"
    make_fixture(model, motion=True)
    with connect_mcp(application) as api:
        def connect(hwnd):
            pid = DWORD()
            user.GetWindowThreadProcessId(hwnd, byref(pid))
            api.call("connect", pid=pid.value)

        def ui(name):
            return next(row for row in api.call("ui", query=name)["items"] if row["name"] == name)

        def click(name):
            row = ui(name)
            assert row["enabled"], row
            api.call("control", id=row["id"], action="activate")

        def click_label(label):
            row = next(row for row in api.call("ui", query=label)["items"]
                       if row["label"] == label and row["enabled"])
            api.call("control", id=row["id"], action="activate")

        def field(name, value):
            api.call("control", id=ui(name)["id"], action="set", value=value)

        def wait_for(predicate, seconds=40):
            deadline = time.monotonic() + seconds
            while time.monotonic() < deadline:
                state = api.call("state")
                if not state["importing"] and predicate(state):
                    return state
                time.sleep(.15)
            raise AssertionError(state)

        def samples(owner):
            sample = api.call("motion_context", owner=owner, startFrame=8, endFrame=39, keyLimit=0,
                              frames=[8, 9, 19, 29, 38, 39], bones=["hips", "leftFoot", "rightFoot"])
            return [{"frame": row["frame"], "pose": row["evaluated"]} for row in sample["samples"]]

        def start_suggestion():
            api.call("command", id="core.MotionSuggestion")
            field("motion-suggestion-prompt", "うれしくてつい足取りが弾む")
            field("motion-suggestion-duration", 1)
            field("motion-suggestion-first", 9)
            wait_for(lambda state: ui("motion-suggestion-start")["enabled"])
            click("motion-suggestion-start")

        def check_limit(text, count, allowed):
            field("motion-suggestion-prompt", text)
            wait_for(lambda state: count in ui("motion-suggestion-usage")["label"])
            assert ui("motion-suggestion-start")["enabled"] is allowed
            assert ui("motion-suggestion-prompt")["value"] == text

        with launch(application, directory, "motion-suggestion") as hwnd:
            connect(hwnd)
            api.call("command", id="core.About")
            click_label("モーション提案のライセンス")
            click_label("THIRD_PARTY_NOTICES.txt")
            attribution = "Licensed by NVIDIA Corporation under the NVIDIA Open Model License"
            assert any(attribution in row["label"] for row in api.call("ui", query=attribution)["items"])
            click_label("戻る")
            click_label("戻る")
            click_label("OK")
            api.call("command", id="core.ImportModel", paths=[str(model)])
            initial = wait_for(lambda state: state["modelMode"])
            owner = initial["selectedOwner"]
            before = samples(owner)
            api.call("command", id="core.MotionSuggestion")
            check_limit("あ" * 100, "100/100 文字", True)
            check_limit("あ" * 101, "101/100 文字", False)
            check_limit(" ".join(["walk"] * 100), "100/100 トークン", True)
            check_limit(" ".join(["walk"] * 101), "101/100 トークン", False)
            check_limit(" ".join(["forward"] * 100), "100/100 トークン", True)
            field("motion-suggestion-prompt", "い" * 101)
            check_limit("い" * 100, "100/100 文字", True)
            click("motion-suggestion-cancel")
            assert wait_for(lambda state: not state["dialog"])["undo"] == initial["undo"]

            start_suggestion()
            click("motion-suggestion-cancel")
            assert wait_for(lambda state: not state["dialog"])["undo"] == initial["undo"]
            assert samples(owner) == before

            start_suggestion()
            wait_for(lambda state: ui("motion-suggestion-start")["enabled"], seconds=240)
            assert ui("motion-suggestion-apply")["enabled"], ui("motion-suggestion-status")
            assert api.call("state")["undo"] == initial["undo"]
            click("motion-suggestion-apply")
            assert wait_for(lambda state: not state["dialog"])["undo"] == initial["undo"] + 1
            api.call("transport", action="stop")
            after = samples(owner)
            assert after[0] == before[0] and after[-1] == before[-1]
            assert after[1:-1] != before[1:-1]
            api.call("transport", action="undo")
            assert samples(owner) == before
            api.call("transport", action="redo")
            assert samples(owner) == after
            api.call("command", id="core.SaveAs", paths=[str(project)])
        with launch(application, directory, "motion-suggestion-reopen") as hwnd:
            connect(hwnd)
            api.call("command", id="core.Open", paths=[str(project)])
            restored = wait_for(lambda state: state["projectPath"] == str(project))
            assert samples(restored["selectedOwner"]) == after
    print("PASS motion suggestion input limits, cancellation, playback, range, undo/redo and reopen", flush=True)


if __name__ == "__main__":
    check(*(Path(arg).resolve() for arg in sys.argv[1:]))
