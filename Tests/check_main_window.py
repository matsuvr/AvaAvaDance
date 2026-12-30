"""Exercise window placement across clean launches of the WPF host."""
import argparse
import ctypes as c
from ctypes import wintypes as w
from contextlib import contextmanager
from functools import partial
import json
import math
import os
from pathlib import Path
import socket
import struct
import subprocess
import time


user = c.WinDLL("user32", use_last_error=True)
user.SetProcessDpiAwarenessContext(c.c_void_p(-4))
user.FindWindowExW.argtypes = [w.HWND, w.HWND, w.LPCWSTR, w.LPCWSTR]
user.FindWindowExW.restype = w.HWND
user.GetClassNameW.argtypes = [w.HWND, w.LPWSTR, c.c_int]
user.GetClassNameW.restype = c.c_int
user.IsWindowVisible.argtypes = [w.HWND]
user.IsWindowVisible.restype = w.BOOL
user.MonitorFromWindow.argtypes = [w.HWND, w.DWORD]
user.MonitorFromWindow.restype = w.HANDLE


class Monitor(c.Structure):
    _fields_ = [("size", w.DWORD), ("bounds", w.RECT), ("work", w.RECT),
                ("flags", w.DWORD), ("device", w.WCHAR * 32)]


def monitor(hwnd):
    info = Monitor(size=c.sizeof(Monitor))
    handle = user.MonitorFromWindow(hwnd, 2)
    assert user.GetMonitorInfoW(w.HANDLE(handle), c.byref(info))
    return info


def bounds(hwnd):
    rect = w.RECT()
    assert user.GetWindowRect(hwnd, c.byref(rect))
    return rect.left, rect.top, rect.right - rect.left, rect.bottom - rect.top


def other_display(current):
    monitors = []
    callback = c.WINFUNCTYPE(w.BOOL, w.HANDLE, w.HDC, c.POINTER(w.RECT), w.LPARAM)

    @callback
    def visit(handle, dc, rect, data):
        info = Monitor(size=c.sizeof(Monitor))
        if user.GetMonitorInfoW(w.HANDLE(handle), c.byref(info)) and info.device != current:
            monitors.append(info)
        return True

    user.EnumDisplayMonitors(None, None, visit, 0)
    return monitors[0] if monitors else None


def main_window(pid):
    hwnd = None
    while True:
        hwnd = user.FindWindowExW(None, hwnd, None, None)
        if not hwnd:
            return None
        owner = w.DWORD()
        user.GetWindowThreadProcessId(hwnd, c.byref(owner))
        if owner.value != pid or not user.IsWindowVisible(hwnd):
            continue
        buffer = c.create_unicode_buffer(256)
        user.GetWindowTextW(hwnd, buffer, len(buffer))
        if buffer.value != "AvaAvaDance" and not buffer.value.endswith(" — AvaAvaDance"):
            continue
        if user.GetClassNameW(hwnd, buffer, len(buffer)) and buffer.value.startswith("HwndWrapper["):
            return hwnd


def status_bounds(hwnd):
    pid = w.DWORD()
    user.GetWindowThreadProcessId(hwnd, c.byref(pid))
    for directory in (Path(os.environ["USERPROFILE"]) / ".avaavadance/Mcp",
                      Path(os.environ["LOCALAPPDATA"]) / "AvaAvaDance/Mcp"):
        for descriptor in sorted(directory.glob(f"{pid.value}-*.json"), key=lambda path: path.stat().st_mtime_ns, reverse=True):
            try:
                return read_status_bounds(descriptor)
            except (OSError, ValueError, KeyError):
                continue
    raise FileNotFoundError(f"No live MCP descriptor for PID {pid.value}.")


def read_status_bounds(descriptor):
    endpoint = json.loads(descriptor.read_text("utf-8-sig"))
    request = json.dumps({"tool": "ui", "args": {"query": "status"}}).encode()
    with socket.create_connection(("127.0.0.1", endpoint["port"]), timeout=5) as sock:
        sock.sendall(endpoint["token"].encode() + struct.pack("<I", len(request)) + request)
        with sock.makefile("rb") as stream:
            length, = struct.unpack("<I", stream.read(4))
            rows = json.loads(stream.read(length))["result"]["items"]
    status = next(row for row in rows if "status" in row["classes"])
    return status["bounds"]


def workspace_ready(hwnd):
    try:
        rect = status_bounds(hwnd)
        return all(isinstance(value, (float, int)) and math.isfinite(value) for value in rect) and min(rect[2:]) > 0
    except (StopIteration, OSError, KeyError):
        return False


def check_initial_ui(hwnd):
    x, y, width, height = status_bounds(hwnd)
    client = w.RECT()
    assert user.GetClientRect(hwnd, c.byref(client))
    scale = user.GetDpiForWindow(hwnd) / 96
    work = monitor(hwnd).work
    if bounds(hwnd)[3] < work.bottom - work.top:
        assert y >= -1 and y + height <= client.bottom / scale + 1, ((x, y, width, height), client.bottom / scale)
    assert x >= -1 and x + width <= client.right / scale + 1


