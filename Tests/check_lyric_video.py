# /// script
# requires-python = ">=3.10,<3.15"
# dependencies = ["pywinauto==0.6.9", "pillow>=11,<13", "imageio-ffmpeg"]
# ///
"""Exercise the installed lyric plugin through its own window and the real Windows player."""
import base64
import os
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
                  "for ($attempt=1; $attempt -le 3; $attempt++) { try { "
                  f"[DesktopSmokePointer]::Click([IntPtr]{hwnd},{int(x)},{int(y)},{clicks}); break "
                  "} catch [System.InvalidOperationException] { if ($attempt -eq 3) { throw }; "
                  "Start-Sleep -Milliseconds 250 } }")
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

    placement = "--placement" in sys.argv
    if placement:
        app.call("transport", action="seek", frame=6)
        app.call("command", id="ava.lyric-video.edit")
        window = until(find_window, "open lyric editor")
    else:
        window = open_layer_cell("歌詞 1", 2)
    assert win32gui.GetClassName(window).startswith("HwndWrapper[")
    root = Desktop(backend="uia").window(handle=window)

    def control(number):
        return root.child_window(auto_id=f"lyric-{number}").wrapper_object()
    def text(number):
        element = control(number)
        return element.selected_text() if number in (10, 33) else element.element_info.name
    def selected(frame):
        return text(100 + frame % 10) == f"フレーム {frame} 選択中"
    def key_state(frame, registered):
        status = "登録済み" if registered else "未登録"
        return text(120 + frame % 10) == f"フレーム {frame} {status}"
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

    def blue_in_gate():
        image = camera()
        box = color_pixels(image, "blue")
        if box:
            scale = min(image.width / 640, image.height / 360)
            return tuple((v - size / 2) / scale + output / 2
                         for v, size, output in zip(box, image.size * 2, (640, 360) * 2))

    def matches(box, expected):
        return box and max(abs(a - b) for a, b in zip(box, expected)) <= 2

    def choose_font(name):
        choice = control(33)
        def font_item():
            choice.expand()
            return next(iter(choice.children(title=name)), None)
        try:
            until(font_item, f"lyric font option {name}").iface_selection_item.Select()
        finally:
            choice.collapse()
        until(lambda: text(33) == name, f"select lyric font {name}")

    def blue_width():
        box = blue_in_gate()
        return box[2] - box[0] if box else 0

    if placement:
        until(lambda: text(52) == "3D配置", "lyric window")
        write(31, "空に光る"); write(44, "0033FF"); write(41, "30")
        click(1)
        until(lambda: key_state(6, True) and color_pixels(camera(), "blue"), "screen lyric registered")
        win32gui.SendMessage(window, win32con.WM_CLOSE, 0, 0)
        until(lambda: not find_window(), "close screen lyric editor")
        fixed = blue_in_gate()
        app.call("command", id="core.PlaceLyric")
        button(app, "配置して編集")
        window = until(find_window, "open lyric from accessory controls")
        root = Desktop(backend="uia").window(handle=window)
        until(lambda: text(52) == "配置を選択", "lyric layer attached to scene")
        assert not control(40).is_enabled() and not control(41).is_enabled()
        def scene_text():
            box = blue_in_gate()
            return box if box and abs(box[1] + box[3] - 360) < 360 * .12 else None
        placed = until(scene_text, "single 3D lyric at scene center")
        assert placed != fixed
        monitor = next(r for r in app.call("ui", query="toggle-shot-thumbnail")["items"] if r["name"] == "toggle-shot-thumbnail")
        app.call("control", id=monitor["id"], action="set", value=True)
        write(31, "iiiiiiii")
        narrow = until(lambda: (w := blue_width()) and w < (placed[2] - placed[0]) * .75 and w, "3D draft")
        deadline = time.monotonic() + 1
        while time.monotonic() < deadline:
            assert control(31).iface_value.CurrentValue == "iiiiiiii", "output monitor reset the lyric draft"
            time.sleep(.1)
        app.call("control", id=monitor["id"], action="set", value=False)
        choose_font("Courier New")
        until(lambda: blue_width() > narrow * 1.5, "3D lyric font preview")
        choose_font("標準")
        write(31, "空に光る")
        until(lambda: matches(scene_text(), placed), "restore default 3D font")
        app.call("transport", action="undo")
        until(lambda: text(52) == "3D配置" and matches(blue_in_gate(), fixed), "undo placement")
        click(52)
        until(lambda: text(52) == "配置を選択" and scene_text(), "place from lyric window")
        write(31, "空に光る星")
        enter()
        until(lambda: any(row["label"] == "Translate X" for row in app.call("ui", query="Translate X")["items"]),
              "lyric registration keeps the placement channels selected")
        win32gui.SendMessage(window, win32con.WM_CLOSE, 0, 0)
        until(lambda: not find_window(), "close scene lyric editor")
        move = next(row for row in app.call("ui", query="Translate X")["items"] if row["label"] == "Translate X")
        app.call("control", id=move["id"], action="set", value=3)
        app.call("command", id="core.RegisterKeys")
        shifted = until(lambda: (box := scene_text()) and abs(box[0] - placed[0]) > 10 and box,
                        "move lyric with the accessory channel box")
        def parent():
            return next((r for r in app.call("ui", query="prop-parent")["items"] if r["name"] == "prop-parent"), None)
        def translate(axis, value):
            label = "Translate " + axis
            field = next(r for r in app.call("ui", query=label)["items"] if r["label"] == label)
            app.call("control", id=field["id"], action="set", value=value)
            app.call("command", id="core.RegisterKeys")
        def foreground():
            def field():
                return next(r for r in app.call("ui", query="prop-foreground")["items"] if r["name"] == "prop-foreground")
            assert not field()["value"]
            app.call("control", id=field()["id"], action="activate")
            assert field()["value"]
        app.call("control", id=parent()["id"], action="set", value="出力カメラ（画面座標）")
        app.call("command", id="core.MatchProp")
        translate("X", 55)
        translate("Z", 30)
        shifted = until(scene_text, "camera plane")
        translate("Z", 60)
        until(lambda: matches(scene_text(), shifted), "fixed XY across Z")
        from make_spring_bone_fixture import make_fixture, write_glb
        wall = output / "wall.glb"
        model, binary = make_fixture(output / "wall.vrm", unconstrained=True)
        for key in ("extensions", "extensionsUsed", "skins"):
            del model[key]
        model.update(nodes=[dict(mesh=0, scale=[40, 2, 1])], scenes=[dict(nodes=[0])], materials=[dict(doubleSided=True)])
        primitive = model["meshes"][0]["primitives"][0]
        primitive["material"] = 0
        del primitive["attributes"]["JOINTS_0"], primitive["attributes"]["WEIGHTS_0"]
        write_glb(wall, model, binary)
        app.call("command", id="core.ImportProp", paths=[str(wall)])
        until(lambda: not color_pixels(camera(), "blue"), "opaque GLB occludes distant lyric")
        app.call("command", id="core.PlaceLyric")
        button(app, "配置して編集")
        window = until(find_window, "select camera lyric")
        win32gui.SendMessage(window, win32con.WM_CLOSE, 0, 0)
        until(lambda: not find_window(), "close camera lyric editor")
        translate("Z", 30)
        until(scene_text, "lyric in front of GLB")
        translate("Z", 60)
        until(lambda: not color_pixels(camera(), "blue"), "behind GLB again")
        foreground()
        until(scene_text, "foreground bypasses GLB depth")
        png = output / "placed.png"
        app.call("command", id="core.ExportImage", paths=[str(png)])
        button(app, "OK")
        with Image.open(png) as image:
            box = color_pixels(image, "blue")
            assert box and abs(box[0] / image.width - shifted[0] / 640) < .01, box
        video = output / "placed.mp4"
        app.call("command", id="core.ExportMp4", paths=[str(video)])
        button(app, "OK")
        until(lambda: video.exists() and not app.call("state")["exporting"], "placed lyric MP4", 60)
        reader = imageio_ffmpeg.read_frames(str(video), pix_fmt="rgb24")
        dimensions = next(reader)["size"]
        frames = [Image.frombytes("RGB", dimensions, data) for data in reader]
        assert len(frames) == 7 and not color_pixels(frames[5], "blue") and color_pixels(frames[6], "blue")

        avatar = output / "dancer.vrm"
        make_fixture(avatar, unconstrained=True, motion=True)
        app.call("command", id="core.ImportModel", paths=[str(avatar)])
        until(lambda: not app.call("state")["importing"] and app.call("state")["modelMode"], "load parent avatar")
        app.call("transport", action="seek", frame=5)
        pose = str(output / "pose.avapose")
        app.call("command", id="core.SavePose", paths=[pose])
        app.call("command", id="core.InsertMotionMaterial", paths=[pose])
        button(app, "挿入")
        until(lambda: not app.call("state")["dialog"], "insert a one-frame pose before the lyric")
        app.call("command", id="ava.lyric-video.edit")
        window = until(find_window, "inspect lyric after insertion")
        root = Desktop(backend="uia").window(handle=window)
        until(lambda: key_state(6, False) and key_state(7, True), "ripple lyric from 6 to 7")
        app.call("transport", action="undo")
        until(lambda: key_state(6, True) and key_state(7, False), "undo lyric ripple")
        app.call("transport", action="redo")
        until(lambda: key_state(6, False) and key_state(7, True), "redo lyric ripple")
        app.call("transport", action="undo")
        app.call("transport", action="seek", frame=6)
        until(lambda: selected(6) and control(31).iface_value.CurrentValue == "空に光る星",
              "restore placed lyric text at its original time")
        win32gui.SendMessage(window, win32con.WM_CLOSE, 0, 0)
        until(lambda: not find_window(), "close lyric editor after insertion")
        app.call("command", id="core.PlaceLyric")
        button(app, "配置して編集")
        window = until(find_window, "edit existing placed lyric")
        win32gui.SendMessage(window, win32con.WM_CLOSE, 0, 0)
        until(lambda: not find_window(), "close editor before parenting")
        choice = until(parent, "accessory parent list")
        head = next(v for v in choice["choices"] if "head" in v.lower())
        app.call("control", id=choice["id"], action="set", value=head)
        app.call("command", id="core.MatchProp")
        assert parent()["value"] == head
        linked = str(output / "linked.avaproject")
        app.call("command", id="core.SaveAs", paths=[linked])
        app.call("command", id="core.New")
        app.call("command", id="core.Open", paths=[linked])
        until(lambda: parent() and parent()["value"] == head, "restore lyric parent from project")
        app.call("command", id="core.UnparentProp")
        assert parent()["value"] == "ワールド（地面）"
        def translation_y():
            return next(r["value"] for r in app.call("ui", query="Translate Y")["items"] if r["label"] == "Translate Y")
        world_y = translation_y()
        app.call("transport", action="undo")
        assert parent()["value"] == head
        app.call("command", id="core.SaveAs", paths=[str(output / "undo.avaproject")])
        app.call("command", id="ava.lyric-video.edit")
        window = until(find_window, "reopen lyric before layer deletion")
        root = Desktop(backend="uia").window(handle=window)
        until(lambda: text(52) == "配置を選択", "restored layer is placed")
        click(12)
        until(lambda: app.call("state")["dialog"], "confirm deletion of a layer with registered keys")
        button(app, "はい")
        until(lambda: text(52) == "3D配置", "detach lyric with deleted layer")
        active = next(r for r in app.call("ui", query="active-model")["items"] if r["name"] == "active-model")
        app.call("control", id=active["id"], action="set", value=active["choices"][1])
        assert app.call("state")["modelMode"]
        app.call("input", id=active["id"], kind="keyDown", key="Delete")
        until(lambda: not app.call("state")["modelMode"], "delete lyric parent model")
        app.call("transport", action="undo")
        until(lambda: text(52) == "配置を選択", "undo deletion after removing the parent")
        click(52)
        until(lambda: parent() and parent()["value"] == "ワールド（地面）" and abs(translation_y() - world_y) < .001,
              "restored lyric retains its world position without a parent")
        return

    until(lambda: text(51).startswith("MMM"), "native lyric controls")
    assert control(31).element_info.name.startswith("歌詞")
    assert control(10).element_info.name == "レイヤ" and control(33).element_info.name == "フォント"
    assert control(102).element_info.control_type == "Button" and control(122).iface_invoke
    until(lambda: selected(2), "empty native lyric cell sets the property editor frame")
    assert key_state(2, False), text(122)
    assert not app.call("state", section="document")["modified"], "opening an empty cell changed the document"
    words = "光のなかへ\nふたたび"
    write(31, words); write(44, "FF0022"); write(42, "12")
    until(lambda: color_pixels(camera(), "red"), "Japanese lyric draft in live camera")
    assert key_state(2, False) and not app.call("state", section="document")["modified"]
    enter()
    until(lambda: key_state(2, True), "Enter registers multiline lyric")
    assert control(31).iface_value.CurrentValue.splitlines() == words.splitlines()
    app.call("transport", action="undo")
    until(lambda: key_state(2, False), "undo first lyric key")
    assert not app.call("state", section="document")["modified"], "undo must restore the absent plugin block"
    app.call("transport", action="redo")
    until(lambda: key_state(2, True) and color_pixels(camera(), "red"), "redo first lyric key")
    write(31, "青い空iiiiiiii"); write(44, "0033FF"); write(41, "30")
    original_width = until(blue_width, "default lyric font")
    if custom_font := os.getenv("AVA_TEST_LYRIC_FONT"):
        choose_font(custom_font)
        until(lambda: 0 < blue_width() != original_width, "custom installed lyric font")
    choose_font("Courier New")
    until(lambda: blue_width() > original_width * 1.2, "screen lyric font preview")
    double_cell(6)
    until(lambda: key_state(6, True) and selected(6), "MMM double-click registers at cell")
    double_cell(2)
    until(lambda: selected(2) and color_pixels(camera(), "red"), "existing key keeps its own value")
    assert text(33) == "標準"
    double_cell(6)
    until(lambda: selected(6) and color_pixels(camera(), "blue"), "second key keeps its own value")
    assert text(33) == "Courier New"
    click(50)
    until(lambda: key_state(6, False), "delete lyric key")
    click(13)
    until(lambda: key_state(6, True), "local undo")
    click(14)
    until(lambda: key_state(6, False), "local redo")
    click(13)
    until(lambda: key_state(6, True), "restore last key")
    app.call("transport", action="seek", frame=9)
    until(lambda: selected(9), "host seek follows")
    write(31, ""); click(1)
    until(lambda: key_state(9, True), "blank key")
    assert app.call("state", section="timeline")["lastFrame"] == 9
    app.call("transport", action="undo")
    until(lambda: key_state(9, False), "main timeline undo reaches lyric editor")
    assert app.call("state", section="timeline")["lastFrame"] == 6
    app.call("transport", action="redo")
    until(lambda: key_state(9, True), "main timeline redo restores blank key")

    app.call("transport", action="seek", frame=6)
    app.call("command", id="core.CopyKeys")
    app.call("transport", action="seek", frame=0)
    app.call("command", id="core.PasteKeys")
    until(lambda: key_state(0, True) and color_pixels(camera(), "blue"), "native lyric paste at zero")
    assert text(33) == "Courier New"
    app.call("command", id="core.DeleteKeys")
    until(lambda: key_state(0, False) and not color_pixels(camera(), "blue"), "delete lyric at zero")
    app.call("transport", action="undo")
    until(lambda: key_state(0, True), "restore lyric at zero")
    app.call("transport", action="undo")
    until(lambda: key_state(0, False), "undo paste without disturbing later keys")

    app.call("transport", action="seek", frame=6)
    until(lambda: selected(6), "select second line")
    click(11)
    until(lambda: "歌詞 2" in text(10), "independent second layer")
    write(31, "重ねる歌詞"); write(44, "FF0022"); click(1)
    until(lambda: key_state(6, True), "second layer registered")
    until(lambda: color_pixels(camera(), "red") and color_pixels(camera(), "blue"), "simultaneous layers")
    win32gui.ShowWindow(window, win32con.SW_MINIMIZE)
    until(lambda: win32gui.IsIconic(window), "minimize lyric properties")
    assert open_layer_cell("歌詞 1", 2) == window
    until(lambda: not win32gui.IsIconic(window) and "歌詞 1" in text(10) and selected(2) and
          control(31).iface_value.CurrentValue.splitlines() == words.splitlines(), "raise existing editor on another layer")
    win32gui.SendMessage(window, win32con.WM_CLOSE, 0, 0)
    until(lambda: not find_window(), "lyric property editor close")
    window = open_layer_cell("歌詞 2", 6)
    root = Desktop(backend="uia").window(handle=window)
    until(lambda: "歌詞 2" in text(10) and selected(6) and control(31).iface_value.CurrentValue == "重ねる歌詞",
          "native lyric cell reopens its own overlapping key")
    click(13)
    until(lambda: key_state(6, False), "undo second layer key")
    click(12)
    until(lambda: "歌詞 1" in text(10) and key_state(6, True), "remove empty second row")
    app.call("transport", action="undo")
    until(lambda: "歌詞 2" in text(10) and key_state(6, False), "undo layer removal")
    app.call("transport", action="undo")
    until(lambda: "歌詞 1" in text(10) and key_state(6, True), "undo layer creation")
    win32gui.SendMessage(window, win32con.WM_CLOSE, 0, 0)
    project = str(output / "lyrics.avaproject")
    app.call("command", id="core.SaveAs", paths=[project])
    app.call("command", id="core.New")
    until(lambda: not color_pixels(camera(), "blue"), "new document clears overlay")
    missing = output / "missing-font.avaproject"
    missing.write_bytes(Path(project).read_bytes().replace(b'"Courier New"', b'"MissingFont"'))
    app.call("command", id="core.Open", paths=[str(missing)])
    app.call("transport", action="seek", frame=6)
    app.call("command", id="ava.lyric-video.edit")
    window = until(find_window, "reopen with unavailable font")
    root = Desktop(backend="uia").window(handle=window)
    until(lambda: text(33) == "MissingFont" and "標準フォント" in text(51), "preserve missing font name")
    until(lambda: abs(blue_width() - original_width) <= original_width * .05, "missing font uses default")
    win32gui.SendMessage(window, win32con.WM_CLOSE, 0, 0)
    until(lambda: not find_window(), "close missing font editor")
    app.call("command", id="core.New")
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
    assert blue_width() > original_width * 1.2, "saved font after reload"
    png = output / "lyric.png"
    app.call("command", id="core.ExportImage", paths=[str(png)])
    button(app, "OK")
    with Image.open(png) as image:
        left, _, right, _ = color_pixels(image, "blue")
        assert (right - left) / image.width > original_width / 640 * 1.2, "restored font in PNG"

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
    left, _, right, _ = color_pixels(frames[6], "blue")
    assert (right - left) / frames[6].width > original_width / 640 * 1.2, "restored font in MP4"

    from make_spring_bone_fixture import make_fixture
    avatar = output / "ripple.vrm"
    make_fixture(avatar, motion=True)
    app.call("command", id="core.ImportModel", paths=[str(avatar)])
    until(lambda: app.call("state")["modelMode"] and not app.call("state")["importing"], "load ripple avatar")
    def red_top(at):
        app.call("transport", action="seek", frame=at)
        image = camera()
        box = color_pixels(image, "red")
        assert box
        return (box[1] - image.height / 2) / min(image.width * 9 / 16, image.height)
    before, after = red_top(3), red_top(5)
    app.call("transport", action="seek", frame=4)
    pose = str(output / "ripple.avapose")
    app.call("command", id="core.SavePose", paths=[pose])
    app.call("command", id="core.InsertMotionMaterial", paths=[pose])
    button(app, "挿入")
    until(lambda: not app.call("state")["dialog"], "insert a pose during lyric interpolation")
    assert abs(red_top(3) - before) < .008 and abs(red_top(6) - after) < .008
    app.call("transport", action="undo")
    assert abs(red_top(3) - before) < .008 and abs(red_top(5) - after) < .008

    print("PASS native Enter and double-click, lyric layers, history, reload, PNG and MP4")


def quit_player(app, player):
    try:
        app.call("command", id="core.Quit")
    except ConnectionError:
        pass
    assert player.wait(timeout=20) == 0, "native host shutdown"


if __name__ == "__main__":
    exe = Path(sys.argv[1]).resolve() if len(sys.argv) > 1 else ROOT / "Builds/Windows/AvaAvaDance.exe"
    with tempfile.TemporaryDirectory(prefix="ava-lyric-video-") as work, connect_mcp(exe) as app:
        output = Path(work)
        with subprocess.Popen([str(exe), "-screen-fullscreen", "0", "-avaSmokeOutput", str(output),
                               "-logFile", str(output / "player.log")]) as player:
            try:
                check(app, player, output)
                quit_player(app, player)
            finally:
                if player.poll() is None:
                    player.kill()
