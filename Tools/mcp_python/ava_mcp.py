# /// script
# requires-python = ">=3.10,<3.15"
# dependencies = ["mcp==1.30.0", "pywinauto==0.6.9", "pillow>=11,<13"]
# ///
"""AvaAvaDance MCP server. Start with uv run --script ava_mcp.py."""

import asyncio
import base64
import io
import json
import os
import socket
import struct
import subprocess
import sys
import time
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path
from typing import Annotated, Any, Literal

from mcp.server.fastmcp import FastMCP, Image
from mcp.types import ImageContent, TextContent
from pydantic import BaseModel, ConfigDict, Field

if __name__ == "__main__":
    sys.dont_write_bytecode = True

server = FastMCP("AvaAvaDance", instructions=(
    "Use ava_state for current status, ava_commands for menus, ava_ui for controls. "
    "File operations accept absolute paths on the app's machine. Read the returned status and dialog, "
    "and poll after imports/exports. Use ava_native_ui for separate extension windows. "
    "For motion editing, call ava_motion_context, ava_motion_compile, ava_motion_preview, then ava_motion_apply."
))
selected = None
Offset = Annotated[int, Field(ge=0)]
Limit = Annotated[int, Field(ge=1, le=256)]
Frame = Annotated[int, Field(ge=0, le=600000)]


def read_exact(stream, size):
    data = stream.read(size)
    if len(data) != size:
        raise ConnectionError("AvaAvaDance closed the connection.")
    return data


def rpc(instance, tool, args, timeout=55):
    data = json.dumps({"tool": tool, "args": args}, ensure_ascii=False, allow_nan=False).encode("utf-8")
    if len(data) > 4 * 1024**2:
        raise ValueError("Request exceeds 4 MiB. Split the edit into smaller batches.")
    with socket.create_connection(("127.0.0.1", instance["port"]), timeout=min(timeout, 2)) as sock:
        sock.settimeout(timeout)
        sock.sendall(instance["token"].encode("ascii") + struct.pack("<I", len(data)) + data)
        with sock.makefile("rb") as stream:
            size, = struct.unpack("<I", read_exact(stream, 4))
            if size > 16 * 1024**2:
                raise ValueError("Reply exceeds the bridge limit.")
            reply = json.loads(read_exact(stream, size))
    if "error" in reply:
        raise ValueError(reply["error"])
    return reply["result"]


def instances(pid=None):
    pattern = f"{pid}-*.json" if pid is not None else "*.json"
    paths = list((Path(os.environ["USERPROFILE"]) / ".avaavadance/Mcp").glob(pattern))
    paths.extend((Path(os.environ["LOCALAPPDATA"]) / "AvaAvaDance/Mcp").glob(pattern))

    def identify(path):
        try:
            item = json.loads(path.read_text(encoding="utf-8-sig"))
            if (item["protocol"] == 1 and not item.get("editor", False)
                    and rpc(item, "identify", {}, 0.6)["pid"] == item["pid"]):
                return item
        except (OSError, KeyError, ValueError, TypeError):
            pass
        return None

    if not paths:
        return []
    live = {}
    with ThreadPoolExecutor(max_workers=min(8, len(paths))) as probes:
        for item in probes.map(identify, paths):
            if item is not None:
                live.setdefault(item["pid"], item)
    return list(live.values())


def instance():
    global selected
    if selected is None:
        live = instances()
        if not live:
            raise ValueError("Start AvaAvaDance with ava_launch.")
        if len(live) != 1:
            raise ValueError("Several instances are open. Use ava_instances and ava_connect(pid).")
        selected = live[0]
    return selected


def call(tool, **args):
    try:
        return rpc(instance(), tool, args)
    except OSError as err:
        raise ConnectionError(f"Connection interrupted. Check ava_instances, then ava_connect. "
                              f"Inspect state before repeating an edit. {err}") from err


def public(item):
    return {"pid": item["pid"], "editor": False, "appPath": item["appPath"]}


@server.tool()
def ava_instances() -> dict:
    """List running AvaAvaDance desktop applications on this account."""
    return {"instances": [public(item) for item in instances()]}


