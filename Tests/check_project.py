"""Validate project inputs and assembly boundaries without launching Unity."""
import json
from pathlib import Path
import re
import xml.etree.ElementTree as ET

ROOT = Path(__file__).resolve().parents[1]


def read_json(path):
    return json.loads(path.read_text(encoding="utf-8-sig"))


def require(condition, reason):
    if not condition:
        raise ValueError(reason)


def main():
    dependencies = read_json(ROOT / "Packages/manifest.json")["dependencies"]
    locked = read_json(ROOT / "Packages/packages-lock.json")["dependencies"]
    for name, version in dependencies.items():
        require(name in locked and locked[name]["version"] == version,
                f"{name} {version} does not match packages-lock.json")

    assets = ROOT / "Assets"
    guids = {}
    for path in assets.rglob("*"):
        if not path.is_file():
            continue
        if path.suffix != ".meta":
            require(Path(str(path) + ".meta").is_file(), f"Missing asset metadata for {path}")
            continue
        match = re.search(r"^guid: ([0-9a-f]{32})$", path.read_text(encoding="utf-8-sig"), re.MULTILINE)
        require(match, f"Missing or invalid GUID in {path}")
        guid = match[1]
        require(guid not in guids, f"Duplicate GUID {guid} in {path} and {guids.get(guid)}")
        guids[guid] = path.with_suffix("")

    scene = assets / "Scenes/Main.unity"
    require(scene.is_file(), f"Missing startup scene {scene}")
    settings = (ROOT / "ProjectSettings/EditorBuildSettings.asset").read_text(encoding="utf-8-sig")
    enabled = re.findall(r"- enabled: 1\s+path: ([^\r\n]+)\s+guid: ([a-f0-9]{32})", settings)
    require(any(ROOT / path == scene and guids.get(guid) == scene for path, guid in enabled),
            "Main.unity must be enabled with its asset GUID")

    source = assets / "AvaAvaDance"
    editor = read_json(source / "Editor/AvaAvaDance.Editor.asmdef")
    runtime = read_json(source / "Runtime/AvaAvaDance.Runtime.asmdef")
    require(editor.get("includePlatforms") == ["Editor"], "Editor assembly must be Editor-only")
    require(runtime["name"] in editor["references"] and editor["name"] not in runtime["references"],
            "Editor must depend on the runtime assembly in one direction")
    for path in ("ExtensionSdk/Ava.ExtensionSdk.asmdef", "MotionSizing/Ava.MotionSizing.asmdef"):
        require(read_json(source / path).get("noEngineReferences"), f"{path} must compile independently of Unity")
    host = ET.parse(ROOT / "Native/Desktop/Windows/AvaAvaDance.csproj")
    require(host.findtext(".//UseWPF") == "true", "Windows host must build with WPF")
    print(f"PASS project inputs: {len(dependencies)} direct dependencies, {len(guids)} unique asset GUIDs, startup scene, assembly boundaries and WPF host")


if __name__ == "__main__":
    main()
