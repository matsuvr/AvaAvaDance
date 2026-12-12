"""Compare the Windows import with an independently imported author prefab in Unity 2022.3."""
import argparse
import gzip
from contextlib import contextmanager
from pathlib import Path
import shutil
import subprocess
import tarfile
import tempfile
import time

import numpy as np
from PIL import Image

ROOT = Path(__file__).resolve().parents[1]
TYPES = {".fbx", ".prefab", ".mat", ".png", ".jpg", ".jpeg", ".exr", ".tga", ".asset", ".shader", ".hlsl", ".cginc", ".inc"}


def unpack(package, project, roots):
    with tempfile.TemporaryFile() as unpacked:
        with gzip.open(package) as source:
            while block := source.read(1024 * 1024):
                if unpacked.tell() + len(block) > 1024**3:
                    raise ValueError("Package exceeds 1 GiB")
                unpacked.write(block)
        unpacked.seek(0)
        with tarfile.open(fileobj=unpacked, mode="r:") as archive:
            for member in archive.getmembers():
                if not member.name.endswith("/pathname"):
                    continue
                path = archive.extractfile(member).read().decode("utf-8-sig")
                if not path.startswith("Assets/") or not any(path.startswith(root) for root in roots):
                    continue
                target = (project / path).resolve()
                if not target.is_relative_to(project / "Assets") or target.suffix.lower() not in TYPES:
                    continue
                target.parent.mkdir(parents=True, exist_ok=True)
                group = member.name.rsplit("/", 1)[0]
                for name, dest in (("asset", target), ("asset.meta", Path(str(target) + ".meta"))):
                    with archive.extractfile(group + "/" + name) as src, dest.open("wb") as out:
                        shutil.copyfileobj(src, out)


def compare(reference, player):
    def rgb(path):
        with Image.open(path) as picture:
            return np.asarray(picture.convert("RGB"), dtype=np.int16)

    a, b = rgb(reference), rgb(player)
    masks = [np.any(img != img[0, 0], axis=2) for img in (a,b)]
    for img, mask in zip((a,b), masks):
        if mask.mean() < .05 or ((img[mask] == [255,0,255]).all(axis=1)).mean() > .1:
            raise ValueError("Empty or invalid-shader avatar render")
    union = masks[0] | masks[1]
    return abs(a-b)[union].mean(), (masks[0] & masks[1]).sum()/union.sum()


@contextmanager
def temporary_workspace():
    work = tempfile.TemporaryDirectory(prefix="ava-shader-parity-")
    try:
        yield Path(work.name)
    finally:
        deadline = time.monotonic() + 60
        while True:
            try:
                work.cleanup()
                break
            except PermissionError:
                if time.monotonic() >= deadline:
                    raise
                time.sleep(.25)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    for name in ("desktop", "model", "reference-package"):
        parser.add_argument("--"+name, required=True, type=Path)
    parser.add_argument("--shader", type=Path, help="Separate shader package, when required by the avatar")
    parser.add_argument("--prefab", required=True)
    parser.add_argument("--fbx", help="Unity project path of the FBX referenced by the prefab")
    parser.add_argument("--asset-root", action="append", required=True)
    parser.add_argument("--max-foreground-mae", type=float)
    parser.add_argument("--min-silhouette-iou", type=float)
    args = parser.parse_args()
    with temporary_workspace() as tmp:
        player = tmp / "player"
        player.mkdir()
        cmd = [args.desktop.resolve(), "-avaSmokeOutput", player,
               "-avaSmokePackage", args.model.resolve(), "-avaShaderComparison", "-logFile", tmp/"player.log"]
        if args.shader:
            cmd += ["-avaShaderPack", args.shader.resolve()]
        if args.model.suffix.lower() != ".vrm":
            if args.prefab.lower().endswith(".fbx"):
                cmd += ["-avaSmokeFbx", Path(args.prefab).name]
            else:
                cmd += ["-avaSmokePrefab", Path(args.prefab).name]
        subprocess.run(cmd, check=True, timeout=1200)
        if not (player/"result.txt").read_text("utf-8-sig").startswith("PASS"):
            raise RuntimeError((player/"result.txt").read_text("utf-8-sig"))
        project = tmp / "Unity"
        editor = project / "Assets/Editor"
        editor.mkdir(parents=True)
        unpack(args.reference_package, project, args.asset_root)
        if args.shader:
            unpack(args.shader, project, ["Assets/"])
        settings = project / "ProjectSettings"
        settings.mkdir()
        for file in ("ProjectVersion.txt","ProjectSettings.asset","QualitySettings.asset","GraphicsSettings.asset"):
            shutil.copyfile(ROOT/"ProjectSettings"/file, settings/file)
        packages = project/"Packages"
        packages.mkdir()
        (packages/"manifest.json").write_text('{"dependencies":{"com.unity.modules.animation":"1.0.0",'
                                              '"com.unity.modules.imageconversion":"1.0.0","com.unity.modules.physics":"1.0.0"}}')
        for package in (player/"settings/VpmPackages").glob("*/package.json"):
            destination = packages / package.parent.name
            destination.mkdir()
            shutil.copyfile(package, destination/"package.json")
            shutil.copytree(package.parent/"Shader",destination/"Shader")
        for script in (ROOT/"Tests/AvatarShaderReference.cs", ROOT/"Assets/AvaAvaDance/Runtime/AvatarShaderComparison.cs",
                       ROOT/"Assets/AvaAvaDance/Runtime/Import/HumanoidPreview.cs"):
            shutil.copyfile(script, editor/script.name)
        picture = tmp/"reference.png"
        cmd = ["unity","run",project,"--timeout","600","--no-tail","--log-file",tmp/"unity.log","--",
               "-force-d3d11","-executeMethod","AvaAvaDance.AvatarShaderReference.Render",
               "-avatarPrefab",args.prefab,"-picture",picture]
        fbx_path = args.fbx or (args.prefab if args.prefab.lower().endswith(".fbx") else None)
        if fbx_path:
            cmd += ["-fbxMeta", project / (fbx_path + ".meta")]
        subprocess.run(cmd, check=True, timeout=640)
        mae, iou = compare(picture, player/"comparison.png")
        print(f"Avatar foreground RGB MAE {mae:.2f}/255, silhouette IoU {iou:.2%}")
        if args.max_foreground_mae is not None and mae > args.max_foreground_mae:
            raise AssertionError("Avatar foreground color difference exceeds threshold")
        if args.min_silhouette_iou is not None and iou < args.min_silhouette_iou:
            raise AssertionError("Avatar silhouettes differ beyond threshold")


if __name__ == "__main__":
    main()
