"""Check changed TLA+ models and replay their observations against AvaAvaDance."""
import argparse
import hashlib
import io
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
          "AccessoryBinding", "Backdrop", "LyricPlacement", "CompositionRetiming", "DesktopInputQueue", "EffectImport", "FootPlant", "McpDiscovery", "McpDispatch", "MotionAccentSpan", "MotionSuggestionInput", "ProjectChooser", "ProjectJobs", "ProjectShaderOpen", "SceneObjectNames", "SceneLook", "ShaderMaterials", "MaterialVariants", "VpmInstall", "TimelineData", "VideoPose", "VmcCapture", "VrmConstraints", "WindowPlacement", "WindowsInstaller", "Workspace", "WorkspaceEditing", "WorkspaceInput", "WorkspaceLanguage", "WorkspacePreferences"}
HOOK = b'#!/bin/sh\nexec python Tools/verify_formal.py --staged\n'
REQUIRED_OBSERVATIONS = {
    "Playback": {"play", "transport"},
    "EffectImport": {"effectPath"},
    "MotionSuggestionInput": {"promptUsage"},
    "TimelineData": {"retime", "ripple", "bake", "audio", "videoFrame", "output", "movieBackdrop", "movieThumbnail", "pasteFeedback"},
    "EvaluationOrder": {"hooks"}, "PackageAssembly": {"package"}, "ProjectArchive": {"archive"},
    "ShaderManifest": {"shaderManifest"}, "ShaderRestore": {"shaderRestore"},
    "WindowPlacement": {"window", "layout"},
    "DesktopDelivery": {"desktop"}, "DesktopCapture": {"desktopCapture"},
    "DesktopWindows": {"desktopWindow"}, "DesktopContextMenu": {"desktopMenu"},
    "FootPlant": {"footContact"}, "WorkspaceLanguage": {"workspaceLanguage"},
}
REPLAY_MODELS = set(REQUIRED_OBSERVATIONS) - {"ShaderRestore"}
VERIFIER_CHECKS = {"Playback", "ProjectShaderOpen", "ExtensionQueue"}
MODEL_SOURCES = {
    "Playback": {"PlaybackRange", "TimelineBookmarks"},
    "TimelineData": {"KeyRetiming", "PhysicsBakeRange", "MediaPlacement", "OutputPreset", "MovieOutputView", "PasteFeedback"},
    "EvaluationOrder": {"ExtensionEvaluation", "Evaluation"},
    "PackageAssembly": {"LegacyUnityAsset", "UnityPackageReader", "PackageAvatar", "UnityMaterialData", "ModelFileId"},
    "ProjectArchive": {"AvaGlb", "ProjectResources", "ProjectFiles"},
    "ProjectJobs": {"ProjectFiles", "MovieOutput", "PhysicsBaking", "WorkspaceSmoke"},
    "ProjectShaderOpen": {"ProjectFiles", "ShaderLibrary", "MaterialLook"},
    "ProjectChooser": {"ProjectFiles", "McpActions"},
    "ExtensionQueue": {"ExtensionHost", "ExtensionMotion", "McpActions"},
    "Workspace": {"ProjectFiles", "ExtensionMotion", "McpActions", "PhysicsBaking"},
    "ShaderManifest": {"ShaderPackManifest"},
    "ShaderRestore": {"ShaderLibrary", "OfficialShaderStore"},
    "EffectImport": {"BoundedFile", "EffectController"},
    "MotionSuggestionInput": {"MotionSuggestionProtocol", "MotionSuggestion"},
    "MotionCleanup": {"MotionCleanupDialog", "MotionCleanupFilter"},
    "MotionAccentSpan": {"MotionCleanup", "MotionCleanupFilter"},
    "FootPlant": {"FootContact"},
    "WorkspaceLanguage": {"WorkspaceLanguages"},
    "WorkspaceEditing": {"RigHandles", "BoneMotion", "DraftEditing", "PoseIk", "MenuEditing", "SceneContextMenu", "AnimationContext"},
    "DesktopInputQueue": {"EngineBridge"},
    "McpDiscovery": {"DesktopPaths", "McpBridge", "McpEndpoint", "ava_mcp"},
    "WindowPlacement": {"DesktopPaths", "WindowState", "PanelPlacement"},
    "WindowsInstaller": {"AppxManifest", "build_windows_installer"},
    "DesktopCapture": {"DesktopDelivery"},
    "DesktopWindows": {"DesktopDelivery"},
    "DesktopContextMenu": {"DesktopDelivery"},
}


