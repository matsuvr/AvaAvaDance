"""Exhaustive local TLC checks and replay against AvaAvaDance runtime sources."""
import argparse
import hashlib
import json
import os
from pathlib import Path
import re
import runpy
import shutil
import subprocess
import sys
import tempfile

ROOT = Path(__file__).resolve().parents[1]
SUITE = ROOT / "Formal"
JAR = ROOT / "Tools/TLA/tla2tools-1.7.4.jar"
DIGEST = "936a262061c914694dfd669a543be24573c45d5aa0ff20a8b96b23d01e050e88"
MODELS = {"AiInbetween", "AvatarDependencies", "DesktopCapture", "DesktopContextMenu", "DesktopDelivery", "DesktopField", "DesktopPackage", "DesktopStartup", "DesktopWindows", "EditorHistory", "EvaluationOrder", "ExtensionQueue", "ModelImport", "MotionCleanup", "MotionDraft", "MotionSizing", "MotionSuggestion", "MotionTransfer", "PackageAssembly", "Playback", "PostEffectFrames", "ProductionSession", "ProjectArchive", "ShaderCompile", "ShaderManifest", "ShaderRestore",
          "AccessoryBinding", "Backdrop", "LyricPlacement", "CompositionRetiming", "DesktopInputQueue", "EffectImport", "FootPlant", "McpDispatch", "MotionAccentSpan", "MotionSuggestionInput", "ProjectChooser", "ProjectJobs", "ProjectShaderOpen", "SceneObjectNames", "SceneLook", "ShaderMaterials", "MaterialVariants", "VpmInstall", "TimelineData", "VideoPose", "VmcCapture", "VrmConstraints", "WindowPlacement", "WindowsInstaller", "Workspace", "WorkspaceEditing", "WorkspaceInput", "WorkspaceLanguage", "WorkspacePreferences"}
HOOK = b'#!/bin/sh\nexec python Tools/verify_formal.py --staged\n'
REQUIRED_OBSERVATIONS = {
    "Playback": {"play", "transport"},
    "EffectImport": {"effectPath"},
    "MotionSuggestionInput": {"promptUsage"},
    "TimelineData": {"retime", "ripple", "bake", "audio", "videoFrame", "output", "movieBackdrop", "movieThumbnail", "pasteFeedback"},
    "EvaluationOrder": {"hooks"}, "PackageAssembly": {"package"}, "ProjectArchive": {"archive"},
    "ShaderManifest": {"shaderManifest"}, "WindowPlacement": {"window", "layout"},
    "DesktopDelivery": {"desktop"}, "DesktopCapture": {"desktopCapture"},
    "DesktopWindows": {"desktopWindow"}, "DesktopContextMenu": {"desktopMenu"},
    "FootPlant": {"footContact"}, "WorkspaceLanguage": {"workspaceLanguage"},
}


def git(*args):
    return subprocess.check_output(["git", *args], cwd=ROOT, text=True).strip()


def install_hook():
    configured = subprocess.run(["git", "config", "--get", "core.hooksPath"], cwd=ROOT,
                                capture_output=True)
    if configured.returncode == 0:
        raise ValueError("Custom core.hooksPath in use. Add 'python Tools/verify_formal.py --staged' to its pre-commit hook.")
    if configured.returncode != 1:
        configured.check_returncode()
    path = ROOT / git("rev-parse", "--git-path", "hooks/pre-commit")
    path.parent.mkdir(parents=True, exist_ok=True)
    if path.is_symlink() or (path.exists() and path.read_bytes() != HOOK):
        raise ValueError(f"Existing hook at {path}. Add 'python Tools/verify_formal.py --staged' there.")
    if not path.exists():
        with path.open("xb") as hook:
            hook.write(HOOK)
    path.chmod(0o755)
    print(f"Local pre-commit hook installed at {path}")


