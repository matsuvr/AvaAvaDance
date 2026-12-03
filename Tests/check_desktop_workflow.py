# /// script
# requires-python = ">=3.10,<3.15"
# dependencies = ["pywinauto==0.6.9", "pillow>=11,<13", "psutil>=7,<8"]
# ///
"""Edit and save in WPF, exit, reopen in a fresh host, then export and decode a clip."""
import argparse
from ctypes import byref
from ctypes.wintypes import DWORD
import json
from pathlib import Path
import subprocess
import time

from PIL import ImageGrab
from pywinauto import Desktop
from psutil import Process

import check_main_window as window
from desktop_mcp import connect_mcp
from make_spring_bone_fixture import make_fixture


def wait_for(description, probe):
    deadline = time.monotonic() + 40
    while time.monotonic() < deadline:
        if probe():
            return
        time.sleep(.1)
    raise RuntimeError(f"Timed out waiting for {description}")


def measure_reopens(api, pid, project, count, check_loaded):
    process = Process(pid)
    for i in range(count):
        start = time.monotonic()
        api.call("command", id="core.New")
        wait_for("unloaded scene", lambda: not api.call("state", section="scene")["Objects"])
        cleared = time.monotonic()
        idle_bytes = process.memory_info().private
        api.call("command", id="core.Open", paths=[str(project)])
        wait_for("reopened document", lambda: api.call("state")["projectPath"] == str(project))
        check_loaded()
        sample = dict(cycle=i + 1, clear_seconds=cleared - start, reopen_seconds=time.monotonic() - cleared,
                      empty_private_bytes=idle_bytes, loaded_private_bytes=process.memory_info().private)
        print(json.dumps(sample), flush=True)