def workspace():
    parent = ROOT / "LocalVerification"
    parent.mkdir(exist_ok=True)
    return tempfile.TemporaryDirectory(prefix="verify-", dir=parent)


def git(*args):
    return subprocess.check_output(["git", *args], cwd=ROOT, encoding="utf-8").strip()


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


def changed_paths(staged):
    roots = ["Formal", "Tests/FormalHarness", "Tools/TLA", "Tools/verify_formal.py",
               "Tools/build_windows_installer.py", "Tools/mcp_python/ava_mcp.py",
               "Assets/AvaAvaDance", "Native/Desktop/Windows"]
    names = git("-c", "core.safecrlf=false", "diff", "--cached" if staged else "HEAD",
                "--no-renames", "--name-only", "-z", "--", *roots)
    if not staged:
        names += git("ls-files", "--others", "--exclude-standard", "-z", "--", *roots)
    return {Path(name) for name in names.split("\0") if name}


def imports(source):
    text = source.read_text(encoding="utf-8")
    extended = re.findall(r"\bEXTENDS\s+(\w+(?:\s*,\s*\w+)*)", text)
    return set(re.findall(r"\w+", " ".join(extended))) | set(re.findall(r"\bINSTANCE\s+(\w+)", text))


def affected_models(paths, tree):
    suite = tree / "Formal"
    models = set()
    modules = set()
    unmapped = []
    for path in sorted(paths):
        if path.parts[0] == "Tools" and path.stem not in {"ava_mcp", "build_windows_installer"}:
            models.update(VERIFIER_CHECKS)
        elif Path("Tests/FormalHarness") in path.parents:
            models.update({"EvaluationProbe": {"EvaluationOrder"}, "PackageProbe": {"PackageAssembly"},
                           "FileFormatProbe": {"ProjectArchive", "ShaderManifest"}}.get(path.stem, REPLAY_MODELS))
        elif path.parent == Path("Formal") and path.suffix in {".cfg", ".tla"}:
            if path.suffix == ".tla":
                modules.add(path.stem)
            if path.stem in MODELS:
                models.add(path.stem)
        elif path.suffix in {".cs", ".py", ".xml"}:
            matched = {name for name, sources in MODEL_SOURCES.items() if path.stem in sources}
            if path.stem in MODELS:
                matched.add(path.stem)
            if not matched and path.suffix == ".cs":
                unmapped.append(path.name)
            models.update(matched)
    if unmapped:
        more = f" (+{len(unmapped) - 3})" if len(unmapped) > 3 else ""
        print(f"No automatic model for {', '.join(unmapped[:3])}{more}. See Docs/formal-verification.md.")
    if modules:
        sources = {p.stem: imports(p) for p in suite.glob("*.tla")}
        while dependents := {name for name, used in sources.items() if used & modules} - modules:
            modules.update(dependents)
        models.update(modules & MODELS)
    return models


def select_models(all_models, names=None):
    if all_models:
        return MODELS
    return set(names) if names else affected_models(changed_paths(False), ROOT)


def check_registry(suite):
    configured = {p.stem for p in suite.glob("*.cfg")}
    modules = {p.stem for p in suite.glob("*.tla")}
    missing = MODELS - (configured & modules)
    if missing:
        raise ValueError(f"Missing TLC model or configuration: {sorted(missing)}")
    if configured - MODELS:
        raise ValueError(f"Register new TLC models in MODELS: {sorted(configured - MODELS)}")


def checkout_staged(tree, *paths):
    files = subprocess.check_output(["git", "ls-files", "-z", "--", *paths], cwd=ROOT)
    subprocess.run(["git", "checkout-index", "--prefix=" + tree.as_posix() + "/", "-z", "--stdin"],
                   cwd=ROOT, input=files, check=True)


