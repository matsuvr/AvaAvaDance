"""Package the Windows x64 release build from BuildApp.Windows as MSIX."""
import argparse
import hashlib
import os
from pathlib import Path
import re
import shutil
import subprocess
import tempfile
from urllib.request import urlopen
from xml.dom import minidom


ROOT = Path(__file__).resolve().parents[1]
MANIFEST = ROOT / "Native/Desktop/Windows/AppxManifest.xml"
PRODUCT_CHECK = MANIFEST.with_name("check-product-build.ps1")
LOGOS = ("msix-44.png", "msix-50.png", "msix-150.png")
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


def find_sdk_bin():
    kits = Path(os.environ["ProgramFiles(x86)"]) / "Windows Kits/10/bin"
    sdk_bins = [tool.parent for tool in kits.glob("10.*/x64/makeappx.exe")]
    return max(sdk_bins, key=lambda path: tuple(map(int, path.parent.name.split("."))), default=None)


def package_mapping(files, work, version, publisher, store=False):
    manifest = work / MANIFEST.name
    with minidom.parse(str(MANIFEST)) as document:
        identity = document.getElementsByTagName("Identity")[0]
        identity.setAttribute("Version", version)
        if store:
            identity.setAttribute("Name", "44601F0F.AvaAvaDance")
            identity.setAttribute("Publisher", "CN=57AB3783-13AE-4025-9030-41DDC87884CE")
            document.getElementsByTagName("PublisherDisplayName")[0].firstChild.data = "松xR"
        elif publisher:
            identity.setAttribute("Publisher", publisher)
        manifest.write_bytes(document.toxml(encoding="utf-8"))
    files[Path(manifest.name)] = manifest
    for logo in LOGOS:
        files[Path("Assets") / logo] = ROOT / "Icons/png" / logo
    mapping = work / "PackageMapping.txt"
    lines = ["[Files]", *(f'"{source}" "{relative}"' for relative, source in files.items())]
    mapping.write_text("\n".join(lines) + "\n", encoding="utf-16")
    return mapping


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--app-dir", type=Path, default=ROOT / "Builds/Windows")
    parser.add_argument("--output-dir", type=Path, default=ROOT / "Builds/Release")
    parser.add_argument("--sdk-bin", type=Path, help="Windows SDK x64 tools directory")
    parser.add_argument("--version", help="Defaults to Unity's bundleVersion")
    parser.add_argument("--store", action="store_true", help="Build an unsigned MSIX with the Microsoft Store identity")
    parser.add_argument("--publisher", help="Signing certificate subject (defaults to CN=matsuvr)")
    parser.add_argument("--sign-thumbprint", help="Code-signing certificate thumbprint in CurrentUser\\My")
    parser.add_argument("--timestamp-url", help="RFC 3161 timestamp server for SignTool")
    args = parser.parse_args()
    if os.name != "nt":
        parser.error("Run this command on Windows.")
    if args.store and any(value is not None for value in (args.publisher, args.sign_thumbprint, args.timestamp_url)):
        parser.error("--store cannot be combined with --publisher, --sign-thumbprint or --timestamp-url.")
    settings = (ROOT / "ProjectSettings/ProjectSettings.asset").read_text(encoding="utf-8")
    configured_version = re.search(r"^  bundleVersion: (.+)$", settings, re.MULTILINE)
    version = args.version or (configured_version[1].strip() if configured_version else "")
    if not re.fullmatch(r"[0-9]{1,5}(?:\.[0-9]{1,5}){1,3}", version) or any(
            int(part) > 65535 for part in version.split(".")):
        parser.error("Use a version with two to four numeric components in the range 0–65535.")
    if args.sign_thumbprint and not re.fullmatch(r"[0-9a-fA-F]{40}", args.sign_thumbprint):
        parser.error("Use a 40-digit hexadecimal certificate thumbprint.")
    if args.timestamp_url and not args.sign_thumbprint:
        parser.error("--timestamp-url requires --sign-thumbprint.")
    sdk_bin = args.sdk_bin.resolve() if args.sdk_bin else find_sdk_bin()
    if sdk_bin is None or not (sdk_bin / "makeappx.exe").is_file():
        parser.error("Install Windows SDK or set --sdk-bin to its x64 tools directory.")
    if args.sign_thumbprint and not (sdk_bin / "signtool.exe").is_file():
        parser.error("SignTool.exe is missing from the Windows SDK tools directory.")
    parts = [str(int(part)) for part in version.split(".")]
    package_version = ".".join(parts + ["0"] * (4 - len(parts)))
    output = args.output_dir.resolve()
    output.mkdir(parents=True, exist_ok=True)
    suffix = "-Store" if args.store else "" if args.sign_thumbprint else "-Unsigned"
    setup = output / f"AvaAvaDance-{'.'.join(parts)}-Windows-x64{suffix}.msix"
    temp_root = ROOT / "LocalVerification"
    temp_root.mkdir(exist_ok=True)
    with tempfile.TemporaryDirectory(prefix="msix-", dir=temp_root) as folder:
        work = Path(folder)
        package = work / setup.name
        files = payload_files(args.app_dir.resolve(), work)
        mapping = package_mapping(files, work, package_version, args.publisher, args.store)
        packed = subprocess.run([sdk_bin / "makeappx.exe", "pack", "/f", mapping, "/p", package],
                                stdout=subprocess.PIPE, stderr=subprocess.STDOUT, text=True, errors="replace")
        if packed.returncode:
            raise ValueError(packed.stdout.strip())
        if args.sign_thumbprint:
            sign = [sdk_bin / "signtool.exe", "sign", "/fd", "SHA256", "/sha1", args.sign_thumbprint]
            if args.timestamp_url:
                sign.extend(["/tr", args.timestamp_url, "/td", "SHA256"])
            subprocess.run([*sign, package], check=True)
        digest = sha256(package)
        if work.stat().st_dev == output.stat().st_dev:
            os.replace(package, setup)
        else:
            with tempfile.TemporaryDirectory(prefix="msix-", dir=output) as stage:
                staged = shutil.copyfile(package, Path(stage) / setup.name)
                os.replace(staged, setup)
    print(setup)
    print(f"SHA-256 {digest}", flush=True)


if __name__ == "__main__":
    try:
        main()
    except (OSError, ValueError, subprocess.CalledProcessError) as error:
        raise SystemExit(str(error)) from None
