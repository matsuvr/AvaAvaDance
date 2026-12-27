"""Run local checks by feature or execution environment and print the results."""
import argparse
from collections import deque
import hashlib
import json
import os
from pathlib import Path
import subprocess
import sys
import time

import verify_formal
from verify_smoke import CASES, ROOT, TESTS, integration, run
from build_windows_installer import MOTION_SUGGESTION_DLLS, MOTION_SUGGESTION_LICENSES, MOTION_SUGGESTION_MODELS

HARNESSES = {
    "retiming": "TimelineRetiming", "playback": "Playback", "media-placement": "MediaPlacement",
    "physics-range": "PhysicsBake", "motion-sizing": "MotionSizing", "pose": "Pose",
    "packages": "Reader", "materials": "Material", "song-lip": "SongLip", "vsqx": "Vsqx",
    "product-build": "ProductBuild", "gait": "Gait",
}
PROPERTY_CHECKS = {"motion-properties", "player-motion-properties"}
GROUPS = {
    "fast": ["static", *HARNESSES, "motion-properties"],
    "wpf": ["wpf-rendering"],
    "formal": ["models"],
    "player": ["unhosted", *(name for name, case in CASES.items() if case.route == "player"),
               "player-motion-properties"],
    "desktop": [*(name for name, case in CASES.items() if case.route in ("batch", "desktop")),
                "desktop-workflow", "desktop-mcp", "motion-mcp", "motion-mcp-python", "vmc-capture", "foot-ik", "motion-cleanup", "walk-generator", "desktop-host", "desktop-placement", "desktop-rtl",
                "desktop-motion-suggestion", "model-import", "motion-materials", "lyric-video", "lyric-placement"],
    "desktop-ime": ["ime-ja", "ime-zh-hans", "ime-zh-hant", "ime-ko"],
    "performance": ["startup", "repeated-open"],
    "ai-inbetween": ["motionbricks"],
    "motion-suggestion": ["motion-suggestion-model", "desktop-motion-suggestion"],
}
EXPECTED = {
    "static": "Project metadata, runtime/editor boundary and WPF workspace contracts",
    "models": "Changed TLC models and C# replay",
    "motion-properties": "FsCheck: project resource associations and retargeted rig dimensions",
    "player-motion-properties": "FsCheck in Unity: interpolation, history, shifted paste, files and rig hierarchy",
    "wpf-rendering": "WPF input coalescing and FIFO reads, native layout, paths and converted pixels",
    "unhosted": "Unhosted Player exits without creating workspace settings",
    "desktop-workflow": "Native seek, model and key history, saved state after restart, decoded H.264",
    "vmc-capture": "Loopback and LAN OSC recording, insertion on a VRM, key history and saved project playback",
    "foot-ik": "World-space foot contacts, swing, range boundaries, undo and reload on edited and captured motion",
    "motion-cleanup": "Denoising, arm, leg and torso accents, foot pivots and support transfers, preview, undo and cold reopen",
    "walk-generator": "Procedural gait generation for a selected avatar and range, preview, forward/in-place modes, undo/redo and reload",
    "motion-suggestion-model": "Packaged model files, bit-identical Japanese condition, unconditional zeros and 100 Kimodo steps",
    "desktop-motion-suggestion": "Japanese prompt, live preview, regeneration, base key insertion, undo/redo and project reopen",
    "model-import": "Filter UnityPackage FBX choices, validate Humanoid avatars and reopen self-contained glTF models",
    "motion-materials": "Insert a pose on two avatars, verify sizing, undo, persisted spans and gap commands",
    "lyric-video": "Edit lyric layers from the timeline, reopen the project and check PNG/movie output",
    "lyric-placement": "Place a lyric layer in 3D, parent to a bone, save, restore and unparent",
    "desktop-mcp": "Shipped MCP stdio server, tool validation, native UI, project editing and media export",
    "motion-mcp": "MCP motion examples, kinematic images, curves, draft revisions, retries, undo and project round trip",
    "motion-mcp-python": "The motion MCP integration cases through the Python stdio bridge",
    "desktop-host": "Native WPF input, Unity response, viewport, splash, secondary windows and shutdown",
    "desktop-placement": "Window position, restore, maximize and DPI fallback across launches",
    "desktop-rtl": "Arabic (101) scan codes, bidirectional display and editing, Unity search, multiline lyrics",
    **{name: "Windows IME scan codes, native search and lyric composition, commit, cancellation and focus"
       for name in GROUPS["desktop-ime"]},
    "startup": "Five cold process launches reach a measured WPF workspace and exit cleanly",
    "repeated-open": "Ten clear/reopen cycles restore the saved key and print private bytes and elapsed time",
    **{name: f"Production C# passes {harness}Harness assertions" for name, harness in HARNESSES.items()},
    **{name: ", ".join([case.verdict, *case.files, *case.markers]) for name, case in CASES.items()},
}
BUILD_EXPECTATION = "Compile Unity Player, native WPF host and extensions from the working tree into a new directory"