def exercise(api, application, directory, repeat):
    def connect(hwnd):
        pid = DWORD()
        window.user.GetWindowThreadProcessId(hwnd, byref(pid))
        api.call("connect", pid=pid.value)
        print(f"Connected to WPF host PID {pid.value}", flush=True)
        return pid.value

    directory.mkdir(parents=True, exist_ok=False)
    model = directory / "spring.vrm"
    project = directory / "workflow.avaproject"
    movie = directory / "workflow.mp4"
    make_fixture(model)
    frame = 2
    with window.launch(application, directory, "edit-save") as hwnd:
        connect(hwnd)
        api.call("command", id="core.ImportModel", paths=[str(model)])
        wait_for("VRM import", lambda: len(api.call("state", section="scene")["Objects"]) == 1)
        owner = api.call("state", section="scene")["Objects"][0]["Id"]
        native = Desktop(backend="uia").window(handle=hwnd)
        field = native.child_window(auto_id="current-frame").wrapper_object()
        field.set_focus()
        field.iface_value.SetValue(str(frame))
        native.child_window(auto_id="dock-tab-scene").wrapper_object().set_focus()
        wait_for("native frame field to reach Unity", lambda: api.call("state")["frame"] == frame)
        camera = next(t for t in api.call("tracks", owner="scene")["items"] if t["channel"] == "Camera")
        track = dict(owner=camera["owner"], track=camera["id"])
        keys = api.call("keys", **track)
        original = api.call("sample", **track, frame=frame)["Distance"]
        distance = original + 3
        api.call("edit_keys", document=keys["document"], edits=[dict(
            Owner=track["owner"], Track=track["track"], Frame=frame, Revision=keys["revision"],
            Value=dict(keys["current"], Distance=distance))])

        check_key(api, track, frame, distance, True)
        api.call("transport", action="undo")
        check_key(api, track, frame, original, False)
        api.call("transport", action="redo")
        check_key(api, track, frame, distance, True)
        api.call("select", **track)
        api.call("command", id="core.SelectCamera")
        api.call("command", id="core.CopyKeys")
        api.call("transport", action="seek", frame=4)
        pasted = api.call("command", id="core.PasteKeys")
        assert pasted["status"] == "貼り付け　2 個のキー　｜　フレーム 4～6", pasted
        check_key(api, track, 6, distance, True)
        repeated = api.call("command", id="core.PasteKeys")
        assert repeated["status"] == "貼り付け　変更なし" and repeated["undo"] == pasted["undo"], repeated
        api.call("transport", action="undo")
        check_key(api, track, 6, distance, False)
        api.call("transport", action="seek", frame=0)
        api.call("command", id="core.SaveAs", paths=[str(project)])
        assert project.stat().st_size and not api.call("state", section="document")["modified"]

    with window.launch(application, directory, "reopen-export") as hwnd:
        pid = connect(hwnd)
        api.call("command", id="core.Open", paths=[str(project)])
        wait_for("saved project", lambda: api.call("state")["projectPath"] == str(project))
        def check_loaded():
            assert [o["Id"] for o in api.call("state", section="scene")["Objects"]] == [owner]
            check_key(api, track, frame, distance, True)

        check_loaded()
        if repeat:
            measure_reopens(api, pid, project, repeat, check_loaded)
        native = Desktop(backend="uia").window(handle=hwnd)
        window.user.ShowWindow(hwnd, 3)
        api.call("transport", action="seek", frame=0)
        before = api.call("state", section="document")

        def background(expected):
            preview = native.child_window(auto_id="movie-preview-image", control_type="Image")

            def matches():
                if not preview.exists(timeout=0):
                    return False
                rect = preview.rectangle()
                if rect.width() <= 0 or rect.height() <= 0:
                    return False
                x = (rect.left + rect.right) // 2 + min(45, rect.width() // 5)
                y = (rect.top + rect.bottom) // 2
                with ImageGrab.grab((x, y, x + 1, y + 1), all_screens=True) as image:
                    return all(abs(channel - expected) <= 8 for channel in image.getpixel((0, 0))[:3])

            wait_for(f"native output preview background {expected}", matches)

        api.call("command", id="core.Black")
        api.call("command", id="core.ExportMp4", paths=[str(movie)])
        background(0)
        cancel = next(e for e in api.call("ui", query="キャンセル")["items"] if e["type"] == "Button")
        api.call("control", id=cancel["id"], action="activate")
        assert not movie.exists() and api.call("state")["frame"] == 0
        api.call("command", id="core.Black")
        assert api.call("state", section="document") == before
        api.call("command", id="core.ExportMp4", paths=[str(movie)])
        background(255)
        for name, value in [("movie-first", "0"), ("movie-last", str(frame))]:
            field = next(e for e in api.call("ui", query=name)["items"] if e["name"] == name)
            api.call("control", id=field["id"], action="set", value=value)
        confirm = next(e for e in api.call("ui", query="OK")["items"] if e["label"] == "OK")
        api.call("control", id=confirm["id"], action="activate")

        def exported():
            state = api.call("state")
            if state["exportError"]:
                raise RuntimeError(state["exportError"])
            return not state["exporting"] and movie.is_file()

        wait_for("MP4 publication", exported)
        output = api.call("state", section="render")["output"]
        if api.call("state", section="document")["modified"]:
            api.call("command", id="core.SaveAs", paths=[str(directory / "after-export.avaproject")])

    streams = json.loads(subprocess.check_output([
        "ffprobe", "-v", "error", "-count_frames", "-show_streams", "-of", "json", movie]))["streams"]
    video, = streams
    assert (video["codec_name"], video["width"], video["height"], video["nb_read_frames"]) == (
        "h264", output["width"], output["height"], str((3 * output["fps"] + 29) // 30)), video
    subprocess.run(["ffmpeg", "-v", "error", "-xerror", "-i", movie, "-f", "null", "-"], check=True)
    corner = subprocess.check_output(["ffmpeg", "-v", "error", "-i", movie, "-vf", "crop=2:2:0:0",
                                      "-frames:v", "1", "-pix_fmt", "rgb24", "-f", "rawvideo", "-"])
    assert len(corner) == 12 and min(corner) >= 247, corner
    print(f"PASS native seek, VRM, camera paste/undo/redo, cold restore, output preview, {video['nb_read_frames']} decoded frames")


def check_key(api, track, frame, expected, exists):
    actual = api.call("sample", **track, frame=frame)["Distance"]
    present = any(k["frame"] == frame for k in api.call("keys", **track)["items"])
    if (actual, present) != (expected, exists):
        raise ValueError(f"Camera key at {frame}: {(actual, present)} != {(expected, exists)}")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("application", type=Path)
    parser.add_argument("results", type=Path)
    parser.add_argument("--repeat", type=int, default=0, help="measure repeated clear/reopen cycles in one host")
    args = parser.parse_args()
    if args.repeat < 0 or not __debug__:
        parser.error("Use a nonnegative repeat count and enable Python assertions")
    application = args.application.resolve()
    with connect_mcp(application) as api:
        exercise(api, application, args.results.resolve(), args.repeat)
