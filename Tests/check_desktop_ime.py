# /// script
# requires-python = ">=3.10,<3.15"
# dependencies = ["pywinauto==0.6.9", "pillow>=11,<13"]
# ///
"""Drive the installed Windows IME in the shipping WPF text fields."""
import argparse
from dataclasses import dataclass
import json
from pathlib import Path
import sys
import time

import check_main_window as window
from desktop_ime_input import (InputProfile, activate_profile, active_profile, desktop_input,
                               guid, profile_manager, send, window_language)
from desktop_mcp import connect_mcp
from make_spring_bone_fixture import make_fixture
from PIL import ImageGrab
from pywinauto import Desktop
from pywinauto.uia_defines import IUIA
import win32gui
import win32process


@dataclass(frozen=True)
class Scenario:
    name: str
    language: int
    service: str
    profile: str
    mode: tuple
    search: tuple
    lyrics: tuple
    cancel: str


SCANS = {key: start + index for start, row in ((0x02, "1234567890"), (0x10, "qwertyuiop"),
                                              (0x1e, "asdfghjkl"), (0x2c, "zxcvbnm"))
         for index, key in enumerate(row)}
SHIFT, CTRL, ALT = 0x2a, 0x1d, 0x38
ESC, BACKSPACE, ENTER, SPACE, UP, DOWN, RIGHT, END = 1, 0x0e, 0x1c, 0x39, 0xe048, 0xe050, 0xe04d, 0xe04f
CASES = {
    "ime-ja": Scenario("Microsoft Japanese IME", 0x0411,
                       "03b5835f-f03c-411b-9ce2-aa23e1171e36", "a76c93d9-5523-4e90-aafa-4db112f9ac76",
                       (ALT, 0x29), ("hennkann", "変換"), (("hikari", "光"), ("sora", "空")), "kana"),
    "ime-zh-hans": Scenario("Microsoft Pinyin", 0x0804,
                            "81d4e9c9-1d3b-41bc-9e6c-4b40bf79e35e", "fa550b04-5ad7-411f-a5ac-ca038ec515d7",
                            (SHIFT,), ("nihao", "你好"), (("nihao", "你好"), ("nihao", "你好")), "nihao"),
    "ime-zh-hant": Scenario("Microsoft Bopomofo", 0x0404,
                            "b115690a-ea02-48d5-a231-e3578d2fdf80", "b2f9c502-1742-11d4-9790-0080c882687e",
                            (SHIFT,), ("su3cl3", "你好"), (("su3cl3", "你好"), ("su3cl3", "你好")), "su"),
    "ime-ko": Scenario("Microsoft Korean IME", 0x0412,
                       "a028ae76-01b1-46c2-99c4-acd9858ae02f", "b5fe1f02-d5f2-4445-9c03-c568f23c99a1",
                       (0xe038,), ("gksrmf", "한글"), (("gksrmf", "한글"), ("gksrmf", "한글")), "r"),
}


def wait_for(description, read, timeout=8):
    deadline = time.monotonic() + timeout
    while time.monotonic() < deadline:
        value = read()
        if value:
            return value
        time.sleep(.075)
    raise AssertionError(f"Timed out waiting for {description}")


def owned_window(pid, caption):
    found = []

    def visit(hwnd, _):
        if (win32gui.GetWindowText(hwnd) == caption and win32gui.IsWindowVisible(hwnd)
                and win32process.GetWindowThreadProcessId(hwnd)[1] == pid
                and win32gui.GetClassName(hwnd).startswith("HwndWrapper[")):
            found.append(hwnd)
        return True

    win32gui.EnumWindows(visit, None)
    return next(iter(found), None)


def snapshot(api):
    state = api.call("state")
    return {key: state[key] for key in ("document", "projectPath", "frame", "playing", "undo", "redo")}