@server.tool()
def ava_connect(pid: int) -> dict:
    """Select a live instance for this MCP client, including after a player restart."""
    global selected
    for item in instances(pid):
        if item["pid"] == pid:
            selected = item
            return public(item)
    raise ValueError("No live AvaAvaDance instance with that PID.")


@server.tool()
async def ava_launch() -> dict:
    """Open the bundled desktop application and connect to its new session."""
    global selected
    root = Path(__file__).resolve().parents[2]
    exe = root / "AvaAvaDance.exe"
    if not exe.is_file():
        exe = root / "Builds" / "Windows" / "AvaAvaDance.exe"
    if not exe.is_file():
        raise FileNotFoundError("Build the desktop application first.")
    player = subprocess.Popen([str(exe)], cwd=exe.parent, stdin=subprocess.DEVNULL, stdout=subprocess.DEVNULL,
                              stderr=subprocess.DEVNULL, creationflags=subprocess.DETACHED_PROCESS)
    deadline = time.monotonic() + 45
    while time.monotonic() < deadline:
        for item in await asyncio.to_thread(instances, player.pid):
            if item["pid"] == player.pid:
                selected = item
                return public(item)
        if player.poll() is not None:
            raise RuntimeError(f"Player exited with code {player.returncode}.")
        await asyncio.sleep(0.25)
    raise TimeoutError(f"Player {player.pid} has not published its endpoint. Check ava_instances before launching again.")


@server.tool()
def ava_state(section: Literal["summary", "document", "scene", "timeline", "audio", "render", "physics",
                               "extensions", "materials", "rig", "project"] = "summary",
              owner: str | None = None, offset: Offset = 0, limit: Limit = 64, pointer: str | None = None) -> dict:
    """Read live state. document includes unsaved changes, scene lists owner IDs, rig needs a model owner,
    materials is paginated, project is the saved-format snapshot without binary assets. Use a JSON
    Pointer to return a subtree, e.g. /sceneMotion/tracks in project. Selected arrays are paginated."""
    result = call("state", section=section, owner=owner, offset=offset, limit=limit, pointer=pointer)
    if isinstance(result, dict):
        return result
    return {"items": result} if isinstance(result, list) else {"value": result}


@server.tool()
def ava_commands(offset: Offset = 0, limit: Limit = 128) -> dict:
    """Discover registered core and extension menu command IDs, Japanese/English labels, enabled and checked states."""
    return call("commands", offset=offset, limit=limit)


@server.tool()
def ava_command(id: str, paths: list[str] | None = None) -> dict:
    """Run an enabled menu command. Supply ordered absolute paths for open/save dialogs requested by this step.
    Inspect dialog/status and unusedPaths. A subsequent confirmation may request paths on its own click."""
    return call("command", id=id, paths=paths)


@server.tool()
def ava_ui(query: str = "", offset: Offset = 0, limit: Limit = 64, all_elements: bool = False) -> dict:
    """Find visible workspace controls by label, type, name, tooltip, or window. Lists IDs, values,
    choices, enabled state and bounds in panel points. Set all_elements for unlabelled drawing surfaces
    and internal children. Modal dialogs are listed while open."""
    return call("ui", query=query, offset=offset, limit=limit, all_elements=all_elements)


@server.tool()
def ava_control(id: int, action: Literal["activate", "set", "focus", "reveal"],
                value: str | int | float | bool | None = None, paths: list[str] | None = None) -> dict:
    """Click a button, change a field/toggle/choice, focus, or scroll to a control by its live ava_ui ID.
    Supply paths when this button opens a file picker. Refresh IDs after switching windows/dialogs."""
    return call("control", id=id, action=action, value=value, paths=paths)


@server.tool()
def ava_input(id: int, kind: Literal["down", "up", "move", "drag", "wheel", "keyDown", "keyUp"],
              x: float = 0, y: float = 0, dx: float = 0, dy: float = 0,
              button: Literal[0, 1, 2] = 0, clicks: Literal[1, 2] = 1, key: str | None = None,
              shift: bool = False, ctrl: bool = False, alt: bool = False, paths: list[str] | None = None) -> dict:
    """Send pointer, wheel or Unity KeyCode events to a live control. x/y are relative to the control's
    top left, dx/dy are drag/wheel deltas. Pair down/up for clicks and keyDown/keyUp for shortcuts."""
    return call("input", **locals())


