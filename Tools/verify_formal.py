"""Exhaustive local TLC checks and replay against AvaAvaDance runtime sources."""
import argparse
import hashlib
import json
import os
from pathlib import Path
import re
import shutil
import subprocess
import sys
import tempfile

ROOT = Path(__file__).resolve().parents[1]
SUITE = ROOT / "Formal"
JAR = ROOT / "Tools/TLA/tla2tools-1.7.4.jar"
DIGEST = "936a262061c914694dfd669a543be24573c45d5aa0ff20a8b96b23d01e050e88"
MODELS = {"AiInbetween", "AvatarDependencies", "DesktopCapture", "DesktopContextMenu", "DesktopDelivery", "DesktopField", "DesktopPackage", "DesktopStartup", "DesktopWindows", "EditorHistory", "EvaluationOrder", "ExtensionQueue", "ModelImport", "MotionCleanup", "MotionDraft", "MotionSizing", "MotionSuggestion", "MotionTransfer", "PackageAssembly", "Playback", "ProductionSession", "ProjectArchive", "ShaderCompile", "ShaderManifest", "ShaderRestore",
          "DesktopInputQueue", "EffectImport", "FootPlant", "McpDispatch", "MotionAccentSpan", "MotionSuggestionInput", "ProjectChooser", "ProjectJobs", "ProjectShaderOpen", "SceneObjectNames", "SceneLook", "ShaderMaterials", "TimelineData", "VideoPose", "VmcCapture", "VrmConstraints", "WindowPlacement", "WindowsInstaller", "Workspace", "WorkspaceEditing", "WorkspaceInput", "WorkspaceLanguage", "WorkspacePreferences"}
HOOK = b'#!/bin/sh\nexec python Tools/verify_formal.py --staged\n'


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


def staged():
    with tempfile.TemporaryDirectory(prefix="ava-staged-") as directory:
        tree = Path(directory).resolve()
        git("checkout-index", "--all", "--prefix=" + tree.as_posix() + "/")
        subprocess.run([sys.executable, tree / "Tools/verify_formal.py"], cwd=tree, check=True)


def model_check(config, run_dir, observations):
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
    lines = result.stdout.splitlines()
    for line in lines:
        if line.startswith('<<"'):
            row = line.rstrip()
            if not row.endswith(">>"):
                raise ValueError(f"Invalid observation for {name}: {row}")
            observations.write(json.dumps(json.loads("[" + row[2:-2] + "]")) + "\n")
            emitted += 1
        elif line.startswith("Model checking completed. No error has been found."):
            completed = True
        elif match := re.search(r"(\d+) distinct states found, 0 states left on queue", line):
            count = int(match[1])
    if result.returncode or not completed or not count:
        for line in lines:
            if not line.startswith('<<"'):
                print(line, file=sys.stderr)
        raise ValueError(f"TLC failed for {name} (exit {result.returncode})")
    if name in {"ProjectArchive", "ShaderManifest", "ShaderRestore", "TimelineData"} and emitted != count:
        raise ValueError(f"{name}: emitted {emitted} test inputs for {count} states")
    print(f"{name}: {count} distinct states", flush=True)
    return count


def replay(cases, run_dir):
    harness = ROOT / "Tests/FormalHarness"
    project = harness / "FormalHarness.csproj"
    env = dict(os.environ, DOTNET_CLI_TELEMETRY_OPTOUT="1", DOTNET_NOLOGO="1",
               DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE="true")
    artifacts = run_dir / "dotnet"
    subprocess.run(["dotnet", "restore", project, "--configfile", harness / "NuGet.Config",
                    f"-p:ArtifactsPath={artifacts}"], cwd=harness, env=env, check=True)
    subprocess.run(["dotnet", "build", project, "--no-restore", "--artifacts-path", artifacts,
                    "--configuration", "Release", "--verbosity", "quiet"], cwd=harness, env=env, check=True)
    subprocess.run(["dotnet", artifacts / "bin/FormalHarness/release/FormalHarness.dll", cases],
                   cwd=harness, env=env, check=True)


def check_jar():
    if hashlib.sha256(JAR.read_bytes()).hexdigest() != DIGEST:
        raise ValueError(f"TLC jar checksum mismatch: {JAR}")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    mode = parser.add_mutually_exclusive_group()
    mode.add_argument("--install-hook", action="store_true", help="install a local Git pre-commit check")
    mode.add_argument("--staged", action="store_true", help="verify only the contents of the Git index")
    mode.add_argument("--player", type=Path, help="also run the built Windows Player's integration checks")
    parser.add_argument("--desktop", type=Path, help="also exercise the packaged WPF application")
    args = parser.parse_args()
    if args.install_hook:
        install_hook()
        return
    if args.staged:
        staged()
        return
    check_jar()
    configs = sorted(SUITE.glob("*.cfg"))
    missing = MODELS - {cfg.stem for cfg in configs}
    if missing:
        raise ValueError(f"Missing TLC configurations: {sorted(missing)}")
    with tempfile.TemporaryDirectory(prefix="ava-formal-") as directory:
        run_dir = Path(directory).resolve()
        (run_dir / "tmp").mkdir()
        for source in [*SUITE.glob("*.tla"), *configs]:
            shutil.copyfile(source, run_dir / source.name)
        cases = run_dir / "cases.jsonl"
        shader_cases = run_dir / "shader-restore.jsonl"
        with cases.open("w", encoding="utf-8") as rows, shader_cases.open("w", encoding="utf-8") as shader_rows:
            counts = [model_check(config, run_dir, shader_rows if config.stem == "ShaderRestore" else rows)
                      for config in configs]
        replay(cases, run_dir)
        if args.player or args.desktop:
            from verify_local import GROUPS, run_suite
            names = (GROUPS["player"] if args.player else []) + (GROUPS["desktop"] if args.desktop else [])
            run_suite(names, run_dir, args.player and args.player.resolve(), args.desktop and args.desktop.resolve(),
                      shader_cases)
    print(f"PASS: {len(configs)} TLC models, {sum(counts)} distinct states across models")


if __name__ == "__main__":
    try:
        main()
    except (OSError, ValueError, subprocess.SubprocessError) as error:
        sys.exit(str(error))