def build_identity(exe):
    files = [exe, exe.parent / "AvaAvaDance_Data/Managed/AvaAvaDance.Runtime.dll"]
    digests = {}
    for path in files:
        if path.is_file():
            digest = hashlib.sha256()
            with path.open("rb") as stream:
                for chunk in iter(lambda: stream.read(1024 * 1024), b""):
                    digest.update(chunk)
            digests[path.name] = digest.hexdigest()
    return {"path": str(exe), "sha256": digests}


def run_suite(names, directory, player, desktop, formal_models=None, build=False, build_dotnet=None,
              ime_hid_driver=None, property_settings=None, verbose=False):
    if sys.flags.optimize or os.environ.get("PYTHONOPTIMIZE"):
        raise ValueError("Run without Python -O or PYTHONOPTIMIZE so test assertions execute")
    failed = []
    shader_cases = directory / "shader-restore.jsonl" if "file-io" in names else None
    if formal_models is not None or shader_cases is not None:
        try:
            verify_formal.verify(formal_models or set(), verbose, shader_cases)
        except (OSError, ValueError, subprocess.SubprocessError) as error:
            if shader_cases is not None:
                names = [name for name in names if name != "file-io"]
                print("BLOCKED file-io (formal)", flush=True)
            if not names:
                raise
            failed.append("formal")
            print(f"FAILED formal ({error})", file=sys.stderr, flush=True)
    if build:
        player = directory / "build-windows/Engine/AvaAvaDance.exe"
        desktop = directory / "build-windows/Desktop/AvaAvaDance.exe"
        names = ["build-windows", *names]
    elif verbose:
        for group, exe in [("player", player), ("desktop", desktop)]:
            members = GROUPS[group]
            if group == "desktop":
                members = members + GROUPS["desktop-ime"] + GROUPS["performance"] + GROUPS["motion-suggestion"]
            if any(name in members for name in names):
                print(f"{group}: {json.dumps(build_identity(exe), ensure_ascii=False)}", flush=True)

    for name in names:
        if "build-windows" in failed and not any(name in GROUPS[group] for group in ("fast", "wpf")):
            print(f"BLOCKED {name} (build-windows)", flush=True)
            continue
        out = directory / name
        out.mkdir()
        started = time.monotonic()
        live_output = verbose or name in GROUPS["performance"]
        if live_output:
            expected = BUILD_EXPECTATION if name == "build-windows" else EXPECTED[name]
            print(f"RUN {name}: {expected}", flush=True)
        log = sys.stdout if live_output else None
        try:
            if name == "build-windows":
                env = dict(os.environ, AVA_WINDOWS_ENGINE_DIR=str(player.parent),
                           AVA_WINDOWS_BUILD_DIR=str(desktop.parent))
                if build_dotnet:
                    if build_dotnet.name.lower() != "dotnet.exe" or not build_dotnet.is_file():
                        raise ValueError(f"Expected the Windows build SDK's dotnet.exe at {build_dotnet}")
                    env["PATH"] = str(build_dotnet.parent) + os.pathsep + env.get("PATH", "")
                run(["unity", "run", ROOT, "--timeout", "1800", "--no-tail", "--log-file", out / "editor.log",
                     "--", "-executeMethod", "AvaAvaDance.Editor.BuildApp.Windows"], log, env=env, timeout=1860)
                for key, exe in [("player", player), ("desktop", desktop)]:
                    identity = build_identity(exe)
                    if len(identity["sha256"]) != 2:
                        raise ValueError(f"Incomplete Windows build at {exe}")
                    if verbose:
                        print(f"{key}: {json.dumps(identity, ensure_ascii=False)}", flush=True)
            elif name == "static":
                run([sys.executable, TESTS / "check_project.py"], log)
            elif name in PROPERTY_CHECKS:
                project = TESTS / "MotionPropertyHarness"
                artifacts = out / "dotnet"
                run(["dotnet", "build", project / "MotionPropertyHarness.csproj", "-c", "Release",
                     "--artifacts-path", artifacts, "-p:RestoreConfigFile=" + str(project / "NuGet.Config"),
                     "--nologo", "-v:q"], log)
                command = ["dotnet", artifacts / "bin/MotionPropertyHarness/release/MotionPropertyHarness.dll"]
                if name == "player-motion-properties":
                    package = out / "triangle.unitypackage"
                    run([sys.executable, TESTS / "make_smoke_package.py", "--output", package], log)
                    command += [player, package, out]
                run(command, log, env={**os.environ, **(property_settings or {})}, timeout=1800)
                if name == "player-motion-properties" and (out / "result.txt").read_text("utf-8-sig").strip() != "PASS motion properties":
                    raise ValueError("Missing Player property smoke verdict")
            elif name in HARNESSES or name == "wpf-rendering":
                project = ("DesktopRendering" if name == "wpf-rendering" else HARNESSES[name]) + "Harness"
                artifacts = out / "dotnet"
                run(["dotnet", "build", TESTS / project / (project + ".csproj"), "-c", "Release",
                     "--artifacts-path", artifacts, "-p:RestoreConfigFile=" + str(TESTS / "FormalHarness/NuGet.Config"),
                     "--nologo", "-v:q"], log)
                run(["dotnet", artifacts / "bin" / project / "release" / (project + ".dll")], log)
            elif name == "motion-suggestion-model":
                app = desktop.parent
                for folder, files in (("runtimes/win-x64/native", MOTION_SUGGESTION_DLLS + ("LICENSE-llama.cpp", "LICENSE-LLVM-OpenMP")),
                                      ("models/motion_suggestion", MOTION_SUGGESTION_MODELS),
                                      ("licenses", MOTION_SUGGESTION_LICENSES)):
                    for filename in files:
                        if not (app / folder / filename).is_file():
                            raise ValueError(f"Missing published motion suggestion file {folder}/{filename}")
                project = TESTS / "MotionSuggestionHarness"
                artifacts = out / "dotnet"
                run(["dotnet", "build", project / "MotionSuggestionHarness.csproj", "-c", "Release",
                     "--artifacts-path", artifacts, "-p:RestoreConfigFile=" + str(TESTS / "FormalHarness/NuGet.Config"),
                     "--nologo", "-v:q", "-warnaserror"], log)
                run(["dotnet", artifacts / "bin/MotionSuggestionHarness/release/MotionSuggestionHarness.dll", app],
                    log, timeout=240)
            else:
                exe = player if name in GROUPS["player"] or name in GROUPS["ai-inbetween"] else desktop
                integration(name, exe, out, log, shader_cases, ime_hid_driver=ime_hid_driver)
        except (OSError, ValueError, subprocess.SubprocessError) as error:
            failed.append(name)
            print(f"FAILED {name} ({time.monotonic() - started:.2f}s): {error}", file=sys.stderr, flush=True)
            sources = ("result.txt", "player.log", "editor.log", "Cold/player.log")
            logs = [out / name for name in sources if (out / name).is_file()]
            output = getattr(error, "output", None)
            excerpt_length = 3000 if verbose else 3000 // max(1, len(logs) + bool(output))
            if output:
                print(output.decode("utf-8", errors="replace")[-excerpt_length:], file=sys.stderr)
            for path in logs:
                try:
                    with path.open("rb") as lines:
                        tail = b"".join(deque(lines, maxlen=20))
                    try:
                        detail = tail.decode("utf-8-sig")
                    except UnicodeDecodeError:
                        detail = tail.decode("mbcs" if os.name == "nt" else "utf-8", errors="replace")
                    print(f"{path.relative_to(out)}:\n{detail[-excerpt_length:]}", file=sys.stderr, flush=True)
                except OSError as diagnostic_error:
                    print(diagnostic_error, file=sys.stderr, flush=True)
        else:
            print(f"PASSED {name} ({time.monotonic() - started:.2f}s)", flush=True)
    if failed:
        raise ValueError("Failed checks: " + ", ".join(failed))


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("checks", nargs="*", help="case or group names (default: static); all runs every group")
    parser.add_argument("--list", action="store_true", help="list the groups and selectable cases")
    parser.add_argument("--verbose", action="store_true", help="stream full subprocess output for diagnostics")
    parser.add_argument("--build", action="store_true", help="build both Windows binaries from source for this run")
    parser.add_argument("--build-dotnet", type=Path, help="dotnet.exe for the app build if installed separately")
    parser.add_argument("--player", type=Path, help="existing Unity Player (default: Builds/WindowsEngine/AvaAvaDance.exe)")
    parser.add_argument("--desktop", type=Path, help="existing WPF app (default: Builds/Windows/AvaAvaDance.exe)")
    parser.add_argument("--ime-hid-driver", type=Path, help="use this test HID keyboard driver for the IME and RTL checks")
    parser.add_argument("--property-cases", type=int, help="number of FsCheck cases per property (default: 300)")
    parser.add_argument("--property-name", help="run just this property within the selected property check")
    replay = parser.add_mutually_exclusive_group()
    replay.add_argument("--property-replay", help="replay a failing FsCheck step as seed,gamma,size")
    replay.add_argument("--property-input", help="replay one concrete case as a JSON integer array")
    args = parser.parse_args()
    if args.list:
        for group, members in GROUPS.items():
            print(f"{group}: {', '.join(members)}")
        return
    if args.build and (args.player or args.desktop):
        parser.error("--build produces its own binaries; omit --player and --desktop")
    if args.build_dotnet and not args.build:
        parser.error("--build-dotnet requires --build")
    names = []
    for selection in args.checks or ["static"]:
        if selection == "all":
            names.extend(name for members in GROUPS.values() for name in members)
        elif selection in GROUPS:
            names.extend(GROUPS[selection])
        elif selection in EXPECTED:
            names.append(selection)
        else:
            parser.error(f"Unknown check {selection!r}; use --list")
    if args.ime_hid_driver and (not args.ime_hid_driver.is_file()
                                or not any(name in GROUPS["desktop-ime"] or name == "desktop-rtl" for name in names)):
        parser.error("--ime-hid-driver requires an existing executable and at least one IME or RTL check")
    selected_checks = PROPERTY_CHECKS.intersection(names)
    if args.property_cases is not None and (args.property_cases < 1 or not selected_checks):
        parser.error("--property-cases requires a positive number and a property check")
    if args.property_name and len(selected_checks) != 1:
        parser.error("--property-name requires exactly one property check")
    if (args.property_replay is not None or args.property_input is not None) and not args.property_name:
        parser.error("--property-replay and --property-input require --property-name")
    property_settings = {key: str(value) for key, value in {
        "AVA_PROPERTY_CASES": args.property_cases, "AVA_PROPERTY_NAME": args.property_name,
        "AVA_PROPERTY_REPLAY": args.property_replay, "AVA_PROPERTY_INPUT": args.property_input,
    }.items() if value is not None}
    player = args.player or ROOT / "Builds/WindowsEngine/AvaAvaDance.exe"
    desktop = args.desktop or ROOT / "Builds/Windows/AvaAvaDance.exe"
    names = list(dict.fromkeys(names))
    models = None
    if "models" in names:
        names.remove("models")
        models = verify_formal.select_models("all" in args.checks)
    with verify_formal.workspace() as directory:
        run_suite(names, Path(directory).resolve(), player.resolve(), desktop.resolve(), formal_models=models, build=args.build,
                  build_dotnet=args.build_dotnet and args.build_dotnet.resolve(),
                  ime_hid_driver=args.ime_hid_driver and args.ime_hid_driver.resolve(), property_settings=property_settings,
                  verbose=args.verbose)


if __name__ == "__main__":
    try:
        main()
    except (OSError, ValueError, subprocess.SubprocessError) as error:
        sys.exit(str(error))