def staged(verbose):
    changed = git("diff", "--cached", "--no-renames", "--name-only", "-z", "--",
                  "Formal", "Tests/FormalHarness", "Tools/TLA", "Tools/verify_formal.py").split("\0")
    paths = [Path(name) for name in changed if name]
    if not paths:
        if verbose:
            print("No staged formal model or verifier changes.")
        return
    with tempfile.TemporaryDirectory(prefix="ava-staged-") as directory:
        tree = Path(directory).resolve()
        git("checkout-index", "--all", "--prefix=" + tree.as_posix() + "/")
        inputs = runpy.run_path(str(tree / "Tools/restore_inputs.py"))
        plugin = Path("Assets/Plugins/AssetsTools.NET.dll")
        digest = next(checksum for *_, members in inputs["MANAGED_LIBRARIES"]
                      for member, checksum in members if Path(member).name == plugin.name)
        if not inputs["matches"](ROOT / plugin, digest):
            raise ValueError(f"Run python Tools/restore_inputs.py to restore {plugin}.")
        shutil.copyfile(ROOT / plugin, tree / plugin)
        command = [sys.executable, tree / "Tools/verify_formal.py"]
        if verbose:
            command.append("--verbose")
        if all(path.parent == Path("Formal") and path.suffix in {".cfg", ".tla"}
               and path.stem in MODELS and (tree / path).is_file() for path in paths):
            models = {path.stem for path in paths}
            modules = {path.stem for path in paths if path.suffix == ".tla"}
            shared = any(re.search(r"\b" + re.escape(module) + r"\b", source.read_text(encoding="utf-8"))
                         for source in (tree / "Formal").glob("*.tla") for module in modules if source.stem != module)
            if not shared:
                command.extend(["--models", *sorted(models)])
        subprocess.run(command, cwd=tree, check=True)


def print_diagnostic(detail, verbose):
    if not verbose and len(detail) > 3000:
        detail = detail[:1500] + "\n... (--verbose for full output) ...\n" + detail[-1500:]
    print(detail.rstrip(), file=sys.stderr)


def model_check(config, run_dir, observations, verbose):
    name = config.stem
    command = ["java", "-Xmx512m", "-XX:+UseParallelGC", "-Dfile.encoding=UTF-8",
               f"-Duser.home={run_dir}", f"-Djava.io.tmpdir={run_dir / 'tmp'}",
               "-cp", JAR, "tlc2.TLC", "-workers", "1", "-fp", "0", "-seed", "1",
               "-metadir", f"states-{name}", "-config", config.name, name]
    result = subprocess.run(command, cwd=run_dir, stdout=subprocess.PIPE, stderr=subprocess.STDOUT,
                            encoding="utf-8", errors="replace")
    count = None
    completed = False
    emitted = 0
    kinds = set()
    lines = result.stdout.splitlines()
    for line in lines:
        if line.startswith('<<"'):
            row = line.rstrip()
            if not row.endswith(">>"):
                raise ValueError(f"Invalid observation for {name}: {row}")
            values = json.loads("[" + row[2:-2] + "]")
            kinds.add(values[0])
            observations.write(json.dumps(values) + "\n")
            emitted += 1
        elif line.startswith("Model checking completed. No error has been found."):
            completed = True
        elif match := re.search(r"(\d+) distinct states found, 0 states left on queue", line):
            count = int(match[1])
    if result.returncode or not completed or not count:
        diagnostic = "\n".join(line for line in lines if not line.startswith('<<"'))
        if not verbose and "Error:" in diagnostic:
            diagnostic = diagnostic[diagnostic.index("Error:"):]
        print_diagnostic(diagnostic, verbose)
        raise ValueError(f"TLC failed for {name} (exit {result.returncode})")
    if name in {"ProjectArchive", "ShaderManifest", "ShaderRestore", "TimelineData"} and emitted != count:
        raise ValueError(f"{name}: emitted {emitted} test inputs for {count} states")
    missing = REQUIRED_OBSERVATIONS.get(name, set()) - kinds
    if missing:
        raise ValueError(f"{name}: missing TLC observations: {sorted(missing)}")
    if verbose:
        print(f"{name}: {count} distinct states", flush=True)
    return count


