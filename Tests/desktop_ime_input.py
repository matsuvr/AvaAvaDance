"""Win32 keyboard and Text Services Framework APIs for the desktop IME test."""
import ctypes as c
from ctypes import wintypes as w
from contextlib import contextmanager
import subprocess
import time
from uuid import UUID

import win32api
import win32event
import win32gui
import win32process

from check_main_window import user


class KeyboardInput(c.Structure):
    _fields_ = [("vk", w.WORD), ("scan", w.WORD), ("flags", w.DWORD),
                ("time", w.DWORD), ("extra", c.c_size_t)]


class MouseInput(c.Structure):
    _fields_ = [("x", w.LONG), ("y", w.LONG), ("data", w.DWORD),
                ("flags", w.DWORD), ("time", w.DWORD), ("extra", c.c_size_t)]


class InputData(c.Union):
    _fields_ = [("key", KeyboardInput), ("mouse", MouseInput)]


class Input(c.Structure):
    _fields_ = [("type", w.DWORD), ("data", InputData)]


user.SendInput.argtypes = [w.UINT, c.POINTER(Input), c.c_int]
user.SendInput.restype = w.UINT
user.GetKeyboardLayout.argtypes = [w.DWORD]
user.GetKeyboardLayout.restype = w.HANDLE
user.LoadKeyboardLayoutW.argtypes = [w.LPCWSTR, w.UINT]
user.LoadKeyboardLayoutW.restype = w.HANDLE
user.UnloadKeyboardLayout.argtypes = [w.HANDLE]
user.UnloadKeyboardLayout.restype = w.BOOL
user.GetDpiForWindow.argtypes = [w.HWND]
user.GetDpiForWindow.restype = w.UINT

SCAN_CODE = 8
KEY_UP = 2
EXTENDED_KEY = 1
MODIFIERS = (0x10, 0x11, 0x12, 0x5B, 0x5C)


def scan_input(scan, up=False):
    flags = SCAN_CODE | (KEY_UP if up else 0) | (EXTENDED_KEY if scan >> 8 == 0xE0 else 0)
    return Input(1, InputData(key=KeyboardInput(0, scan & 0xFF, flags, 0, 0)))


def send(hwnd, field, *scans, hid_driver=None):
    if not field.element_info.element.CurrentHasKeyboardFocus or win32gui.GetForegroundWindow() != hwnd:
        raise AssertionError("The IME test field lost foreground keyboard focus")
    if any(win32api.GetAsyncKeyState(key) < 0 for key in MODIFIERS):
        raise AssertionError("A keyboard modifier is held. Run on an idle Windows desktop.")
    if hid_driver is not None:
        subprocess.run([hid_driver, *(f"{scan:04x}" for scan in scans)], check=True, timeout=5)
        time.sleep(.075)
        return
    releases = [scan_input(scan, up=True) for scan in reversed(scans)]
    events = (Input * (2 * len(scans)))(*[scan_input(scan) for scan in scans], *releases)
    sent = user.SendInput(len(events), events, c.sizeof(Input))
    if sent != len(events):
        error = c.get_last_error()
        if sent:
            user.SendInput(len(releases), (Input * len(releases))(*releases), c.sizeof(Input))
        raise OSError(f"SendInput queued {sent}/{len(events)} keyboard events (Win32 error {error})")
    time.sleep(.075)


@contextmanager
def desktop_input():
    lock = win32event.CreateMutex(None, False, r"Local\AvaAvaDance.DesktopSmokePointer")
    try:
        if win32event.WaitForSingleObject(lock, 20000) not in (0, 0x80):
            raise TimeoutError("Another test is using the desktop input stream")
        try:
            yield
        finally:
            win32event.ReleaseMutex(lock)
    finally:
        lock.Close()


class Guid(c.Structure):
    _fields_ = [("data1", w.DWORD), ("data2", w.WORD), ("data3", w.WORD), ("data4", c.c_ubyte * 8)]


def guid(value):
    return Guid.from_buffer_copy(UUID(value).bytes_le)


class InputProfile(c.Structure):
    _fields_ = [("kind", w.DWORD), ("language", w.WORD), ("service", Guid),
                ("profile", Guid), ("category", Guid), ("substitute", w.HANDLE),
                ("capabilities", w.DWORD), ("layout", w.HANDLE), ("flags", w.DWORD)]

    def identity(self):
        if self.kind == 1:
            return (self.language, str(UUID(bytes_le=bytes(self.service))),
                    str(UUID(bytes_le=bytes(self.profile))))
        return (self.language, self.layout)


@contextmanager
def profile_manager():
    clsid = guid("33c53a50-f456-4884-b049-85fd643ecfed")
    iid = guid("71c6e74c-0f28-11d8-a82a-00065b84435c")
    instance = c.c_void_p()
    create = c.OleDLL("ole32").CoCreateInstance
    create.argtypes = [c.POINTER(Guid), c.c_void_p, w.DWORD, c.POINTER(Guid), c.POINTER(c.c_void_p)]
    create(c.byref(clsid), None, 1, c.byref(iid), c.byref(instance))
    table = c.cast(instance, c.POINTER(c.POINTER(c.c_void_p))).contents
    try:
        yield instance, table
    finally:
        c.WINFUNCTYPE(w.ULONG, c.c_void_p)(table[2])(instance)


def active_profile(manager):
    instance, table = manager
    keyboard = guid("34745c63-b2f0-4784-8b67-5e12c8701a31")
    result = InputProfile()
    get_active = c.WINFUNCTYPE(w.LONG, c.c_void_p, c.POINTER(Guid), c.POINTER(InputProfile))(table[10])
    status = get_active(instance, c.byref(keyboard), c.byref(result))
    if status != 0:
        raise OSError(f"TSF could not read the active keyboard profile (HRESULT 0x{status & 0xffffffff:08x})")
    return result


def activate_profile(manager, profile):
    instance, table = manager
    activate = c.WINFUNCTYPE(w.LONG, c.c_void_p, w.DWORD, w.WORD, c.POINTER(Guid),
                             c.POINTER(Guid), w.HANDLE, w.DWORD)(table[3])
    status = activate(instance, profile.kind, profile.language, c.byref(profile.service),
                      c.byref(profile.profile), profile.layout, 0x20000000)
    if status != 0:
        raise OSError(f"TSF could not activate {profile.identity()} (HRESULT 0x{status & 0xffffffff:08x})")


def window_layout(hwnd):
    thread, _ = win32process.GetWindowThreadProcessId(hwnd)
    return user.GetKeyboardLayout(thread)


def window_language(hwnd):
    return window_layout(hwnd) & 0xffff


@contextmanager
def arabic_keyboard(hwnd):
    original = window_layout(hwnd)
    loaded = set(win32api.GetKeyboardLayoutList())
    layout = user.LoadKeyboardLayoutW("00000401", 0)
    if not layout or layout & 0xffff != 0x0401:
        raise OSError("Could not load the built-in Windows Arabic (101) keyboard layout")

    def select(target):
        win32gui.PostMessage(hwnd, 0x0050, 0, target)
        deadline = time.monotonic() + 5
        while time.monotonic() < deadline:
            if window_layout(hwnd) == target:
                return
            time.sleep(.05)
        raise AssertionError(f"WPF did not activate keyboard layout {target:#x}")

    try:
        select(layout)
        yield layout
    finally:
        try:
            if win32gui.IsWindow(hwnd) and window_layout(hwnd) != original:
                select(original)
        finally:
            if layout not in loaded and not user.UnloadKeyboardLayout(layout):
                raise OSError(f"Could not unload the test keyboard layout (Win32 error {c.get_last_error()})")
