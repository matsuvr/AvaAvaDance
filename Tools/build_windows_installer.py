"""Package the release build from BuildApp.Windows with NSIS 3."""
import argparse
import hashlib
import os
from pathlib import Path
import re
import shutil
import subprocess
import tempfile
from urllib.request import urlopen


ROOT = Path(__file__).resolve().parents[1]
SCRIPT = ROOT / "Native/Desktop/Windows/Installer.nsi"
PRODUCT_CHECK = SCRIPT.with_name("check-product-build.ps1")
ROOT_FILES = ("AvaAvaDance.exe", "UnityPlayer.dll", "UnityCrashHandler64.exe", "LICENSE",
              "DirectWriteForwarder.dll", "System.Printing.dll", "ijwhost.dll", "vcruntime140_cor3.dll")
APP_DIRS = ("AvaAvaDance_Data", "MonoBleedingEdge", "Extensions", "ShaderPackages", "ThirdPartyNotices",
            "runtimes", "models", "licenses")
MOTION_SUGGESTION_DLLS = (
    "llama.dll", "ggml.dll", "ggml-base.dll", "libomp.dll",
    *(f"ggml-cpu-{name}.dll" for name in ("alderlake", "cannonlake", "cascadelake", "cooperlake", "haswell",
      "icelake", "ivybridge", "piledriver", "sandybridge", "sapphirerapids", "skylakex", "sse42", "x64", "zen4")),
)
MOTION_SUGGESTION_MODELS = ("ardy-text-v4-Q8_0.gguf", "condition-head-v4.onnx", "kimodo-denoiser.onnx")
MOTION_SUGGESTION_LICENSES = (
    "THIRD_PARTY_NOTICES.txt", "LICENSE-Apache-2.0.txt", "LICENSE-NVIDIA-Open-Model.txt", "LICENSE-llama.cpp.txt",
    "LICENSE-LLVM-OpenMP.txt", "LICENSE-ONNX-Runtime.txt", "ONNX-Runtime-ThirdPartyNotices.txt",
)
REQUIRED_FILES = (
    "AvaAvaDance_Data/globalgamemanagers", "AvaAvaDance_Data/Managed/AvaAvaDance.Runtime.dll",
    "AvaAvaDance_Data/Plugins/x86_64/AvaWindows.dll", "AvaAvaDance_Data/Plugins/x86_64/AvaRenderBridge.dll",
    *(f"AvaAvaDance_Data/Plugins/x86_64/{name}" for name in ("onnxruntime.dll", "onnxruntime_providers_shared.dll", "DirectML.dll")),
    "MonoBleedingEdge/EmbedRuntime/mono-2.0-bdwgc.dll",
    "ShaderPackages/vrm/shaders.avadshader",
    "ThirdPartyNotices/dotnet-runtime-LICENSE.txt", "ThirdPartyNotices/dotnet-runtime-ThirdPartyNotices.txt",
    "ThirdPartyNotices/WPF-LICENSE.txt",
    "ThirdPartyNotices/Unity-PostProcessing.txt", "ThirdPartyNotices/Unity-Companion-License.txt",
    *(f"runtimes/win-x64/native/{name}" for name in MOTION_SUGGESTION_DLLS + ("LICENSE-llama.cpp", "LICENSE-LLVM-OpenMP")),
    *(f"models/motion_suggestion/{name}" for name in MOTION_SUGGESTION_MODELS),
    *(f"licenses/{name}" for name in MOTION_SUGGESTION_LICENSES),
)

ORIGINAL_PLAYER = "c2871ee449bef29e658380bf47f1a23839abde7d1e4dcb9bc1ada7a93ae08da6"
PATCHED_PLAYER = "65eed96432dd0009dbc1dc3b7b664fd295df071b36b90907dc5bc8ecf9bb3ccc"
PATCH_URL = ("https://security-patches.unity.com/bc0977e0-21a9-4f6e-9414-4f44b242110a/winplayers/"
             "695685fa84a511c66c16f035123dd524b34876ef/UnityPlayerP.dll")


def sha256(path):
    digest = hashlib.sha256()
    with path.open("rb") as file:
        for chunk in iter(lambda: file.read(1024 * 1024), b""):
            digest.update(chunk)
    return digest.hexdigest()


def player_for_release(path, work):
    digest = sha256(path)
    if digest == PATCHED_PLAYER:
        return path
    if digest != ORIGINAL_PLAYER:
        raise ValueError("Unrecognized UnityPlayer.dll. Use BuildApp.Windows with the pinned Unity version.")
    patched = work / path.name
    with urlopen(PATCH_URL, timeout=60) as response, patched.open("wb") as file:
        shutil.copyfileobj(response, file)
    if sha256(patched) != PATCHED_PLAYER:
        raise ValueError("The patched UnityPlayer.dll did not match the expected SHA-256.")
    return patched


