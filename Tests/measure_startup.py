"""Measure real WPF workspace readiness without changing the user's window settings."""
import argparse
import json
from pathlib import Path
import statistics
import subprocess
import time

import check_main_window as window


def measure(application, directory):
    directory.mkdir(parents=True, exist_ok=False)
    log = directory / "player.log"
    start = time.perf_counter()
    process = subprocess.Popen([str(application), "-logFile", str(log),
                                "-avaSmokeOutput", str(directory), "-avaStartupTiming"],
                               cwd=application.parent)
    shown = None
    try:
        deadline = time.perf_counter() + 90
        while time.perf_counter() < deadline and process.poll() is None:
            hwnd = window.main_window(process.pid)
            if hwnd:
                if shown is None:
                    shown = time.perf_counter() - start
                if window.workspace_ready(hwnd):
                    ready = time.perf_counter() - start
                    break
            time.sleep(.02)
        else:
            raise RuntimeError(f"Workspace did not become ready: {log}")
        window.check_initial_ui(hwnd)
        assert window.user.PostMessageW(hwnd, 0x10, 0, 0)
        assert process.wait(timeout=30) == 0
        phases = {}
        for line in log.read_text(encoding="utf-8-sig", errors="replace").splitlines():
            if line.startswith("AVA_STARTUP "):
                _, name, milliseconds = line.split()
                phases[name] = float(milliseconds)
        return {"window_seconds": shown, "ready_seconds": ready, "phases_ms": phases}
    finally:
        if process.poll() is None:
            process.kill()
            process.wait()


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("application", type=Path)
    parser.add_argument("results", type=Path)
    parser.add_argument("--runs", type=int, default=5)
    args = parser.parse_args()
    if args.runs < 1:
        parser.error("--runs must be positive")
    directory = args.results.resolve()
    directory.mkdir(parents=True, exist_ok=False)
    runs = []
    for i in range(args.runs):
        result = measure(args.application.resolve(), directory / str(i + 1))
        runs.append(result)
        print(json.dumps(result), flush=True)
    median = statistics.median(run["ready_seconds"] for run in runs)
    print(f"Median workspace ready: {median:.3f}s", flush=True)


if __name__ == "__main__":
    main()
