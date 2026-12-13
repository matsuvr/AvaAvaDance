using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Text;
using System.Threading;
using AvaAvaDance.Import;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UniGLTF;
using UnityEngine;

namespace AvaAvaDance
{
    public sealed partial class DanceApp
    {
        bool RunMotionProperties(string pipeName, string directory, System.Action addModel)
        {
            using var pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut);
            pipe.Connect(10000);
            using var reader = new StreamReader(pipe, Encoding.UTF8, false, 4096, true);
            using var writer = new StreamWriter(pipe, new UTF8Encoding(false), 4096, true) { AutoFlush = true };
            string request;
            while (!string.IsNullOrEmpty(request = reader.ReadLine()))
            {
                if (request == "abort") return false;
                string error = "";
                try
                {
                    var message = JObject.Parse(request);
                    var values = message["values"].ToObject<int[]>();
                    switch ((string)message["name"])
                    {
                        case "key-order": CheckPropertyKeyOrder(values); break;
                        case "endpoints": CheckPropertyEndpoints(values); break;
                        case "interpolation": CheckPropertyInterpolation(values); break;
                        case "unit-rotation": CheckPropertyRotations(values); break;
                        case "history": CheckPropertyEditing(values, false); break;
                        case "paste": CheckPropertyEditing(values, true); break;
                        case "motion-round-trip": CheckPropertyMotionFile(values, directory); break;
                        case "project-round-trip": CheckPropertyProjectFile(values, directory, addModel); break;
                        case "rig-hierarchy": CheckPropertyRig(values); break;
                        default: throw new InvalidDataException("Unknown motion property.");
                    }
                }
                catch (Exception ex) { error = JsonConvert.SerializeObject(ex.ToString()); }
                writer.WriteLine(error);
            }
            return request != null;
        }

        static void PropertyRequire(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }

        static int PropertyIndex(int token, int count) => (int)(unchecked((uint)token) % (uint)count);

        static BonePose PropertyPose(int token, int index)
        {
            var random = new System.Random(unchecked(token * 397 ^ index));
            float Coordinate() => random.Next(-128, 129) / 32f;
            float Control() => random.Next(0, 17) / 16f;
            var pose = new BonePose {
                Position = new Vector3(Coordinate(), Coordinate(), Coordinate()),
                Rotation = Quaternion.Euler(Coordinate() * 45, Coordinate() * 45, Coordinate() * 45),
                PhysicsOff = random.Next(2) == 0
            };
            if (index % 3 != 0) pose.Curves = new CurveSet { channels = Enumerable.Range(0, 4).Select(_ => new EaseCurve {
                custom = random.Next(4) != 0, a = new Vector2(Control(), Control()), b = new Vector2(Control(), Control())
            }).ToArray() };
            return pose;
        }

        static (int at, BonePose pose)[] PropertyKeys(int[] values) => values.Prepend(0).Append(1)
            .Select((token, index) => (index * 16 + PropertyIndex(token, 15), PropertyPose(token, index))).ToArray();

        static MotionTrack<BonePose> PropertyTrack(string name = "Motion property") =>
            new MotionTrack<BonePose>(name, BonePose.Rest, BonePose.Blend, _ => { });

        static void CheckPropertyPose(BonePose actual, BonePose expected, string context)
        {
            PropertyRequire(Vector3.Distance(actual.Position, expected.Position) < .00005f, context + ": position changed");
            PropertyRequire(Mathf.Abs(Quaternion.Dot(actual.Rotation, expected.Rotation)) > .99999f,
                context + ": orientation changed");
            PropertyRequire(actual.PhysicsOff == expected.PhysicsOff, context + ": physics flag changed");
            for (int axis = 0; axis < 4; axis++)
                PropertyRequire(CurveSet.Get(actual.Curves, axis).Equals(CurveSet.Get(expected.Curves, axis)), context + ": curve changed");
        }

        static IEnumerable<float> PropertySamples((int at, BonePose pose)[] keys)
        {
            for (int i = 0; i < keys.Length; i++)
            {
                int start = keys[i].at;
                yield return start;
                if (i + 1 == keys.Length) break;
                int gap = keys[i + 1].at - start;
                yield return start + gap * .125f;
                yield return start + gap * .5f;
                yield return start + gap * .875f;
            }
        }

