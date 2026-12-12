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
from check_main_window import main_window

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

    def find_window():
        found = []
        def visit(hwnd, _):
            if win32process.GetWindowThreadProcessId(hwnd)[1] == player.pid and win32gui.GetWindowText(hwnd) == "リリックビデオ":
                found.append(hwnd)
        win32gui.EnumWindows(visit, None)
        return next(iter(found), None)

    main = until(lambda: main_window(player.pid), "WPF workspace")
    workspace = Desktop(backend="uia").window(handle=main)

    def pointer(hwnd, x, y, clicks):
        script = ("$ErrorActionPreference='Stop'; Add-Type -Path Tests/DesktopSmokePointer.cs; "
                  f"[DesktopSmokePointer]::Click([IntPtr]{hwnd},{int(x)},{int(y)},{clicks})")
        subprocess.run(["powershell.exe", "-NoProfile", "-NonInteractive", "-Command", script],
                       cwd=ROOT, check=True, timeout=35)

    def sheet_row(caption):
        board = next(r for r in app.call("ui", query="timeline")["items"] if r["name"] == "timeline")
        for direction in (1, -1):
            previous = None
            while True:
                rows = [r for r in app.call("ui", query="track-name")["items"] if r["parent"] == board["id"]]
                match = next((r for r in rows if r["label"].lstrip("−+ ") == caption), None)
                if match:
                    bounds = workspace.child_window(auto_id=str(match["id"])).wrapper_object().rectangle()
                    return match["label"], bounds
                labels = [r["label"] for r in rows]
                if labels == previous:
                    break
                previous = labels
                app.call("input", id=board["id"], kind="wheel", x=10, y=25, dy=direction)
        raise AssertionError(f"Missing dope sheet row: {caption}")

    def open_layer_cell(layer, frame):
        label, bounds = sheet_row("リリック")
        if label.startswith("+"):
            pointer(main, bounds.left + 6, bounds.mid_point().y, 1)
        _, bounds = sheet_row(layer)
        ticks = sorted((int(t.element_info.automation_id.removeprefix("timeline-tick-")), t.rectangle().left)
                       for t in workspace.descendants(control_type="Text")
                       if t.element_info.automation_id.startswith("timeline-tick-"))
        (at, x), (end, right) = ticks[:2]
        pointer(main, x + (frame - at + .5) * (right - x) / (end - at), bounds.mid_point().y, 2)
        return until(find_window, f"lyric properties from native cell {layer} / {frame}")

    window = open_layer_cell("歌詞 1", 2)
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
        pointer(window, point.x, point.y, 2)
    def camera():
        return Image.open(BytesIO(base64.b64decode(app.call("preview", surface="camera", size=800))))

    until(lambda: text(51).startswith("MMM"), "native lyric controls")
    until(lambda: text(102) == "[2]", "empty native lyric cell sets the property editor frame")
    assert text(122) == "·" and not app.call("state", section="document")["modified"]
    words = "光のなかへ\nふたたび"
    write(31, words); write(44, "FF0022"); write(42, "12")
    until(lambda: color_pixels(camera(), "red"), "Japanese lyric draft in live camera")
    assert text(122) == "·" and not app.call("state", section="document")["modified"]
    enter()
    until(lambda: text(122) == "◆", "Enter registers multiline lyric")
    assert control(31).iface_value.CurrentValue.splitlines() == words.splitlines()
    app.call("transport", action="undo")
    until(lambda: text(122) == "·", "undo first lyric key")
    assert not app.call("state", section="document")["modified"], "undo must restore the absent plugin block"
    app.call("transport", action="redo")
    until(lambda: text(122) == "◆" and color_pixels(camera(), "red"), "redo first lyric key")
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
    assert app.call("state", section="timeline")["lastFrame"] == 9
    app.call("transport", action="undo")
    until(lambda: text(129) == "·", "main timeline undo reaches lyric editor")
    assert app.call("state", section="timeline")["lastFrame"] == 6
    app.call("transport", action="redo")
    until(lambda: text(129) == "◆", "main timeline redo restores blank key")

    app.call("transport", action="seek", frame=6)
    app.call("command", id="core.CopyKeys")
    app.call("transport", action="seek", frame=0)
    app.call("command", id="core.PasteKeys")
    until(lambda: text(120) == "◆" and color_pixels(camera(), "blue"), "native lyric paste at zero")
    app.call("command", id="core.DeleteKeys")
    until(lambda: text(120) == "·" and not color_pixels(camera(), "blue"), "delete lyric at zero")
    app.call("transport", action="undo")
    until(lambda: text(120) == "◆", "restore lyric at zero")
    app.call("transport", action="undo")
    until(lambda: text(120) == "·", "undo paste without disturbing later keys")

    app.call("transport", action="seek", frame=6)
    until(lambda: text(106) == "[6]", "select second line")
    click(11)
    until(lambda: "歌詞 2" in text(10), "independent second layer")
    write(31, "重ねる歌詞"); write(44, "FF0022"); click(1)
    until(lambda: text(126) == "◆", "second layer registered")
    until(lambda: color_pixels(camera(), "red") and color_pixels(camera(), "blue"), "simultaneous layers")
    win32gui.ShowWindow(window, win32con.SW_MINIMIZE)
    until(lambda: win32gui.IsIconic(window), "minimize lyric properties")
    assert open_layer_cell("歌詞 1", 2) == window
    until(lambda: not win32gui.IsIconic(window) and "歌詞 1" in text(10) and text(102) == "[2]" and
          control(31).iface_value.CurrentValue.splitlines() == words.splitlines(), "raise existing editor on another layer")
    win32gui.SendMessage(window, win32con.WM_CLOSE, 0, 0)
    until(lambda: not find_window(), "lyric property editor close")
    window = open_layer_cell("歌詞 2", 6)
    root = Desktop(backend="uia").window(handle=window)
    until(lambda: "歌詞 2" in text(10) and text(106) == "[6]" and control(31).iface_value.CurrentValue == "重ねる歌詞",
          "native lyric cell reopens its own overlapping key")
    click(13)
    until(lambda: text(126) == "·", "undo second layer key")
    click(12)
    until(lambda: "歌詞 1" in text(10) and text(126) == "◆", "remove empty second row")
    app.call("transport", action="undo")
    until(lambda: "歌詞 2" in text(10) and text(126) == "·", "undo layer removal")
    app.call("transport", action="undo")
    until(lambda: "歌詞 1" in text(10) and text(126) == "◆", "undo layer creation")
    win32gui.SendMessage(window, win32con.WM_CLOSE, 0, 0)
    project = str(output / "lyrics.avaproject")
    app.call("command", id="core.SaveAs", paths=[project])
    app.call("command", id="core.New")
    until(lambda: not color_pixels(camera(), "blue"), "new document clears overlay")
    app.call("command", id="core.Open", paths=[project])
    app.call("transport", action="seek", frame=6)
    def enable_plugin(enabled):
        app.call("command", id="core.PlugInManager")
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
    print(f"PASS native Enter and double-click, live Japanese multiline draft, shared key and layer history, "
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