@server.tool()
def ava_transport(action: Literal["seek", "play", "stop", "undo", "redo"], frame: Frame | None = None) -> dict:
    """Control the playhead, playback or undo history. Seek requires a frame in 0..600000."""
    if action == "seek" and frame is None:
        raise ValueError("Seek requires frame.")
    return call("transport", action=action, frame=frame)


@server.tool()
def ava_select(owner: str, track: str | None = None) -> dict:
    """Select scene, model or accessory by owner ID and optionally a track (see ava_tracks)."""
    return call("select", owner=owner, track=track)


@server.tool()
def ava_order(document: int, owners: list[str], physics: bool = False) -> dict:
    """Set model draw order, or simulation order when physics=true. Pass all owner IDs from ava_state(scene)."""
    return call("order", document=document, owners=owners, physics=physics)


@server.tool()
def ava_tracks(owner: str | None = None, offset: Offset = 0, limit: Limit = 64) -> dict:
    """List motion tracks, channels, revisions and key counts. Use owner and id to query or edit keys."""
    return call("tracks", owner=owner, offset=offset, limit=limit)


@server.tool()
def ava_keys(owner: str, track: str, offset: Offset = 0, limit: Limit = 32) -> dict:
    """Read current pose, document/revision and a page of complete keyframes, including interpolation."""
    return call("keys", owner=owner, track=track, offset=offset, limit=limit)


@server.tool()
def ava_sample(owner: str, track: str, frame: Annotated[float, Field(ge=0, le=600000)]) -> dict:
    """Sample the evaluated channel at an integer or fractional frame without moving the playhead."""
    return call("sample", owner=owner, track=track, frame=frame)


class KeyEdit(BaseModel):
    model_config = ConfigDict(extra="forbid")
    Owner: str
    Track: str
    Revision: int
    Frame: Frame
    Value: dict[str, Any] | None
    Curves: Literal["Preserve", "Replace", "Clear"] = "Preserve"
    SourceMetadata: Literal["Preserve", "Replace", "Clear"] = "Preserve"


@server.tool()
def ava_edit_keys(document: int, edits: list[KeyEdit]) -> dict:
    """Apply an undoable batch. Copy a complete Value from ava_keys/ava_sample and modify it, or set
    Value=null to delete. Use the document and track Revision from ava_keys. Frame zero cannot be deleted."""
    return call("edit_keys", document=document, edits=[edit.model_dump(exclude_unset=True) for edit in edits])


@server.tool()
def ava_preview(size: Annotated[int, Field(ge=64, le=1600)] = 800,
                surface: Literal["camera", "workspace", "operations", "timeline", "audio"] = "camera") -> Image:
    """Return a PNG of the camera, full workspace including controls, or an open detached UI panel.
    size is the maximum pixel length of the longer side."""
    return Image(data=base64.b64decode(call("preview", size=size, surface=surface), validate=True), format="png")


class MotionInput(BaseModel):
    model_config = ConfigDict(extra="forbid")


RelativeFrame = Annotated[int, Field(ge=0, le=900, description="Relative to motion.startFrame")]
MotionSpace = Literal["world", "modelStart", "modelFrame"]
MotionInterpolation = Literal["linear", "easeInOut", "easeIn", "easeOut", "hold"]
Meters = Annotated[tuple[float, float, float], Field(description="Metres [x,y,z]")]
Rotation = Annotated[tuple[float, float, float, float], Field(description="Unit quaternion [x,y,z,w]")]


class MotionKnot(MotionInput):
    frame: RelativeFrame
    position: Meters | None = None
    interpolation: MotionInterpolation | None = Field(default=None, description="Interpolation arriving at this knot")


class PoseKnot(MotionKnot):
    rotation: Rotation | None = None


class RootKnot(MotionKnot):
    yawDegrees: Annotated[float, Field(ge=-108000, le=108000)] | None = None


