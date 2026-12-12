using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using UnityEngine;
using UnityEngine.Rendering;
using AvaAvaDance.Bindings;

namespace AvaAvaDance
{
    public sealed partial class DanceApp
    {
        void CheckPostEffects(string directory)
        {
            const int width = 96, height = 64;
            static void Check(bool result, string check)
            {
                if (!result) throw new InvalidOperationException("Camera post effects: " + check);
            }
            bool warp = Environment.GetCommandLineArgs().Contains("-force-driver-type-warp");
            if (warp) Check(SystemInfo.graphicsDeviceVendorID == 0x1414, "WARP adapter: " + SystemInfo.graphicsDeviceName);
            var texture = new Texture2D(width, height, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point };
            var pixels = new Color32[width * height];
            for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                byte v = (byte)(Math.Abs(x - 25 - y / 3) < 9 ? 245 : 85);
                pixels[y * width + x] = new Color32(v, v, v, 255);
            }
            texture.SetPixels32(pixels);
            texture.Apply();
            var pattern = new CommandBuffer { name = "Post effects fixture" };
            pattern.Blit(texture, BuiltinRenderTextureType.CameraTarget);
            previewCamera.AddCommandBuffer(CameraEvent.AfterForwardAlpha, pattern);
            var saved = viewOptions.look;
            var savedChannels = CaptureFinishChannels();
            var selection = (modelMode, selectedTrack, frame);
            var past = undo.ToArray(); var future = redo.ToArray();
            Texture2D readback = null;
            Color32[] Render(CameraLook look)
            {
                viewOptions.look = look;
                RenderMoviePreview(movie, width, height, ref readback);
                return readback.GetPixels32();
            }
            try
            {
                RestoreFinishChannels(null);
                ChangeMode(false);
                SetFrame(0);
                var original = Render(null);
                Check(original.Max(p => p.g) - original.Min(p => p.g) > 100, "fixture contrast");
                int Changed(Color32[] result) => result.Where((p, i) => Math.Abs(p.g - original[i].g) > 5).Count();
                var warm = Render(new CameraLook { configured = true, temperature = 65 });
                Check(warm.Any(p => p.r > p.b + 12), "white balance");
                Check(Changed(Render(new CameraLook { configured = true, contrast = 60 })) > width, "contrast");
                var bloom = Render(new CameraLook { configured = true, bloom = 5 });
                Check(bloom.Where((p, i) => original[i].g < 110 && p.g > original[i].g + 8).Count() > 10, "bloom halo");
                var grain = Render(new CameraLook { configured = true, grain = 1 });
                Check(grain.Where((p, i) => original[i].g == original[0].g).Select(p => p.g).Distinct().Count() > 5, "film grain");
                var vignette = Render(new CameraLook { configured = true, vignette = .8f });
                Check(vignette[0].g < original[0].g - 20 &&
                    Math.Abs(vignette[(width * height + width) / 2].g - original[(width * height + width) / 2].g) < 5, "vignette");
                var fringe = Render(new CameraLook { configured = true, chromaticAberration = 1 });
                Check(fringe.Count(pixel => Math.Abs(pixel.r - pixel.b) > 8) > 8, "chromatic aberration");
                foreach (float intensity in new[] { -55f, 55f })
                {
                    Check(Changed(Render(new CameraLook { configured = true, lensDistortion = intensity })) > width, "lens distortion");
                    var point = new Vector2(.17f, .76f);
                    Check(Vector2.Distance(MapLensPoint(MapLensPoint(point, true), false), point) < .0001f, "lens picking");
                }
                var exposed = Render(new CameraLook { configured = true, autoExposureTarget = .04f });
                Check(exposed.Average(pixel => pixel.g) < original.Average(pixel => pixel.g) - 10, "automatic exposure");
                Check(Changed(Render(new CameraLook { configured = true, aperture = .5f, focus = .15f })) > 8, "optical depth of field");
                previewCamera.RemoveCommandBuffer(CameraEvent.AfterForwardAlpha, pattern);
                var wall = GameObject.CreatePrimitive(PrimitiveType.Cube);
                var block = GameObject.CreatePrimitive(PrimitiveType.Cube);
                try
                {
                    var rotation = Quaternion.LookRotation(-front, Vector3.up);
                    wall.transform.SetPositionAndRotation(rotation * Vector3.forward * .55f, rotation);
                    wall.transform.localScale = new Vector3(3, 2, .1f);
                    block.transform.SetPositionAndRotation(Vector3.zero, rotation * Quaternion.Euler(0, 0, 20));
                    var unshaded = Render(null);
                    var shaded = Render(new CameraLook { configured = true, ambientOcclusion = 4 });
                    Check(shaded.Where((p, i) => p.g + 5 < unshaded[i].g).Count() > 8, "ambient occlusion");
                }
                finally
                {
                    block.SetActive(false);
                    wall.SetActive(false);
                    Destroy(block);
                    Destroy(wall);
                    previewCamera.AddCommandBuffer(CameraEvent.AfterForwardAlpha, pattern);
                }
                foreach (var aa in new[] { FinishAntialias.FXAA, FinishAntialias.SMAA })
                    Check(Changed(Render(new CameraLook { configured = true, antialias = aa })) > 8, aa.ToString());
                var spatial = Render(new CameraLook { configured = true, antialias = FinishAntialias.SMAA });
                var single = Render(new CameraLook { configured = true, antialias = FinishAntialias.TAA });
                Check(single.Where((p, i) => Math.Abs(p.g - spatial[i].g) > 3).Count() == 0, "single frame TAA fallback");
                Check(postLayer.antialiasingMode == UnityEngine.Rendering.PostProcessing.PostProcessLayer.Antialiasing.TemporalAntialiasing,
                    "preview TAA");
                Check(Render(null).SequenceEqual(original), "disable restores original pixels");

                ShowCameraLook();
                var edits = new List<KeyChange>();
                void Set(string property, float value)
                {
                    var track = finishTracks[FinishChannel(property)];
                    edits.Add(FinishEdit(track, frame, value));
                }
                Set(nameof(CameraLook.temperature), 30);
                Set(nameof(CameraLook.bloom), 2);
                Set(nameof(CameraLook.grain), .4f);
                Set(nameof(CameraLook.vignette), .3f);
                Set(nameof(CameraLook.chromaticAberration), .2f);
                Set(nameof(CameraLook.lensDistortion), -20);
                Set(nameof(CameraLook.autoExposureTarget), .18f);
                Set(nameof(CameraLook.ambientOcclusion), .8f);
                Set(nameof(CameraLook.aperture), 4);
                Set(nameof(CameraLook.shutterAngle), 180);
                Set(nameof(CameraLook.antialias), (int)FinishAntialias.TAA);
                CommitFinishKeys(edits);
                var edited = CurrentCameraLook.Copy();
                ApplyHistory(false);
                Check(CurrentCameraLook == null, "undo all authored channels as one edit");
                ApplyHistory(true);
                Check(lookFields.All(f => f.read(CurrentCameraLook) == f.read(edited)) && CameraSamples == 1, "redo");
                compareLook.value = true;
                Check(CompareLookInView && DisplayedCameraLook == null, "compare with neutral preview");
                string imagePath = Path.Combine(directory, "post-effects.png");
                WriteOutputImage(imagePath, width, height);
                Check(readback.LoadImage(File.ReadAllBytes(imagePath)) && readback.GetPixels32().Any(p => p.r > p.b + 8),
                    "still export uses work grading during comparison");
                Check(CompareLookInView && !postLayer.enabled && previewCamera.targetTexture == previewTexture,
                    "restore comparison after export");
                compareLook.value = false;
                Execute(Command.Antialias);
                Check(viewOptions.noAA && DisplayedAntialias == FinishAntialias.Standard && CameraSamples == 1,
                    "master switch disables AA");
                Execute(Command.Antialias);
                Check(DisplayedAntialias == FinishAntialias.TAA && CameraSamples == 1, "restore selected AA");
                var path = Path.Combine(directory, "post-effects.avaproject");
                WriteProjectFile(path, CaptureProject());
                using var file = File.OpenRead(path);
                var state = ReadArchive(file, new List<byte[]>(), CancellationToken.None);
                RestoreFinishChannels(state.finishChannels);
                Check(CurrentCameraLook.antialias == FinishAntialias.TAA &&
                    lookFields.All(field => field.read(CurrentCameraLook) == field.read(edited)), "archive");
                var invalidStatic = edited.Copy(); invalidStatic.grain = float.NaN;
                Check(!ValidProductionView(new ViewOptions { look = invalidStatic }), "invalid static intensity");

                RestoreFinishChannels(null);
                var expectedPixels = Render(new CameraLook { configured = true, exposure = -1, saturation = .75f });
                viewOptions.look = new CameraLook { configured = true, exposure = -2, saturation = .75f };
                var exposure = finishTracks[FinishChannel(nameof(CameraLook.exposure))];
                var aaTrack = finishTracks.Single(t => IsFinishAA(t.Channel));
                SetFrame(10);
                Check(CurrentCameraLook.exposure == -2 && finishFields[exposure.Channel].value == -2, "legacy static look");
                SelectTrack(exposure);
                Check(EditFinishTimelineTrack(exposure, frame), "open exposure property from timeline");
                finishFields[exposure.Channel].value = 2;
                ClickSmokeButton(finishMarks[exposure.Channel]);
                Check(exposure.Sample(0) == 2, "first numeric key holds before its time");
                viewOptions.look = new CameraLook { configured = true, exposure = -2, saturation = .75f };
                CommitFinishKeys(new[] { FinishEdit(exposure, 0, -2) });
                SetFrame(6); finishAntialias.index = (int)FinishAntialias.FXAA;
                Check(exposure.Frames.SequenceEqual(new[] { 0, 10 }) && aaTrack.Frames.SequenceEqual(new[] { 6 }) &&
                    finishTracks.Count(t => t.Frames.Count != 0) == 2, "independent sparse channel keys");

                EvaluateAnimation(2.5f, true);
                Check(CurrentCameraLook.exposure == -1 && CurrentCameraLook.antialias == FinishAntialias.Standard &&
                    CurrentCameraLook.saturation == .75f, "subframe interpolation and untouched static channel");
                RenderMoviePreview(movie, width, height, ref readback);
                Check(readback.GetPixels32().SequenceEqual(expectedPixels), "fractional sample reaches clean output pixels");
                SetFrame(6);
                Check(CurrentCameraLook.antialias == FinishAntialias.FXAA &&
                    Mathf.Approximately(finishFields[exposure.Channel].value, .4f), "held AA cut and scrubbed inspector");
                SetFrame(10); SelectTrack(exposure);
                var ease = Controls(64, 0, 127, 64);
                WriteCurve(ease);
                Check(exposure.Sample(5.5f) < .2f, "timeline ease-in changes the exposure ramp");
                string animatedPath = Path.Combine(directory, "animated-effects.avaproject");
                WriteProjectFile(animatedPath, CaptureProject());
                using var animated = File.OpenRead(animatedPath);
                var restored = ReadArchive(animated, new List<byte[]>(), CancellationToken.None);
                RestoreFinishChannels(null); viewOptions.look = restored.display.look; RestoreFinishChannels(restored.finishChannels);
                EvaluateAnimation(5.5f, false);
                Check(Mathf.Approximately(CurrentCameraLook.exposure, Mathf.Lerp(-2, 2, ease.Evaluate(.55f))) && CurrentCameraLook.antialias == FinishAntialias.Standard &&
                    CurrentCameraLook.saturation == .75f, "saved subframe animation and legacy baseline");

                SetFrame(10);
                CommitFinishKeys(new[] { new KeyChange { Track = exposure, Frame = 0, DocumentFrame = 10 } });
                SelectTrack(exposure); DeleteKeys();
                Check(CurrentCameraLook.exposure == -2 && CurrentCameraLook.antialias == FinishAntialias.FXAA,
                    "last-key deletion restores the static property without affecting another track");
                ApplyHistory(false);
                Check(CurrentCameraLook.exposure == 2 && CurrentCameraLook.antialias == FinishAntialias.FXAA, "undo last-key deletion");
                restored.finishChannels.Single(c => c.property == nameof(CameraLook.antialias)).values[0] = .5f;
                bool rejected = false;
                try { ValidateFinishChannels(restored.finishChannels); } catch (InvalidDataException) { rejected = true; }
                Check(rejected, "reject non-integral antialias key");
                Debug.Log("AVA_POST_EFFECTS PASS " + (warp ? "WARP " : "") + SystemInfo.graphicsDeviceName);
            }
            finally
            {
                if (modal != null) CloseDialog();
                viewOptions.look = saved;
                RestoreFinishChannels(savedChannels);
                ChangeMode(selection.modelMode); SetFrame(selection.frame); SelectTrack(selection.selectedTrack);
                undo.Clear(); foreach (var group in past.Reverse()) undo.Push(group);
                redo.Clear(); foreach (var group in future.Reverse()) redo.Push(group);
                RefreshKeyButtons();
                previewCamera.RemoveCommandBuffer(CameraEvent.AfterForwardAlpha, pattern);
                pattern.Release();
                Destroy(texture);
                if (readback != null) Destroy(readback);
                ApplyView();
            }
        }