        static void CheckPropertyKeyOrder(int[] values)
        {
            var keys = PropertyKeys(values);
            var ordered = PropertyTrack();
            var shuffled = PropertyTrack();
            foreach (var key in keys) ordered.Write(key.at, key.pose);
            foreach (var key in keys.OrderBy(key => values.ElementAtOrDefault(key.at / 16)).ThenByDescending(key => key.at))
                shuffled.Write(key.at, key.pose);
            PropertyRequire(ordered.Frames.SequenceEqual(shuffled.Frames), "key order changed the frame list");
            foreach (float time in PropertySamples(keys)) CheckPropertyPose(shuffled.Sample(time), ordered.Sample(time), $"frame {time}");
        }

        static void CheckPropertyEndpoints(int[] values)
        {
            var keys = PropertyKeys(values);
            var track = PropertyTrack();
            foreach (var key in keys) track.Write(key.at, key.pose);
            foreach (var key in keys) CheckPropertyPose(track.Sample(key.at), key.pose, $"endpoint {key.at}");
            CheckPropertyPose(track.Sample(-1), keys[0].pose, "before first key");
            CheckPropertyPose(track.Sample(keys.Last().at + 1), keys.Last().pose, "after last key");
        }

        static void CheckPropertyRotations(int[] values)
        {
            var keys = PropertyKeys(values);
            var track = PropertyTrack();
            foreach (var key in keys) track.Write(key.at, key.pose);
            foreach (float time in PropertySamples(keys))
            {
                var rotation = track.Sample(time).Rotation;
                PropertyRequire(Mathf.Abs(Quaternion.Dot(rotation, rotation) - 1) < .00002f, $"frame {time}: non-unit quaternion");
            }
        }

        static void CheckPropertyInterpolation(int[] values)
        {
            var keys = PropertyKeys(values);
            var track = PropertyTrack();
            foreach (var key in keys)
            {
                if (key.pose.Curves?.channels != null)
                    for (int i = 0; i < key.pose.Curves.channels.Length; i++)
                    {
                        var curve = key.pose.Curves.channels[i];
                        curve.a.x = 1f / 3;
                        curve.b.x = 2f / 3;
                        key.pose.Curves.channels[i] = curve;
                    }
                track.Write(key.at, key.pose);
            }

            for (int i = 1; i < keys.Length; i++)
            {
                var a = keys[i - 1];
                var b = keys[i];
                foreach (float t in new[] { .125f, .5f, .875f })
                {
                    float Weight(int channel)
                    {
                        var curve = CurveSet.Get(b.pose.Curves, channel);
                        if (!curve.custom) return t;
                        float v = 1 - t;
                        return (3 * v * v * curve.a.y + 3 * v * t * curve.b.y + t * t) * t;
                    }

                    float frame = a.at + (b.at - a.at) * t;
                    var actual = track.Sample(frame);
                    var expected = a.pose.Position;
                    for (int channel = 0; channel < 3; channel++)
                        expected[channel] += (b.pose.Position[channel] - a.pose.Position[channel]) * Weight(channel);
                    PropertyRequire(Vector3.Distance(actual.Position, expected) < .0004f, $"frame {frame}: position did not follow the curves");
                    var rotation = Quaternion.Slerp(a.pose.Rotation, b.pose.Rotation, Weight(3));
                    PropertyRequire(Mathf.Abs(Quaternion.Dot(actual.Rotation, rotation)) > .999999f,
                        $"frame {frame}: rotation did not follow the curve");
                }
            }
        }

        void CheckPropertyEditing(int[] values, bool paste)
        {
            var keys = PropertyKeys(values);
            var track = PropertyTrack();
            int destination = keys.Last().at + 16 + PropertyIndex(values.FirstOrDefault(), 31);
            sceneTracks.Add(track);
            try
            {
                ChangeMode(false);
                SelectTrack(track);
                SetFrame(0);
                if (paste)
                {
                    foreach (var key in keys) track.Write(key.at, key.pose);
                    SelectKeys(0, keys.Last().at, false);
                    CopyKey();
                    SetFrame(destination);
                    PasteOriginalKeys(false);
                    foreach (var key in keys)
                        CheckPropertyPose((BonePose)track.KeyAt(destination + key.at), key.pose, $"pasted key {key.at}");
                    foreach (float time in PropertySamples(keys))
                        CheckPropertyPose(track.Sample(destination + time), track.Sample(time), $"translated sample {time}");
                    return;
                }

                track.Write(keys.Last().at, BonePose.Rest);
                var before = track.Frames.ToDictionary(at => at, track.SnapshotKey);
                CommitKeys(keys.Select(key => new KeyChange { Track = track, Frame = key.at, After = key.pose, DocumentFrame = 0 }));
                var after = track.Frames.ToDictionary(at => at, track.SnapshotKey);
                PropertyRequire(after.Keys.SequenceEqual(keys.Select(key => key.at)) &&
                    keys.All(key => Equals(after[key.at], key.pose)), "edit did not insert and replace the requested keys");
                ApplyHistory(false);
                PropertyRequire(track.Frames.SequenceEqual(before.Keys) && before.All(key => Equals(track.SnapshotKey(key.Key), key.Value)),
                    "undo did not restore the original keys");
                ApplyHistory(true);
                PropertyRequire(track.Frames.SequenceEqual(after.Keys) && after.All(key => Equals(track.SnapshotKey(key.Key), key.Value)),
                    "redo did not restore the edited keys");
            }
            finally
            {
                undo.Clear(); redo.Clear(); keyClipboard.Clear();
                selectedKeys.Clear(); rangeSelected = false;
                SelectTrack(cameraTrack);
                sceneTracks.Remove(track);
                SetFrame(0);
            }
        }

