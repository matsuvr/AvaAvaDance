"""Apply a Japanese motion suggestion in the packaged Windows editor."""
from ctypes import byref
from ctypes.wintypes import DWORD
from pathlib import Path
import json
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
            mode = ui("motion-suggestion-placement")
            assert mode["value"] == "挿入して後続をずらす" and "新規レイヤーに追加" in mode["choices"], mode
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

        def advanced():
            api.call("command", id="core.Preferences")
            click("preferences-category-advanced")

        with launch(application, directory, "motion-suggestion") as hwnd:
            connect(hwnd)
            advanced()
            assert ui("preferences-inbetween-gpu")["value"] is True
            assert ui("preferences-suggestion-gpu")["value"] is True
            field("preferences-inbetween-gpu", False)
            click("preferences-cancel")
            advanced()
            assert ui("preferences-inbetween-gpu")["value"] is True
            field("preferences-inbetween-gpu", False)
            click("preferences-save")
            advanced()
            assert ui("preferences-inbetween-gpu")["value"] is False
            assert ui("preferences-suggestion-gpu")["value"] is True
            click("preferences-cancel")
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
            hips = api.call("motion_context", owner=owner, startFrame=0, endFrame=1, bones=["hips"])["roles"]["hips"]
            hip_keys = api.call("keys", owner=owner, track=hips)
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
            assert int(ui("motion-suggestion-frames")["value"]) == 30
            assert api.call("keys", owner=owner, track=hips) == hip_keys
            first_image = api.call("preview", surface="camera", size=320)
            wait_for(lambda state: api.call("preview", surface="camera", size=320) != first_image)
            click("motion-suggestion-start")
            wait_for(lambda state: ui("motion-suggestion-apply")["enabled"], seconds=240)
            assert ui("motion-suggestion-prompt")["value"] == "うれしくてつい足取りが弾む"
            assert api.call("state")["undo"] == initial["undo"]
            click("motion-suggestion-apply")
            assert wait_for(lambda state: not state["dialog"])["undo"] == initial["undo"] + 1
            api.call("transport", action="stop")
            after = samples(owner)
            assert after[0] == before[0] and after[-1] == before[-1]
            assert after[1:-1] != before[1:-1]
            context = api.call("motion_context", owner=owner, startFrame=9, endFrame=38, keyLimit=32, bones=["hips"])
            assert set(range(9, 39)) <= {key["frame"] for key in context["keys"][0]["keys"]}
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
            owner = restored["selectedOwner"]
            context = api.call("motion_context", owner=owner, startFrame=99, endFrame=110, bones=["hips"])
            hips = context["roles"]["hips"]
            name = next(t["name"] for t in context["tracks"] if t["track"] == hips)
            for at, x in ((100, -.5), (106, .5)):
                pose = directory / f"pose-{at}.avapose"
                pose.write_text(json.dumps({"format": "AvaAvaDance pose 1", "bones": [
                    dict(name=name, position=dict(x=x, y=0, z=0), rotation=dict(x=0, y=0, z=0, w=1))]}), encoding="utf8")
                api.call("transport", action="seek", frame=at)
                api.call("command", id="core.InsertMotionMaterial", paths=[str(pose)])
                field("material-sizing", False)
                click("material-insert")
                wait_for(lambda state: not state["dialog"])
            def gap_keys():
                page = api.call("motion_context", owner=owner, startFrame=100, endFrame=106, bones=["hips"])
                return {key["frame"]: key["value"] for key in page["keys"][0]["keys"]}
            advanced()
            field("preferences-suggestion-gpu", False)
            click("preferences-save")
            boundaries = gap_keys()
            api.call("transport", action="seek", frame=103)
            api.call("command", id="core.MotionSuggestion")
            assert ui("motion-suggestion-placement")["value"] == "前後のキーの間を埋める"
            assert ui("motion-suggestion-first")["value"] == 101 and ui("motion-suggestion-frames")["value"] == 5
            field("motion-suggestion-placement", "現在位置に上書き")
            assert ui("motion-suggestion-first")["value"] == 103 and ui("motion-suggestion-frames")["value"] == 120
            field("motion-suggestion-placement", "前後のキーの間を埋める")
            assert ui("motion-suggestion-first")["value"] == 101 and ui("motion-suggestion-frames")["value"] == 5
            click_label("手を振る")
            wait_for(lambda state: ui("motion-suggestion-start")["enabled"])
            click("motion-suggestion-start")
            wait_for(lambda state: ui("motion-suggestion-apply")["enabled"], seconds=240)
            click("motion-suggestion-apply")
            wait_for(lambda state: not state["dialog"])
            api.call("transport", action="stop")
            filled = gap_keys()
            assert all(filled[at] == value for at, value in boundaries.items() if at not in (101, 105))
            target = boundaries[106]["Position"]["X"]
            assert abs(filled[105]["Position"]["X"] - target) < abs(boundaries[105]["Position"]["X"] - target)
            assert set(range(101, 106)) <= filled.keys()
            api.call("transport", action="undo")
            assert gap_keys() == boundaries
            api.call("transport", action="seek", frame=420)
            api.call("command", id="core.InsertMotionMaterial", paths=[str(directory / "pose-100.avapose")])
            field("material-sizing", False)
            click("material-insert")
            wait_for(lambda state: not state["dialog"])
            def long_gap_keys():
                page = api.call("motion_context", owner=owner, startFrame=106, endFrame=420, keyLimit=32, bones=["hips"])
                assert page["keys"][0].get("nextOffset") is None
                return {key["frame"]: key["value"] for key in page["keys"][0]["keys"]}
            original = long_gap_keys()
            assert 106 in original and 420 in original
            history = api.call("state")["undo"]
            api.call("transport", action="seek", frame=225)
            api.call("command", id="core.MotionSuggestion")
            assert ui("motion-suggestion-placement")["value"] == "前後のキーの間を埋める"
            assert ui("motion-suggestion-frames")["value"] == 240
            click_label("手を振る")
            field("motion-suggestion-frames", 5)
            field("motion-suggestion-first", 418)
            wait_for(lambda state: ui("motion-suggestion-start")["enabled"])
            click("motion-suggestion-start")
            assert ui("motion-suggestion-first")["enabled"] and api.call("state")["undo"] == history
            field("motion-suggestion-first", 221)
            click("motion-suggestion-start")
            wait_for(lambda state: ui("motion-suggestion-apply")["enabled"], seconds=240)
            click("motion-suggestion-apply")
            wait_for(lambda state: not state["dialog"])
            api.call("transport", action="stop")
            filled = long_gap_keys()
            assert api.call("state")["undo"] == history + 1
            assert set(range(221, 226)) <= filled.keys()
            assert all(filled[f] == value for f, value in original.items())
            api.call("transport", action="undo")
            assert long_gap_keys() == original
            api.call("command", id="core.Save")
    print("PASS motion suggestion preview, regeneration, ripple insertion, gap fitting, undo/redo and reopen", flush=True)


if __name__ == "__main__":
    check(*(Path(arg).resolve() for arg in sys.argv[1:]))
