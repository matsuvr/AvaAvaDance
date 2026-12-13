# /// script
# requires-python = ">=3.10,<3.15"
# dependencies = ["mcp==1.30.0", "pillow>=11,<13"]
# ///
"""Exercise the shipped stdio server against a fresh Windows player with private test preferences."""
import asyncio
import base64
import ctypes
import json
import io
import os
import tarfile
import subprocess
import sys
import tempfile
import wave
from pathlib import Path

from PIL import Image
from mcp import ClientSession, StdioServerParameters
from mcp.client.stdio import stdio_client
from make_inbetween_fixture import avatar, write_package

ROOT = Path(__file__).resolve().parents[1]


async def exercise(session, pid, directory, vrm_files):
    async def call(name, **args):
        result = await session.call_tool("ava_" + name, args)
        assert not result.isError, (name, result.content)
        if result.content[0].type == "image":
            return base64.b64decode(result.content[0].data)
        return json.loads(result.content[0].text)

    async def until(probe, message):
        for _ in range(60):
            result = await probe()
            if result:
                return result
            await asyncio.sleep(0.25)
        raise AssertionError(message)

    async def ready():
        return any(item["pid"] == pid for item in (await call("instances"))["instances"])

    async def ui(query, label=None, require_enabled=False):
        return next((e for e in (await call("ui", query=query))["items"]
                     if (label is None or e["label"] == label) and (not require_enabled or e["enabled"])), None)

    async def click(query, label):
        row = await ui(query, label)
        assert row, label
        return await call("control", id=row["id"], action="activate")

    async def wpf_window(title):
        return next((w for w in (await call("native_ui"))["windows"]
                     if w["class"].startswith("HwndWrapper[") and
                     (w["title"] == title or title == "AvaAvaDance" and w["title"].endswith(" — AvaAvaDance"))), None)

    initialized = await session.initialize()
    assert initialized.serverInfo.name == "AvaAvaDance"
    tools = (await session.list_tools()).tools
    assert len(tools) == 25
    for name, arguments, detail in (
        ("ava_transport", {"action": "seek"}, "Seek requires frame"),
        ("ava_preview", {"size": 1601}, "maximum"),
        ("ava_edit_keys", {"document": 1, "edits": [{"Owner": "scene", "Track": "camera",
            "Revision": 1, "Frame": 2, "Value": None, "Unexpected": True}]}, "Unexpected"),
    ):
        invalid = await session.call_tool(name, arguments)
        assert invalid.isError and detail in invalid.content[0].text, invalid
    await until(ready, "Player did not publish an endpoint")
    assert (await call("connect", pid=pid))["pid"] == pid
    summary = await call("state")
    desktop = await until(lambda: wpf_window("AvaAvaDance"), "WPF host window did not open")
    hwnd_arg = ctypes.c_void_p(desktop["window"])
    ctypes.windll.user32.ShowWindow(hwnd_arg, 6)
    try:
        await asyncio.sleep(12)
        assert (await call("transport", action="seek", frame=2))["frame"] == 2
    finally:
        ctypes.windll.user32.ShowWindow(hwnd_arg, 9)
    menus = (await call("commands", limit=256))["items"]
    assert any(m["id"] == "core.LoadPose" and not m["enabled"] for m in menus)
    ext = "ava.mme.assign"
    assert any(m["id"] == ext for m in menus)
    assert any(m["id"] == "ava.effekseer.open" and m["enabled"] for m in menus)
    print(f"Discovered {len(menus)} menu commands and {len(tools)} MCP tools", flush=True)

    frame = 18
    assert (await call("transport", action="seek", frame=frame))["frame"] == frame
    camera = next(t for t in (await call("tracks"))["items"] if t["channel"] == "Camera")
    handle = {"owner": camera["owner"], "track": camera["id"]}
    keys = await call("keys", **handle)
    value = keys["current"].copy()
    value["Distance"] += 2
    edit = {"Owner": camera["owner"], "Track": camera["id"], "Frame": frame,
            "Revision": keys["revision"], "Value": value}
    await call("edit_keys", document=summary["document"], edits=[edit])
    assert (await call("sample", **handle, frame=frame))["Distance"] == value["Distance"]
    stale = await session.call_tool("ava_edit_keys", {"document": summary["document"], "edits": [edit]})
    assert stale.isError
    await call("transport", action="undo")
    assert (await call("sample", **handle, frame=frame))["Distance"] == keys["current"]["Distance"]
    await call("transport", action="redo")
    assert (await call("preview", size=240)).startswith(b"\x89PNG")
    assert (await call("preview", size=320, surface="workspace")).startswith(b"\x89PNG")
    await call("command", id="core.OutputSize")
    assert (await call("state"))["dialog"]
    width = await ui("幅", "幅")
    await call("control", id=width["id"], action="set", value=320)
    async def laid_out_ok():
        button = await ui("OK", "OK", True)
        return button if button and all(size > 0 for size in button["bounds"][2:]) else None

    ok = await until(laid_out_ok, "Output size dialog did not lay out its OK button")
    pos = {"id": ok["id"], "x": ok["bounds"][2] / 2, "y": ok["bounds"][3] / 2}
    await call("input", kind="down", **pos)
    await call("input", kind="up", **pos)
    assert not (await call("state"))["dialog"]
    assert (await call("state", section="render"))["output"]["width"] == 320
    print("Passed key edit, stale revision, undo/redo, preview and modal button", flush=True)

    async def finished_import():
        state = await call("state")
        return state if not state["importing"] else None

    picker = await until(lambda: ui("モデル読込", "モデル読込", True), "Model import remained disabled")
    assert picker and picker["type"] == "Button"
    fixture = directory / "humanoid.unitypackage"
    write_package(fixture, avatar)
    await call("control", id=picker["id"], action="activate", paths=[str(fixture)])
    consent = await until(lambda: ui("このアプリで利用できるアバターです", "このアプリで利用できるアバターです"), "No import dialog")
    await call("control", id=consent["id"], action="set", value=True)
    await click("読み込む", "読み込む")
    state = await until(finished_import, "Humanoid avatar import did not finish")
    assert state["modelMode"] and not state["dialog"], state
    scene = await call("state", section="scene")
    owner = scene["Objects"][0]["Id"]
    generic = directory / "generic.unitypackage"
    triangle = (ROOT / "Native/skinned-triangle.fbx").read_text(encoding="utf-8")
    write_package(generic, [("Triangle.fbx", triangle, None)])
    prior = await call("state")
    await call("command", id="core.ImportModel", paths=[str(generic)])
    state = await until(finished_import, "Generic avatar validation did not finish")
    assert not state["dialog"] and "Humanoid" in state["status"], state
    assert all(state[key] == prior[key] for key in ("selectedOwner", "undo", "redo"))
    missing = directory / "missing-bones.unitypackage"
    write_package(missing, [("Triangle.fbx", triangle, "fileFormatVersion: 2\nModelImporter:\n  animationType: 3\n  avatarSetup: 1\n")])
    await call("command", id="core.ImportModel", paths=[str(missing)])
    consent = await until(lambda: ui("このアプリで利用できるアバターです"), "No Humanoid avatar selection")
    await call("control", id=consent["id"], action="set", value=True)
    load = await ui("読み込む", "読み込む")
    await call("control", id=load["id"], action="activate")
    state = await until(finished_import, "Missing bone validation did not finish")
    assert state["dialog"], state
    assert "必須ボーン" in state["status"] and "Hips" in state["status"], state
    assert state["selectedOwner"] == owner and state["undo"] == prior["undo"] and state["redo"] == prior["redo"]
    assert (await call("state", section="scene"))["Objects"] == scene["Objects"]
    await click("キャンセル", "キャンセル")
    assert (await call("state", section="materials"))["items"]
    assert (await call("tracks", owner=owner))["items"]
    await call("select", owner="scene", track=camera["id"])
    for section in ["timeline", "audio", "render", "physics", "extensions", "project", "document"]:
        assert await call("state", section=section)
    project_page = await call("state", section="project", pointer="/sceneMotion/tracks", limit=1)
    assert len(project_page["items"]) == 1 and project_page["nextOffset"] == 1
    path = directory / "test.avaproject"
    curve = {"Custom": True, "First": {"X": 0.25, "Y": 0.1}, "Second": {"X": 0.75, "Y": 0.9}}
    current = await call("keys", **handle)
    curve_edit = {**edit, "Revision": current["revision"], "Curves": "Replace", "Value": {**value, "Curves": [curve]}}
    await call("edit_keys", document=current["document"], edits=[curve_edit])

    def curves_by_frame(keys):
        return {row["frame"]: row["value"]["Curves"] for row in keys["items"]}

    original_curves = curves_by_frame(await call("keys", **handle))
    assert original_curves[frame][0]["Custom"]
    assert None in original_curves.values()
    await call("command", id="core.SaveAs", paths=[str(path)])
    assert path.is_file() and not (await call("state", section="document"))["modified"]
    await until(lambda: wpf_window(path.name + " — AvaAvaDance"), "Saved filename missing from title")
    await call("command", id="core.New")
    assert not (await call("state", section="scene"))["Objects"]
    opened = await call("command", id="core.Open", paths=[str(path)])
    assert not opened.get("unusedPaths") and not opened["dialog"]
    assert curves_by_frame(await call("keys", **handle)) == original_curves
    assert (await call("state", section="scene"))["Objects"][0]["Id"] == owner
    current = await call("keys", **handle)
    edit.update(Frame=19, Revision=current["revision"])
    await call("edit_keys", document=current["document"], edits=[edit])
    await until(lambda: wpf_window(path.name + " * — AvaAvaDance"), "Edited document missing the unsaved mark")
    pending = await call("command", id="core.Open", paths=[str(path)])
    assert pending["dialog"] and pending["unusedPaths"]
    await click("キャンセル", "キャンセル")
    assert (await call("state", section="document"))["modified"]
    await call("command", id="core.Open")
    discard = await ui("保存しない", "保存しない")
    reopened = await call("control", id=discard["id"], action="activate", paths=[str(path)])
    assert not reopened.get("unusedPaths") and not (await call("state", section="document"))["modified"]
    bad_file = directory / "broken.avaproject"
    bad_file.write_bytes(b"invalid archive")
    assert (await session.call_tool("ava_command", {"id": "core.Open", "paths": [str(bad_file)]})).isError
    assert (await call("state"))["projectPath"] == str(path)
    print("Passed avatar import, state sections and project save/new/reopen", flush=True)

    audio = directory / "beat.wav"
    with wave.open(str(audio), "wb") as sound:
        sound.setparams((1, 2, 44100, 0, "NONE", "not compressed"))
        sound.writeframes(bytes(44100 * 2))
    await call("command", id="core.LoadWave", paths=[str(audio)])

    async def audio_loaded():
        return (await call("state", section="audio"))["samples"] == 44100

    await until(audio_loaded, "WAV not loaded")
    assert (await call("transport", action="play"))["playing"]
    assert not (await call("transport", action="stop"))["playing"]
    for cmd, suffix in [("SaveMotion", ".avamotion"), ("ExportImage", ".png")]:
        output = directory / ("frame" + suffix)
        await call("command", id="core." + cmd, paths=[str(output)])
        if cmd == "ExportImage":
            await click("OK", "OK")
        assert output.stat().st_size > 0
    movie = directory / "clip.mp4"
    await call("command", id="core.ExportMp4", paths=[str(movie)])
    for field in (await call("ui", query="TextField"))["items"]:
        if field["type"] == "TextField":
            await call("control", id=field["id"], action="set", value="0")
    await click("OK", "OK")

    async def exported():
        result = await call("state")
        assert not result["exportError"], result
        return not result["exporting"] and movie.is_file()

    await until(exported, "MP4 did not finish")
    assert movie.stat().st_size > 0
    print("Passed WAV, playback, AvaAvaDance motion/PNG export and MP4 rendering", flush=True)

    async def check_window_capture(hwnd):
        data = await call("native_image", window=hwnd)
        with Image.open(io.BytesIO(data)) as image:
            assert image.format == "PNG" and max(image.size) <= 1600
            inside = image.crop((image.width // 10, image.height // 5,
                                 image.width * 9 // 10, image.height * 4 // 5)).convert("RGB")
            assert inside.getcolors(8) is None, "WPF window capture contains no control detail"

    await check_window_capture(desktop["window"])
    await call("command", id="core.OperationPanel")
    panel = await until(lambda: wpf_window("操作パネル"), "WPF operation window did not open")
    await check_window_capture(panel["window"])
    await call("native_control", window=panel["window"], control="root", action="close")
    print("Passed nonblank native main and newly opened WPF operation window capture", flush=True)

    await call("command", id=ext)
    assignment = await until(lambda: wpf_window("AvaAvaEffect - エフェクトファイル割り当て"), "No native extension window")
    hwnd = assignment["window"]
    async def cancel_button():
        controls = (await call("native_ui", window=hwnd, limit=128))["items"]
        return next((e for e in controls if e["name"] == "キャンセル" and e["enabled"] and "invoke" in e["actions"]), None)
    cancel = await until(cancel_button, "No native effect assignment Cancel button")
    await call("native_input", window=hwnd, control=cancel["id"], kind="keyDown", virtual_key=9)
    await call("native_input", window=hwnd, control=cancel["id"], kind="keyUp", virtual_key=9)
    assert (await call("native_image", window=hwnd)).startswith(b"\x89PNG")
    await call("native_control", window=hwnd, control=cancel["id"], action="click")

    async def closed():
        return not any(w["window"] == hwnd for w in (await call("native_ui"))["windows"])

    await until(closed, "Native extension window did not close")
    await check_avatar_dependencies(call, until, ui, click, directory, fixture, finished_import)
    for i, source in enumerate(vrm_files):
        await call("command", id="core.New")
        await call("command", id="core.ToggleBookmark")
        await call("command", id="core.ImportModel", paths=[str(source)])

        async def imported():
            state = await call("state")
            return not state["importing"] and state["modelMode"]

        await until(imported, f"Desktop VRM import failed for {source.name}")
        scene = (await call("state", section="scene"))["Objects"]
        assert len(scene) == 1 and (await call("state", section="timeline"))["bookmarks"] == [0]
        dest = directory / f"avatar-{i}.avaproject"
        await call("command", id="core.SaveAs", paths=[str(dest)])
        await call("command", id="core.New")
        await call("command", id="core.Open", paths=[str(dest)])
        assert (await call("state", section="scene"))["Objects"] == scene
        print(f"Passed desktop VRM import and project round trip: {source.name}", flush=True)
    await call("command", id="core.Quit")
    print("Passed native extension control, screenshot and quit", flush=True)


async def check_avatar_dependencies(call, until, ui, click, directory, humanoid_package, finished_import):
    model, prefab, material, texture, unused, included, damaged = [str(i) * 32 for i in range(1, 8)]

    def package(name, assets):
        path = directory / (name + ".unitypackage")
        with tarfile.open(path, "w:gz", format=tarfile.USTAR_FORMAT) as archive:
            for guid, filename, payload in assets:
                members = [("pathname", ("Assets/" + filename).encode()), ("asset", payload)]
                if filename.endswith(".fbx"):
                    members.append(("asset.meta", skeleton_meta))
                for member, data in members:
                    info = tarfile.TarInfo(guid + "/" + member)
                    info.size = len(data)
                    archive.addfile(info, io.BytesIO(data))
        return str(path)

    if (await call("command", id="core.New"))["dialog"]:
        await click("保存しない", "保存しない")
    renderer = ("--- !u!1 &1\nGameObject:\n  m_Name: Triangle\n--- !u!137 &2\nSkinnedMeshRenderer:\n"
                "  m_GameObject: {fileID: 1}\n  m_Mesh: {fileID: 4300000, guid: "+model+", type: 3}\n"
                "  m_Materials:\n  - {fileID: 2100000, guid: "+material+", type: 2}\n"
                "  - {fileID: 2100000, guid: "+included+", type: 2}\n")
    data = ("Material:\n  m_Name: Extra\n  m_Shader: {fileID: 46}\n  m_SavedProperties:\n    m_TexEnvs:\n"
            "    - _MainTex:\n        m_Texture: {fileID: 2800000, guid: "+texture+", type: 3}\n")
    tga = bytes([0, 0, 10, 0, 0, 0, 0, 0, 0, 0, 0, 0, 2, 0, 2, 0, 24, 0, 131, 0, 129, 255])
    with tarfile.open(humanoid_package, "r:gz") as archive:
        skeleton = archive.extractfile("1" * 32 + "/asset").read()
        skeleton_meta = archive.extractfile("1" * 32 + "/asset.meta").read()
    avatar = package("external", [(model, "Triangle.fbx", skeleton),
                                  (prefab, "Triangle.prefab", renderer.encode()),
                                  (included, "Included.mat", data.replace("Extra", "Included").replace(texture, damaged).encode()),
                                  (damaged, "Included.tga", tga[:18] + bytes([132]) + tga[19:])])
    picker = await until(lambda: ui("モデル読込", "モデル読込", True), "Model import remained disabled")
    await call("control", id=picker["id"], action="activate", paths=[avatar])
    consent = await until(lambda: ui("このアプリで利用できるアバターです"), "No avatar selection")
    await call("control", id=consent["id"], action="set", value=True)
    await click("読み込む", "読み込む")
    await until(finished_import, "Avatar with damaged texture did not finish loading")
    await click("不足の詳細", "不足の詳細")
    assert await ui(material)
    assert await ui(damaged) and await ui("画像をデコードできません")
    png = base64.b64decode("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAAC0lEQVR4nGP4DwQACfsD/fteaysAAAAASUVORK5CYII=")
    supplement = package("supplement", [(material,"Extra.mat",data.encode()), (texture,"Extra.png",png),
                                         (damaged,"Included.tga",tga), (unused,"Unused.png",png)])
    button = await ui("取得済みのパッケージを追加…", "取得済みのパッケージを追加…")
    await call("control", id=button["id"], action="activate", paths=[supplement])

    async def applied():
        return "モデルに追加しました" in (await call("state"))["status"]

    await until(applied, "Supplement was not applied")
    assert (await ui("shader-add"))["label"] == "シェーダー追加"
    path = str(directory / "supplemented.avaproject")
    await call("command", id="core.SaveAs", paths=[path])
    await call("command", id="core.New")
    await call("command", id="core.Open", paths=[path])
    restored = {a["guid"] for a in (await call("state", section="project", pointer="/assets"))["items"]}
    assert {material, texture, damaged} <= restored and unused not in restored
    assert (await ui("shader-add"))["label"] == "シェーダー追加"
    print("Passed missing material notice, supplemental material/texture application and project restore", flush=True)


async def main():
    exe = Path(sys.argv[1]).resolve() if len(sys.argv) > 1 else ROOT / "Builds" / "Windows" / "AvaAvaDance.exe"
    with tempfile.TemporaryDirectory(prefix="ava-mcp-") as tmp:
        directory = Path(tmp)
        player = subprocess.Popen([str(exe), "-avaSmokeOutput", tmp, "-logFile", str(directory / "player.log")])
        try:
            params = StdioServerParameters(command=str(exe), args=["--mcp"], env={
                "PATH": str(Path(os.environ["SystemRoot"]) / "System32"),
                "DOTNET_ROOT": str(directory / "no-dotnet"),
            })
            async with stdio_client(params) as (reader, writer), ClientSession(reader, writer) as session:
                await exercise(session, player.pid, directory, [Path(arg).resolve(strict=True) for arg in sys.argv[2:]])
            assert await asyncio.to_thread(player.wait, 15) == 0
        finally:
            if player.poll() is None:
                player.terminate()
                player.wait(timeout=10)


if __name__ == "__main__":
    asyncio.run(main())