        void CheckPropertyMotionFile(int[] values, string directory)
        {
            var track = actor.bones[0].Track;
            var morph = actor.modelTracks.OfType<MotionTrack<float>>().First();
            var keys = values.Length == 0 ? new[] { (at: 0, pose: PropertyPose(0, 0)) } : PropertyKeys(values);
            if (values.Length > 0) keys[keys.Length - 1].at = MaxFrame;
            string path = Path.Combine(directory, "property.avamotion");
            ResetTrack(track); ResetTrack(morph);
            var curve = CurveSet.Get(PropertyPose(values.FirstOrDefault(), 1).Curves, 0);
            curve.custom = true;
            var weight = new MorphKey { Weight = PropertyIndex(values.LastOrDefault(), 101) / 100f, Curve = curve };
            var emptyLayer = new MotionLayer { name = "Empty property layer" };
            string trackId = track.Id;
            try
            {
                foreach (var key in keys) track.Write(key.at, key.pose);
                int last = keys.Last().at;
                morph.Write(last, weight);
                track.Layers.Add(emptyLayer);
                track.ActiveLayer = emptyLayer.id;
                var saved = CaptureMotion(true);
                WriteFile(path, EncodeMotion(saved, (ExportingGltfData)null));
                ResetTrack(track); ResetTrack(morph);
                track.Write(0, BonePose.Rest);
                morph.Write(last, 0f);
                track.Layers.Clear(); track.ActiveLayer = null;
                string destinationId = Guid.NewGuid().ToString("N");
                track.Id = destinationId;
                ChangeMode(true);
                int history = undo.Count;
                LoadMotion(path);
                PropertyRequire(track.Frames.SequenceEqual(keys.Select(key => key.at)), "motion changed frame numbers or the base-only track");
                foreach (var key in keys) CheckPropertyPose((BonePose)track.KeyAt(key.at), key.pose, $"restored key {key.at}");
                PropertyRequire(Equals(morph.SnapshotKey(last), weight), "motion changed the exact morph weight or curve");
                using var stream = File.OpenRead(path);
                var loaded = DecodeMotion(stream);
                PropertyRequire(loaded.model == saved.model && loaded.scope == "model" &&
                    track.Id == destinationId && loaded.tracks.Single(t => t.name == track.Name).id == trackId,
                    "motion overwrote the destination track identity");
                PropertyRequire(track.ActiveLayer == emptyLayer.id && track.Layers.Single().keys.Count == 0,
                    "motion did not restore the empty editable layer");
                PropertyRequire(undo.Count == history + 1, "motion overwrite must be a single operation");
                ApplyHistory(false);
                PropertyRequire(track.Id == destinationId && track.Layers.Count == 0 && track.Frames.Count == 1 &&
                    Equals(track.KeyAt(0), BonePose.Rest) && Equals(morph.SnapshotKey(last), 0f), "motion Undo did not restore the old tracks");
                ApplyHistory(true);
                PropertyRequire(track.Id == destinationId && track.ActiveLayer == emptyLayer.id && Equals(morph.SnapshotKey(last), weight),
                    "motion Redo changed the destination identity, layer or expression");
            }
            finally
            {
                ResetTrack(track); ResetTrack(morph); track.Write(0, BonePose.Rest); morph.Write(0, 0f);
                track.Layers.Clear(); track.ActiveLayer = null; track.Id = trackId;
                undo.Clear(); redo.Clear();
            }
        }

        static void ResetTrack(MotionTrack track)
        {
            while (track.Frames.Count > 1) track.Write(track.Frames[track.Frames.Count - 1], null);
        }

