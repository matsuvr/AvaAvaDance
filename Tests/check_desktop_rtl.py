# /// script
# requires-python = ">=3.10,<3.15"
# dependencies = ["pywinauto==0.6.9", "pillow>=11,<13"]
# ///
"""Exercise the built-in Arabic keyboard in the real WPF text fields."""
import argparse
import os
from pathlib import Path
import sys

from PIL import ImageGrab
import win32gui
import win32process

import check_main_window as window
from check_desktop_ime import (BACKSPACE, ENTER, RIGHT, SHIFT, SPACE, Field, owned_window,
                               search_value, snapshot, wait_for)
from desktop_ime_input import arabic_keyboard, desktop_input, window_layout
from desktop_mcp import connect_mcp


HELLO_KEYS, HELLO = "lvpfh", "مرحبا"
PEACE_KEYS, PEACE = "sghl", "سلام"
LYRIC_TITLES = {"ar": "شريط فيديو", "en": "Lyric video"}


def type_pair(field, *, digits):
    field.type(HELLO_KEYS)
    field.press(SPACE)
    if digits:
        field.type("12")
        field.press(SPACE)
    field.type(PEACE_KEYS)


def check_visual_order(field, phase, *, digits):
    control = field.control.wrapper_object()
    text = control.iface_text.DocumentRange
    words = (HELLO, "1", "2", PEACE) if digits else (HELLO, PEACE)
    rectangles = {}
    for word in words:
        match = text.FindText(word, False, False)
        assert match, f"{field.label}: the displayed text is missing {word!r}"
        rect = tuple(match.GetBoundingRectangles())
        assert len(rect) == 4 and rect[2] > 0 and rect[3] > 0, (
            f"{field.label}: no visible single-line bounds for {word!r}: {rect}"
        )
        rectangles[word] = rect

    visual_order = (PEACE, "1", "2", HELLO) if digits else (PEACE, HELLO)
    left_edges = [rectangles[word][0] for word in visual_order]
    field.record(phase=phase, text_rectangles=rectangles, visual_order=visual_order)
    bounds = control.rectangle()
    ImageGrab.grab((bounds.left, bounds.top, bounds.right, bounds.bottom), all_screens=True).save(
        field.evidence.parent / f"{field.label}-{phase}.png")
    assert all(a < b for a, b in zip(left_edges, left_edges[1:])), (
        f"{field.label}: unexpected bidirectional reading order {rectangles}"
    )


def exercise_search(api, field, locale):
    baseline = snapshot(api)
    type_pair(field, digits=False)
    expected = f"{HELLO} {PEACE}"
    field.check("logical Arabic search", expected)
    check_visual_order(field, "arabic-order", digits=False)

    if locale == "ar":
        field.press(RIGHT)
        field.press(BACKSPACE)
        field.check("visual Right then Backspace", f"{HELLO} سلم")
        field.type("h")
        field.check("reinsert at edited caret", expected)
    else:
        field.press(BACKSPACE)
        field.check("Arabic Backspace in the English UI", f"{HELLO} سلا")
        field.type("l")
        field.check("restore the final character", expected)

    assert snapshot(api) == baseline, "Arabic editing triggered a workspace shortcut"
    wait_for("Arabic search value in Unity", lambda: search_value(api) == expected)
    assert field.focused(), "Arabic input moved search focus"
    field.root.child_window(auto_id="dock-tab-scene").wrapper_object().set_focus()
    wait_for("search blur", lambda: not field.focused())
    field.check("Arabic search after blur", expected)
    assert search_value(api) == expected


def close_panel(hwnd):
    if not window.user.PostMessageW(hwnd, 0x0010, 0, 0):
        raise OSError("Could not close the tested lyrics window")
    wait_for("closed lyrics window", lambda: not win32gui.IsWindowVisible(hwnd))


def exercise_lyrics(api, pid, layout, directory, evidence, locale, hid_driver):
    def open_lyrics():
        api.call("command", id="ava.lyric-video.edit")
        hwnd = wait_for("owned WPF lyrics window", lambda: owned_window(pid, LYRIC_TITLES[locale]))
        return Field(hwnd, "lyric-31", evidence, "lyrics", hid_driver)

    field = open_lyrics()
    field.focus()
    assert window_layout(field.hwnd) == layout, "The lyrics editor did not receive the Arabic keyboard layout"
    baseline = snapshot(api)
    first = f"{HELLO} 12 {PEACE}"
    type_pair(field, digits=True)
    field.check("Arabic and Western digits", first)
    check_visual_order(field, "mixed-digit-order", digits=True)
    field.press(SHIFT, ENTER)
    field.type(PEACE_KEYS)
    expected = f"{first}\n{PEACE}"
    field.check("multiline Arabic", expected)

    undo = field.root.child_window(auto_id="lyric-13")
    assert field.focused() and not undo.wrapper_object().is_enabled(), "Typing Arabic registered lyrics or moved focus"
    assert snapshot(api) == baseline, "Arabic input triggered a workspace action before registration"
    field.press(ENTER)
    wait_for("registered Arabic lyric key", lambda: undo.wrapper_object().is_enabled())
    field.check("registered Arabic lyrics", expected)
    registered = snapshot(api)
    expected_state = {**baseline, "undo": baseline["undo"] + 1, "redo": 0}
    assert registered == expected_state, f"Expected one lyric edit at the same frame: {expected_state}, got {registered}"
    close_panel(field.hwnd)

    reopened = open_lyrics()
    reopened.check("Arabic lyrics after reopening the editor", expected)
    control = reopened.control.wrapper_object()
    rect = control.rectangle()
    ImageGrab.grab((rect.left, rect.top, rect.right, rect.bottom), all_screens=True).save(
        directory / "lyrics-reopened.png")
    close_panel(reopened.hwnd)


def exercise(application, directory, hid_driver):
    directory.mkdir(parents=True, exist_ok=False)
    with desktop_input(), connect_mcp(application) as api:
        for locale in LYRIC_TITLES:
            results = directory / locale
            results.mkdir()
            evidence = results / "rtl.jsonl"
            env = dict(os.environ, AVA_UI_LANGUAGE=locale)
            with window.launch(application, results, "player", env=env) as hwnd:
                _, pid = win32process.GetWindowThreadProcessId(hwnd)
                api.call("connect", pid=pid)
                if not api.call("ui", query="outliner-search")["items"]:
                    api.call("command", id="core.Outliner")
                search = Field(hwnd, "outliner-search", evidence, "search", hid_driver)
                search.focus()
                with arabic_keyboard(hwnd) as layout:
                    search.record(phase="start", locale=locale, layout=f"{layout:#x}",
                                  input_source=str(hid_driver) if hid_driver else "SendInput",
                                  windows_build=sys.getwindowsversion().build)
                    exercise_search(api, search, locale)
                    exercise_lyrics(api, pid, layout, results, evidence, locale, hid_driver)
            print(f"PASS Arabic (101) with {locale} UI: search and lyrics in {results}", flush=True)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("application", type=Path)
    parser.add_argument("results", type=Path)
    parser.add_argument("--hid-driver", type=Path)
    args = parser.parse_args()
    if args.hid_driver and not args.hid_driver.is_file():
        parser.error(f"HID driver executable not found: {args.hid_driver}")
    exercise(args.application.resolve(), args.results.resolve(),
             args.hid_driver.resolve() if args.hid_driver else None)