def payload_files(app, work):
    if not (app / ".ava-desktop-build").is_file():
        raise ValueError(f"Expected a Windows desktop build from BuildApp.Windows at {app}")
    subprocess.run(["powershell.exe", "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass",
                    "-File", PRODUCT_CHECK, "-PayloadDirectory", app], check=True)
    for relative in (*ROOT_FILES, *REQUIRED_FILES):
        if not (app / relative).is_file():
            raise ValueError(f"Missing build file: {relative}")
    for relative in APP_DIRS:
        if not (app / relative).is_dir():
            raise ValueError(f"Missing build directory: {relative}")
    files = {Path(name): app / name for name in ROOT_FILES}
    for name in APP_DIRS:
        for folder, dirs, names in os.walk(app / name):
            for entry in [Path(folder), *(Path(folder) / item for item in (*dirs, *names))]:
                if entry.lstat().st_file_attributes & 0x400:
                    raise ValueError(f"Unexpected link in the build: {entry}")
            dirs[:] = sorted(item for item in dirs if not item.endswith("_DoNotShip"))
            if Path(folder) == app / "ShaderPackages":
                dirs[:] = [item for item in dirs if item == "vrm"]
            for item in sorted(names):
                path = Path(folder) / item
                if not item.startswith(".") and path.suffix.lower() not in {".log", ".pdb", ".mdb"}:
                    files[path.relative_to(app)] = path
    for path in files.values():
        if path.lstat().st_file_attributes & 0x400:
            raise ValueError(f"Unexpected link in the build: {path}")
    files[Path("UnityPlayer.dll")] = player_for_release(app / "UnityPlayer.dll", work)
    return files


def payload_include(files, path):
    directories = sorted({parent for relative in files for parent in relative.parents},
                         key=lambda folder: (len(folder.parts), str(folder)))

    def destination(relative):
        return "${root}" + ("\\" + str(relative).replace("$", "$$") if relative.parts else "")

    extract = ["!macro ExtractPayload root failed"]
    check = ["!macro CheckPayloadDirs root failed"]
    delete = ["!macro DeletePayload root"]
    for folder in directories:
        extract.extend((f'  SetOutPath "{destination(folder)}"', "  IfErrors ${failed}"))
        if folder.parts:
            check.append(f'  !insertmacro CheckDirectory "{destination(folder)}" ${{failed}}')
        for relative, source in files.items():
            if relative.parent == folder:
                extract.extend((f'  File "{source}"', "  IfErrors ${failed}"))
                delete.append(f'  Delete "{destination(relative)}"')
    delete.extend(f'  RMDir "{destination(folder)}"' for folder in reversed(directories) if folder.parts)
    content = "\n!macroend\n\n".join(("\n".join(extract), "\n".join(check), "\n".join(delete)))
    path.write_text(content + "\n!macroend\n", encoding="utf-8-sig")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--app-dir", type=Path, default=ROOT / "Builds/Windows")
    parser.add_argument("--output-dir", type=Path, default=ROOT / "Builds/Release")
    parser.add_argument("--makensis", default=shutil.which("makensis") or str(
        Path(os.environ.get("ProgramFiles(x86)", "C:/Program Files (x86)")) / "NSIS/makensis.exe"))
    parser.add_argument("--version", help="Defaults to Unity's bundleVersion")
    args = parser.parse_args()
    if os.name != "nt":
        parser.error("Run this command on Windows.")
    settings = (ROOT / "ProjectSettings/ProjectSettings.asset").read_text(encoding="utf-8")
    configured_version = re.search(r"^  bundleVersion: (.+)$", settings, re.MULTILINE)
    version = args.version or (configured_version[1].strip() if configured_version else "")
    if not re.fullmatch(r"[0-9]{1,5}(?:\.[0-9]{1,5}){1,3}", version) or any(
            int(part) > 65535 for part in version.split(".")):
        parser.error("Use a version with two to four numeric components in the range 0–65535.")
    file_version = ".".join((version.split(".") + ["0"] * 4)[:4])
    output = args.output_dir.resolve()
    output.mkdir(parents=True, exist_ok=True)
    setup = output / f"AvaAvaDance-{version}-Windows-x64-Setup.exe"
    with tempfile.TemporaryDirectory(prefix="nsis-", dir=output) as folder:
        work = Path(folder)
        include = work / "Payload.nsh"
        compiled = work / setup.name
        payload_include(payload_files(args.app_dir.resolve(), work), include)
        subprocess.run([args.makensis, "/WX", "/V2", "/INPUTCHARSET", "UTF8",
                        f"/DPAYLOAD_INCLUDE={include}", f"/DSETUP_FILE={compiled}",
                        f"/DPRODUCT_VERSION={version}", f"/DFILE_VERSION={file_version}", SCRIPT], check=True)
        os.replace(compiled, setup)
    print(setup)
    print(f"SHA-256 {sha256(setup)}", flush=True)


if __name__ == "__main__":
    try:
        main()
    except (OSError, ValueError, subprocess.CalledProcessError) as error:
        raise SystemExit(str(error)) from None
