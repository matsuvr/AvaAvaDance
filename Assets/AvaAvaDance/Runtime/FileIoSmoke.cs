using System;
using System.IO;
using System.Linq;
using AvaAvaDance.Import;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace AvaAvaDance
{
    public sealed partial class DanceApp
    {
        static void CheckShaderRestoreCases(string directory, string cases)
        {
            byte[] pack = { 11, 22, 33 }, first = { 1 }, second = { 2 }, damaged = { 0 };
            var release = new OfficialShaderRelease("fixture", "Fixture", "1", "",
                new OfficialShaderDownload("first.zip", "", OfficialShaderCatalog.Hash(first)),
                new OfficialShaderDownload("second.zip", "", OfficialShaderCatalog.Hash(second)));
            string cache = Path.Combine(directory, "cache"), payload = Path.Combine(directory, "payload");
            string sources = Directory.CreateDirectory(Path.Combine(cache, release.Id, release.Version)).FullName;
            string bundled = Directory.CreateDirectory(Path.Combine(payload, release.Id)).FullName;
            string hash = OfficialShaderCatalog.Hash(pack), receiptFile = Path.Combine(sources, "consent.json");
            int count = 0, accepted = 0;
            foreach (string line in File.ReadLines(cases))
            {
                var row = JArray.Parse(line);
                if ((string)row[0] != "shaderRestore") throw new InvalidDataException("Unknown restore case " + line);
                int receiptFault = (int)row[1], metadataFault = (int)row[2];
                string[] SourceHashes(bool reversed) => (reversed ? release.Downloads.Reverse() : release.Downloads)
                    .Select(download => download.Sha256).ToArray();
                var receipt = new OfficialShaderConsent {
                    id = receiptFault == 2 ? "other" : release.Id, version = receiptFault == 3 ? "0" : release.Version,
                    acceptedUtc = receiptFault == 4 ? "" : "2000-01-01T00:00:00Z",
                    sourceSha256 = SourceHashes(receiptFault == 5), packSha256 = receiptFault == 6 ? "wrong" : hash
                };
                var metadata = new OfficialShaderPayload {
                    id = metadataFault == 2 ? "other" : release.Id, version = metadataFault == 3 ? "0" : release.Version,
                    unity = metadataFault == 4 ? "other" : ShaderLibrary.UnityVersion,
                    sourceSha256 = SourceHashes(metadataFault == 5), packSha256 = metadataFault == 6 ? "" : hash
                };
                if (receiptFault == 1) File.Delete(receiptFile);
                else File.WriteAllText(receiptFile, receiptFault == 7 ? new string(' ', 8193) : JsonUtility.ToJson(receipt));
                string metadataFile = Path.Combine(bundled, "install.json");
                if (metadataFault == 1) File.Delete(metadataFile);
                else File.WriteAllText(metadataFile, JsonUtility.ToJson(metadata));
                File.WriteAllBytes(Path.Combine(sources, "first.zip"), (int)row[3] == 1 ? damaged : first);
                File.WriteAllBytes(Path.Combine(sources, "second.zip"), (int)row[4] == 1 ? damaged : second);
                File.WriteAllBytes(Path.Combine(bundled, "shaders.avadshader"), (int)row[5] == 1 ? damaged : pack);
                bool expected = (int)row[6] == 1;
                foreach (bool preload in new[] { false, true })
                {
                    byte[] restored = null;
                    string digest = null;
                    try { restored = OfficialShaderStore.ReadConsentedPack(release, payload, cache, out digest, preload); }
                    catch (FileNotFoundException) when (!expected) { }
                    catch (InvalidDataException) when (!expected) { }
                    if (expected != (restored != null) || (expected && (hash != digest || !pack.SequenceEqual(restored))))
                        throw new InvalidOperationException("Shader restore mismatch: " + line + ", preload=" + preload);
                }
                count++;
                if (expected)
                {
                    accepted++;
                    File.Delete(receiptFile);
                    string previousCache = OfficialShaderStore.VerificationCacheRoot;
                    try
                    {
                        OfficialShaderStore.VerificationCacheRoot = cache;
                        var prepared = OfficialShaderStore.PrepareVerifiedPack(release, payload, null, default).GetAwaiter().GetResult();
                        if (!pack.SequenceEqual(prepared.bytes) || prepared.digest != hash || File.Exists(receiptFile))
                            throw new InvalidOperationException("Prepared shader identity or consent order changed");
                        OfficialShaderStore.WriteConsent(release, prepared.digest);
                        var restored = OfficialShaderStore.ReadConsentedPack(release, payload, cache, out string recorded);
                        if (recorded != hash || restored == null || !restored.SequenceEqual(pack))
                            throw new InvalidOperationException("Receipt does not identify the prepared bytes");
                    }
                    finally { OfficialShaderStore.VerificationCacheRoot = previousCache; }
                }
            }
            if (count == 0 || accepted == 0 || accepted == count) throw new InvalidDataException("Incomplete shader restore observations");
            Debug.Log("AVA_SHADER_RESTORE PASS " + count);
        }

        static void CheckLockedDestination(string path, Action save)
        {
            var original = File.ReadAllBytes(path);
            using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                ExpectFileError<IOException>(save);
            if (!original.SequenceEqual(File.ReadAllBytes(path)) ||
                Directory.GetFiles(Path.GetDirectoryName(path), "*.tmp").Length != 0)
                throw new InvalidOperationException("Failed save changed the destination or left a temporary file: " + path);
        }

        static void ExpectFileError<T>(Action operation) where T : Exception
        {
            try { operation(); }
            catch (T) { return; }
            throw new InvalidOperationException("Expected " + typeof(T).Name + " from " + operation.Method.Name);
        }

        void CheckFileIo(string directory, string pack)
        {
            void Check(bool ok, string message) { if (!ok) throw new InvalidOperationException(message); }
            string PathInRun(string name) => Path.Combine(directory, name);
            string MaterialShader() => actor.avatar.GetComponentInChildren<Renderer>().sharedMaterial.shader.name;
            CheckExtensibleWave();

            var binary = Enumerable.Range(0, 10).Select(i => (byte)i).ToArray();
            for (int length = 0; length <= 8; length++)
            {
                var projection = UniGLTF.Glb.Create("{\"name\":\"動作\"}" + new string(' ', length % 4),
                    new ArraySegment<byte>(binary, 2, length));
                var reference = projection.ToBytes();
                Check(reference.SequenceEqual(EncodeProjection(projection, reference.Length)) &&
                    EncodeProjection(projection, reference.Length - 1) == null, "Projected motion encoding and size limit");
            }
            var applied = actor.avatar.GetComponentInChildren<Renderer>().sharedMaterial;
            var count = shaderLibrary.Count;
            Check(MaterialShader() == "AvaAvaDance/GrabFixture" && shaderLibrary.Load(pack) == 0, "Duplicate shader pack");
            var broken = PathInRun("broken.avadshader");
            File.WriteAllBytes(broken, new byte[32]);
            ExpectFileError<InvalidDataException>(() => shaderLibrary.Load(broken));
            Check(shaderLibrary.Count == count && shaderLibrary.ProjectPackCount == 1 &&
                actor.avatar.GetComponentInChildren<Renderer>().sharedMaterial == applied, "Rejected shader pack changed bindings");

            var originalActor = actor;
            var order = drawOrder.ToArray();
            var badModel = new UnityPackageReader.PackageAsset(new string('a', 32), "Assets/Broken.fbx", new byte[32], null);
            ExpectFileError<InvalidOperationException>(() => ImportModel(badModel, new() { badModel }, null));
            string externalVrm = PathInRun("external.vrm");
            using (var stream = File.Create(externalVrm))
            {
                var gltf = new JObject { ["asset"] = new JObject { ["version"] = "2.0" },
                    ["buffers"] = new JArray(new JObject { ["byteLength"] = 4 }),
                    ["images"] = new JArray(new JObject { ["uri"] = "external.png" }) };
                AvaGlb.WriteHeader(stream, gltf, 4096, 4);
                stream.Write(new byte[4], 0, 4);
            }
            var vrm = ReadModelFile(externalVrm);
            ExpectFileError<InvalidDataException>(() => ImportModel(vrm, new() { vrm }, null));
            Check(actor == originalActor && drawOrder.SequenceEqual(order) && MaterialShader() == "AvaAvaDance/GrabFixture", "Rejected model changed actors");

            string unrelated = OfficialShaderStore.ValidatePayload(OfficialShaderCatalog.Vrm);
            Check(shaderLibrary.Load(unrelated) > 0 && ReapplyPackageShaders() == 0 &&
                actor.avatar.GetComponentInChildren<Renderer>().sharedMaterial == applied, "Unrelated pack changed an existing material");
            count = shaderLibrary.Count;
            var slot = EnumerateMaterials().First(e => e.renderer.sharedMaterials[e.index] == applied);
            var toon = shaderLibrary.MaterialShaders().First(e => e.name.Contains("MToon") &&
                new MaterialProperties(shaderLibrary.Resolve(e.guid)).Color != null);
            FocusMaterial(slot.slot.Id);
            materialFields.Q<Bindings.DropdownField>("material-shader").value = toon.name;
            materialFields.Q<Bindings.TextField>("material-BaseColor").value = "#336699";
            void CheckAssignedShader()
            {
                PrepareRenderLooks();
                try
                {
                    var material = actor.avatar.GetComponentInChildren<Renderer>().sharedMaterial;
                    Check(material.shader == shaderLibrary.Resolve(toon.guid), "Imported shader selection");
                    var color = material.GetColor(new MaterialProperties(material.shader).Color);
                    Check(ColorUtility.ToHtmlStringRGB(color) == "336699", "Imported shader color");
                }
                finally { RestoreRenderLooks(); }
                Check(MaterialShader() == "AvaAvaDance/GrabFixture", "Source material was changed");
            }
            CheckAssignedShader();
            ApplyHistory(false);
            ApplyHistory(false);
            Check(!slotLooks.ContainsKey(slot.slot.Id), "Undo shader and base color");
            ApplyHistory(true);
            ApplyHistory(true);
            CheckAssignedShader();
            SelectInspector(InspectorTab.Channels);

            ChangeMode(false);
            string motion = PathInRun("scene.avamotion"), project = PathInRun("saved.avaproject");
            SaveMotion(motion);
            SaveProject(project);
            SetFrame(13);
            RegisterKey(cameraTrack);
            Check(ProjectChanged(), "Fixture edit did not mark the project dirty");
            CheckLockedDestination(motion, () => SaveMotion(motion));
            CheckLockedDestination(project, () => SaveProject(project));
            Check(ProjectChanged() && projectPath == project, "Failed save changed the saved baseline");
            SaveMotion(motion);
            front = Vector3.right;
            SaveProject(project);
            Check(!ProjectChanged(), "Successful overwrite did not update the saved baseline");

            var badMotion = CaptureMotion(false);
            badMotion.tracks[0].id = "must-never-be-applied";
            badMotion.tracks.Last().frames[0] = 1;
            string invalid = PathInRun("invalid.avamotion");
            WriteFile(invalid, EncodeMotion(badMotion, "Invalid"));
            string before = JsonUtility.ToJson(CaptureMotion(false));
            int history = undo.Count;
            ExpectFileError<InvalidDataException>(() => LoadMotion(invalid));
            Check(JsonUtility.ToJson(CaptureMotion(false)) == before && undo.Count == history, "Late invalid track partially applied");
            ChangeMode(true);
            ExpectFileError<InvalidDataException>(() => LoadMotion(motion));
            ChangeMode(false);
            WriteKey(cameraTrack, null);
            SetShotRig(true);
            shotTrack.Write(3, .5f);
            SetFrame(13);
            Check(OutputCamera == cameraB, "Existing scene uses the second camera");
            var exposure = finishTracks[FinishChannel(nameof(CameraLook.exposure))];
            exposure.Restore(new FinishValue(.75f));
            string cameraId = cameraTrack.Id;
            history = undo.Count;
            LoadMotion(motion);
            Check(cameraTrack.KeyAt(13) != null && undo.Count == history + 1 &&
                OutputCamera == cameraTrack && shotTrack.KeyAt(3) == null, "Single-camera motion replaces the cut list");
            Check(exposure.Draft == .75f, "Scene overwrite preserves the finish draft");
            ApplyHistory(false);
            Check(cameraTrack.KeyAt(13) == null && cameraTrack.Id == cameraId && OutputCamera == cameraB && exposure.Draft == .75f,
                "Scene overwrite Undo");
            ApplyHistory(true);
            Check(cameraTrack.KeyAt(13) != null && cameraTrack.Id == cameraId && OutputCamera == cameraTrack && exposure.Draft == .75f,
                "Scene overwrite Redo");

            ClearAllActors();
            shaderLibrary.Dispose();
            shaderLibrary = new ShaderLibrary();
            OpenProject(project);
            Check(front == Vector3.right, "Project did not restore camera orientation independently of the active actor");
            Check(cameraTrack.KeyAt(13) != null && shaderLibrary.Count == count && MaterialShader() == "AvaAvaDance/GrabFixture",
                "Project did not restore motion, model and embedded shader");
            CheckAssignedShader();
            string badProject = PathInRun("broken.avaproject");
            File.Copy(project, badProject);
            using (var stream = File.Open(badProject, FileMode.Open, FileAccess.ReadWrite))
            {
                var reader = new ProjectResourceReader(stream, MaxProjectJson);
                int length = reader.Seek("shader/1", ShaderLibrary.MaxBytes);
                stream.Write(new byte[length], 0, length);
            }
            SetFrame(18);
            RegisterKey(cameraTrack);
            string actorId = actor.id;
            history = undo.Count;
            ExpectFileError<InvalidDataException>(() => OpenProject(badProject));
            Check(actor.id == actorId && drawOrder.Count == order.Length && MaterialShader() == "AvaAvaDance/GrabFixture" &&
                shaderLibrary.Count == count && projectPath == project && ProjectChanged() && undo.Count == history &&
                cameraTrack.KeyAt(18) != null, "Failed project shader restore lost workspace state");
            var invalidOrder = CaptureProject();
            invalidOrder.renderOrder = Array.Empty<string>();
            WriteProjectFile(badProject, invalidOrder);
            ExpectFileError<InvalidDataException>(() => OpenProject(badProject));
            Check(actor.id == actorId && undo.Count == history, "Invalid render order changed the active project");
            var invalidMaterialProject = CaptureProject();
            var badLook = invalidMaterialProject.materialLooks.Single().Copy();
            badLook.assignment = Guid.NewGuid().ToString("N");
            badLook.changed |= LookProperty.Assignment;
            invalidMaterialProject.materialLooks = new[] { badLook };
            WriteProjectFile(badProject, invalidMaterialProject);
            ExpectFileError<InvalidDataException>(() => OpenProject(badProject));
            CheckAssignedShader();
            Check(actor.id == actorId && projectPath == project && undo.Count == history && cameraTrack.KeyAt(18) != null,
                "Failed material assignment restore lost workspace state");
            ApplyHistory(false);
            Check(cameraTrack.KeyAt(18) == null && cameraTrack.KeyAt(13) != null, "Undo was not restored");
            Debug.Log("AVA_FILE_IO PASS");
        }

        static void CheckExtensibleWave()
        {
            byte[] Wave(Guid subtype, ushort channels, ushort bits, ushort valid, byte[] samples)
            {
                using var output=new MemoryStream();using var writer=new BinaryWriter(output);
                void Tag(string name)=>writer.Write(System.Text.Encoding.ASCII.GetBytes(name));
                ushort align=(ushort)(channels*bits/8);
                Tag("RIFF");writer.Write(60+samples.Length);Tag("WAVE");Tag("fmt ");writer.Write(40);
                writer.Write((ushort)0xfffe);writer.Write(channels);writer.Write(48000);writer.Write(48000*align);
                writer.Write(align);writer.Write(bits);writer.Write((ushort)22);writer.Write(valid);writer.Write(0);
                writer.Write(subtype.ToByteArray());Tag("data");writer.Write(samples.Length);writer.Write(samples);
                return output.ToArray();
            }
            var pcm=Wave(WavePcmSubtype,2,32,24,new byte[]{0,0,0,64,0,0,0,192});
            var wave=Wave(WaveFloatSubtype,1,32,32,BitConverter.GetBytes(.25f));
            foreach(var (bytes,expected) in new[]{(pcm,new[]{.5f,-.5f}),(wave,new[]{.25f})})
            {
                var clip=DecodeMixWave(bytes,"extensible");
                try
                {
                    var data=new float[expected.Length];
                    if(clip.samples!=1 || clip.channels!=data.Length || clip.frequency!=48000 ||
                        !clip.GetData(data,0) || !data.SequenceEqual(expected))throw new InvalidOperationException("Extensible WAV sample mismatch");
                }
                finally{Destroy(clip);}
            }
            var bad=Wave(Guid.Empty,1,32,32,BitConverter.GetBytes(0f));
            ExpectFileError<InvalidDataException>(()=>DecodeMixWave(bad,"unsupported subtype"));
            Debug.Log("AVA_EXTENSIBLE_WAVE PASS");
        }
    }
}
