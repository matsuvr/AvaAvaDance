"""Drop the official VPM installer onto the Windows workspace and an occupied viewport."""
from ctypes import byref
from ctypes.wintypes import DWORD
import io
import json
from pathlib import Path
import shutil
import subprocess
import sys
import tarfile
import time

from PIL import Image

from check_main_window import launch, user
from check_model_import import mesh_avatar
from make_inbetween_fixture import write_package
from check_motion_materials import drop_file
from desktop_mcp import connect_mcp

def material_fixture(path, guid, red=False, texture=False, keywords=(), matcap=False):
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
                if matcap:
                    data = data.replace(b"m_TexEnvs: []", b"m_TexEnvs:\n    - _MatCapTex:\n"
                                        b"        m_Texture: {fileID: 2800000, guid: a06ed8ab718f1884fa52fe010de1c3c7, type: 3}\n"
                                        b"        m_Scale: {x: 1, y: 1}\n        m_Offset: {x: 0, y: 0}")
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


def check_mixed_package(app, out, code):
    folder = out / "mixed"
    headers = Path("settings/VpmPackages/CompilerHeaders")
    (folder / headers).mkdir(parents=True)
    for archive in (out / headers).glob("*.zip"):
        shutil.copyfile(archive, folder / headers / archive.name)
    avatar = folder / "Mixed.unitypackage"
    independent = code.replace("AvaAvaDance/CustomFixture", "Test/IndependentShader")
    custom = independent.replace("float4 _Color;", '#include "Assets/lilToon/Shared.hlsl"\n float4 _Color;')
    custom = custom.replace("return _Color;", "return Tint(_Color);")
    extra = [
        ("Assets/lilToon/CustomFixture.shader", code, None),
        ("Assets/lilToon/package.json", '{"name":"jp.lilxyzw.liltoon","version":"1.8.3"}', None),
        ("Assets/lilToon/Shared.hlsl", "float4 Tint(float4 c) { return c.bgra; }", None),
        ("Assets/Custom/Custom.shader", custom, None),
        ("Custom.mat", "%YAML 1.1\n--- !u!21 &2100000\nMaterial:\n  m_Name: Other\n"
         "  m_Shader: {fileID: 4800000, guid: " + "7" * 32 + ", type: 3}\n", None)
    ]
    mesh_avatar(avatar, extra=extra, shader="4" * 32, extra_material="8" * 32)
    with launch(app, folder, "mixed") as hwnd, connect_mcp(app) as api:
        pid = DWORD()
        user.GetWindowThreadProcessId(hwnd, byref(pid))
        api.call("connect", pid=pid.value)

        def wait(dialog=None):
            deadline = time.monotonic() + 60
            while time.monotonic() < deadline:
                state = api.call("state")
                if not state["importing"] or dialog and state["dialog"] == dialog:
                    return state
                time.sleep(.05)
            raise AssertionError(state)

        def activate(query):
            target = next(row for row in api.call("ui", query=query)["items"] if query in (row["name"], row["label"]))
            api.call("control", id=target["id"], action="activate")

        def field(name):
            return next(row for row in api.call("ui", query=name)["items"] if row["name"] == name)

        def change(name, value):
            api.call("control", id=field(name)["id"], action="set", value=value)

        def add_package(path, dialog):
            activate("shader-add")
            menu = next(item for item in api.call("ui", query="パッケージを追加")["items"] if item["type"] == "BindingMenuEntry")
            api.call("control", id=menu["id"], action="activate", paths=[str(path)])
            state = wait(dialog)
            assert state["dialog"] == dialog, state
            activate("切り替えて導入")
            return wait()

        def save(path):
            api.call("command", id="core.SaveAs", paths=[str(path)])
            assert not api.call("state", section="document")["modified"]
            data = path.read_bytes()
            length = int.from_bytes(data[12:16], "little")
            manifest = json.loads(data[20:20+length])
            state = manifest["extensions"]["AVA_project"]["state"]
            assert state["display"]["translucent"] and state["lilToonVersion"] == "1.8.3", state["lilToonVersion"]
            assert len(state["lilToonSource"]) == 64 and state["shaderCount"] == 1
            assert any(look["shaderGuid"] == "7" * 32 for look in state["materialLooks"])
            assert state["materials"][0]["shaderGuid"] == "4" * 32
            view = manifest["bufferViews"][manifest["extensions"]["AVA_project"]["resources"]["shader/0"]]
            start = 28 + length + view["byteOffset"]
            return state["lilToonSource"], data[start:start + view["byteLength"]]

        api.call("command", id="core.ImportModel", paths=[str(avatar)])
        assert wait()["dialog"]
        activate("このアプリで利用できるアバターです")
        activate("読み込む")
        state = wait()
        assert not state["dialog"] and "shader適用 2 / 未対応・材質不明 0" in state["status"], state
        activate("材質")
        shaders = field("material-shader")["choices"]
        assert "Test/IndependentShader" in shaders and "AvaAvaDance/CustomFixture" in shaders, shaders
        change("material-shader", "Test/IndependentShader")
        change("material-BaseColor", "#224488")
        change("material-slot", field("material-slot")["choices"][1])
        activate("material-new")
        change("material-new-shader", "AvaAvaDance/CustomFixture")
        assert field("material-color")["enabled"] and not field("material-image")["enabled"]
        assert not field("material-metallic")["enabled"] and not field("material-smoothness")["enabled"]
        change("material-color", "#339966")
        activate("material-apply")
        api.call("command", id="core.TransparentModel")
        original = save(folder / "original.avaproject")
        owner = state["selectedOwner"]
        missing = folder / "MissingGuid.unitypackage"
        write_package(missing, [extra[1], extra[0], extra[2]])
        state = add_package(missing, "lilToon の切り替え")
        assert "使用中のシェーダーがありません" in state["status"] and state["selectedOwner"] == owner, state
        assert not api.call("state", section="document")["modified"]
        assert save(folder / "after-missing-guid.avaproject") == original
        invalid = folder / "Collapsed.unitypackage"
        mesh_avatar(invalid, extra=[*extra[:3], ("Assets/Custom/Custom.shader", independent, None)],
                    shader="7" * 32, collapsed=True)
        api.call("command", id="core.ImportModel", paths=[str(invalid)])
        assert wait()["dialog"]
        activate("このアプリで利用できるアバターです")
        activate("読み込む")
        state = wait("シェーダーの切り替え")
        assert state["dialog"] == "シェーダーの切り替え", state
        activate("切り替えて導入")
        state = wait()
        assert state["selectedOwner"] == owner and "不正なモデル寸法" in state["status"], state
        activate("キャンセル")
        assert not api.call("state", section="document")["modified"]
        assert save(folder / "after-failure.avaproject") == original

        replacement = folder / "Custom.shader"
        replacement.write_text(independent, encoding="utf-8")
        replacement.with_suffix(".shader.meta").write_text("guid: " + "7" * 32 + "\n", encoding="utf-8")
        state = add_package(replacement, "シェーダーの切り替え")
        assert not state["dialog"] and "1 個のシェーダー" in state["status"], state
        assert api.call("state", section="document")["modified"]
        updated = folder / "updated.avaproject"
        digest, pack = save(updated)
        assert digest == original[0] and pack != original[1]
        api.call("command", id="core.New")
        api.call("command", id="core.Open", paths=[str(updated)])
        state = wait()
        assert not state["dialog"] and state["projectPath"] == str(updated), state
        assert not api.call("state", section="document")["modified"]
        save(folder / "reopened.avaproject")
    print("PASS material shader assignment, mixed shader includes, translucent model save, same-GUID replacement and project reopen")


