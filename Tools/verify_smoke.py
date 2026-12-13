"""Windows integration cases shared by the local and formal verification entry points."""
from dataclasses import dataclass
import hashlib
import os
from pathlib import Path
import shutil
import subprocess
import sys

ROOT = Path(__file__).resolve().parents[1]
TESTS = ROOT / "Tests"


@dataclass(frozen=True)
class Smoke:
    route: str
    fixture: str
    flags: tuple
    verdict: str
    files: tuple = ()
    markers: tuple = ()


CASES = {
    "post-effects": Smoke("batch", "triangle", ("-avaPostEffectsSmoke",), "PASS standalone", markers=("AVA_POST_EFFECTS PASS",)),
    "post-effects-warp": Smoke("batch", "triangle", ("-avaPostEffectsSmoke", "-force-driver-type-warp"), "PASS standalone",
                               markers=("AVA_POST_EFFECTS PASS WARP",)),
    "video-pose": Smoke("player", "video-pose", (), "PASS video pose", ("pose.avaproject",)),
    "motion": Smoke("player", "triangle", ("-avaMotionSmoke",), "registered bone/morph/camera/light"),
    "sizing": Smoke("player", "triangle", ("-avaFileSizingSmoke",), "PASS AvaMotion file sizing", ("sized.avamotion",)),
    "vpm-install": Smoke("desktop", "vpm", (), "PASS VPM drop, shader compilation and rendering"),
    "file-io": Smoke("player", "shader", ("-avaFileIoSmoke",), "PASS standalone", ("scene.avamotion", "saved.avaproject"),
                     ("AVA_FILE_IO PASS", "AVA_SHADER_RESTORE PASS", "AVA_SHADER_VALIDATED AvaAvaDance/GrabFixture", "AVA_EXTENSIBLE_WAVE PASS")),
    "host": Smoke("player", "rig", ("-avaPhysicsBakeSmoke", "-avaProjectTransportSmoke", "-avaExtensionSmoke"),
                  "PASS standalone", ("host.avaproject", "blobs.avaproject"), ("AVA_PHYSICS_BAKING PASS PhysBone", "AVA_PROJECT_TRANSPORT PASS")),
    "vrm-constraints": Smoke("player", "vrm", ("-avaVrmConstraintSmoke",), "PASS VRM node and spring constraints", ("vrm-constraints.avaproject",)),
    "movie": Smoke("player", "rig", ("-avaProductionSmoke", "-avaMovieEdgeSmoke"), "project/IK/physics/shadows/MP4",
                   ("dance.avaproject", "dance.mp4", "segment.mp4"), ("AVA_PRODUCTION_OK",)),
    "backdrop-video": Smoke("player", "backdrop-video", ("-avaBackdropVideoSmoke",), "background MP4/MOV"),
    "desktop-batch": Smoke("batch", "triangle", ("-avaMotionSmoke",), "registered bone/morph/camera/light"),
    "workspace-editing": Smoke("desktop", "triangle", ("-avaWorkspaceEditingSmoke",), "PASS workspace editing",
                               ("scaled.avaproject", "editing-workspace.png", "interpolation-curves.png")),
    "workspace-layout": Smoke("desktop", "triangle", ("-avaWorkspaceLayoutSmoke",), "PASS workspace layout: 156 ",
                              ("360x640-Channels.png", "1280x900-Materials.png", "1280x900-Post.png")),
    "menu": Smoke("desktop", "rig", ("-avaMenuSmoke",), "MMD menus/keys/AvaMotion/AVI",
                  ("menu.avi", "mmd-menu.png"), ("AVA_MOTION_PERFORMANCE PASS", "AVA_PRODUCTION_TOOLS PASS")),
    "bone-layers": Smoke("desktop", "rig", ("-avaBoneLayerSmoke",), "PASS standalone",
                         ("bone-layers.txt", "bone-layers.png")),
    "curves": Smoke("desktop", "triangle", ("-avaCurveSmoke",), "PASS",
                    ("curve-start.avaproject", "curve-track.txt", "palette-default.txt")),
    "motionbricks": Smoke("inference", "inbetween", (), "PASS AI inbetweening",
                           ("inbetween-vrm.avaproject", "inbetween-prefab.avaproject"), ("AVA_INBETWEEN_MODEL CPU FP32",)),
}


def run(command, log, *, cwd=ROOT, timeout=240, env=None):
    print(subprocess.list2cmdline([str(part) for part in command]), file=log, flush=True)
    with subprocess.Popen(command, cwd=cwd, env=env, stdout=log, stderr=subprocess.STDOUT) as process:
        try:
            code = process.wait(timeout)
        except (subprocess.TimeoutExpired, KeyboardInterrupt):
            if os.name == "nt" and process.poll() is None:
                subprocess.run(["taskkill", "/PID", str(process.pid), "/T", "/F"], stdout=log, stderr=log)
            if process.poll() is None:
                process.kill()
            raise
        if code:
            raise subprocess.CalledProcessError(code, command)