class Field:
    def __init__(self, hwnd, automation_id, evidence, label, hid_driver=None):
        self.hwnd = hwnd
        self.root = Desktop(backend="uia").window(handle=hwnd)
        self.control = self.root.child_window(auto_id=automation_id)
        self.evidence = evidence
        self.label = label
        self.hid_driver = hid_driver

    def record(self, **event):
        with self.evidence.open("a", encoding="utf-8") as log:
            log.write(json.dumps({"field": self.label, **event}, ensure_ascii=False) + "\n")

    def focus(self):
        if win32gui.GetForegroundWindow() != self.hwnd:
            self.root.set_focus()
        self.control.wrapper_object().set_focus()
        wait_for(self.label + " keyboard focus", self.focused)

    def focused(self):
        return (win32gui.GetForegroundWindow() == self.hwnd
                and self.control.wrapper_object().element_info.element.CurrentHasKeyboardFocus)

    def value(self):
        return self.control.wrapper_object().iface_value.CurrentValue.replace("\r\n", "\n").replace("\r", "\n")

    def press(self, *keys):
        self.record(scans=[f"{key:04x}" for key in keys])
        send(self.hwnd, self.control.wrapper_object(), *keys, hid_driver=self.hid_driver)

    def type(self, keys):
        for key in keys:
            self.press(SCANS[key])

    def check(self, phase, expected):
        try:
            wait_for(f"{self.label} {phase} {expected!r}", lambda: self.value() == expected, timeout=3)
        finally:
            self.record(phase=phase, expected=expected, observed=self.value(), focused=bool(self.focused()))

    def candidate(self, phase):
        rect = self.control.wrapper_object().rectangle()
        scale = window.user.GetDpiForWindow(self.hwnd) / 96
        uia = IUIA()

        def nearby_menu():
            for dy in (28, 48, 68, -12, -30):
                for dx in (18, 52, 110, 190, 300):
                    point = rect.left + round(dx * scale), rect.top + round(dy * scale)
                    if point[0] >= rect.right + round(32 * scale):
                        continue
                    hwnd = win32gui.WindowFromPoint(point)
                    if not hwnd or win32gui.GetClassName(hwnd) != "Windows.UI.Core.CoreWindow":
                        continue
                    element = uia.iuia.ElementFromPoint(uia.UIA_dll.tagPOINT(*point))
                    while element and element.CurrentClassName != "Windows.UI.Core.CoreWindow":
                        if element.CurrentClassName == "menu" and not element.CurrentIsOffscreen:
                            return element.CurrentBoundingRectangle
                        element = uia.iuia.RawViewWalker.GetParentElement(element)

        popup = wait_for(f"{self.label} candidates near the text insertion point", nearby_menu, timeout=3)
        bounds = (popup.left, popup.top, popup.right, popup.bottom)
        self.record(phase=phase, candidate_bounds=bounds, field_bounds=(rect.left, rect.top, rect.right, rect.bottom))
        area = (min(rect.left, popup.left), min(rect.top, popup.top),
                max(rect.right, popup.right), max(rect.top + round(28 * scale), popup.bottom))
        ImageGrab.grab(area, all_screens=True).save(self.evidence.parent / f"{self.label}-{phase}.png")


def type_reading(field, case, keys, prefix="", allow_mode_switch=False):
    field.type(keys)
    if field.value()[len(prefix):].lower() == keys and allow_mode_switch:
        assert not prefix, "Mode initialization requires an empty field"
        field.press(CTRL, SCANS["a"])
        field.press(BACKSPACE)
        field.check("clear direct input before enabling IME", "")
        field.press(*case.mode)
        field.type(keys)
    value = field.value()
    field.record(phase="preedit", observed=value, preceding_commit=prefix)
    assert value.startswith(prefix) and len(value) > len(prefix), f"{field.label}: missing IME reading {value!r}"
    assert value[len(prefix):].lower() != keys, (
        f"{field.label}: {case.name} emitted direct input {keys!r}. "
        "Check Windows Basic typing, the IME layout and its input mode."
    )


def compose(field, case, keys_and_text, prefix="", check_preedit=lambda: None, allow_mode_switch=False):
    keys, expected = keys_and_text
    type_reading(field, case, keys, prefix, allow_mode_switch)
    check_preedit()
    if case.language == 0x0411:
        field.press(SPACE)
        check_preedit()
        field.press(SPACE)
        check_preedit()
        field.candidate("candidate-second-line" if prefix else "candidate-first-line")
        first = field.value()
        field.press(DOWN)
        if field.value() == first:
            field.press(UP)
        assert field.value() != first, f"{field.label}: arrows did not move the IME candidate selection"
        for _ in range(12):
            previous = field.value()
            if previous == prefix + expected:
                break
            field.press(UP)
            if field.value() == previous:
                break
        for _ in range(12):
            if field.value() == prefix + expected:
                break
            field.press(DOWN)
        field.check("Japanese candidate", prefix + expected)
        check_preedit()
        field.press(ENTER)
    elif case.language == 0x0804:
        field.candidate("candidate-second-line" if prefix else "candidate-first-line")
        field.press(SPACE)
    elif case.language == 0x0404:
        field.check("Zhuyin conversion", prefix + expected)
        field.press(ENTER)
    else:
        field.check("Hangul syllable composition", prefix + expected)
        field.press(RIGHT)
    field.check("IME commit", prefix + expected)
    assert field.focused(), f"{field.label}: IME commit moved keyboard focus"
    return prefix + expected


