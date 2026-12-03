# /// script
# requires-python = ">=3.10,<3.15"
# dependencies = ["pywinauto==0.6.9", "pillow>=11,<13", "imageio-ffmpeg"]
# ///
"""Exercise the installed lyric plugin through its own window and the real Windows player."""
import base64
from io import BytesIO
from pathlib import Path
import subprocess
import sys
import tempfile
import time

import imageio_ffmpeg
from PIL import Image, ImageChops
from pywinauto import Desktop
import win32con
import win32gui
import win32process
from desktop_mcp import connect_mcp

ROOT = Path(__file__).resolve().parents[1]


def until(check, message, timeout=15):
    deadline = time.monotonic() + timeout
    while time.monotonic() < deadline:
        value = check()
        if value:
            return value
        time.sleep(.1)
    raise AssertionError(message)


def button(app, label):
    row = next(r for r in app.call("ui", query=label)["items"] if r["type"] == "Button" and r["label"] == label)
    return app.call("control", id=row["id"], action="activate")


def color_pixels(image, channel):
    r, g, b = image.convert("RGB").split()
    high, low = (r, b) if channel == "red" else (b, r)
    mask = ImageChops.darker(ImageChops.subtract(high, low), ImageChops.subtract(high, g))
    return mask.point(lambda v: 255 if v > 100 else 0).getbbox()


