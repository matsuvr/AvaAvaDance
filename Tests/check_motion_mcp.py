# /// script
# requires-python = ">=3.10,<3.15"
# dependencies = ["mcp==1.30.0", "pillow>=11,<13"]
# ///
"""Run version 1 motion examples over an MCP stdio bridge on Windows."""

import asyncio
import base64
import io
import json
import math
from pathlib import Path
import subprocess
import sys

from mcp import ClientSession, StdioServerParameters
from mcp.client.stdio import stdio_client
from PIL import Image, ImageChops
from make_spring_bone_fixture import make_fixture

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT / "Tools"))
from mcp_motion_examples import LEGS, RIGHT_ARM, axis_angle, bow, placed_model_reach, through_poses, walk, wave


async def exercise(session, pid, out):
    await session.initialize()
    tools = {tool.name: tool for tool in (await session.list_tools()).tools}
    assert {"ava_motion_context", "ava_motion_compile", "ava_motion_preview", "ava_motion_apply"} <= tools.keys()
    assert "MotionSpec" in tools["ava_motion_compile"].inputSchema["$defs"]

    async def call(tool, *, media=False, error=None, **args):
        result = await session.call_tool("ava_" + tool, args)
        assert not result.isError, (tool, result.content)
        data = json.loads(result.content[0].text)
        if error:
            assert data["error"]["code"] == error, data
        else:
            assert "error" not in data, (tool, data)
        if media:
            pictures = [Image.open(io.BytesIO(base64.b64decode(item.data))).convert("RGB")
                        for item in result.content[1:] if item.type == "image"]
            assert len(pictures) == len(args["frames"]) + 1, len(pictures)
            assert pictures[-1].size[0] > pictures[0].size[0]
            assert all(p.getextrema()[0][0] != p.getextrema()[0][1] for p in pictures)
            return data, pictures
        return data

    async def control(query, action, **params):
        for _ in range(20):
            elements = (await call("ui", query=query))["items"]
            element = next((e for e in elements if e["enabled"] and (e["name"] == query or e["label"] == query)),None)
            if element:
                return await call("control", id=element["id"], action=action, **params)
            await asyncio.sleep(.15)
        raise AssertionError((query, elements, await call("state")))

    for _ in range(80):
        if any(item["pid"] == pid for item in (await call("instances"))["instances"]):
            break
        await asyncio.sleep(.25)
    await call("connect", pid=pid)
    await call("command", id="core.ImportModel", paths=[str(out / "humanoid.vrm")])
    for _ in range(100):
        state = await call("state")
        if state["modelMode"] and not state["importing"]:
            break
        await asyncio.sleep(.15)
    state = await call("state")
    owner = state["selectedOwner"]
    assert state["modelMode"], state
    roles = [*RIGHT_ARM, *LEGS, "root", "spine", "hips", "leftHand", "rightShoulder", "head"]

    async def context(a, b, frames=None):
        return await call("motion_context", owner=owner, startFrame=a, endFrame=b, bones=roles, frames=frames)

    ctx = await context(0, 154)
    assert ctx["fps"] == 30 and ctx["lastFrame"] == 0, ctx
    tracks = ctx["roles"]
    ids = {role: dict(owner=owner, track=track) for role, track in tracks.items()}
    arm = await call("keys", **ids["rightLowerArm"])
    hand = await call("keys", **ids["rightHand"])
    morph = next(t for t in (await call("tracks", owner=owner, limit=256))["items"] if t["channel"] == "Morph")
    morph_handle = dict(owner=owner, track=morph["id"])
    expression = await call("keys", **morph_handle)

    def authored(snapshot, track, at, rotation, curved=False):
        value = dict(snapshot["current"], Rotation=dict(zip(("X", "Y", "Z", "W"), rotation)))
        if curved:
            value["Curves"] = [dict(Custom=True, First=dict(X=.19, Y=.03), Second=dict(X=.78, Y=.91))] * 4
        return dict(Owner=owner, Track=track, Revision=snapshot["revision"], Frame=at, Value=value,
                    Curves="Replace" if curved else "Clear")

    await call("edit_keys", document=ctx["document"], edits=[
        authored(arm, tracks["rightLowerArm"], 150, axis_angle((0, 0, 1), 24), True),
        authored(hand, tracks["rightHand"], 64, axis_angle((0, 1, 0), 14)),
        dict(Owner=owner, Track=morph["id"], Revision=expression["revision"], Frame=41,
             Value=dict(expression["current"], Weight=.75)),
    ])
    await call("motion_compile", contextId=ctx["contextId"], motion=wave(ctx, 8, 114), error="stale_context")
    start, duration = 8, 114
    bookends = [0, 7, 8, 64, 122, 123, 149, 150]
    await context(start, start + duration, bookends)
    untouched = (await call("keys", **ids["leftHand"]))["items"]
    untouched_expression = (await call("keys", **morph_handle))["items"]
    old_arm = (await call("keys", **ids["rightLowerArm"]))["items"]
    outside = {at: await call("sample", **ids["rightLowerArm"], frame=at)
               for at in (2.5, 7.5, 122.25, 123.5, 145.5)}

    def spec(c, example, first=start, length=duration):
        return example(c, first, length)

    async def compile_request(c, motion, error=None):
        return await call("motion_compile", contextId=c["contextId"], motion=motion, error=error)

    async def preview(at, draft=None, picture=False, view="front"):
        return await call("motion_preview", owner=owner, draftId=draft, frames=at, bones=roles,
                          view=view, images=picture, size=320, media=picture)

    def landmark(payload, at, role):
        frame = next(sample for sample in payload["frames"] if sample["frame"] == at)
        return next(item for item in frame["landmarks"] if item["role"] == role)

    def same_pose(a, b, tolerance=2e-5):
        assert math.dist(a["position"], b["position"]) < tolerance, (a, b)
        assert abs(sum(x*y for x, y in zip(a["rotation"], b["rotation"]))) > .99999, (a, b)

    for example in (wave, through_poses):
        current = await context(start, start + duration)
        request = spec(current, example)
        if example == wave:
            await compile_request(current, dict(request, writeMask=request["writeMask"][1:]), error="write_mask")
        before = await call("state")
        draft = await compile_request(current, request)
        assert draft["added"] > 0 and draft["chains"][0]["role"] == "rightHand", draft
        check_at = [start, start + 28, start + 56, start + duration]
        evaluated, pictures = await preview(check_at, draft["draftId"], picture=True)
        pictures[-1].save(out / "motion-sheet.png")
        assert (await call("state")) == before
        initial_hand = landmark(evaluated, start, "rightHand")["position"]
        raised_hand = landmark(evaluated, start + 28, "rightHand")["position"]
        assert math.dist(initial_hand, raised_hand) > .05, (initial_hand, raised_hand)
        assert ImageChops.difference(pictures[0], pictures[1]).getbbox(), (initial_hand, raised_hand)
        if example == through_poses:
            anchor = start + duration // 2
            same_pose(landmark(await preview([anchor]), anchor, "rightHand"),
                      landmark(await preview([anchor], draft["draftId"]), anchor, "rightHand"))
        applied = await call("motion_apply", draftId=draft["draftId"])
        assert applied["undo"] == before["undo"] + 1
        assert await call("motion_apply", draftId=draft["draftId"]) == applied
        actual = await preview(check_at)
        for at in check_at:
            for role in ("rightHand", "leftHand", "root"):
                same_pose(landmark(evaluated, at, role), landmark(actual, at, role))
        assert (await call("keys", **ids["leftHand"]))["items"] == untouched
        assert (await call("keys", **morph_handle))["items"] == untouched_expression
        for at, original in outside.items():
            actual = await call("sample", **ids["rightLowerArm"], frame=at)
            assert math.dist(list(original["Position"].values()), list(actual["Position"].values())) < .0001
            assert abs(sum(original["Rotation"][k]*actual["Rotation"][k] for k in "XYZW")) > .99999
        result_arm = (await call("keys", **ids["rightLowerArm"], limit=256))["items"]
        await call("transport", action="undo")
        assert (await call("keys", **ids["rightLowerArm"]))["items"] == old_arm
        assert await call("motion_apply", draftId=draft["draftId"]) == applied
        await call("transport", action="redo")
        assert (await call("keys", **ids["rightLowerArm"], limit=256))["items"] == result_arm
        if example == wave:
            await call("transport", action="undo")
    print("PASS wave, anchors, write mask, curve splits, parity, undo/redo and retry", flush=True)

    bow_ctx = await context(24, 72)
    bow_draft = await compile_request(bow_ctx, spec(bow_ctx, bow, 24, 48))
    assert max(r["contactOffset"] for r in bow_draft["residuals"] if r["kind"] == "contact") < .006
    assert any(a["reason"] == "ikSwitch" for a in bow_draft["auxiliary"])
    await call("motion_apply", draftId=bow_draft["draftId"])
    constrained = await context(24, 72)
    constrained_track = next(t["track"] for t in constrained["tracks"] if t["name"] == "ConstraintRotation")
    blocked = await compile_request(constrained, dict(schemaVersion=1, startFrame=24, durationFrames=48, placement="replace",
                                    editTarget="base", writeMask=[constrained_track], poseKeys=[dict(bone=constrained_track,
                                    keys=[dict(frame=16, rotation=axis_angle((0, 1, 0), 45))])]))
    assert any(r["frame"] == 40 and r["rotationError"] > 5 for r in blocked["unsatisfied"]), blocked["unsatisfied"][:2]

    start, duration = 150, 48
    walk_ctx = await context(start, start + duration)
    walk_draft = await compile_request(walk_ctx, spec(walk_ctx, walk, start, duration))
    before = await preview([start])
    posed = await preview([start, start + duration, start + duration + 10], walk_draft["draftId"])
    same_pose(landmark(before, start, "root"), landmark(posed, start, "root"))
    same_pose(landmark(posed, start + duration, "root"), landmark(posed, start + duration + 10, "root"))
    root0, root1 = [landmark(posed, at, "root")["position"] for at in (start, start + duration)]
    expected = min(walk_ctx["measurements"][side + "Leg"] for side in ("left", "right")) * .32
    assert abs(math.dist(root0, root1) - expected) < .001
    await call("motion_apply", draftId=walk_draft["draftId"])
    actual = await preview([start + duration])
    same_pose(landmark(actual, start + duration, "root"), landmark(posed, start + duration, "root"))
    turn_context = await context(start + duration, start + duration + 60)
    turn = dict(schemaVersion=1, startFrame=start + duration, durationFrames=60, placement="append",
                editTarget="base", writeMask=[tracks["root"]],
                rootPath=dict(keys=[dict(frame=0, yawDegrees=0), dict(frame=60, yawDegrees=720)]))
    turn_draft = await compile_request(turn_context, turn)
    turns = []
    turn_frames = list(range(turn["startFrame"], turn["startFrame"] + 61, 5))
    for part in (turn_frames[:7], turn_frames[7:]):
        for row in (await preview(part, turn_draft["draftId"]))["frames"]:
            x, _, z = row["modelSpace"]["forward"]
            turns.append(math.degrees(math.atan2(x, z)))
    assert abs(sum((b-a+180)%360-180 for a,b in zip(turns,turns[1:])) - 720) < .5, turns
    print("PASS bow contact and two-step append tail", flush=True)

    prior_placement = await context(8, 122)
    old_draft = await compile_request(prior_placement, spec(prior_placement, wave, 8, 114))
    await call("select", owner=owner, track=tracks["root"])
    await call("command", id="core.ModelPlacement")
    await control("model-placement-position-x", "set", value=1.2)
    await control("model-placement-rotation-y", "set", value=73)
    await control("適用", "activate")
    await call("select", owner=owner, track=prior_placement["ik"][0]["switchTrack"])
    channel_tab = (await call("ui", query="dock-tab-channel"))["items"][0]
    if "active-tool" not in channel_tab["classes"]:
        await control("dock-tab-channel", "activate")
    await control("model-scale", "set", value=1.5)
    assert (await context(8, 122))["model"]["scale"] == 1.5
    rejected = await call("motion_apply", draftId=old_draft["draftId"], error="stale_context")
    assert rejected["error"]["details"]["sceneChanged"], rejected
    scaled = await context(8, 122)
    assert scaled["measurements"]["rightArm"] > ctx["measurements"]["rightArm"] * 1.4
    masked = spec(scaled, placed_model_reach, 8, 114)
    proposal = await compile_request(scaled, masked)
    residuals = [r for r in proposal["residuals"] if r["frame"] == 33]
    assert residuals and max(r["positionError"] for r in residuals) < .005, residuals
    await call("motion_apply", draftId=proposal["draftId"])
    expected = await preview([33, 198])
    path = out / "motion.avaproject"
    await call("command", id="core.SaveAs", paths=[str(path)])
    await call("command", id="core.New")
    await call("command", id="core.Open", paths=[str(path)])
    assert (await call("state", section="timeline"))["lastFrame"] == 198
    saved = await preview([33, 198])
    same_pose(landmark(expected, 33, "rightHand"), landmark(saved, 33, "rightHand"))
    same_pose(landmark(expected, 198, "root"), landmark(saved, 198, "root"))
    await call("select", owner=owner, track=tracks["root"])
    await call("command", id="core.SaveAvaMotion", paths=[str(out / "motion.avamotion")])
    assert (out / "motion.avamotion").stat().st_size > 0
    await call("command", id="core.ImportModel", paths=[str(out / "short-forearm.vrm")])
    for _ in range(60):
        state = await call("state")
        if state["modelMode"] and not state["importing"] and state["selectedOwner"] != owner:
            break
        await asyncio.sleep(.15)
    assert state["selectedOwner"] != owner, state
    owner = state["selectedOwner"]
    short = await context(8, 122)
    assert short["measurements"]["rightArm"] < ctx["measurements"]["rightArm"] * .95
    short_request = spec(short, placed_model_reach, 8, 114)
    short_draft = await compile_request(short, short_request)
    assert any(r["frame"] == 33 and r["positionError"] < .005 for r in short_draft["residuals"])
    await compile_request(ctx, short_request, error="unknown_context")
    await call("command", id="core.Quit")
    print("PASS different proportions and placement, dependency rejection, cache eviction, reload and export", flush=True)


async def main(exe, out, bridge="native"):
    make_fixture(out / "humanoid.vrm", motion=True)
    make_fixture(out / "short-forearm.vrm", unconstrained=True, motion=True, forearm_scale=.67)
    with (out / "launch.txt").open("wb") as launch:
        player = subprocess.Popen([str(exe), "-avaSmokeOutput", str(out), "-logFile", str(out / "player.log")],
                                  stdout=launch, stderr=subprocess.STDOUT)
        try:
            params = (StdioServerParameters(command="uv", args=["run", "--offline", "--script",
                      str(ROOT / "Tools/mcp_python/ava_mcp.py")]) if bridge == "python"
                      else StdioServerParameters(command=str(exe), args=["--mcp"]))
            async with stdio_client(params) as (reader, writer), ClientSession(reader, writer) as session:
                await exercise(session, player.pid, out)
            assert await asyncio.to_thread(player.wait, 15) == 0
        finally:
            if player.poll() is None:
                player.terminate()
                player.wait(timeout=10)


if __name__ == "__main__":
    asyncio.run(main(*(Path(arg).resolve() for arg in sys.argv[1:3]), *sys.argv[3:]))