def staged(verbose):
    paths = changed_paths(True)
    if not paths:
        if verbose:
            print("No staged formal model or verifier changes.")
        return
    with workspace() as directory:
        tree = Path(directory).resolve()
        checkout_staged(tree, "Formal", "Tools/TLA", "Tools/verify_formal.py")
        check_registry(tree / "Formal")
        models = affected_models(paths, tree)
        if not models:
            return
        if models & REPLAY_MODELS:
            checkout_staged(tree, "Tests/FormalHarness", "Assets/AvaAvaDance/**/*.cs", "Tools/restore_inputs.py")
            inputs = runpy.run_path(str(tree / "Tools/restore_inputs.py"))
            plugin = Path("Assets/Plugins/AssetsTools.NET.dll")
            digest = next(checksum for *_, members in inputs["MANAGED_LIBRARIES"]
                          for member, checksum in members if Path(member).name == plugin.name)
            if not inputs["matches"](ROOT / plugin, digest):
                raise ValueError(f"Run python Tools/restore_inputs.py to restore {plugin}.")
            (tree / plugin).parent.mkdir(parents=True, exist_ok=True)
            shutil.copyfile(ROOT / plugin, tree / plugin)
        command = [sys.executable, tree / "Tools/verify_formal.py"]
        if verbose:
            command.append("--verbose")
        command.extend(["--models", *sorted(models)])
        subprocess.run(command, cwd=tree, check=True)


def print_diagnostic(detail, verbose):
    if not verbose and len(detail) > 3000:
        detail = detail[:1500] + "\n... (--verbose for full output) ...\n" + detail[-1500:]
    print(detail.rstrip(), file=sys.stderr)


def model_check(config, run_dir, observations, verbose):
    name = config.stem
    settings = re.sub(r'\\\*[^\n]*|\(\*.*?\*\)|"(?:\\.|[^"\\])*"', " ", config.read_text(encoding="utf-8"), flags=re.S)
    temporal = re.search(r"\bPROPERT(?:Y|IES)\s+\w", settings)
    if not temporal and not re.search(r"\bINVARIANTS?\s+\w", settings):
        raise ValueError(f"{name}: no invariant or temporal property configured")
    if temporal and re.search(r"\bSYMMETRY\b", settings):
        raise ValueError(f"{name}: temporal properties cannot be checked reliably with symmetry reduction")
    command = ["java", "-Xmx512m", "-XX:+UseParallelGC", "-Dfile.encoding=UTF-8",
               f"-Duser.home={run_dir}", f"-Djava.io.tmpdir={run_dir / 'tmp'}",
               "-cp", JAR, "tlc2.TLC", "-workers", "1", "-fp", "0", "-seed", "1",
               "-coverage", "0", "-metadir", f"states-{name}", "-config", config.name, name]
    result = subprocess.run(command, cwd=run_dir, stdout=subprocess.PIPE, stderr=subprocess.STDOUT,
                            encoding="utf-8", errors="replace")
    count = None
    completed = False
    emitted = 0
    kinds = set()
    actions = {}
    lines = result.stdout.splitlines()
    for line in lines:
        if line.startswith('<<"'):
            row = line.rstrip()
            if not row.endswith(">>"):
                raise ValueError(f"Invalid observation for {name}: {row}")
            values = json.loads("[" + row[2:-2] + "]")
            kinds.add(values[0])
            if observations is not None:
                observations.write(json.dumps(values) + "\n")
            emitted += 1
        elif line.startswith("Model checking completed. No error has been found."):
            completed = True
        elif match := re.fullmatch(r"\d+ states generated, (\d+) distinct states found, (\d+) states left on queue\.", line):
            count = int(match[1]) if match[2] == "0" else None
        elif match := re.fullmatch(r"<(.+)>: \d+:(\d+)", line):
            actions[match[1]] = int(match[2])
    if result.returncode or not completed or not count:
        diagnostic = "\n".join(line for line in lines if not line.startswith('<<"'))
        if not verbose and "Error:" in diagnostic:
            diagnostic = diagnostic[diagnostic.index("Error:"):]
        print_diagnostic(diagnostic, verbose)
        raise ValueError(f"TLC failed for {name} (exit {result.returncode})")
    for index, line in enumerate(lines):
        if line.startswith(("Warning:", "Error:")):
            raise ValueError(f"{name}: " + "\n".join(lines[index:index + 3]))
    if not actions:
        raise ValueError(f"{name}: missing TLC action coverage")
    unreachable = [action for action, generated in actions.items() if generated == 0]
    if unreachable:
        raise ValueError(f"{name}: no transitions generated for {', '.join(unreachable)}")
    if name in {"PackageAssembly", "ProjectArchive", "ShaderManifest", "ShaderRestore", "TimelineData",
                "DesktopWindows", "DesktopContextMenu"} and emitted != count:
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
    build = ["dotnet", "build", project, "--artifacts-path", artifacts,
             f"-p:RestoreConfigFile={harness / 'NuGet.Config'}", "--configuration", "Release", "--verbosity", "quiet"]
    run = ["dotnet", artifacts / "bin/FormalHarness/release/FormalHarness.dll"]
    for command, data in [(build, None), (run, cases)]:
        result = subprocess.run(command, cwd=harness, env=env, input=data,
                                stdout=None if verbose else subprocess.PIPE,
                                stderr=subprocess.STDOUT, text=True, errors="replace")
        if result.returncode:
            if result.stdout:
                print_diagnostic(result.stdout, verbose)
            result.check_returncode()


