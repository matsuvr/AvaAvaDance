"""Exercise material insertion and gap editing in the Windows workspace."""
from ctypes import byref, windll
from ctypes.wintypes import DWORD, HWND, POINT
from pathlib import Path
import io
import math
import os
import subprocess
import sys
import tarfile
import time

from check_main_window import bounds as window_bounds, launch, monitor, other_display, user
from desktop_mcp import connect_mcp
from make_inbetween_fixture import bones, fbx as humanoid_fbx, meta
from make_spring_bone_fixture import make_fixture


def make_motion_inputs(directory):
    bvh = directory / "tilt.bvh"
    frame = []

    def hierarchy(parent):
        for index, name, p, (x, y, z) in bones:
            if p != parent:
                continue
            yield ("ROOT " if parent == 0 else "JOINT ") + name
            yield "{"
            yield f"OFFSET {x} {y} {z}"
            if parent == 0:
                yield "CHANNELS 6 Xposition Yposition Zposition Zrotation Xrotation Yrotation"
                frame.extend([x, y, z])
            else:
                yield "CHANNELS 3 Zrotation Xrotation Yrotation"
            frame.extend([35 if name == "Head" else 0, 0, 0])
            yield from hierarchy(index)
            if not any(b[2] == index for b in bones):
                yield "End Site\n{\nOFFSET 0 0.05 0\n}"
            yield "}"

    text = "\n".join(["HIERARCHY", *hierarchy(0), "MOTION", "Frames: 1", "Frame Time: 0.0333333333", " ".join(map(str, frame))])
    bvh.write_text(text, encoding="ascii")
    missing = directory / "missing-hand.bvh"
    missing.write_text(text.replace("JOINT LeftHand", "JOINT Prop"), encoding="ascii")
    fbx = directory / "hip-take.fbx"
    take = """ AnimationStack: 800, "AnimStack::Move", "" {
 Properties70: {
 P: "LocalStart", "KTime", "Time", "",0
 P: "LocalStop", "KTime", "Time", "",4618615800
 }
 }
 AnimationLayer: 801, "AnimLayer::Base", "" { }
 AnimationCurveNode: 802, "AnimCurveNode::T", "" {
 Properties70: {
 P: "d|X", "Number", "", "A",0
 P: "d|Y", "Number", "", "A",1
 P: "d|Z", "Number", "", "A",0
 }
 }
 AnimationCurve: 803, "AnimCurve::X", "" {
 KeyVer: 4008
 KeyTime: *2 { a: 0,4618615800 }
 KeyValueFloat: *2 { a: 0,0.25 }
 KeyAttrFlags: *1 { a: 24836 }
 KeyAttrDataFloat: *4 { a: 0,0,0,0 }
 KeyAttrRefCount: *1 { a: 2 }
 }
"""
    connections = """ C: "OO",801,800
 C: "OO",802,801
 C: "OP",802,300,"Lcl Translation"
 C: "OP",803,802,"d|X"
"""
    skeleton = humanoid_fbx.replace("Objects: {", "Objects: {\n" + take).replace("Connections: {", "Connections: {\n" + connections)
    fbx.write_text(skeleton.replace("Model::Triangle", "Model::Head"), encoding="ascii")
    fbx.with_suffix(".fbx.meta").write_text(meta.replace("boneName: Head\n", "boneName: Head 1\n"), encoding="ascii")
    prefixed = directory / "prefixed.fbx"
    prefixed.write_text(skeleton.replace("Model::", "Model::Performer_01_"), encoding="ascii")
    broken = directory / "misplaced-hand.fbx"
    hand, _, elbow, _ = next(b for b in bones if b[1] == "LeftHand")
    broken.write_text(skeleton.replace(f' C: "OO",{hand},{elbow}', f' C: "OO",{hand},300'), encoding="ascii")
    package = directory / "two-clips.unitypackage"
    long_clip = directory / "long.anim"
    root_only = directory / "root-only.anim"
    camera = directory / "camera.anim"
    with tarfile.open(package, "w:gz", format=tarfile.USTAR_FORMAT) as archive:
        for index, (name, end) in enumerate((("Idle", ".5"), ("Step", ".1")), 1):
            clip = f"""%YAML 1.1
%TAG !u! tag:unity3d.com,2011:
--- !u!74 &7400000
AnimationClip:
  m_Name: {name}
  m_FloatCurves:
  - curve:
      m_Curve:
      - serializedVersion: 3
        time: 0
        value: 0
      - serializedVersion: 3
        time: {end}
        value: 0.25
    attribute: RootT.x
    path:
    classID: 95
"""
            if name == "Idle":
                root_only.write_text(clip, encoding="ascii")
                camera.write_text(clip.replace("RootT.x", "field of view").replace("classID: 95", "classID: 20"), encoding="ascii")
            else:
                clip += clip[clip.index("  - curve:"):].replace("RootT.x", "Head Nod Down-Up")
                long_clip.write_text(clip.replace("time: .1", "time: 600.6667"), encoding="ascii")
            clip += "  m_SampleRate: 30\n"
            for member, content in (("pathname", f"Assets/Motion/{name}.anim"), ("asset", clip)):
                entry = tarfile.TarInfo(f"{index:032x}/{member}")
                data = content.encode("ascii")
                entry.size = len(data)
                archive.addfile(entry, io.BytesIO(data))
    return bvh, fbx, prefixed, long_clip, package, [missing, broken, root_only, camera]