def search_value(api):
    rows = api.call("ui", query="outliner-search")["items"]
    return next(row["value"] for row in rows if row["name"] == "outliner-search")


def cancel_reading(field, case, committed, check_preedit):
    type_reading(field, case, case.cancel, committed)
    check_preedit()
    if case.language == 0x0411:
        field.press(SPACE)
        field.press(SPACE)
        field.candidate("candidate-before-cancel")
    if case.language == 0x0412:
        field.press(BACKSPACE)
    else:
        for _ in range(3):
            field.press(ESC)
            if field.value() == committed:
                break
    field.check("cancel uncommitted input", committed)
    assert field.focused(), f"{field.label}: cancelling composition moved keyboard focus"
    check_preedit()


def exercise_search(api, field, case):
    field.focus()
    baseline = snapshot(api)

    def preedit():
        expected = "한" if case.language == 0x0412 else ""
        observed = search_value(api)
        assert observed == expected, f"Unity search during composition: expected {expected!r}, got {observed!r}"
        assert snapshot(api) == baseline, "A shortcut ran while composing in search"

    expected = compose(field, case, case.search, check_preedit=preedit, allow_mode_switch=True)
    wait_for("committed search value in Unity", lambda: search_value(api) == expected)

    def retained_commit():
        assert search_value(api) == expected, "Second composition overwrote committed search"
        assert snapshot(api) == baseline, "IME keys triggered a workspace shortcut"

    cancel_reading(field, case, expected, retained_commit)
    field.root.child_window(auto_id="dock-tab-scene").wrapper_object().set_focus()
    wait_for("search blur", lambda: not field.focused())
    field.check("search after blur", expected)
    assert search_value(api) == expected


def exercise_lyrics(api, field, case):
    field.focus()
    baseline = snapshot(api)
    undo = field.root.child_window(auto_id="lyric-13")

    def unregistered():
        assert snapshot(api) == baseline, "IME keys triggered a workspace shortcut in lyrics"
        assert not undo.is_enabled(), "IME confirmation registered lyrics prematurely"

    first, second = case.lyrics
    prefix = compose(field, case, first, check_preedit=unregistered, allow_mode_switch=True)
    unregistered()
    cancel_reading(field, case, prefix, unregistered)
    field.press(SHIFT, ENTER)
    prefix += "\n"
    field.check("Shift+Enter newline", prefix)
    expected = compose(field, case, second, prefix, check_preedit=unregistered)
    unregistered()
    field.press(ENTER)
    try:
        wait_for("registered lyric key", lambda: undo.wrapper_object().is_enabled())
    finally:
        field.record(phase="register lyrics", observed=field.value(), undo_enabled=undo.is_enabled(),
                     focused=bool(field.focused()), state=snapshot(api))
    field.root.child_window(auto_id="lyric-1").wrapper_object().set_focus()
    wait_for("lyric field blur", lambda: not field.focused())
    field.check("registered multiline lyrics after blur", expected)
    registered = snapshot(api)
    expected_state = {**baseline, "undo": baseline["undo"] + 1, "redo": 0}
    assert registered == expected_state, f"Expected a single lyric edit at the same frame: {expected_state}, got {registered}"


