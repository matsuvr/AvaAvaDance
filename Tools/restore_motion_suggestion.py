"""Restore the pinned GGUF, ONNX and Windows x64 llama.cpp build inputs."""

import hashlib
import io
from pathlib import Path
import shutil
import tempfile
from urllib.request import urlopen
import zipfile

ROOT = Path(__file__).resolve().parents[1]
PAYLOAD = ROOT / "Native/Desktop/Windows/MotionSuggestionAssets"
MODEL_URL = ("https://huggingface.co/matsuxr/kimodo-gemma-multilingual/resolve/"
             "40fe2b848023ca502943c651c31dd67baf99d635/")
MODELS = {
    "ardy-text-v4-Q8_0.gguf": "01f27be15f5e358656ea4ae27957ef8acb3b001db3939112354166b2b015d3d4",
    "condition-head-v4.onnx": "ef196c3da84b0a40eea8fe982dc19004fc104a576b69240323015fe3070be269",
    "kimodo-denoiser.onnx": "995aadf915ce6473a42a9807026bc6a3e6762a54a8f6a3e9b03c9ea04a61e1ea",
}
RUNTIME_URL = ("https://github.com/ggml-org/llama.cpp/releases/download/"
               "b13006/llama-b13006-bin-win-cpu-x64.zip")
RUNTIME_SHA256 = "65349e81a6a5e17b6ec56fcde583a2e7434d837366f39e5dd462911f3729df1a"
RUNTIME_FILES = {
    "ggml-base.dll": "7d61f6e7b09c34f8abc5eeba8b8fec6937da5b067d8c8de44f7920d515f9474b",
    "ggml-cpu-alderlake.dll": "f18522e56b5a17a8db21ca6f7dd37c489d36de48a731423db5ba68dd09cb9dbf",
    "ggml-cpu-cannonlake.dll": "56505a120921a589942a779ab0cf788d1bddcab9a98e867b89c21ce1ee78459d",
    "ggml-cpu-cascadelake.dll": "46ed367ae167d6ae103c303011b64e9b4d38e8b9976638935180cac082653077",
    "ggml-cpu-cooperlake.dll": "bf1222d614b93e8179dbbdd9c289ff93ae1434d49c4dba32c504bcd0192dd874",
    "ggml-cpu-haswell.dll": "8f592d89732d87c24a8037b20c263d7acee2b1146e9b3b363efe33acfb00f955",
    "ggml-cpu-icelake.dll": "8004b9a0a5050698a970a435171dfeb0f882fc8e7140aa074780df776aa4231d",
    "ggml-cpu-ivybridge.dll": "689f10bcf624ebab3c969c1700713ea0553d2a0cbcef6431fab5ac14387d850d",
    "ggml-cpu-piledriver.dll": "9fa564039c6a4fb539ac12f4359f61be2b28e7b1af92621b8940b17717593768",
    "ggml-cpu-sandybridge.dll": "01a17ac3f8d8c67a872d52618ab3e34e10d493df807bbcfce04dbdb6e5376ea7",
    "ggml-cpu-sapphirerapids.dll": "374522f1514d37548b0e45fa687054e224b049dcb836a4652185d01b1c7b99ac",
    "ggml-cpu-skylakex.dll": "554e811f5db93d9cd72e83fcc803316e244f08ed61093453eeb6158d3bf39eab",
    "ggml-cpu-sse42.dll": "42c9f30d9510e90f9c80721771d3dbdd76ea35dd1d537c697e82816a16e79640",
    "ggml-cpu-x64.dll": "167becb7aefa0036ffe8e2746ddfcd435333af659f15e5bb81b9c47708ef09b8",
    "ggml-cpu-zen4.dll": "a64de83420dbbdf7f0e5a8fbd1c080bc39bc8a3bc4b48f4bf59c729e7ac7e65a",
    "ggml.dll": "b71e13aba63c1547e63f2dc18ee38cd18e7a0e6ca3c6b44b4ced84787d577d5d",
    "libomp.dll": "1e4222f195d84e7355109d778e751dfe3c085e42c947f7fe3d7853181329dd40",
    "LICENSE-LLVM-OpenMP": "fdad1758a9e1f9d5a81e18879b3406772115edc92c24bfa36b70c654f325e8e4",
    "llama.dll": "eb620ceaa6fdd28ecaa71fe13e361ba587cfe62069582c2c630db12578ba111a",
}


def matches(path, digest):
    if not path.is_file():
        return False
    with path.open("rb") as stream:
        checksum = hashlib.sha256()
        for block in iter(lambda: stream.read(1024 * 1024), b""):
            checksum.update(block)
    return checksum.hexdigest() == digest


def restore_models():
    directory = PAYLOAD / "models/motion_suggestion"
    directory.mkdir(parents=True, exist_ok=True)
    for name, digest in MODELS.items():
        path = directory / name
        if matches(path, digest):
            continue
        with tempfile.TemporaryDirectory(dir=directory) as temporary:
            downloaded = Path(temporary) / name
            with urlopen(MODEL_URL + name, timeout=120) as response, downloaded.open("wb") as output:
                shutil.copyfileobj(response, output, 1024 * 1024)
            if not matches(downloaded, digest):
                raise ValueError(f"Model checksum mismatch: {name}")
            downloaded.replace(path)
        print(f"Restored {path.relative_to(ROOT)}")


def restore_runtime():
    directory = PAYLOAD / "runtimes/win-x64/native"
    missing = [name for name, digest in RUNTIME_FILES.items()
               if not matches(directory / name, digest)]
    if not missing:
        return
    with urlopen(RUNTIME_URL, timeout=120) as response:
        package = response.read()
    if hashlib.sha256(package).hexdigest() != RUNTIME_SHA256:
        raise ValueError("llama.cpp runtime checksum mismatch")
    directory.mkdir(parents=True, exist_ok=True)
    with zipfile.ZipFile(io.BytesIO(package)) as archive:
        for name in missing:
            content = archive.read(name)
            if hashlib.sha256(content).hexdigest() != RUNTIME_FILES[name]:
                raise ValueError(f"Runtime checksum mismatch: {name}")
            (directory / name).write_bytes(content)
            print(f"Restored {(directory / name).relative_to(ROOT)}")


if __name__ == "__main__":
    restore_models()
    restore_runtime()
