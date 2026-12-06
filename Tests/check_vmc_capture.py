"""Record OSC datagrams from loopback and a local interface, then reopen the resulting motion."""
from ctypes import byref
from ctypes.wintypes import DWORD
from pathlib import Path
import math
import socket
import struct
import sys
import time

from check_main_window import launch, user
from desktop_mcp import connect_mcp
from make_spring_bone_fixture import make_fixture


def osc_string(text):
    data = text.encode() + b"\0"
    return data + b"\0" * (-len(data) % 4)


def message(address, name=None, *values):
    tags = "," if name is None else ",s" + "f" * len(values)
    body = b"" if name is None else osc_string(name) + struct.pack(">" + "f" * len(values), *values)
    return osc_string("/VMC/Ext/" + address) + osc_string(tags) + body


def bundle(*messages):
    return b"#bundle\0" + struct.pack(">Q", 1) + b"".join(struct.pack(">I", len(m)) + m for m in messages)


def check(application, directory):
    local = next((item[4][0] for item in socket.getaddrinfo(socket.gethostname(), None, socket.AF_INET)
                  if not item[4][0].startswith("127.")), None)
    model = directory / "vmc.vrm"
    project = directory / "vmc.avaproject"
    make_fixture(model, motion=True)
    with connect_mcp(application) as api:
        def connect(hwnd):
            pid = DWORD()
            user.GetWindowThreadProcessId(hwnd, byref(pid))
            api.call("connect", pid=pid.value)

        def ui(name):
            return next(row for row in api.call("ui", query=name)["items"] if row["name"] == name)

        def click(name):
            api.call("control", id=ui(name)["id"], action="activate")

        def field(name, value):
            api.call("control", id=ui(name)["id"], action="set", value=value)

        def keys(track):
            return {k["frame"]: k["value"] for k in api.call("keys", owner=owner, track=track)["items"]}

        def loaded(predicate):
            deadline = time.monotonic() + 30
            while time.monotonic() < deadline:
                state = api.call("state")
                if not state["importing"] and predicate(state):
                    return state
                time.sleep(.1)
            raise AssertionError(state)

        with launch(application, directory, "capture") as hwnd:
            connect(hwnd)
            api.call("command", id="core.ImportModel", paths=[str(model)])
            owner = loaded(lambda state: state["modelMode"])["selectedOwner"]
            rows = api.call("tracks", owner=owner, limit=256)["items"]
            ids = {t["name"].lower(): t["id"] for t in rows}
            assert "hips" in ids, ids
            hips, root, blink, hand = [ids[n] for n in ("hips", "全ての親", "表情：blink", "lefthand")]
            start = 48
            snapshot = api.call("keys", owner=owner, track=hips)
            original = dict(snapshot["current"], Position=dict(X=0, Y=.25, Z=0))
            api.call("edit_keys", document=snapshot["document"], edits=[
                dict(Owner=owner, Track=hips, Frame=f, Revision=snapshot["revision"], Value=original)
                for f in (start, start + 300)])
            before = [keys(track) for track in (hips, root, blink, hand)]
            history = api.call("state")["undo"]
            api.call("transport", action="seek", frame=9)
            api.call("command", id="core.VmcCapture")
            assert ui("vmc-frame")["value"] == 9 and ui("vmc-port")["value"] == 39539
            with socket.socket(socket.AF_INET, socket.SOCK_DGRAM) as busy:
                busy.bind(("127.0.0.1", 0))
                port = busy.getsockname()[1]
                field("vmc-port", port)
                click("vmc-record")
                assert ui("vmc-record")["enabled"] and not ui("vmc-stop")["enabled"]
            click("vmc-record")
            click("vmc-stop")
            assert ui("vmc-record")["enabled"] and not ui("vmc-insert")["enabled"]
            click("vmc-record")
            with socket.socket(socket.AF_INET, socket.SOCK_DGRAM) as sender:
                def send(packet):
                    sender.sendto(packet, ("127.0.0.1", port))

                send(bundle(message("Bone/Pos", "LeftHand", 4, 5, 6, 0, 0, 0, 1), b"bad!"))
                send(message("Bone/Pos", "LeftHand", 0, 0, 0, 0, math.nan, 0, 1))
                send(bundle(message("Bone/Pos", "LastBone", 0, 0, 0, 0, 0, 0, 1),
                            message("Bone/Pos", "LeftHand", 0, 0, 0, 0, math.nan, 0, 1),
                            message("Root/Pos", "root", .1, 0, 0, 0, 0, 0, 1, 1, 1, 1, 0, 0, 0),
                            bundle(message("Bone/Pos", "Hips", .12, 1.08, 0, 0, 0, 0, 1),
                                   message("Blend/Val", "Blink", .75, 1), message("Blend/Apply"))))
                time.sleep(.16)
                final_pose = message("Bone/Pos", "Hips", .4, 1.15, 0, 0, 0, .6, .8)
                if local:
                    with socket.socket(socket.AF_INET, socket.SOCK_DGRAM) as lan_sender:
                        lan_sender.bind((local, 0))
                        lan_sender.sendto(final_pose, (local, port))
                else:
                    send(final_pose)
                send(message("Blend/Val", "Blink", .1))
                time.sleep(.08)
                click("vmc-stop")
                assert ui("vmc-insert")["enabled"], ui("vmc-status")
                assert api.call("state")["undo"] == history
                field("vmc-frame", 600000)
                click("vmc-insert")
                assert ui("vmc-insert")["enabled"] and api.call("state")["undo"] == history
                field("vmc-frame", start)
                click("vmc-insert")
            state = api.call("state")
            assert state["undo"] == history + 1 and state["frame"] == start, state
            captured = [keys(track) for track in (hips, root, blink, hand)]
            hip, base, face, ignored = captured
            assert ignored == before[3]
            assert abs(hip[start]["Position"]["X"] - .12) < .0001
            assert abs(hip[start]["Position"]["Y"] - .08) < .0001
            assert abs(base[start]["Position"]["X"] - .1) < .0001
            end = max(face) - 1
            duration = end - start + 1
            assert end >= start + 4 and abs(hip[end]["Rotation"]["Z"] - .6) < .0001
            assert hip[start + 300 + duration] == original and hip[start + duration] == original and face[start]["Weight"] == face[end]["Weight"] == .75
            api.call("transport", action="seek", frame=end)
            assert abs(api.call("keys", owner=owner, track=hips)["current"]["Position"]["X"] - .4) < .0001
            api.call("transport", action="undo")
            assert [keys(t) for t in (hips, root, blink, hand)] == before
            api.call("transport", action="redo")
            assert [keys(t) for t in (hips, root, blink, hand)] == captured
            api.call("command", id="core.VmcCapture")
            click("vmc-record")
            click("vmc-cancel")
            with socket.socket(socket.AF_INET, socket.SOCK_DGRAM) as released:
                released.bind(("127.0.0.1", port))
            assert api.call("state")["undo"] == history + 1
            api.call("command", id="core.SaveAs", paths=[str(project)])

        with launch(application, directory, "reopen") as hwnd:
            connect(hwnd)
            api.call("command", id="core.Open", paths=[str(project)])
            loaded(lambda state: state["projectPath"] == str(project))
            assert [keys(t) for t in (hips, root, blink, hand)] == captured
            api.call("transport", action="seek", frame=end)
            assert abs(api.call("keys", owner=owner, track=hips)["current"]["Rotation"]["Z"] - .6) < .0001
    print("PASS VMC loopback capture, timed root/bones/expressions, insertion, cancellation, undo/redo and cold reopen")
    print("PASS VMC capture on a local LAN interface" if local else "SKIP VMC LAN interface (none found)")


if __name__ == "__main__":
    check(*(Path(arg).resolve() for arg in sys.argv[1:]))