        void CheckPropertyProjectFile(int[] values, string directory, System.Action addModel)
        {
            if (drawOrder.Count == 1) addModel();
            PropertyRequire(drawOrder.Count == 2, "project fixture must contain two actors");
            string path = Path.Combine(directory, "property.avaproject");
            var keys = drawOrder.Select((owner, i) => (owner, track: owner.bones[0].Track,
                pose: PropertyPose(values.ElementAtOrDefault(i), i + 1))).ToArray();
            int at = 1 + PropertyIndex(values.LastOrDefault(), 7);
            foreach (var entry in keys) entry.track.Write(at, entry.pose);
            var sessionShaders = shaderLibrary;
            using var archiveShaders = new ShaderLibrary();
            try
            {
                shaderLibrary = archiveShaders;
                var project = CaptureProject();
                WriteProjectFile(path, project);
                using var stream = File.OpenRead(path);
                var loaded = ReadArchive(stream, new List<byte[]>(), CancellationToken.None);
                var byId = loaded.others.Prepend(loaded).ToDictionary(model => model.id);
                PropertyRequire(loaded.renderOrder.SequenceEqual(project.renderOrder) && byId.Count == keys.Length,
                    "project changed model order or IDs");
                foreach (var entry in keys)
                {
                    var model = byId[entry.owner.id];
                    PropertyRequire(model.modelGuid == entry.owner.modelGuid &&
                        (model.prefabGuid ?? "") == (entry.owner.prefabGuid ?? "") &&
                        model.modelMotion.model == entry.owner.avatar.name &&
                        model.payload.Any(asset => asset.Guid == model.modelGuid), "project lost its model association");
                    var track = model.modelMotion.tracks.Single(t => t.id == entry.track.Id);
                    PropertyRequire(track.frames.SequenceEqual(new[] { 0, at }), "project changed motion frame numbers");
                    CheckPropertyPose(track.poses[1], entry.pose, $"model {model.id}, frame {at}");
                }
            }
            finally
            {
                shaderLibrary = sessionShaders;
                foreach (var entry in keys) ResetTrack(entry.track);
            }
        }

        static void CheckPropertyRig(int[] values)
        {
            var tokens = values.Prepend(0).Append(1).ToArray();
            var parents = tokens.Select((value, i) => i == 0 ? -1 : PropertyIndex(value, i)).ToArray();
            var local = tokens.Select(PropertyPose).ToArray();
            var order = Enumerable.Range(0, tokens.Length).OrderByDescending(i => tokens[i]).ThenByDescending(i => i).ToArray();
            var indices = new int[order.Length];
            for (int i = 0; i < order.Length; i++) indices[order[i]] = i;
            var profile = RigFiles.Build("Generated rig", "property", order.Select(i => parents[i] < 0 ? -1 : indices[parents[i]]).ToArray(),
                order.Select(i => "joint-" + i).ToArray(), order.Select(i => Matrix4x4.TRS(local[i].Position, local[i].Rotation, Vector3.one)).ToArray(),
                out var matrices);
            var positions = new Vector3[order.Length];
            var rotations = new Quaternion[order.Length];
            for (int i = 0; i < order.Length; i++)
            {
                int parent = parents[i];
                var pose = local[i];
                positions[i] = parent < 0 ? pose.Position : positions[parent] + rotations[parent] * pose.Position;
                rotations[i] = parent < 0 ? pose.Rotation : rotations[parent] * pose.Rotation;
                var joint = profile.joints[indices[i]];
                var point = new Vector3((float)joint.x, (float)joint.y, (float)joint.z);
                PropertyRequire(joint.name == "joint-" + i && joint.parent == (parent < 0 ? -1 : indices[parent]), $"joint {i}: changed parent or name");
                PropertyRequire(Vector3.Distance(point, positions[i]) < .0002f, $"joint {i}: wrong world position");
                PropertyRequire(Mathf.Abs(Quaternion.Dot(new Quaternion(joint.qx, joint.qy, joint.qz, joint.qw), rotations[i])) > .99999f,
                    $"joint {i}: wrong world rotation");
                PropertyRequire(Vector3.Distance(matrices[indices[i]].MultiplyPoint3x4(Vector3.right), positions[i] + rotations[i] * Vector3.right) < .0002f,
                    $"joint {i}: inconsistent coordinate transform");
                if (parent >= 0) PropertyRequire(Mathf.Abs(Vector3.Distance(point, positions[parent]) - pose.Position.magnitude) < .0002f,
                    $"joint {i}: changed bone length");
            }
        }
    }
}