def check(app, out, package):
    installed = out / "settings/VpmPackages/jp.lilxyzw.liltoon"
    assert not installed.exists() and not (app.parent / "ShaderPackages/liltoon").exists()
    avatar = out / "material.unitypackage"
    guid = "df12117ecd77c31469c224178886498e"
    material_fixture(avatar, guid, matcap=True)
    with launch(app, out, "vpm", args=["-avaSmokePackage", avatar, "-avaWaitForShaderDrop"]) as hwnd, connect_mcp(app) as api:
        pid = DWORD()
        user.GetWindowThreadProcessId(hwnd, byref(pid))
        api.call("connect", pid=pid.value)

        def wait_for(read=None, expected_error=None):
            deadline = time.monotonic() + 480
            while time.monotonic() < deadline:
                if read and read():
                    return
                state = api.call("state")
                if "読込中止" in state["status"]:
                    if expected_error and expected_error in state["status"]:
                        return
                    raise AssertionError(state["status"])
                time.sleep(.1)
            raise AssertionError(api.call("state"))

        wait_for(lambda: api.call("state")["modelMode"])
        def shader_button():
            return next(item["label"] for item in api.call("ui", query="shader-add")["items"] if item["name"] == "shader-add")

        assert "テクスチャ 1件" in shader_button(), shader_button()
        for control in ("viewport", "shader-add"):
            bounds = next(item["bounds"] for item in api.call("ui", query=control, limit=256)["items"] if item["name"] == control)
            license_file = installed / "LICENSE"
            if license_file.exists():
                license_file.unlink()
            drop_file(hwnd, bounds, package)
            expected = "件をコンパイルしました" if control == "viewport" else "件をキャッシュから読み込みました"
            wait_for(lambda: license_file.exists() and expected in api.call("state")["status"])
            assert "不足" not in shader_button(), shader_button()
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
                                             ("b", "Nested/Pixel.hlsl", "\ufeff#if defined(USE_TEXTURE) && !defined(BAD_BRANCH) && !defined(VERT_ENABLED)\n"
                                              + expression + "\n#else\nreturn float4(0,1,0,1);\n#endif"),
                                             ("c", "Nested/Variants.hlsl", "#pragma shader_feature_local_fragment USE_TEXTURE\n"
                                              "#pragma multi_compile_vertex _ VERT_ENABLED\n#pragma shader_feature_local BAD_BRANCH")):
                    for key, data in (("pathname", ("Assets/" + path).encode()), ("asset", code.encode())):
                        entry = tarfile.TarInfo(identity * 32 + "/" + key)
                        entry.size = len(data)
                        archive.addfile(entry, io.BytesIO(data))
            drop_file(hwnd, bounds, shader)
            if label != "applied":
                wait_for(lambda: api.call("state")["dialog"] == "シェーダーの切り替え")
                accept = next(item for item in api.call("ui", query="切り替えて導入", limit=256)["items"]
                              if item["label"] == "切り替えて導入")
                api.call("control", id=accept["id"], action="activate")
            if label == "invalid":
                wait_for(expected_error="ACTIVE_VARIANT_PROBE")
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
    check_mixed_package(app, out, source.read_text())


if __name__ == "__main__":
    check(*(Path(arg).resolve() for arg in sys.argv[1:]))
