"""Check both Poiyomi 10 distribution packages through the desktop file-drop path."""
import argparse
from ctypes import byref
from ctypes.wintypes import DWORD
from pathlib import Path
import time

from check_avatar_shader_parity import temporary_workspace
from check_main_window import launch, user
from check_motion_materials import drop_file
from check_vpm_install import center, material_fixture
from desktop_mcp import connect_mcp


def check(app, builtin, urp, out):
    model = out / "material.unitypackage"
    material_fixture(model, "e9f30272e2d12c945851329f504df73d", texture=True, keywords=("POI_EMISSION_1",))
    with launch(app, out, "poiyomi", args=["-avaSmokePackage", model, "-avaWaitForShaderDrop"]) as hwnd, connect_mcp(app) as api:
        pid = DWORD()
        user.GetWindowThreadProcessId(hwnd, byref(pid))
        api.call("connect", pid=pid.value)

        def wait(check_state, allow_failure=False):
            state = None
            deadline = time.monotonic() + 600
            while time.monotonic() < deadline:
                try:
                    state = api.call("state")
                except RuntimeError as exc:
                    if "Unity is busy" not in str(exc):
                        raise
                    time.sleep(.3)
                    continue
                if check_state(state):
                    return state
                if state["dialog"] or ("読込中止" in state["status"] and not allow_failure):
                    raise AssertionError(state)
                time.sleep(.3)
            raise AssertionError(state)

        wait(lambda state: state["modelMode"])
        bounds = next(item["bounds"] for item in api.call("ui", query="viewport", limit=256)["items"] if item["name"] == "viewport")
        incompatible = lambda state: "UniversalPipeline" in state["status"] and "Built-in" in state["status"]
        result = out / "applied.txt"
        drop_file(hwnd, bounds, urp)
        wait(incompatible, allow_failure=True)
        assert not result.exists()
        print("PASS URP package reports the renderer requirement", flush=True)
        drop_file(hwnd, bounds, builtin)
        state = wait(lambda state: result.is_file(), allow_failure=True)
        assert result.read_text("utf-8-sig") == ".poiyomi/Poiyomi Toon"
        rgb = center(out / "applied.png")
        assert rgb[2] > rgb[0] + 15, rgb
        print("PASS Built-in package, live keyword material and blue texture", rgb, state["status"], flush=True)
        drop_file(hwnd, bounds, urp)
        wait(incompatible, allow_failure=True)
        assert not (out / "updated.txt").exists()
        print("PASS URP mismatch preserves the installed Built-in shader", flush=True)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    for name in ("desktop", "builtin", "urp"):
        parser.add_argument("--"+name, required=True, type=Path)
    args = parser.parse_args()
    with temporary_workspace() as output:
        check(args.desktop.resolve(), args.builtin.resolve(), args.urp.resolve(), output)