class EffectorKnot(MotionKnot):
    rotation: Rotation | None = None
    pole: Meters | None = None
    weight: Annotated[float, Field(ge=0, le=1)] | None = None


class PosePath(MotionInput):
    bone: str
    positionSpace: Literal["localDelta", "world", "modelStart", "modelFrame"] = "localDelta"
    rotationSpace: Literal["localDelta", "anatomicalDelta", "world", "modelStart", "modelFrame"] = "localDelta"
    keys: Annotated[list[PoseKnot], Field(min_length=1, max_length=901)]


class RootPath(MotionInput):
    space: Literal["world", "modelStart"] = "modelStart"
    keys: Annotated[list[RootKnot], Field(min_length=1, max_length=901)]


class EffectorPath(MotionInput):
    bone: str
    space: MotionSpace = "modelStart"
    keys: Annotated[list[EffectorKnot], Field(min_length=1, max_length=901)]


class FootContact(MotionInput):
    bone: str
    start: RelativeFrame
    end: RelativeFrame
    blendIn: RelativeFrame = 0
    blendOut: RelativeFrame = 0
    alignFloor: bool = Field(default=False, description="Set the world contact point height to the app floor")
    position: Meters | None = Field(default=None, description="Fixed world point. Omit to capture the evaluated foot point at contact start.")
    rotation: Rotation | None = Field(default=None, description="Optional fixed absolute world orientation of the foot joint")


class MotionReduction(MotionInput):
    enabled: bool = True
    positionMeters: Annotated[float, Field(gt=0, le=1)] = .002
    rotationDegrees: Annotated[float, Field(gt=0, le=45)] = .5


BoneFilter = Annotated[list[str], Field(max_length=64)]


class MotionSpec(MotionInput):
    schemaVersion: Literal[1]
    startFrame: Annotated[Frame, Field(description="Absolute frame")]
    durationFrames: Annotated[int, Field(ge=1, le=900, description="Inclusive end is startFrame + durationFrames")]
    placement: Literal["replace", "append"]
    editTarget: Literal["base"]
    writeMask: Annotated[BoneFilter, Field(min_length=1, description="Role or track ID for every edited bone, including the full IK chain")]
    anchors: Annotated[list[RelativeFrame], Field(max_length=901)] = Field(default_factory=list)
    poseKeys: Annotated[list[PosePath], Field(max_length=64)] = Field(default_factory=list)
    rootPath: RootPath | None = None
    effectors: Annotated[list[EffectorPath], Field(max_length=4)] = Field(default_factory=list)
    contacts: Annotated[list[FootContact], Field(max_length=1800)] = Field(default_factory=list)
    interpolation: MotionInterpolation = "linear"
    reduction: MotionReduction = Field(default_factory=MotionReduction)


@server.tool()
def ava_motion_context(owner: str, startFrame: Frame, endFrame: Frame,
                       bones: BoneFilter | None = None,
                       frames: Annotated[list[Frame], Field(min_length=1, max_length=32)] | None = None,
                       keyLimit: Annotated[int, Field(ge=0, le=32)] = 8, keyOffset: Offset = 0) -> dict:
    """Discover a rig, editable role/track IDs and an absolute interval. Get contextId before compiling.
    Request selected bones and absolute frames to inspect sampled tracks and evaluated world landmarks.
    Use ranges containing the entire intended edit. Inspect the timeline's lastFrame for append."""
    return call("motion_context", owner=owner, startFrame=startFrame, endFrame=endFrame,
                bones=bones, frames=frames, keyLimit=keyLimit, keyOffset=keyOffset)


@server.tool()
def ava_motion_compile(contextId: str, motion: MotionSpec) -> dict:
    """Build a draft of ordinary base keys without editing the document. Use relative knot, anchor and contact
    frames. Resolve writeMask from context. Inspect residuals, preview, and revise targets before applying."""
    return call("motion_compile", contextId=contextId, motion=motion.model_dump(mode="json", exclude_none=True))