def integration(name, exe, out, log, shader_cases=None, *, ime_hid_driver=None):
    if name == "motion-materials":
        run([sys.executable, TESTS / "check_motion_materials.py", exe, out], log,
            env=dict(os.environ, AVA_UI_LANGUAGE="ja_JP", PYTHONIOENCODING="utf-8"))
        return
    if name == "desktop-motion-suggestion":
        run([sys.executable, TESTS / "check_motion_suggestion.py", exe, out], log,
            env=dict(os.environ, AVA_UI_LANGUAGE="ja_JP", PYTHONIOENCODING="utf-8"), timeout=420)
        return
    if name in {"vmc-capture", "foot-ik", "motion-cleanup", "model-import"}:
        script = "check_" + name.replace("-", "_") + ".py"
        run([sys.executable, TESTS / script, exe, out], log,
            env=dict(os.environ, AVA_UI_LANGUAGE="ja_JP"))
        return
    if name in {"desktop-mcp", "motion-mcp", "motion-mcp-python", "lyric-video", "lyric-placement"}:
        env = {k: v for k, v in os.environ.items() if k.upper() not in {"PYTHONPATH", "PYTHONHOME"}}
        env.update(AVA_UI_LANGUAGE="ja_JP", PYTHONIOENCODING="utf-8")
        bridge = "python" if name == "motion-mcp-python" else "native"
        if name in {"lyric-video", "lyric-placement"}:
            script = "check_lyric_video.py"
            args = ["--placement"] if name == "lyric-placement" else []
        elif name == "desktop-mcp":
            script, args = "test_ava_mcp.py", []
        else:
            script, args = "check_motion_mcp.py", [out, bridge]
        run(["uv", "run", "--offline", "--script", TESTS / script, exe, *args], log, env=env, timeout=300)
        return
    if name == "unhosted":
        run([exe, "-logFile", out / "player.log", "-avaSmokeOutput", out], log, cwd=exe.parent, timeout=30)
        if not (out / "player.log").is_file() or (out / "settings").exists():
            raise ValueError("Expected clean exit from the unhosted Unity Player")
        return
    if name == "desktop-placement":
        run([sys.executable, TESTS / "check_main_window.py", exe, out / "windows"], log, timeout=480)
        return
    if name == "desktop-host":
        env = dict(os.environ, AVA_UI_LANGUAGE="ja_JP")
        run(["powershell.exe", "-NoProfile", "-STA", "-ExecutionPolicy", "Bypass", "-File",
             TESTS / "check_desktop_host.ps1", "-Application", exe, "-Results", out], log, env=env)
        return
    if name == "startup":
        run([sys.executable, TESTS / "measure_startup.py", exe, out / "startup", "--runs", "5"], log, timeout=600)
        return
    if name in {"desktop-workflow", "repeated-open", "desktop-rtl"} or name.startswith("ime-"):
        env = {k: v for k, v in os.environ.items() if k.upper() not in {"PYTHONPATH", "PYTHONHOME"}}
        if name == "desktop-rtl" or name.startswith("ime-"):
            env["PYTHONIOENCODING"] = "utf-8"
            hid = ["--hid-driver", ime_hid_driver] if ime_hid_driver else []
            script, result, scenarios = ("check_desktop_rtl.py", "rtl", []) if name == "desktop-rtl" else (
                "check_desktop_ime.py", "ime", [name])
            run(["uv", "run", "--offline", "--script", TESTS / script, exe, out / result, *scenarios, *hid],
                log, timeout=180, env=env)
            return
        repeat = ["--repeat", "10"] if name == "repeated-open" else []
        run(["uv", "run", "--offline", "--script", TESTS / "check_desktop_workflow.py", exe, out / "workflow", *repeat],
            log, timeout=360, env=env)
        return

    case = CASES[name]
    if "-avaPostEffectsSmoke" in case.flags:
        for filename in ("Unity-PostProcessing.txt", "Unity-Companion-License.txt"):
            notice = Path("ThirdPartyNotices") / filename
            if (exe.parent / notice).read_bytes() != (ROOT / notice).read_bytes():
                raise ValueError(f"Packaged post-processing license mismatch: {filename}")
    fixture = out / "inputs"
    fixture.mkdir()
    flags = list(case.flags)
    if case.fixture == "triangle":
        package = fixture / "triangle.unitypackage"
        run([sys.executable, TESTS / "make_smoke_package.py", "--output", package], log)
        flags += ["-avaSmokePackage", package]
    elif case.fixture == "rig":
        options = ["--scene-models"] if name == "menu" else []
        run([sys.executable, TESTS / "make_production_fixture.py", "--output", fixture, *options], log)
        flags += ["-avaSmokePackage", fixture / "rig.unitypackage", "-avaSmokeWav", fixture / "beat.wav"]
    elif case.fixture == "backdrop-video":
        for filename in ("source.mp4", "source.mov"):
            source = fixture / filename
            run(["ffmpeg", "-loglevel", "error", "-f", "lavfi", "-i",
                 "color=red:s=160x90:r=30,drawbox=color=blue:t=fill:enable='mod(n,2)'",
                 "-frames:v", "30", "-pix_fmt", "yuv420p", "-c:v", "libx264", "-bf", "0", source], log)
            flags.append(source)
    elif case.fixture == "video-pose":
        from urllib.request import urlopen
        model = fixture / "humanoid.vrm"
        run([sys.executable, TESTS / "make_spring_bone_fixture.py", model], log)
        photo = fixture / "person.jpg"
        if "AVA_POSE_TEST_IMAGE" in os.environ:
            shutil.copyfile(os.environ["AVA_POSE_TEST_IMAGE"], photo)
        else:
            with urlopen("https://storage.googleapis.com/mediapipe-assets/pose.jpg", timeout=30) as response:
                photo.write_bytes(response.read())
        if hashlib.sha256(photo.read_bytes()).hexdigest() != "c8a830ed683c0276d713dd5aeda28f415f10cd6291972084a40d0d8b934ed62b":
            raise ValueError("Unexpected pose test image")
        for rate, count, filename in [("24", 8, "24.mp4"), ("60", 20, "60.mp4"),
                                      ("30000/1001", 30, "ntsc.mp4"), ("25", 4, "vfr.mp4")]:
            filters = "scale=500:334,pad=680:334:90:0,crop=560:334:x='120-8*n':y=0"
            if filename == "vfr.mp4":
                filters += ",select='eq(n,0)+eq(n,1)+eq(n,5)+eq(n,7)'"
            run(["ffmpeg", "-loglevel", "error", "-loop", "1", "-framerate", rate, "-i", photo,
                 "-vf", filters, "-frames:v", str(count), "-fps_mode", "vfr", "-pix_fmt", "yuv420p",
                 "-c:v", "libx264", "-bf", "0", fixture / filename], log)
        run(["ffmpeg", "-loglevel", "error", "-f", "lavfi", "-i", "color=black:s=320x240:r=24",
             "-frames:v", "3", "-c:v", "libx264", fixture / "blank.mp4"], log)
        flags += ["-avaVideoPoseSmoke", model, fixture]
    elif case.fixture == "vrm":
        for filename, options in [("spring.vrm", []), ("unconstrained.vrm", ["--unconstrained"])]:
            model = fixture / filename
            run([sys.executable, TESTS / "make_spring_bone_fixture.py", model, *options], log)
            flags.append(model)
    elif case.fixture == "inbetween":
        vrm = fixture / "humanoid.vrm"
        package = fixture / "humanoid.unitypackage"
        run([sys.executable, TESTS / "make_spring_bone_fixture.py", vrm], log)
        run([sys.executable, TESTS / "make_inbetween_fixture.py", package], log)
        cache = Path(os.environ["AVA_MOTIONBRICKS_TEST_CACHE"]).resolve() if "AVA_MOTIONBRICKS_TEST_CACHE" in os.environ else fixture / "models"
        flags += ["-avaInbetweenSmoke", cache, vrm, package]
    elif case.fixture == "vpm":
        if "AVA_VPM_INSTALLER" in os.environ:
            package = Path(os.environ["AVA_VPM_INSTALLER"]).resolve(strict=True)
        else:
            import io
            import tarfile
            package = fixture / "installer.unitypackage"
            with tarfile.open(package, "w:gz", format=tarfile.USTAR_FORMAT) as archive:
                for name, data in (("pathname", b"Assets/com.anatawa12.vpm-package-auto-installer/config.json"),
                                   ("asset", b'{"vpmRepositories":["https://lilxyzw.github.io/vpm-repos/vpm.json"],"vpmDependencies":{"jp.lilxyzw.liltoon":"2.x.x"}}')):
                    entry = tarfile.TarInfo("1" * 32 + "/" + name)
                    entry.size = len(data)
                    archive.addfile(entry, io.BytesIO(data))
        run([sys.executable, TESTS / "check_vpm_install.py", exe, out, package], log,
            env=dict(os.environ, AVA_UI_LANGUAGE="ja_JP", PYTHONIOENCODING="utf-8"), timeout=1200)
        return
    elif case.fixture == "shader":
        if shader_cases is None:
            import verify_formal as formal
            formal.check_jar()
            for suffix in [".tla", ".cfg"]:
                shutil.copyfile(formal.SUITE / ("ShaderRestore" + suffix), fixture / ("ShaderRestore" + suffix))
            (fixture / "tmp").mkdir()
            shader_cases = fixture / "shader-restore.jsonl"
            with shader_cases.open("w", encoding="utf-8") as rows:
                formal.model_check(fixture / "ShaderRestore.cfg", fixture, rows, verbose=log is sys.stdout)
        flags += [shader_cases, "-avaSmokePackage", TESTS / "grab-material.unitypackage",
                  "-avaExpectedShader", "AvaAvaDance/GrabFixture", "-avaLateShaderPack", "-avaShaderPack",
                  TESTS / "GrabFixture.avadshader"]

    entry = [] if case.route == "desktop" else ["-batchmode"]
    run([exe, *entry, "-logFile", out / "player.log", "-avaSmokeOutput", out, *flags], log, cwd=exe.parent)
    verdict = (out / "result.txt").read_text("utf-8-sig").strip()
    if not verdict.startswith("PASS") or case.verdict not in verdict:
        raise ValueError(f"Unexpected {name} verdict: {verdict}")
    trace = (out / "player.log").read_text("utf-8-sig", errors="replace")
    for marker in case.markers:
        if marker not in trace:
            raise ValueError(f"Missing {marker} in player.log")
    if name == "backdrop-video":
        for source in ("source.mp4", "source.mov"):
            for suffix, expected in ((".png", [2]), (".avi", [0, 2, 0, 2, 0, 2])):
                data = subprocess.check_output(["ffmpeg", "-v", "error", "-i", out / (source + suffix),
                                                "-vf", "scale=1:1", "-pix_fmt", "rgb24", "-f", "rawvideo", "-"])
                if len(data) != 3 * len(expected) or any(data[3 * i + channel] < data[3 * i + 2 - channel] + 80
                                                         for i, channel in enumerate(expected)):
                    raise ValueError(f"Background frames out of sync in {source + suffix}: {list(data)}")
    if "-avaPostEffectsSmoke" in flags:
        def movie_frames(effect):
            data = subprocess.check_output(["ffmpeg", "-v", "error", "-i", out / (effect + ".avi"),
                                            "-pix_fmt", "gray", "-f", "rawvideo", "-"])
            size = 256 * 192
            if len(data) != 6 * size:
                raise ValueError(f"Unexpected frame count for {effect}")
            return [data[i:i + size] for i in range(0, len(data), size)]

        def changed(first, second):
            return sum(abs(a - b) > 8 for a, b in zip(first, second))

        def cut_pixels(filename):
            return subprocess.check_output(["ffmpeg", "-v", "error", "-i", out / filename,
                                            "-pix_fmt", "rgb24", "-f", "rawvideo", "-"])

        preview = cut_pixels("cut-%02d.png")
        mp4 = cut_pixels("cuts.mp4")
        frame_size = 256 * 192 * 3
        if len(preview) != 12 * frame_size or len(mp4) != len(preview):
            raise ValueError("Unexpected cut preview or MP4 frame count")
        for index in range(12):
            at = slice(index * frame_size, (index + 1) * frame_size)
            if sum(abs(x - y) for x, y in zip(mp4[at], preview[at])) / frame_size >= 4:
                raise ValueError(f"Camera or Post differs from the preview at 60 fps frame {index}")
        neutral = movie_frames("neutral")
        if changed(neutral[0], neutral[3]) < 100 or changed(neutral[3], neutral[4]) < 100:
            raise ValueError("The post-processing fixture camera did not move")
        for effect in ("shutter", "taa"):
            frames = movie_frames(effect)
            differences = [changed(a, b) for a, b in zip(neutral, frames)]
            if max(differences[1:4]) < 40 or (effect == "shutter" and max(differences[0], differences[4]) > 12):
                raise ValueError(f"Unexpected {effect} frame differences: {differences}")
    for filename in case.files:
        if not (out / filename).stat().st_size:
            raise ValueError(f"Empty {filename}")
    if name == "workspace-editing" and (out / case.files[1]).read_bytes() == (out / case.files[2]).read_bytes():
        raise ValueError("WPF capture did not change after switching editors")
    if name == "movie":
        cold = out / "Cold"
        cold.mkdir()
        run([exe, "-batchmode", "-logFile", cold / "player.log", "-avaSmokeOutput", cold,
             "-avaProjectSmoke", out / "dance.avaproject"], log, cwd=exe.parent)
        if (cold / "result.txt").read_text("utf-8-sig").strip() != "PASS cold project open and export":
            raise ValueError("Cold project export failed")
        run([sys.executable, TESTS / "check_movie_output.py", out], log)