def check(app, player, output):
    def connected():
        return any(instance["pid"] == player.pid for instance in app.call("instances")["instances"])

    until(connected, "player startup", 60)
    app.call("connect", pid=player.pid)
    assert app.call("state")["profile"] == "ribbon"
    assert not app.call("state", section="document")["modified"]
    tracks = app.call("tracks", owner="scene")["items"]

    def find_window():
        found = []
        def visit(hwnd, _):
            if win32process.GetWindowThreadProcessId(hwnd)[1] == player.pid and win32gui.GetWindowText(hwnd) == "リリックビデオ":
                found.append(hwnd)
        win32gui.EnumWindows(visit, None)
        return next(iter(found), None)

    app.call("command", id="ava.lyric-video.edit")
    window = until(find_window, "lyric window")
    assert win32gui.GetClassName(window).startswith("HwndWrapper[")
    root = Desktop(backend="uia").window(handle=window)

    def control(number):
        return root.child_window(auto_id=f"lyric-{number}").wrapper_object()
    def text(number):
        return control(number).element_info.name
    def write(number, value):
        control(number).iface_value.SetValue(value)
    def click(number):
        control(number).iface_invoke.Invoke()
    def enter():
        field = control(31).element_info.element
        field.SetFocus()
        until(lambda: field.CurrentHasKeyboardFocus, "WPF lyric field focus")
        win32gui.PostMessage(window, win32con.WM_KEYDOWN, win32con.VK_RETURN, 0x001C0001)
        win32gui.PostMessage(window, win32con.WM_KEYUP, win32con.VK_RETURN, 0xC01C0001)
    def double_cell(frame):
        point = control(120 + frame % 10).rectangle().mid_point()
        script = ("$ErrorActionPreference='Stop'; Add-Type -Path Tests/DesktopSmokePointer.cs; "
                  f"[DesktopSmokePointer]::Click([IntPtr]{window},{point.x},{point.y},2)")
        subprocess.run(["powershell.exe", "-NoProfile", "-NonInteractive", "-Command", script],
                       cwd=ROOT, check=True, timeout=35)
    def camera():
        return Image.open(BytesIO(base64.b64decode(app.call("preview", surface="camera", size=800))))

    until(lambda: text(51).startswith("MMM"), "native lyric controls")
    app.call("transport", action="seek", frame=2)
    until(lambda: text(102) == "[2]", "current frame in lyric editor")
    assert text(122) == "·" and not app.call("state", section="document")["modified"]
    words = "光のなかへ\nふたたび"
    write(31, words); write(44, "FF0022"); write(42, "12")
    until(lambda: color_pixels(camera(), "red"), "Japanese lyric draft in live camera")
    assert text(122) == "·" and not app.call("state", section="document")["modified"]
    enter()
    until(lambda: text(122) == "◆", "Enter registers multiline lyric")
    assert control(31).iface_value.CurrentValue.splitlines() == words.splitlines()
    write(31, "青い空"); write(44, "0033FF"); write(41, "30")
    double_cell(6)
    until(lambda: text(126) == "◆" and text(106) == "[6]", "MMM double-click registers at cell")
    double_cell(2)
    until(lambda: text(102) == "[2]" and color_pixels(camera(), "red"), "existing key keeps its own value")
    double_cell(6)
    until(lambda: text(106) == "[6]" and color_pixels(camera(), "blue"), "second key keeps its own value")
    click(50)
    until(lambda: text(126) == "·", "delete lyric key")
    click(13)
    until(lambda: text(126) == "◆", "local undo")
    click(14)
    until(lambda: text(126) == "·", "local redo")
    click(13)
    until(lambda: text(126) == "◆", "restore last key")
    app.call("transport", action="seek", frame=9)
    until(lambda: text(109) == "[9]", "host seek follows")
    write(31, ""); click(1)
    until(lambda: text(129) == "◆", "blank key")
    assert app.call("tracks", owner="scene")["items"] == tracks and app.call("state")["undo"] == 0
    assert app.call("state", section="timeline")["lastFrame"] == 0, "core key navigation changed"

    app.call("transport", action="seek", frame=6)
    until(lambda: text(106) == "[6]", "select second line")
    click(11)
    until(lambda: "歌詞 2" in text(10), "independent second layer")
    write(31, "重ねる歌詞"); write(44, "FF0022"); click(1)
    until(lambda: text(126) == "◆", "second layer registered")
    until(lambda: color_pixels(camera(), "red") and color_pixels(camera(), "blue"), "simultaneous layers")
    click(13)
    until(lambda: text(126) == "·", "undo second layer key")
    win32gui.SendMessage(window, win32con.WM_CLOSE, 0, 0)
    project = str(output / "lyrics.avaproject")
    app.call("command", id="core.SaveAs", paths=[project])
    app.call("command", id="core.New")
    until(lambda: not color_pixels(camera(), "blue"), "new document clears overlay")
    app.call("command", id="core.Open", paths=[project])
    app.call("transport", action="seek", frame=6)
    def enable_plugin(enabled):
        app.call("command", id="core.ManageExtensions")
        toggle = next(r for r in app.call("ui", query="リリックビデオ")["items"] if r["type"] == "Toggle")
        app.call("control", id=toggle["id"], action="set", value=enabled)
        button(app, "閉じる")
    enable_plugin(False)
    until(lambda: not color_pixels(camera(), "blue"), "disabled overlay")
    enable_plugin(True)
    until(lambda: color_pixels(camera(), "blue"), "reactivated overlay")
    png = output / "lyric.png"
    app.call("command", id="core.ExportImage", paths=[str(png)])
    button(app, "OK")
    assert color_pixels(Image.open(png), "blue"), "restored key in PNG"

    video = output / "lyrics.mp4"
    app.call("command", id="core.ExportMp4", paths=[str(video)])
    button(app, "OK")
    until(lambda: video.exists() and not app.call("state")["exporting"], "MP4 export", 60)
    reader = imageio_ffmpeg.read_frames(str(video), pix_fmt="rgb24")
    dimensions = next(reader)["size"]
    frames = [Image.frombytes("RGB", dimensions, data) for data in reader]
    assert len(frames) == 10
    for index, image in enumerate(frames):
        assert bool(color_pixels(image, "red")) == (2 <= index < 6), index
        assert bool(color_pixels(image, "blue")) == (6 <= index < 9), index
    assert color_pixels(frames[5], "red")[1] < color_pixels(frames[2], "red")[1]
    try:
        app.call("command", id="core.Quit")
    except ConnectionError:
        pass
    assert player.wait(timeout=20) == 0, "native host shutdown"
    print(f"PASS native Enter and double-click, live Japanese multiline draft, isolated tracks, layers, "
          f"undo/redo, reload, disable/enable, PNG and 10 MP4 frames. Outputs: {output}")


if __name__ == "__main__":
    exe = Path(sys.argv[1]).resolve() if len(sys.argv) > 1 else ROOT / "Builds/Windows/AvaAvaDance.exe"
    with tempfile.TemporaryDirectory(prefix="ava-lyric-video-") as work, connect_mcp(exe) as app:
        output = Path(work)
        with subprocess.Popen([str(exe), "-screen-fullscreen", "0", "-avaSmokeOutput", str(output),
                               "-logFile", str(output / "player.log")]) as player:
            try:
                check(app, player, output)
            finally:
                if player.poll() is None:
                    player.kill()