def drop_file(hwnd, bounds, path, expected_effect="Copy"):
    x, y, width, height = bounds
    assert min(width, height) > 4, bounds
    def drop_point():
        scale = user.GetDpiForWindow(hwnd) / 96
        pt = POINT(round((x + width / 2) * scale), round((y + height / 2) * scale))
        assert user.ClientToScreen(HWND(hwnd), byref(pt))
        return pt
    old = POINT()
    assert user.GetPhysicalCursorPos(byref(old))
    user.WindowFromPhysicalPoint.argtypes = [POINT]
    user.WindowFromPhysicalPoint.restype = HWND
    app = DWORD()
    user.GetWindowThreadProcessId(HWND(hwnd), byref(app))
    script = """
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Windows.Forms
$source = [System.Windows.Forms.Form]::new()
$source.FormBorderStyle = 'None'
$source.ShowInTaskbar = $false
$source.TopMost = $true
$source.Text = "AvaAvaDance file drop source $PID"
$data = [System.Windows.Forms.DataObject]::new()
$files = [System.Collections.Specialized.StringCollection]::new()
$files.AddRange($env:AVA_TEST_DROP_PATH.Split('|'))
$data.SetFileDropList($files)
$script:effect = 'None'
$source.add_MouseDown({
    $script:effect = $source.DoDragDrop($data, [System.Windows.Forms.DragDropEffects]::Copy)
    $source.Close()
})
try {
    [System.Windows.Forms.Application]::Run($source)
    if ($script:effect -ne $env:AVA_TEST_DROP_EFFECT) { throw "The target returned $script:effect" }
} finally { $source.Dispose() }
"""
    topmost = user.GetWindowLongW(HWND(hwnd), -20) & 8
    original = window_bounds(hwnd)
    moved = False
    try:
        foreground = user.GetWindowThreadProcessId(HWND(user.GetForegroundWindow()), None)
        thread = windll.kernel32.GetCurrentThreadId()
        attached = user.AttachThreadInput(thread, foreground, True)
        try:
            user.SetForegroundWindow(HWND(hwnd))
            assert user.BringWindowToTop(HWND(hwnd))
            assert user.SetWindowPos(HWND(hwnd), HWND(-1), 0, 0, 0, 0, 3)
        finally:
            if attached:
                user.AttachThreadInput(thread, foreground, False)
        time.sleep(.1)
        display = monitor(hwnd)
        for area in [None, display, other_display(display.device)]:
            if area:
                moved = True
                user.SetWindowPos(HWND(hwnd), HWND(-1), area.work.left + 8, area.work.top + 8, 0, 0, 1)
                time.sleep(.3)
            target = drop_point()
            pid = DWORD()
            user.GetWindowThreadProcessId(user.WindowFromPhysicalPoint(target), byref(pid))
            if pid.value == app.value:
                break
        else:
            raise AssertionError(("window does not own drop point", original, bounds, target.x, target.y, pid.value))
        with subprocess.Popen(["powershell.exe", "-NoProfile", "-NonInteractive", "-STA", "-Command", script],
                              env=dict(os.environ, AVA_TEST_DROP_PATH="|".join(map(str, path)) if isinstance(path, tuple) else str(path),
                                       AVA_TEST_DROP_EFFECT=expected_effect),
                              creationflags=subprocess.CREATE_NO_WINDOW,
                              stdout=subprocess.PIPE, stderr=subprocess.STDOUT) as drag:
            try:
                deadline = time.monotonic() + 15
                user.FindWindowW.restype = HWND
                title = f"AvaAvaDance file drop source {drag.pid}"
                while not (source := user.FindWindowW(None, title)) or not user.IsWindowVisible(source):
                    if drag.poll() is not None or time.monotonic() > deadline:
                        raise AssertionError(("OLE drag source did not start", path))
                    time.sleep(.025)
                area = monitor(hwnd).work
                assert user.SetWindowPos(HWND(hwnd), HWND(-2), 0, 0, 0, 0, 0x13)
                for dx, dy in [(80, 0), (-80, 0), (0, 80), (0, -80)]:
                    sx, sy = target.x + dx, target.y + dy
                    if not (area.left + 16 <= sx < area.right - 16 and area.top + 16 <= sy < area.bottom - 16):
                        continue
                    assert user.SetWindowPos(HWND(source), HWND(-1), sx - 16, sy - 16, 32, 32, 0)
                    deadline = time.monotonic() + 1
                    while time.monotonic() < deadline:
                        left, top, width, height = window_bounds(source)
                        start = POINT(left + width // 2, top + height // 2)
                        if user.WindowFromPhysicalPoint(start) == source:
                            break
                        user.BringWindowToTop(HWND(source))
                        time.sleep(.05)
                    else:
                        continue
                    break
                else:
                    raise AssertionError(("OLE drag source is obscured", window_bounds(source), target.x, target.y))
                assert user.SetPhysicalCursorPos(start.x, start.y)
                user.mouse_event(2, 0, 0, 0, 0)
                try:
                    time.sleep(.15)
                    for n in range(1, 9):
                        assert user.SetPhysicalCursorPos(round(start.x + (target.x - start.x) * n / 8), round(start.y + (target.y - start.y) * n / 8))
                        time.sleep(.04)
                    time.sleep(.15)
                finally:
                    user.mouse_event(4, 0, 0, 0, 0)
                drag.wait(timeout=5)
                assert drag.returncode == 0, ("OLE file drop failed", path, bounds, drag.stdout.read().decode("mbcs", errors="replace"))
            finally:
                if drag.poll() is None:
                    drag.kill()
    finally:
        user.SetPhysicalCursorPos(old.x, old.y)
        if moved:
            user.SetWindowPos(HWND(hwnd), None, *original, 0x14)
        user.SetWindowPos(HWND(hwnd), HWND(-1 if topmost else -2), 0, 0, 0, 0, 3)


def check(application, directory):
    avatar = directory / "dancer.vrm"
    pose = directory / "anchor.avapose"
    project = directory / "intervals.avaproject"
    make_fixture(avatar, motion=True)
    bvh, fbx, prefixed, long_clip, package, invalid = make_motion_inputs(directory)
    with connect_mcp(application) as api:
        def connect(hwnd):
            pid = DWORD()
            user.GetWindowThreadProcessId(hwnd, byref(pid))
            api.call("connect", pid=pid.value)

        def wait_for(read):
            deadline = time.monotonic() + 45
            while time.monotonic() < deadline:
                value = read()
                if value:
                    return value
                time.sleep(.1)
            raise AssertionError(api.call("state"))

        def controls(query):
            return api.call("ui", query=query, limit=256)["items"]

        def named(name):
            return next(row for row in controls(name) if row["name"] == name)

        def check_workspace_enabled(action):
            for surface in ("viewport", "timeline"):
                assert named(surface)["enabled"], f"{surface} disabled after {action}"

        def command(name, *paths):
            return api.call("command", id="core." + name, paths=[str(path) for path in paths])

        def activate(row):
            return api.call("control", id=row["id"], action="activate")

        def head_track(owner):
            tracks = api.call("tracks", owner=owner, limit=256)["items"]
            return next(t["id"] for t in tracks if t["name"].lower() == "head")

        def head_angle(owner, track, frame):
            q = api.call("sample", owner=owner, track=track, frame=frame)["Rotation"]
            axis = math.sqrt(q["X"]**2 + q["Y"]**2 + q["Z"]**2)
            return math.degrees(2 * math.atan2(axis, abs(q["W"])))

        def gap_button(row, action_label):
            label = next(item for item in controls(avatar.stem) if item["parent"] == row["id"])
            name_right = label["bounds"][0] + label["bounds"][2] - row["bounds"][0]
            api.call("transport", action="seek", frame=0)
            for offset in (12, 24, 48, 96):
                api.call("input", id=row["id"], kind="down", x=name_right + offset, y=row["bounds"][3] / 2)
                state = api.call("state")
                if state["dialog"]:
                    assert 0 < state["frame"] < 12, state
                    return next(button for button in controls(action_label) if button["type"] == "Button")
            raise AssertionError("Clicking the blank summary range did not open the transition dialog.")

        def motion_spans():
            state = api.call("state", section="project")
            return {m["id"]: m.get("materialSpans") or [] for m in [state, *state["others"]]}

        def selected_owner(exclude=None):
            state = api.call("state")
            if state["modelMode"] and state["selectedOwner"] != exclude:
                return state["selectedOwner"]

        with launch(application, directory, "materials") as hwnd:
            connect(hwnd)
            command("ImportModel", avatar)
            first = wait_for(selected_owner)
            head = head_track(first)
            hips = next(t["id"] for t in api.call("tracks", owner=first, limit=256)["items"] if t["name"].lower() == "hips")
            api.call("transport", action="seek", frame=6)
            vrma = directory / "dancer.vrma"
            command("SaveVrma", vrma)
            command("LoadMotion", vrma)
            api.call("transport", action="undo")
            loaded = command("LoadMotion", long_clip)
            assert "6～18026 フレーム" in loaded["status"], loaded
            api.call("transport", action="undo")
            partial = directory / "missing-foot.vrma"
            partial.write_bytes(vrma.read_bytes().replace(b'"leftFoot"', b'"leftProp"'))

            def rejected(action, source):
                state = api.call("state")
                keys = api.call("keys", owner=first, track=head)["items"]
                try:
                    action()
                except RuntimeError as error:
                    assert "Humanoid" in str(error), (source, error)
                else:
                    raise AssertionError(f"Accepted non-Humanoid motion: {source}")
                after = api.call("state")
                assert all(after[k] == state[k] for k in ("frame", "selectedOwner", "undo", "redo")), after
                assert api.call("keys", owner=first, track=head)["items"] == keys
                assert motion_spans() == {first: []}

            for source in [*invalid, partial]:
                rejected(lambda: command("LoadMotion", source), source)
            for source in [*invalid[:2], package]:
                command("InsertMotionMaterial", source)
                wait_for(lambda: controls("material-first"))
                rejected(lambda: activate(named("material-insert")), source)
                activate(next(row for row in controls("キャンセル") if row["type"] == "Button"))
            for source, last, track in ((bvh, 6, head), (fbx, 9, hips), (prefixed, 9, hips), (package, 9, hips)):
                history = api.call("state")["undo"]
                original = api.call("keys", owner=first, track=track)["items"]
                command("InsertMotionMaterial", source)
                wait_for(lambda: controls("material-first"))
                assert named("material-first")["value"] == 6
                if source == package:
                    pick = named("material-source")
                    assert pick["choices"] == ["Assets/Motion/Idle.anim", "Assets/Motion/Step.anim"], pick
                    api.call("control", id=pick["id"], action="set", value=pick["choices"][1])
                activate(named("material-sizing"))
                activate(named("material-insert"))
                wait_for(lambda: not api.call("state")["dialog"])
                check_workspace_enabled(f"inserting {source.name}")
                assert motion_spans() == {first: [{"first": 6, "last": last}]}, motion_spans()
                if source == bvh:
                    assert abs(head_angle(first, head, 6) - 35) < .1
                else:
                    def position(frame):
                        p = api.call("sample", owner=first, track=hips, frame=frame)["Position"]
                        return (p["X"], p["Y"], p["Z"])
                    assert math.dist(position(6), position(last)) > .01
                assert api.call("state")["undo"] == history + 1
                api.call("transport", action="undo")
                check_workspace_enabled(f"undoing {source.name}")
                assert motion_spans() == {first: []}
                assert api.call("keys", owner=first, track=track)["items"] == original
            api.call("transport", action="seek", frame=0)
            snapshot = api.call("keys", owner=first, track=head)
            value = dict(snapshot["current"], Rotation=dict(X=0, Y=.5, Z=0, W=math.sqrt(.75)))
            chains = api.call("motion_context", owner=first, startFrame=0, endFrame=0, keyLimit=0)["ik"]
            assert len(chains) >= 2, chains
            names = {t["id"]: t["name"] for t in api.call("tracks", owner=first, limit=256)["items"]}
            switch = chains[0]["switchTrack"]
            state = api.call("keys", owner=first, track=switch)
            disabled = [names[chains[0]["handle"]]]
            api.call("edit_keys", document=snapshot["document"], edits=[
                dict(Owner=first, Track=head, Frame=0, Revision=snapshot["revision"], Value=value),
                dict(Owner=first, Track=switch, Frame=0, Revision=state["revision"],
                     Value=dict(state["current"], DisabledIK=disabled, Hidden=True))])
            saved = command("SavePose", pose)
            assert pose.is_file() and pose.stat().st_size > 0, (pose, saved, api.call("state"))
            native_motion = directory / "other-actor.avamotion"
            command("SaveMotion", native_motion)
            api.call("transport", action="undo")
            command("ImportModel", avatar)
            second = wait_for(lambda: selected_owner(first))
            second_head = head_track(second)
            previous = api.call("keys", owner=second, track=second_head)["items"]
            history = api.call("state")["undo"]
            command("LoadMotion", native_motion)
            assert head_track(second) == second_head and api.call("state")["undo"] == history + 1
            assert api.call("keys", owner=second, track=second_head)["items"] != previous
            api.call("transport", action="undo")
            assert api.call("keys", owner=second, track=second_head)["items"] == previous
            api.call("transport", action="seek", frame=12)
            original_switch = api.call("sample", owner=first, track=switch, frame=12)
            history = api.call("state")["undo"]
            drop_file(hwnd, named("viewport")["bounds"], directory / "missing.avapose", expected_effect="None")
            assert not api.call("state")["dialog"]
            unsupported = directory / "unsupported.VPD"
            unsupported.write_bytes(pose.read_bytes())
            drop_file(hwnd, named("viewport")["bounds"], unsupported)
            wait_for(lambda: "VPD" in api.call("state")["status"])
            assert not api.call("state")["dialog"] and api.call("state")["undo"] == history
            drop_file(hwnd, named("viewport")["bounds"], (pose, bvh))
            wait_for(lambda: "1件ずつ" in api.call("state")["status"])
            assert not api.call("state")["dialog"] and api.call("state")["undo"] == history
            first_row = next(r for r in controls("material-summary-row") if r["bounds"][3] > 0)
            for surface in ("viewport", "timeline", "material-summary-row"):
                bounds = (first_row if surface == "material-summary-row" else named(surface))["bounds"]
                print(f"OLE file drop to {surface} at client bounds {bounds}", flush=True)
                drop_file(hwnd, bounds, pose)
                wait_for(lambda: api.call("state")["dialog"])
                dropped = named("material-first")["value"]
                if surface == "viewport":
                    assert dropped == 12
                if surface == "material-summary-row":
                    assert named("material-target-" + first)["value"] and not named("material-target-" + second)["value"]
                assert any(item.get("label") == pose.name for item in controls(pose.name))
                activate(next(row for row in controls("キャンセル") if row["type"] == "Button"))
                wait_for(lambda: not api.call("state")["dialog"])
                assert api.call("state")["undo"] == history
                assert api.call("state")["frame"] == 12 and api.call("state")["selectedOwner"] == second
                if surface != "viewport":
                    api.call("input", id=first_row["id"], kind="down", x=bounds[2] / 2, y=first_row["bounds"][3] / 2)
                    assert abs(api.call("state")["frame"] - dropped) <= 1
                    api.call("input", id=controls("material-summary-row")[1]["id"], kind="down", x=8, y=first_row["bounds"][3] / 2)
                    api.call("transport", action="seek", frame=12)
            command("InsertMotionMaterial", pose)
            assert named("material-first")["value"] == 12 and named("material-sizing")["value"]
            activate(named("material-target-" + first))
            activate(named("material-insert"))
            wait_for(lambda: not api.call("state")["dialog"])
            check_workspace_enabled(f"inserting {pose.name}")
            expected = {owner: [{"first": 12, "last": 12}] for owner in (first, second)}
            assert motion_spans() == expected, motion_spans()
            inserted_switch = api.call("sample", owner=first, track=switch, frame=12)
            assert inserted_switch["DisabledIK"] == disabled and inserted_switch["Hidden"] == original_switch["Hidden"]
            assert api.call("state")["undo"] == history + 1
            api.call("transport", action="undo")
            check_workspace_enabled(f"undoing {pose.name}")
            assert motion_spans() == {first: [], second: []}
            assert api.call("sample", owner=first, track=switch, frame=12) == original_switch
            api.call("transport", action="redo")
            assert motion_spans() == expected
            command("SaveAs", project)

        with launch(application, directory, "material-gaps") as hwnd:
            connect(hwnd)
            command("Open", project)
            wait_for(lambda: api.call("state")["projectPath"] == str(project))
            assert motion_spans() == expected
            rows = wait_for(lambda: [r for r in controls("material-summary-row") if r["bounds"][3] > 0])
            assert len(rows) == 2, rows
            for row, owner in zip(rows, (first, second)):
                api.call("input", id=row["id"], kind="down", x=8, y=row["bounds"][3] / 2)
                assert api.call("state")["selectedOwner"] == owner
            head = head_track(second)
            start = head_angle(second, head, 0)
            end = head_angle(second, head, 12)
            assert end - start > 40, (start, end)
            before = head_angle(second, head, 3)
            history = api.call("state")["undo"]
            blink = next(t["id"] for t in api.call("tracks", owner=second, limit=256)["items"]
                         if t["name"].lower().endswith("blink"))
            face = api.call("keys", owner=second, track=blink)
            api.call("edit_keys", document=face["document"], edits=[dict(
                Owner=second, Track=blink, Frame=6, Revision=face["revision"], Value=dict(face["current"], Weight=.6))])
            api.call("transport", action="seek", frame=6)
            command("MotionSuggestion")
            assert named("motion-suggestion-placement")["value"] == "前後のキーの間を埋める"
            assert named("motion-suggestion-first")["value"] == 1 and named("motion-suggestion-frames")["value"] == 11
            activate(named("motion-suggestion-cancel"))
            expressions = api.call("keys", owner=second, track=blink)["items"]
            command("InsertMotionMaterial", pose)
            fit = named("material-placement")
            api.call("control", id=fit["id"], action="set", value=fit["choices"][3])
            activate(named("material-insert"))
            wait_for(lambda: not api.call("state")["dialog"])
            assert api.call("keys", owner=second, track=blink)["items"] == expressions
            assert abs(head_angle(second, head, 6) - end) < .1
            api.call("transport", action="undo")
            api.call("transport", action="undo")
            far = api.call("keys", owner=second, track=head)
            api.call("edit_keys", document=far["document"], edits=[dict(
                Owner=second, Track=head, Frame=412, Revision=far["revision"], Value=value)])
            api.call("transport", action="seek", frame=200)
            command("MotionSuggestion")
            assert named("motion-suggestion-placement")["value"] == "前後のキーの間を埋める"
            assert named("motion-suggestion-frames")["value"] == 240 and named("motion-suggestion-first")["enabled"]
            assert 12 < named("motion-suggestion-first")["value"] <= 172
            activate(named("motion-suggestion-cancel"))
            api.call("transport", action="undo")
            for placement in (1, 2, 3):
                api.call("transport", action="seek", frame=6)
                command("InsertMotionMaterial", pose)
                mode = named("material-placement")
                assert len(mode["choices"]) == 4
                api.call("control", id=mode["id"], action="set", value=mode["choices"][placement])
                assert named("material-reduce")["enabled"] == (placement != 2)
                activate(named("material-insert"))
                wait_for(lambda: not api.call("state")["dialog"])
                assert api.call("state")["undo"] == history + 1
                assert motion_spans()[first] == expected[first]
                assert abs(head_angle(second, head, 0) - start) < .01
                assert abs(head_angle(second, head, 12) - end) < .01
                assert abs(head_angle(second, head, 6) - end) < .1
                if placement == 2:
                    api.call("transport", action="seek", frame=7)
                    command("MotionSuggestion")
                    assert named("motion-suggestion-first")["value"] == 7
                    assert named("motion-suggestion-frames")["value"] == 5
                    activate(named("motion-suggestion-cancel"))
                if placement == 3:
                    assert abs(head_angle(second, head, 1) - end) < .1
                    assert abs(head_angle(second, head, 11) - end) < .1
                api.call("transport", action="undo")
                assert motion_spans() == expected
                assert abs(head_angle(second, head, 3) - before) < .01
            snapshot = api.call("keys", owner=second, track=head)
            edit = dict(Owner=second, Track=head, Frame=11, Revision=snapshot["revision"], Value=value)
            api.call("edit_keys", document=snapshot["document"], edits=[edit])
            activate(gap_button(rows[1], "カーブでつなぐ"))
            assert (named("connection-first")["value"], named("connection-last")["value"]) == (0, 11)
            activate(next(row for row in controls("キャンセル") if row["type"] == "Button"))
            api.call("transport", action="undo")
            activate(gap_button(rows[1], "カーブでつなぐ"))
            assert (named("connection-first")["value"], named("connection-last")["value"]) == (0, 12)
            activate(named("connection-apply"))
            curved = head_angle(second, head, 3)
            assert start + 1 < curved < end - 1 and abs(curved - before) > 1, (start, before, curved, end)
            assert abs(head_angle(second, head, 0) - start) < .01
            assert abs(head_angle(second, head, 12) - end) < .01
            assert api.call("state")["undo"] == history + 1
            api.call("transport", action="undo")
            assert abs(head_angle(second, head, 3) - before) < .01
            api.call("transport", action="redo")
            assert abs(head_angle(second, head, 3) - curved) < .01

            activate(gap_button(rows[1], "AI中割りでつなぐ"))
            assert (named("inbetween-first")["value"], named("inbetween-last")["value"]) == (0, 12)
            activate(next(row for row in controls("キャンセル") if row["type"] == "Button"))
            command("Save")
    print("PASS one-frame BVH, FBX take, packaged Humanoid clip selection, pose IK, native drops, sizing, multi-avatar insertion, stored spans, gap actions and undo/redo", flush=True)


if __name__ == "__main__":
    check(*(Path(arg).resolve() for arg in sys.argv[1:]))
