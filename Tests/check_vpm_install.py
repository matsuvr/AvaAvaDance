"""Drop the official VPM installer onto the Windows workspace and an occupied viewport."""
from ctypes import byref
from ctypes.wintypes import DWORD
import io
import json
from pathlib import Path
import subprocess
import sys
import tarfile
import time

from PIL import Image

from check_main_window import launch, user
from check_motion_materials import drop_file
from desktop_mcp import connect_mcp

def material_fixture(path, guid, red=False, texture=False, keywords=()):
    source = Path(__file__).with_name("grab-material.unitypackage")
    with tarfile.open(source) as src, tarfile.open(path, "w:gz") as dest:
        for member in src:
            if not member.isfile():
                dest.addfile(member)
                continue
            data = src.extractfile(member).read()
            if b"m_Shader:" in data:
                data = data.replace(b"60770d2fcc4a7ad48b5ab4450799de89", guid.encode())
                if keywords:
                    data = data.replace(b"  m_CustomRenderQueue", b"  m_ValidKeywords:\n" +
                                        b"".join(b"  - " + k.encode() + b"\n" for k in keywords) +
                                        b"  m_InvalidKeywords:\n  - BAD_BRANCH\n  m_CustomRenderQueue")
                if red:
                    data = data.replace(b"0.15, g: 0.65, b: 1", b"1, g: 0.65, b: 0.15")
                if texture:
                    data = data.replace(b"m_TexEnvs: []", b"m_TexEnvs:\n    - _MainTex:\n        m_Texture: {fileID: 2800000, guid: " +
                                        b"c" * 32 + b", type: 3}\n        m_Scale: {x: 1, y: 1}\n        m_Offset: {x: 0, y: 0}")
            member.size = len(data)
            dest.addfile(member, io.BytesIO(data))
        if texture:
            image = io.BytesIO()
            Image.new("RGBA", (4, 4), (20, 120, 255, 255)).save(image, "PNG")
            for key, data in (("asset", image.getvalue()), ("pathname", b"Assets/Test/Blue.png")):
                entry = tarfile.TarInfo("c" * 32 + "/" + key)
                entry.size = len(data)
                dest.addfile(entry, io.BytesIO(data))


