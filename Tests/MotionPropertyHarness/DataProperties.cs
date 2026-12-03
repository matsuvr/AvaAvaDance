#nullable enable

using System.Numerics;
using Ava.Extensions;
using Ava.MotionSizing;
using AvaAvaDance;
using Newtonsoft.Json.Linq;

static class DataProperties
{
    internal static void ProjectResources(int[] values)
    {
        const int limit = 64 * 1024;
        var models = new JArray();
        var writer = new ProjectResourceWriter();
        var assets = new Dictionary<string, byte[]>();
        var motions = new Dictionary<string, JObject>();
        for (int i = 0; i < values.Length; i++)
        {
            string id = $"model-{i}";
            string guid = (i + 1).ToString("x32");
            string asset = $"models/{i}/assets/{guid}";
            string motion = $"models/{i}/motion";
            models.Add(new JObject { ["id"] = id, ["modelGuid"] = guid });
            assets.Add(asset, Enumerable.Range(0, (int)((uint)values[i] % 65)).Select(n => (byte)(n ^ values[i])).ToArray());
            writer.Add(asset, assets[asset]);
            var payload = new JObject { ["specVersion"] = AvaGlb.Version, ["model"] = id, ["marker"] = values[i] };
            motions.Add(motion, payload);
            using var embedded = new MemoryStream();
            AvaGlb.WriteHeader(embedded, AvaGlb.Root(AvaGlb.MotionExtension, payload), limit, 0);
            writer.Add(motion, embedded.ToArray());
        }

        var state = new JObject { ["others"] = models };
        using var project = new MemoryStream();
        writer.WritePrefix(project, state, limit, 0, CancellationToken.None);
        project.Position = 0;
        var reader = new ProjectResourceReader(project, limit);
        Require(JToken.DeepEquals(state, reader.State), "model IDs and asset GUIDs changed");
        Require(reader.Names.ToHashSet().SetEquals(assets.Keys.Concat(motions.Keys)), "resource entries changed");
        foreach (var (name, expected) in motions.Reverse())
            Require(JToken.DeepEquals(expected, AvaGlb.Extension(reader.ReadGlb(name, limit), AvaGlb.MotionExtension)), name);
        foreach (var (name, expected) in assets.Reverse())
            Require(reader.Read(name, expected.Length).SequenceEqual(expected), name);
    }

    internal static void Retarget(int[] values)
    {
        float Number(int index) => (values.ElementAtOrDefault(index) % 97) / 32f;
        float sourceLength = .5f + MathF.Abs(Number(0));
        float sizeChange = 1.25f + MathF.Abs(Number(1));
        float targetLength = sourceLength * (Number(1) < 0 ? 1f / sizeChange : sizeChange);
        float shinFraction = .25f + MathF.Abs(Number(2)) * .15f;
        RigProfile Rig(float length, float shin) => new() { joints = new[] {
            Joint("root", -1, 0), Joint("hips", 0, length),
            Joint("leftUpperLeg", 1, length), Joint("leftLowerLeg", 2, length * shin), Joint("leftFoot", 3, 0)
        } };
        var source = Rig(sourceLength, shinFraction);
        var target = Rig(targetLength, .75f - shinFraction / 2);
        var translation = new Vector3(Number(3), Number(4), Number(5));
        var rotation = Quaternion.CreateFromYawPitchRoll(Number(6), Number(7), Number(8));
        var bend = Quaternion.CreateFromAxisAngle(Vector3.UnitX, Number(9));
        var sourceKeys = new[] { Bone(), Bone(translation, rotation), Bone(), Bone(rotation: bend), Bone() };
        TrackSnapshot Track(string owner, int i, KeyValue key) => new() {
            Owner = owner, Id = owner + "/" + i, Name = source.joints[i].name, Role = source.joints[i].role,
            Channel = TrackChannel.Bone, RigJointIndex = i, Frames = new[] { 0, 8 },
            Values = new[] { Bone(), key }, Current = Bone(), Revision = i + 100
        };
        var sourceTracks = sourceKeys.Select((key, i) => Track("source", i, key)).ToArray();
        var targetTracks = sourceKeys.Select((_, i) => Track("target", i, Bone())).ToArray();
        var result = NativeMotionSizing.Calculate(new MotionSnapshot {
            Document = 1, Tracks = sourceTracks.Concat(targetTracks).ToArray(), DrawOrder = new[] { "source", "target" }
        }, source, target, new NativeSizingRequest {
            SourceOwner = "source", TargetOwner = "target", FirstFrame = 0, LastFrame = 8,
            Options = new NativeSizingOptions { MatchFeet = false, AlignHands = false, AlignFingers = false,
                AvoidBody = false, Twist = false, Camera = false }
        }, CancellationToken.None);

        Require(result.Document == 1 && result.Edits.All(e => e.Owner == "target"), "edits escaped the target rig");
        Require(sourceTracks[1].Values[1].Position == translation && sourceTracks[3].Values[1].Rotation == bend,
            "source keys were modified");
        KeyValue At(int i) => result.Edits.SingleOrDefault(e => e.Track == targetTracks[i].Id && e.Frame == 8)?.Value
            ?? targetTracks[i].Values[1];
        float ratio = targetLength / sourceLength;
        Near(At(1).Position, translation * ratio, "hip translation did not scale with the leg length");
        Require(MathF.Abs(Quaternion.Dot(At(1).Rotation, rotation)) > .99999f, "hip rotation changed");
        Require(MathF.Abs(Quaternion.Dot(At(3).Rotation, bend)) > .99999f, "knee rotation changed");

        var positions = new Vector3[target.joints.Length];
        var rotations = new Quaternion[target.joints.Length];
        for (int i = 0; i < target.joints.Length; i++)
        {
            var joint = target.joints[i];
            var value = At(i);
            int parent = joint.parent;
            if (parent < 0) { positions[i] = value.Position; rotations[i] = value.Rotation; continue; }
            var offset = new Vector3(0, (float)(joint.y - target.joints[parent].y), 0);
            positions[i] = positions[parent] + Vector3.Transform(offset + value.Position, rotations[parent]);
            rotations[i] = rotations[parent] * value.Rotation;
            if (i >= 3) Require(MathF.Abs(Vector3.Distance(positions[i], positions[parent]) - offset.Length()) < .0002f,
                $"target bone length changed at {joint.name}");
        }
    }

    static RigJoint Joint(string role, int parent, float y) => new() { name = role, role = role, parent = parent, y = y };

    static KeyValue Bone(Vector3 position = default, Quaternion? rotation = null) =>
        new() { Channel = TrackChannel.Bone, Position = position, Rotation = rotation ?? Quaternion.Identity };

    static void Near(Vector3 actual, Vector3 expected, string message) =>
        Require(Vector3.Distance(actual, expected) < .0002f, $"{message}: expected {expected}, got {actual}");

    static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