def replay(cases, run_dir, verbose):
    harness = ROOT / "Tests/FormalHarness"
    project = harness / "FormalHarness.csproj"
    env = dict(os.environ, DOTNET_CLI_TELEMETRY_OPTOUT="1", DOTNET_NOLOGO="1",
               DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE="true")
    artifacts = run_dir / "dotnet"
    commands = [
        ["dotnet", "restore", project, "--configfile", harness / "NuGet.Config", f"-p:ArtifactsPath={artifacts}"],
        ["dotnet", "build", project, "--no-restore", "--artifacts-path", artifacts,
         "--configuration", "Release", "--verbosity", "quiet"],
        ["dotnet", artifacts / "bin/FormalHarness/release/FormalHarness.dll", cases],
    ]
    for command in commands:
        result = subprocess.run(command, cwd=harness, env=env, stdout=None if verbose else subprocess.PIPE,
                                stderr=subprocess.STDOUT, text=True, errors="replace")
        if result.returncode:
            if result.stdout:
                print_diagnostic(result.stdout, verbose)
            result.check_returncode()


def check_jar():
    if hashlib.sha256(JAR.read_bytes()).hexdigest() != DIGEST:
        raise ValueError(f"TLC jar checksum mismatch: {JAR}")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--verbose", action="store_true", help="show model counts, replay output and full diagnostics")
    mode = parser.add_mutually_exclusive_group()
    mode.add_argument("--install-hook", action="store_true", help="install a local Git pre-commit check")
    mode.add_argument("--staged", action="store_true", help="verify only the contents of the Git index")
    mode.add_argument("--player", type=Path, help="also run the built Windows Player's integration checks")
    mode.add_argument("--models", nargs="+", choices=sorted(MODELS), help="check only the named TLC models")
    parser.add_argument("--desktop", type=Path, help="also exercise the packaged WPF application")
    args = parser.parse_args()
    if args.models and args.desktop:
        parser.error("--desktop requires the full model suite")
    if args.install_hook:
        install_hook()
        return
    if args.staged:
        staged(args.verbose)
        return
    check_jar()
    configs = sorted(SUITE.glob("*.cfg"))
    required = set(args.models) if args.models else MODELS
    missing = required - {cfg.stem for cfg in configs}
    if missing:
        raise ValueError(f"Missing TLC configurations: {sorted(missing)}")
    if args.models:
        configs = [config for config in configs if config.stem in args.models]
    with tempfile.TemporaryDirectory(prefix="ava-formal-") as directory:
        run_dir = Path(directory).resolve()
        (run_dir / "tmp").mkdir()
        for source in [*SUITE.glob("*.tla"), *configs]:
            shutil.copyfile(source, run_dir / source.name)
        cases = run_dir / "cases.jsonl"
        shader_cases = run_dir / "shader-restore.jsonl"
        with cases.open("w", encoding="utf-8") as rows, shader_cases.open("w", encoding="utf-8") as shader_rows:
            counts = [model_check(config, run_dir, shader_rows if config.stem == "ShaderRestore" else rows, args.verbose)
                      for config in configs]
        if not args.models or cases.stat().st_size:
            replay(cases, run_dir, args.verbose)
        if args.player or args.desktop:
            from verify_local import GROUPS, run_suite
            names = (GROUPS["player"] if args.player else []) + (GROUPS["desktop"] if args.desktop else [])
            run_suite(names, run_dir, args.player and args.player.resolve(), args.desktop and args.desktop.resolve(),
                      shader_cases, verbose=args.verbose)
    print(f"PASS: {len(configs)} TLC models, {sum(counts)} distinct states across models")


if __name__ == "__main__":
    try:
        main()
    except (OSError, ValueError, subprocess.SubprocessError) as error:
        sys.exit(str(error))