        IEnumerator CheckPostEffectMovies(string directory)
        {
            var block = GameObject.CreatePrimitive(PrimitiveType.Cube);
            var savedLook = viewOptions.look;
            var firstKey = cameraTrack.KeyAt(0);
            var lastKey = cameraTrack.KeyAt(5);
            bool hadShotRig = shotTrack != null;
            SetShotRig(true);
            var cutKey = shotTrack.KeyAt(4);
            var middleKey = shotTrack.KeyAt(2);
            var savedCamera = cameraC.KeyAt(0);
            var savedChannels = CaptureFinishChannels();
            Texture2D preview = null;
            try
            {
                block.transform.rotation = Quaternion.Euler(12, 15, 20);
                var pose = CameraPose.Initial;
                pose.Center.x = -5;
                cameraTrack.Write(0, pose);
                pose.Center.x = 5;
                cameraTrack.Write(5, pose);
                shotTrack.Write(4, .5f);
                var settings = new MovieSettings { width = 256, height = 192, fps = 30, first = "0", last = "5", audio = false };
                foreach (var item in new[] {
                    ("neutral", new CameraLook()),
                    ("shutter", new CameraLook { configured = true, shutterAngle = 360 }),
                    ("taa", new CameraLook { configured = true, antialias = FinishAntialias.TAA })
                })
                {
                    viewOptions.look = item.Item2;
                    yield return ExportMovie(Path.Combine(directory, item.Item1 + ".avi"), settings);
                    if (movieError != null) yield break;
                }
                viewOptions.look = new CameraLook { configured = true, exposure = -.75f };
                shotTrack.Write(2, .5f);
                shotTrack.Write(4, 1f);
                pose.ViewAngle = 52;
                cameraC.Write(0, pose);
                var focus = finishTracks[FinishIndex(0, 1)];
                focus.Write(2, new FinishValue(1));
                focus.Write(4, new FinishValue(7));
                finishTracks[FinishIndex(1, 1)].Write(2, new FinishValue(2));
                finishTracks[2].Write(0, new FinishValue(0));
                finishTracks[2].Write(5, new FinishValue(1));
                ShowOutputCamera();
                settings.fps = 60;
                for (int index = 0; index < 12; index++)
                {
                    float at = index * .5f;
                    EvaluateAnimation(at, false);
                    var look = DisplayedCameraLook;
                    if (ViewCamera != CameraAtIndex(index / 4) || !Mathf.Approximately(look.glow, Mathf.Min(1, at / 5)) ||
                        (index / 4 == 1 && (!Mathf.Approximately(look.focus, 1 + (at - 2) * 3) || look.blur != 2)) ||
                        (index >= 8 && ViewCamera.Current.ViewAngle != 52))
                    {
                        movieError = "Camera, focus or Post differs at " + at;
                        yield break;
                    }
                    string image = RenderMoviePreview(settings, settings.width, settings.height, ref preview);
                    File.WriteAllBytes(Path.Combine(directory, $"cut-{index:D2}.png"), Convert.FromBase64String(image));
                }
                compareDocument = documentGeneration;
                compareBaseline = null;
                compareLook.value = true;
                yield return ExportMovie(Path.Combine(directory, "cuts.mp4"), settings);
                compareLook.value = false;
            }
            finally
            {
                block.SetActive(false);
                Destroy(block);
                viewOptions.look = savedLook;
                cameraTrack.Write(0, firstKey);
                cameraTrack.Write(5, lastKey);
                if (preview != null) Destroy(preview);
                RestoreFinishChannels(savedChannels);
                cameraC.Write(0, savedCamera);
                shotTrack.Write(2, middleKey);
                shotTrack.Write(4, cutKey);
                SetShotRig(hadShotRig);
                Seek(frame);
            }
        }
    }
}