def exercise_motion_prompt(api, field, case, model):
    make_fixture(model, motion=True)
    api.call("command", id="core.ImportModel", paths=[str(model)])
    wait_for("Humanoid model", lambda: api.call("state")["modelMode"])
    api.call("command", id="core.MotionSuggestion")

    def ui(name):
        return next(row for row in api.call("ui", query=name)["items"] if row["name"] == name)

    def committed(text, count, allowed):
        return (ui("motion-suggestion-prompt")["value"] == text
                and f"{count}/100 文字" in ui("motion-suggestion-usage")["label"]
                and ui("motion-suggestion-start")["enabled"] is allowed)

    field.focus()
    type_reading(field, case, "a", allow_mode_switch=True)
    field.press(ENTER)
    wait_for("first committed motion prompt character", lambda: committed("あ", 1, True))
    prefix = "あ" * 99
    field.control.wrapper_object().iface_value.SetValue(prefix)
    wait_for("99 committed characters", lambda: committed(prefix, 99, True))
    field.check("set the native field near the limit", prefix)
    field.focus()
    field.press(END)
    type_reading(field, case, "a", prefix)
    assert committed(prefix, 99, True), "The counter changed before the IME committed its reading"
    field.press(ENTER)
    full = prefix + "あ"
    wait_for("100 committed characters", lambda: committed(full, 100, True))
    type_reading(field, case, "i", full)
    assert committed(full, 100, True), "An uncommitted reading consumed the character budget"
    field.press(ENTER)
    wait_for("101 committed characters", lambda: committed(full + "い", 101, False))
    field.check("over-limit text stays in the field", full + "い")
    field.press(BACKSPACE)
    wait_for("back below the limit", lambda: committed(full, 100, True))
    api.call("control", id=ui("motion-suggestion-cancel")["id"], action="activate")
    print("PASS Japanese IME: committed motion prompt at 99, 100 and 101 characters", flush=True)


def exercise(application, directory, case, hid_driver=None):
    directory.mkdir(parents=True, exist_ok=False)
    evidence = directory / "ime.jsonl"
    with (desktop_input(), connect_mcp(application) as api,
          window.launch(application, directory, "player") as hwnd, profile_manager() as manager):
        _, pid = win32process.GetWindowThreadProcessId(hwnd)
        api.call("connect", pid=pid)
        if not api.call("ui", query="outliner-search")["items"]:
            api.call("command", id="core.Outliner")
        search = Field(hwnd, "outliner-search", evidence, "search", hid_driver)
        search.focus()
        original = active_profile(manager)
        profile = InputProfile(kind=1, language=case.language, service=guid(case.service), profile=guid(case.profile))
        try:
            if original.identity() != profile.identity():
                activate_profile(manager, profile)
            wait_for(case.name, lambda: active_profile(manager).identity() == profile.identity()
                     and window_language(hwnd) == case.language)
            source = str(hid_driver) if hid_driver else "SendInput"
            search.record(phase="start", ime=case.name, profile=profile.identity(), input_source=source,
                          windows_build=sys.getwindowsversion().build)
            print(f"Active IME: {case.name} {profile.identity()} via {source}", flush=True)
            exercise_search(api, search, case)
            api.call("command", id="ava.lyric-video.edit")
            lyrics = wait_for("owned WPF lyrics window", lambda: owned_window(pid, "リリックビデオ"))
            field = Field(lyrics, "lyric-31", evidence, "lyrics", hid_driver)
            wait_for("lyrics IME language", lambda: window_language(lyrics) == case.language)
            exercise_lyrics(api, field, case)
            if not window.user.PostMessageW(lyrics, 0x10, 0, 0):
                raise OSError("Could not close the tested lyrics window")
            wait_for("closed lyrics window", lambda: not win32gui.IsWindowVisible(lyrics))
            if case.language == 0x0411:
                exercise_motion_prompt(api, Field(hwnd, "motion-suggestion-prompt", evidence, "motion-prompt", hid_driver),
                                       case, directory / "motion-prompt.vrm")
        finally:
            if active_profile(manager).identity() != original.identity():
                activate_profile(manager, original)
                wait_for("restored Windows input profile",
                         lambda: active_profile(manager).identity() == original.identity())
    print(f"PASS {case.name}: search and multiline lyrics. Evidence in {directory}", flush=True)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("application", type=Path)
    parser.add_argument("results", type=Path)
    parser.add_argument("scenario", choices=CASES)
    parser.add_argument("--hid-driver", type=Path, help="Executable that sends a chord through a test HID keyboard")
    args = parser.parse_args()
    if args.hid_driver and not args.hid_driver.is_file():
        parser.error(f"HID driver executable not found: {args.hid_driver}")
    exercise(args.application.resolve(), args.results.resolve(), CASES[args.scenario],
             args.hid_driver.resolve() if args.hid_driver else None)