def center(path):
    with Image.open(path) as picture:
        return picture.getpixel((picture.width // 2, picture.height // 2))[:3]


def render(app, out, model, name, shader=None):
    args = [app, "-avaSmokeOutput", out, "-avaSmokePackage", model, "-avaExpectedShader", name, "-logFile", out / "render.log"]
    if shader:
        args.extend(["-avaShaderPack", shader])
    subprocess.run(args, check=True, timeout=180)
    assert (out / "result.txt").read_text().startswith("PASS")
    return center(out / "preview.png")


def check(app, out, package):
    installed = out / "settings/VpmPackages/jp.lilxyzw.liltoon"
    assert not installed.exists() and not (app.parent / "ShaderPackages/liltoon").exists()
    avatar = out / "material.unitypackage"
    guid = "df12117ecd77c31469c224178886498e"
    material_fixture(avatar, guid)
    with launch(app, out, "vpm", args=["-avaSmokePackage", avatar, "-avaWaitForShaderDrop"]) as hwnd, connect_mcp(app) as api:
        pid = DWORD()
        user.GetWindowThreadProcessId(hwnd, byref(pid))
        api.call("connect", pid=pid.value)

        def wait_for(read):
            deadline = time.monotonic() + 480
            while time.monotonic() < deadline:
                if read():
                    return
                state = api.call("state")
                if "読込中止" in state["status"]:
                    raise AssertionError(state["status"])
                time.sleep(.1)
            raise AssertionError(api.call("state"))

        wait_for(lambda: api.call("state")["modelMode"])
        for control in ("viewport", "shader-add"):
            bounds = next(item["bounds"] for item in api.call("ui", query=control, limit=256)["items"] if item["name"] == control)
            license_file = installed / "LICENSE"
            if license_file.exists():
                license_file.unlink()
            drop_file(hwnd, bounds, package)
            wait_for(lambda: license_file.exists() and "件をコンパイルしました" in api.call("state")["status"])
            manifest = json.loads((installed / "package.json").read_text("utf-8-sig"))
            assert manifest["name"] == "jp.lilxyzw.liltoon" and manifest["version"].startswith("2.")
            assert manifest["repo"] == "https://lilxyzw.github.io/vpm-repos/vpm.json"
            assert any((installed / "Shader").glob("*.shader")) and not api.call("state")["dialog"]
            assert (installed / "AvaAvaDance.compiled").is_file()
        wait_for(lambda: (out / "applied.txt").is_file())
        assert (out / "applied.txt").read_text(encoding="utf-8-sig") == "lilToon"
        blue = center(out / "applied.png")
        assert blue[2] > blue[0] + 12, blue
    material_fixture(avatar, guid, red=True)
    red = render(app, out, avatar, "lilToon")
    assert red[0] > red[2] + 8, red
    print("PASS official VPM drop, live material replacement, restart and rendered material colors", manifest["version"])

    generic = out / "generic"
    generic.mkdir()
    material_fixture(avatar, "a" * 32, texture=True, keywords=("USE_TEXTURE", "VERT_ENABLED", "UNDECLARED"))
    source = Path(__file__).resolve().parents[1] / "Assets/AvaAvaDance/ShaderFixtures/CustomFixture.shader"
    shader_text = source.read_text().replace('Properties {', 'Properties { _MainTex("Texture", 2D)="white" {}')
    shader_text = shader_text.replace("float4 _Color;", "float4 _Color; sampler2D _MainTex;")
    shader_text = shader_text.replace("return _Color;", '\n#include "Pixel.hlsl"\n')
    shader_text = shader_text.replace("#pragma fragment frag", '#pragma fragment frag\n #include_with_pragmas "Variants.hlsl"')
    shader_text = shader_text.replace("return UnityObjectToClipPos(vertex);", """
#ifdef VERT_ENABLED
return UnityObjectToClipPos(vertex);
#else
return float4(0,0,0,1);
#endif
""")
    with launch(app, generic, "generic", args=["-avaSmokePackage", avatar, "-avaWaitForShaderDrop"]) as hwnd, connect_mcp(app) as api:
        pid = DWORD()
        user.GetWindowThreadProcessId(hwnd, byref(pid))
        api.call("connect", pid=pid.value)
        wait_for(lambda: api.call("state")["modelMode"])
        bounds = next(item["bounds"] for item in api.call("ui", query="viewport", limit=256)["items"] if item["name"] == "viewport")
        for label, expression in (("applied", "return tex2D(_MainTex, 0.5);"),
                                  ("invalid", "#error ACTIVE_VARIANT_PROBE"),
                                  ("updated", "return tex2D(_MainTex, 0.5).bgra;")):
            shader = generic / "test.unitypackage"
            with tarfile.open(shader, "w:gz") as archive:
                for identity, path, code in (("a", "Nested/Test.shader", shader_text),
                                             ("b", "Nested/Pixel.hlsl", "#if defined(USE_TEXTURE) && !defined(BAD_BRANCH) && !defined(VERT_ENABLED)\n"
                                              + expression + "\n#else\nreturn float4(0,1,0,1);\n#endif"),
                                             ("c", "Nested/Variants.hlsl", "#pragma shader_feature_local_fragment USE_TEXTURE\n"
                                              "#pragma multi_compile_vertex _ VERT_ENABLED\n#pragma shader_feature_local BAD_BRANCH")):
                    for key, data in (("pathname", ("Assets/" + path).encode()), ("asset", code.encode())):
                        entry = tarfile.TarInfo(identity * 32 + "/" + key)
                        entry.size = len(data)
                        archive.addfile(entry, io.BytesIO(data))
            drop_file(hwnd, bounds, shader)
            if label == "invalid":
                wait_for(lambda: "ACTIVE_VARIANT_PROBE" in api.call("state")["status"])
                assert not (generic / "updated.txt").exists()
                continue
            wait_for(lambda: (generic / (label + ".txt")).is_file())
            assert (generic / (label + ".txt")).read_text(encoding="utf-8-sig") == "AvaAvaDance/CustomFixture"
            color = center(generic / (label + ".png"))
            low, high = (0, 2) if label == "applied" else (2, 0)
            assert color[low] + 100 < color[high], color
    material_fixture(avatar, "a" * 32, texture=True, keywords=("VERT_ENABLED",))
    green = render(app, generic, avatar, "AvaAvaDance/CustomFixture", shader)
    assert green[1] > max(green[0],green[2]) + 100, green
    print("PASS generic material keywords, stage scope, include_with_pragmas, keyword off and source replacement")


if __name__ == "__main__":
    check(*(Path(arg).resolve() for arg in sys.argv[1:]))