@contextmanager
def launch(application, directory, case, *, env=None, args=()):
    log = directory / (case + ".log")
    process = subprocess.Popen([application, "-logFile", log, "-avaSmokeOutput", directory, *args], env=env)
    try:
        deadline = time.monotonic() + 50
        while time.monotonic() < deadline and process.poll() is None:
            hwnd = main_window(process.pid)
            if hwnd and workspace_ready(hwnd):
                break
            time.sleep(.1)
        else:
            raise AssertionError(f"{case}: WPF host did not apply its placement. See {log}")
        time.sleep(.4)
        yield hwnd
        assert user.PostMessageW(hwnd, 0x10, 0, 0)
        assert process.wait(timeout=20) == 0, case
    finally:
        if process.poll() is None:
            process.kill()
            process.wait()


def check(application, directory):
    directory.mkdir(parents=True, exist_ok=False)
    settings = directory / "settings" / "Windows" / "MainWindow.json"
    run = partial(launch, application, directory)
    with run("first") as hwnd:
        display = monitor(hwnd)
        area = display.work
        x, y, width, height = bounds(hwnd)
        first_bounds = (x, y, width, height)
        dpi = user.GetDpiForWindow(hwnd)
        assert (area.left <= x and area.top <= y and x + width <= area.right and y + height <= area.bottom), bounds(hwnd)
        assert abs(2*x + width - area.left - area.right) <= 1 and abs(2*y + height - area.top - area.bottom) <= 1
        assert width >= min(area.right-area.left, round(1280*dpi/96)), (width, dpi)
        check_initial_ui(hwnd)
        size = (area.left + 37, area.top + 53, min(width-60, 825), min(height-80, 633))
        assert user.SetWindowPos(hwnd, None, *size, 0x14)
        assert bounds(hwnd) == size
    assert settings.is_file()
    with run("restore") as hwnd:
        assert bounds(hwnd) == size, (bounds(hwnd), size)
        user.ShowWindow(hwnd, 3)
        assert user.IsZoomed(hwnd)
    with run("maximized") as hwnd:
        assert user.IsZoomed(hwnd)
        user.ShowWindow(hwnd, 6)
    with run("minimized-from-maximized") as hwnd:
        assert user.IsZoomed(hwnd), "Lost the maximized state while minimized"
        user.ShowWindow(hwnd, 9)
        assert bounds(hwnd) == size
        user.ShowWindow(hwnd, 6)
    with run("after-minimize") as hwnd:
        assert not user.IsIconic(hwnd) and bounds(hwnd) == size, (bounds(hwnd), size, monitor(hwnd).device)
    saved = json.loads(settings.read_text("utf-8-sig"))
    saved.update(monitor="disconnected", x=-50000, y=50000, dpi=2*dpi)
    settings.write_text(json.dumps(saved), encoding="utf-8")
    with run("monitor-fallback") as hwnd:
        area = monitor(hwnd).work
        x, y, width, height = bounds(hwnd)
        assert abs(width*2-size[2]) <= 1 and abs(height*2-size[3]) <= 1, bounds(hwnd)
        assert abs(2*x+width-area.left-area.right) <= 1 and abs(2*y+height-area.top-area.bottom) <= 1
    settings.write_text("{invalid", encoding="utf-8")
    with run("damaged-record") as hwnd:
        assert not user.IsZoomed(hwnd) and bounds(hwnd) == first_bounds, (bounds(hwnd), first_bounds)
        check_initial_ui(hwnd)
        other = other_display(display.device)
        if other:
            assert user.SetWindowPos(hwnd, None, other.work.left+60, other.work.top+60, 824, 630, 0x14)
            time.sleep(.5)
            second_bounds = bounds(hwnd)
            assert monitor(hwnd).device == other.device
    if other:
        with run("second-display") as hwnd:
            assert monitor(hwnd).device == other.device and bounds(hwnd) == second_bounds, (bounds(hwnd), second_bounds)
    saved = json.loads(settings.read_text("utf-8-sig"))
    saved.update(width=100000, height=100000, x=-8000, y=5000)
    settings.write_text(json.dumps(saved), encoding="utf-8")
    with run("work-area-cap") as hwnd:
        area = monitor(hwnd).work
        assert bounds(hwnd) == (area.left, area.top, area.right-area.left, area.bottom-area.top), bounds(hwnd)
    print(f"PASS main window: first launch at {dpi} DPI, restart, maximize, minimize, monitor/DPI fallback, damaged record", flush=True)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("application", type=Path)
    parser.add_argument("results", type=Path)
    args = parser.parse_args()
    check(args.application.resolve(), args.results.resolve())