def check_jar():
    if hashlib.sha256(JAR.read_bytes()).hexdigest() != DIGEST:
        raise ValueError(f"TLC jar checksum mismatch: {JAR}")


def verify(models, verbose=False, shader_cases=None):
    check_registry(SUITE)
    selected = set(models)
    if shader_cases is not None:
        selected.add("ShaderRestore")
    if not selected:
        print("SKIP: no related models. Use --models to select a contract.")
        return
    check_jar()
    rows = io.StringIO()
    shader_rows = io.StringIO() if shader_cases is not None else None
    with workspace() as directory:
        run_dir = Path(directory).resolve()
        (run_dir / "tmp").mkdir()
        for source in SUITE.glob("*.tla"):
            shutil.copyfile(source, run_dir / source.name)
        for name in sorted(selected):
            config = run_dir / (name + ".cfg")
            shutil.copyfile(SUITE / config.name, config)
            model_check(config, run_dir, shader_rows if name == "ShaderRestore" else rows, verbose)
        if rows.tell():
            replay(rows.getvalue(), run_dir, verbose)
        if shader_cases is not None:
            shader_cases.write_text(shader_rows.getvalue(), encoding="utf-8")
    label = ", ".join(sorted(selected)) if len(selected) <= 6 else f"{len(selected)} models"
    print(f"PASS formal ({label}, .NET replay: {len(selected & REPLAY_MODELS)})")
    if "ShaderRestore" in selected and shader_cases is None:
        print("ShaderRestore: inputs only. Use file-io for the Player check.")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--verbose", action="store_true", help="show model counts, replay output and full diagnostics")
    mode = parser.add_mutually_exclusive_group()
    mode.add_argument("--install-hook", action="store_true", help="install a local Git pre-commit check")
    mode.add_argument("--staged", action="store_true", help="verify only the contents of the Git index")
    mode.add_argument("--changed", action="store_true", help="check models related to changes since HEAD (default)")
    mode.add_argument("--all", action="store_true", help="explicitly check every registered model")
    parser.add_argument("--player", type=Path, help="also run the built Windows Player's integration checks")
    mode.add_argument("--models", nargs="+", metavar="NAME", choices=sorted(MODELS), help="check only the named TLC models")
    parser.add_argument("--desktop", type=Path, help="also exercise the packaged WPF application")
    args = parser.parse_args()
    if (args.desktop or args.player) and (args.staged or args.install_hook):
        parser.error("Windows integration cannot be combined with hook options")
    if args.install_hook:
        install_hook()
        return
    if args.staged:
        staged(args.verbose)
        return
    models = select_models(args.all, args.models)
    if not args.player and not args.desktop:
        verify(models, args.verbose)
        return
    from verify_local import GROUPS, run_suite
    names = (GROUPS["player"] if args.player else []) + (GROUPS["desktop"] if args.desktop else [])
    with workspace() as directory:
        run_suite(names, Path(directory), args.player and args.player.resolve(), args.desktop and args.desktop.resolve(),
                  formal_models=models, verbose=args.verbose)


if __name__ == "__main__":
    try:
        main()
    except (OSError, ValueError, subprocess.SubprocessError) as error:
        sys.exit(str(error))
