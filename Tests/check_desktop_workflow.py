# /// script
# requires-python = ">=3.10,<3.15"
# dependencies = ["mcp==1.30.0", "pywinauto==0.6.9", "pillow>=11,<13", "psutil>=7,<8"]
# ///
"""Edit and save in WPF, exit, reopen in a fresh host, then export and decode a clip."""
import argparse
from ctypes import byref
from ctypes.wintypes import DWORD
import json
from pathlib import Path
import subprocess
import sys
import time

from PIL import ImageGrab
from pywinauto import Desktop
from psutil import Process

import check_main_window as window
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
        api.ava_command("core.New")
        wait_for("unloaded scene", lambda: not api.ava_state("scene")["Objects"])
        cleared = time.monotonic()
        idle_bytes = process.memory_info().private
        api.ava_command("core.Open", [str(project)])
        wait_for("reopened document", lambda: api.ava_state()["projectPath"] == str(project))
        check_loaded()
        sample = dict(cycle=i + 1, clear_seconds=cleared - start, reopen_seconds=time.monotonic() - cleared,
                      empty_private_bytes=idle_bytes, loaded_private_bytes=process.memory_info().private)
        print(json.dumps(sample), flush=True)


def exercise(application, directory, repeat):
    sys.path.insert(0, str(application.parent / "Mcp"))
    import ava_mcp as api

    def connect(hwnd):
        pid = DWORD()
        window.user.GetWindowThreadProcessId(hwnd, byref(pid))
        api.ava_connect(pid.value)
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
        api.ava_command("core.ImportModel", [str(model)])
        wait_for("VRM import", lambda: len(api.ava_state("scene")["Objects"]) == 1)
        owner = api.ava_state("scene")["Objects"][0]["Id"]
        native = Desktop(backend="uia").window(handle=hwnd)
        field = native.child_window(auto_id="current-frame").wrapper_object()
        field.set_focus()
        field.iface_value.SetValue(str(frame))
        native.child_window(auto_id="dock-tab-scene").wrapper_object().set_focus()
        wait_for("native frame field to reach Unity", lambda: api.ava_state()["frame"] == frame)
        camera = next(t for t in api.ava_tracks("scene")["items"] if t["channel"] == "Camera")
        track = dict(owner=camera["owner"], track=camera["id"])
        keys = api.ava_keys(**track)
        original = api.ava_sample(**track, frame=frame)["Distance"]
        distance = original + 3
        api.call("edit_keys", document=keys["document"], edits=[dict(
            Owner=track["owner"], Track=track["track"], Frame=frame, Revision=keys["revision"],
            Value=dict(keys["current"], Distance=distance))])

        check_key(api, track, frame, distance, True)
        api.ava_transport("undo")
        check_key(api, track, frame, original, False)
        api.ava_transport("redo")
        check_key(api, track, frame, distance, True)
        api.ava_select(**track)
        api.ava_command("core.SelectCamera")
        api.ava_command("core.CopyKeys")
        api.ava_transport("seek", 4)
        pasted = api.ava_command("core.PasteKeys")
        assert pasted["status"] == "貼り付け　2 個のキー　｜　フレーム 4～6", pasted
        check_key(api, track, 6, distance, True)
        repeated = api.ava_command("core.PasteKeys")
        assert repeated["status"] == "貼り付け　変更なし" and repeated["undo"] == pasted["undo"], repeated
        api.ava_transport("undo")
        check_key(api, track, 6, distance, False)
        api.ava_transport("seek", 0)
        api.ava_command("core.SaveAs", [str(project)])
        assert project.stat().st_size and not api.ava_state("document")["modified"]

    with window.launch(application, directory, "reopen-export") as hwnd:
        pid = connect(hwnd)
        api.ava_command("core.Open", [str(project)])
        wait_for("saved project", lambda: api.ava_state()["projectPath"] == str(project))
        def check_loaded():
            assert [o["Id"] for o in api.ava_state("scene")["Objects"]] == [owner]
            check_key(api, track, frame, distance, True)

        check_loaded()
        if repeat:
            measure_reopens(api, pid, project, repeat, check_loaded)
        native = Desktop(backend="uia").window(handle=hwnd)
        window.user.ShowWindow(hwnd, 3)
        api.ava_transport("seek", 0)
        before = api.ava_state("document")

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

        api.ava_command("core.Black")
        api.ava_command("core.ExportMp4", [str(movie)])
        background(0)
        cancel = next(e for e in api.ava_ui("キャンセル")["items"] if e["type"] == "Button")
        api.ava_control(cancel["id"], "activate")
        assert not movie.exists() and api.ava_state()["frame"] == 0
        api.ava_command("core.Black")
        assert api.ava_state("document") == before
        api.ava_command("core.ExportMp4", [str(movie)])
        background(255)
        for name, value in [("movie-first", "0"), ("movie-last", str(frame))]:
            field = next(e for e in api.ava_ui(name)["items"] if e["name"] == name)
            api.ava_control(field["id"], "set", value)
        confirm = next(e for e in api.ava_ui("OK")["items"] if e["label"] == "OK")
        api.ava_control(confirm["id"], "activate")

        def exported():
            state = api.ava_state()
            if state["exportError"]:
                raise RuntimeError(state["exportError"])
            return not state["exporting"] and movie.is_file()

        wait_for("MP4 publication", exported)
        output = api.ava_state("render")["output"]
        if api.ava_state("document")["modified"]:
            api.ava_command("core.SaveAs", [str(directory / "after-export.avaproject")])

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
    actual = api.ava_sample(**track, frame=frame)["Distance"]
    present = any(k["frame"] == frame for k in api.ava_keys(**track)["items"])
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
    exercise(args.application.resolve(), args.results.resolve(), args.repeat)