def motion_contact_sheet(frames, pictures):
    from PIL import Image as PillowImage, ImageDraw

    cells = [PillowImage.open(io.BytesIO(picture)).convert("RGB") for picture in pictures]
    columns = min(4, len(cells))
    rows = (len(cells) + columns - 1) // columns
    width, height = cells[0].size
    sheet = PillowImage.new("RGB", (columns * width, rows * (height + 22)), "#182129")
    draw = ImageDraw.Draw(sheet)
    for index, (item, cell) in enumerate(zip(frames, cells)):
        x, y = index % columns * width, index // columns * (height + 22)
        draw.text((x + 7, y + 4), f"Frame {item['frame']}", fill="white")
        sheet.paste(cell, (x, y + 22))
    stream = io.BytesIO()
    sheet.save(stream, format="PNG")
    return stream.getvalue()


@server.tool(structured_output=False)
def ava_motion_preview(draftId: str | None = None, owner: str | None = None,
                       frames: Annotated[list[Frame], Field(min_length=1, max_length=8)] | None = None,
                       view: Literal["current", "front", "side"] = "current", fit: bool | None = None,
                       bones: BoneFilter | None = None, images: bool = True,
                       size: Annotated[int, Field(ge=96, le=640)] = 480) -> list[TextContent | ImageContent]:
    """Evaluate selected absolute frames. Returns world landmarks, residuals, PNGs and a numbered contact sheet.
    Omit draftId and give owner to verify applied keys. Use front/side with fit to frame the model,
    or images=false for numerical checks. Evaluation excludes time-dependent physics."""
    result = call("motion_preview", draftId=draftId, owner=owner, frames=frames,
                  view=view, fit=fit, bones=bones, images=images, size=size)
    pictures = [base64.b64decode(png) for png in result.pop("png", [])]
    contents = [TextContent(type="text", text=json.dumps(result, ensure_ascii=False))]
    if pictures:
        contents.extend(Image(data=png, format="png").to_image_content() for png in pictures)
        contents.append(Image(data=motion_contact_sheet(result["frames"], pictures), format="png").to_image_content())
    return contents


@server.tool()
def ava_motion_apply(draftId: str) -> dict:
    """Apply the compiled keys as a single undoable edit. Retrying an already applied draftId
    returns its original receipt. Request a new context if dependencies changed."""
    return call("motion_apply", draftId=draftId)


def native_target():
    item = instance()
    rpc(item, "identify", {}, 2)
    return item["pid"]


@server.tool()
def ava_native_ui(window: int | None = None, offset: Offset = 0, limit: Limit = 64) -> dict:
    """List this instance's native windows. Supply a window handle to inspect its Windows UI Automation
    controls, IDs, bounds and supported actions (extension windows, file pickers and detached panels)."""
    from ava_mcp_windows import inspect
    return inspect(native_target(), window, offset, limit)


@server.tool()
def ava_native_control(window: int, control: str, action: Literal["invoke", "set", "select", "toggle", "expand", "collapse",
                                                                  "click", "doubleClick", "close"],
                       value: str = "", x: int | None = None, y: int | None = None) -> dict:
    """Operate a native control discovered by ava_native_ui. Click coordinates are local pixels within
    that control (default center). close applies to the window root."""
    from ava_mcp_windows import operate
    return operate(native_target(), window, control, action, value, x, y)


@server.tool()
def ava_native_input(window: int, control: str, kind: Literal["up", "down", "move", "drag", "wheel", "keyDown", "keyUp", "text"],
                     x: int = 0, y: int = 0, button: Literal["left", "right", "middle"] = "left",
                     wheel: Annotated[int, Field(ge=-32768, le=32767)] = 120, virtual_key: int = 0, text: str = "",
                     ctrl: bool = False, shift: bool = False) -> dict:
    """Send window-local mouse/drag/wheel, virtual-key or Unicode text messages to a native control.
    Coordinates are pixels within the inspected control. ctrl and shift modify mouse events."""
    from ava_mcp_windows import send_input
    return send_input(native_target(), window, control, kind, x, y, button, wheel, virtual_key, text, ctrl, shift)


@server.tool()
def ava_native_image(window: int) -> Image:
    """Capture a selected native app window into a PNG (for native extension layouts)."""
    from ava_mcp_windows import picture
    return Image(data=picture(native_target(), window), format="png")


if __name__ == "__main__":
    server.run(transport="stdio")
