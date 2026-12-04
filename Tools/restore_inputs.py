"""Restore the pinned source, font and libraries used by the player."""
import hashlib
import io
import zipfile
from pathlib import Path
from urllib.request import urlopen

ROOT = Path(__file__).resolve().parents[1]
UFBX = "https://raw.githubusercontent.com/ufbx/ufbx/83bc7cf44f76bc8622de63b809a42b5d557cd733/"
FONT = "https://raw.githubusercontent.com/google/fonts/a24c920263576ec723d64c1b26f8afabb841601d/ofl/mplus1p/"
POSE_MODELS = "https://media.githubusercontent.com/media/opencv/opencv_zoo/48b10fa505aeb51fbd127fc60a5c660040e823b7/models/"
INPUTS = (
    ("Native/ufbx.c", UFBX + "ufbx.c", "b06f17dc6ddfa8174903749151182a07b2666cc09e2e43af59363ddd2432e03a"),
    ("Native/ufbx.h", UFBX + "ufbx.h", "1f2a99608749e4d5d57fb924c79dbd9190a4c3c89c55219e436d20427da46fb4"),
    ("Assets/AvaAvaDance/Resources/MPLUS1p-Regular.ttf", FONT + "MPLUS1p-Regular.ttf",
     "2f294ad496432b1608f070d310e3aa2adcf1de4af429f4901df97ec4bd361ed1"),
    ("Assets/StreamingAssets/VideoPose/person_detection_mediapipe_2023mar.onnx",
     POSE_MODELS + "person_detection_mediapipe/person_detection_mediapipe_2023mar.onnx",
     "47fd5599d6fa17608f03e0eb0ae230baa6e597d7e8a2c8199fe00abea55a701f"),
    ("Assets/StreamingAssets/VideoPose/pose_estimation_mediapipe_2023mar.onnx",
     POSE_MODELS + "pose_estimation_mediapipe/pose_estimation_mediapipe_2023mar.onnx",
     "9d89c599319a18fb7d2e28451a883476164543182bafca5f09eb2cf767ed2f3f"),
)
WINDOWS_INFERENCE = (
    ("microsoft.ml.onnxruntime.directml", "1.24.4",
     "57e9f11b73437bef7a309496135d4c1f96b1a8e9ddba60013fa27bfc1d788681",
     (("runtimes/win-x64/native/onnxruntime.dll", "e7eedec6a6f26dc39dc948276a75ef6d2bee3fff944d874ceed0bbd3b97bff40"),
      ("runtimes/win-x64/native/onnxruntime_providers_shared.dll",
       "265c8daf29637cb259cac8be9f08f2cd45f3883f0f0e4949cbfddd5b4cbec3b6"))),
    ("microsoft.ai.directml", "1.15.4",
     "4e7cb7ddce8cf837a7a75dc029209b520ca0101470fcdf275c1f49736a3615b9",
     (("bin/x64-win/DirectML.dll", "9c9e6d822561c6c41b90e6994b3e8857cf1d66dbfb1e0c4c799c7c89b4e92da1"),)),
)


def restore_windows_inference():
    directory = ROOT / "Assets/Plugins/x86_64"
    for name, version, digest, members in WINDOWS_INFERENCE:
        missing = [(member, checksum, directory / Path(member).name) for member, checksum in members
                   if not (directory / Path(member).name).is_file()
                   or hashlib.sha256((directory / Path(member).name).read_bytes()).hexdigest() != checksum]
        if not missing:
            continue
        url = f"https://api.nuget.org/v3-flatcontainer/{name}/{version}/{name}.{version}.nupkg"
        with urlopen(url, timeout=60) as response:
            package = response.read()
        if hashlib.sha256(package).hexdigest() != digest:
            raise ValueError(f"Package checksum mismatch: {name}")
        directory.mkdir(parents=True, exist_ok=True)
        with zipfile.ZipFile(io.BytesIO(package)) as archive:
            for member, checksum, path in missing:
                library = archive.read(member)
                if hashlib.sha256(library).hexdigest() != checksum:
                    raise ValueError(f"Library checksum mismatch: {member}")
                path.write_bytes(library)
                print(f"Restored {path.relative_to(ROOT)}")


def restore_bundle_reader():
    path = ROOT / "Assets/Plugins/AssetsTools.NET.dll"
    digest = "6b03d589163623b67620fbbc6f425dcb47f856584bd3ab1a34c896b2666372e4"
    if path.is_file() and hashlib.sha256(path.read_bytes()).hexdigest() == digest:
        return
    url = "https://api.nuget.org/v3-flatcontainer/assetstools.net/3.0.5/assetstools.net.3.0.5.nupkg"
    with urlopen(url, timeout=60) as response:
        package = response.read()
    if hashlib.sha256(package).hexdigest() != "e3b79ad8271aa8d84df541ddecba2402448408fd648b33b6a3c2e2a9a1c1d384":
        raise ValueError("Bundle reader package checksum mismatch")
    with zipfile.ZipFile(io.BytesIO(package)) as archive:
        library = archive.read("lib/netstandard2.0/AssetsTools.NET.dll")
    if hashlib.sha256(library).hexdigest() != digest:
        raise ValueError("Bundle reader checksum mismatch")
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_bytes(library)


def restore():
    restore_bundle_reader()
    restore_windows_inference()
    for relative, url, digest in INPUTS:
        path = ROOT / relative
        if path.is_file() and hashlib.sha256(path.read_bytes()).hexdigest() == digest:
            continue
        with urlopen(url, timeout=60) as response:
            data = response.read()
        if hashlib.sha256(data).hexdigest() != digest:
            raise ValueError(f"Checksum mismatch: {relative}")
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_bytes(data)
        print(f"Restored {relative}")


if __name__ == "__main__":
    restore()
