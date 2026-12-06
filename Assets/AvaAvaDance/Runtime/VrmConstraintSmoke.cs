using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using AvaAvaDance.Bindings;
using Newtonsoft.Json.Linq;
using UniGLTF;
using UniGLTF.SpringBoneJobs;
using UniVRM10;
using UnityEngine;

namespace AvaAvaDance
{
    public sealed partial class DanceApp
    {
        async Task CheckVrmConstraints(string path, string unconstrainedPath, string directory)
        {
            void Require(bool condition, string label)
            {
                if (!condition) throw new InvalidOperationException(label);
            }
            async Task WaitForSimulation()
            {
                for (int i = 0; i < 16; i++) await Task.Yield();
            }
            async Task<Actor> Import(string modelPath = null)
            {
                var model = ReadVrmFile(modelPath ?? path);
                await ImportModelAsync(model, new() { model }, null);
                return actor;
            }
            BoneBinding Bone(Actor owner, string name) => owner.bones.Single(b => b.Joint.name == name);
            var keyRotation = Quaternion.AngleAxis(45, Vector3.forward);
            void WriteTestPose(Actor owner)
            {
                Bone(owner, "ConstraintSource").Track.Write(0, new BonePose { Rotation = Quaternion.AngleAxis(60, Vector3.up) });
                foreach (string name in new[] { "ConstraintRotation", "ConstraintCascade", "ConstraintAim", "ConstraintRoll" })
                    Bone(owner, name).Track.Write(0, new BonePose { Rotation = keyRotation });
                SetFrame(0);
            }
            void Rotation(BoneBinding bone, Quaternion expected, string test)
            {
                float difference = Quaternion.Angle(bone.Joint.localRotation, bone.RestRotation * expected);
                Require(difference < 1, $"{test} ({bone.Joint.name}): local rotation differs by {difference}°");
            }
            void NodePose(Actor owner, bool applied, string test)
            {
                var source = Bone(owner, "ConstraintSource");
                var aim = Bone(owner, "ConstraintAim");
                var rotation = Bone(owner, "ConstraintRotation");
                Rotation(rotation, applied ? Quaternion.AngleAxis(30, Vector3.up) : keyRotation, test);
                Rotation(Bone(owner, "ConstraintCascade"), applied ? Quaternion.AngleAxis(15, Vector3.up) : keyRotation, test);
                Rotation(Bone(owner, "ConstraintRoll"), applied ? Quaternion.AngleAxis(30, Vector3.up) : keyRotation, test);
                if (applied)
                    Require(Vector3.Angle(aim.Joint.up, source.Joint.position - aim.Joint.position) < 1, test + ": aim");
                else
                    Rotation(aim, keyRotation, test);
                Require(Quaternion.Angle(rotation.Track.Current.Rotation, keyRotation) < 1, test + ": constraint preserves the key");
            }
            VRM10SpringBoneJoint Hair(Actor owner) => Bone(owner, "HairSpring").Joint.GetComponent<VRM10SpringBoneJoint>();
            void SpringPose(Actor owner, bool applied, string test, bool authored = true)
            {
                var spring = Hair(owner);
                float angle = Vector3.Angle(Vector3.up, spring.transform.localRotation * Vector3.up);
                Require(applied ? Mathf.Abs(angle - 25) < 1 : angle > 60, $"{test}: spring angle {angle}°");
                Require(spring.m_anglelimitType == (authored ? AnglelimitTypes.Cone : AnglelimitTypes.None),
                    test + ": preserve the model's original limit");
            }
            void Toggle(Actor owner, bool apply)
            {
                ChooseMode(owner.label);
                Require(actor == owner && Available(Command.VrmConstraints), "Select model with VRM constraints");
                Require(commands[Command.VrmConstraints].Checked() != apply, "Previous menu check state");
                Require(Execute(Command.VrmConstraints), "Execute constraint mode command");
                Require(owner.ignoreVrmConstraints == !apply && commands[Command.VrmConstraints].Checked() == apply,
                    "Apply constraint mode and update the menu check mark");
            }

            Time.captureFramerate = 60;
            Require(!Available(Command.VrmConstraints), "No constraint command without a model");
            var first = await Import();
            await CheckIncompleteAvatarImport(path, directory, first);
            WriteTestPose(first);
            await WaitForSimulation();
            Require(!first.ignoreVrmConstraints, "New VRM applies its authored constraints");
            NodePose(first, true, "Imported node constraints");
            SpringPose(first, true, "Imported cone");
            string project = Path.Combine(directory, "vrm-constraints.avaproject");
            await SaveProjectAsync(project, new RuntimeOnlyAwaitCaller());

            Toggle(first, false);
            NodePose(first, false, "Ignoring constraints restores the key pose immediately");
            await WaitForSimulation();
            NodePose(first, false, "Node constraints stay disabled on later frames");
            SpringPose(first, false, "Ignored cone permits a greater bend");
            Require(ProjectChanged(), "Mode change marks the project dirty");

            var unconstrained = await Import(unconstrainedPath);
            WriteTestPose(unconstrained);
            await WaitForSimulation();
            Require(!Available(Command.VrmConstraints), "VRM without authored limits has no constraint command");
            NodePose(unconstrained, false, "Nodes without constraints move freely");
            SpringPose(unconstrained, false, "Spring without a limit moves freely", authored: false);
            NodePose(first, false, "Other VRM keeps its mode after import");
            SpringPose(first, false, "Ignored cone after buffer rebuild on import");
            await CheckMotionMaterialWorkflow(first, unconstrained, directory);
            RemoveCurrentAvatar();
            await WaitForSimulation();
            SpringPose(first, false, "Ignored cone after buffer rebuild on removal");

            var second = await Import();
            WriteTestPose(second);
            await WaitForSimulation();
            NodePose(first, false, "First model keeps ignoring node constraints");
            SpringPose(first, false, "First model keeps ignoring the cone");
            NodePose(second, true, "Second model applies its node constraints");
            SpringPose(second, true, "Second model applies its cone");

            await SaveProjectAsync(project, new RuntimeOnlyAwaitCaller());
            await OpenProjectAsync(project);
            await WaitForSimulation();
            Require(!ProjectChanged() && drawOrder.Count == 2, "Reopen the saved modes");
            NodePose(drawOrder[0], false, "Reopened first model ignores node constraints");
            SpringPose(drawOrder[0], false, "Reopened first model ignores the cone");
            NodePose(drawOrder[1], true, "Reopened second model applies node constraints");
            SpringPose(drawOrder[1], true, "Reopened second model applies the cone");

            var invalid = CaptureProject();
            invalid.renderOrder[1] = invalid.renderOrder[0];
            string bad = Path.Combine(directory, "invalid-constraints.avaproject");
            WriteProjectFile(bad, invalid);
            bool rejected = false;
            try { await OpenProjectAsync(bad); }
            catch (InvalidDataException) { rejected = true; }
            await WaitForSimulation();
            Require(rejected && !ProjectChanged() && projectPath == project && drawOrder.Count == 2, "Invalid project rolled back");
            NodePose(drawOrder[0], false, "First model after rollback");
            SpringPose(drawOrder[0], false, "First model cone after rollback");
            NodePose(drawOrder[1], true, "Second model after rollback");
            SpringPose(drawOrder[1], true, "Second model cone after rollback");

            Toggle(drawOrder[0], true);
            await WaitForSimulation();
            NodePose(drawOrder[0], true, "Restored node constraints");
            SpringPose(drawOrder[0], true, "Restored authored cone");
        }

        async Task CheckIncompleteAvatarImport(string source, string directory, Actor current)
        {
            string invalid = Path.Combine(directory, "missing-hand.vrm");
            using (var original = File.OpenRead(source))
            {
                var root = AvaGlb.Read(original, MaxAvaMotionBytes, out long binStart, out long binLength);
                var roles = (JObject)root["extensions"]["VRMC_vrm"]["humanoid"]["humanBones"];
                if (!roles.Remove("leftHand")) throw new InvalidOperationException("Missing humanoid test input");
                original.Position = binStart;
                var buffer = new byte[(int)binLength];
                ReadFully(original, buffer, buffer.Length);
                File.WriteAllBytes(invalid, Glb.Create(root.ToString(), new ArraySegment<byte>(buffer)).ToBytes());
            }
            var order = drawOrder.ToArray();
            var past = undo.ToArray();
            var future = redo.ToArray();
            ImportPickedPackage(invalid);
            while (importing) await Task.Yield();
            if (actor != current || !drawOrder.SequenceEqual(order) || !undo.SequenceEqual(past) || !redo.SequenceEqual(future) ||
                !status.text.Contains("LeftHand"))
                throw new InvalidOperationException("Rejected VRM import changed the editor or omitted the missing role: " + status.text);
        }

        async Task CheckMotionMaterialWorkflow(Actor source, Actor target, string directory)
        {
            var sourceHead = source.bones.Single(b => b.Joint == source.humanBones[HumanBodyBones.Head]).Track;
            var targetHead = target.bones.Single(b => b.Joint == target.humanBones[HumanBodyBones.Head]).Track;
            var pose = BonePose.Rest;
            pose.Rotation = Quaternion.Euler(0, 33, 0);
            ChooseMode(source.label);
            sourceHead.Write(3, pose);
            SetFrame(3);
            string still = Path.Combine(directory, "素材.avapose"), motion = Path.Combine(directory, "素材.avamotion");
            SavePoseFile(still);
            SaveMotion(motion);
            foreach (var file in new[] { still, motion })
            {
                bool single = file == still;
                ChangeMode(false);
                SetFrame(2);
                int history = undo.Count;
                OpenMotionMaterial(file);
                var dialog = modal ?? throw new InvalidOperationException("Material dialog unavailable: " + status.text);
                dialog.Q<Toggle>("material-target-" + source.id).value = false;
                dialog.Q<Toggle>("material-target-" + target.id).value = true;
                dialog.Q<Toggle>("material-sizing").value = false;
                ClickSmokeButton(dialog.Q<Button>("material-insert"));
                while (importing) await Task.Yield();
                int duration = single ? 1 : 4;
                int end = 2 + duration - 1;
                if (modal != null || actor != target || frame != 2 || undo.Count != history + 1 ||
                    targetHead.KeyAt(end) is not BonePose key || Quaternion.Angle(key.Rotation, pose.Rotation) > .2f ||
                    sourceHead.KeyAt(3 + duration) == null || targetHead.KeyAt(end + 1) == null)
                    throw new InvalidOperationException("Cross-avatar material insertion failed: " + status.text);
                ApplyHistory(false);
                if (targetHead.LastFrame != 0 || sourceHead.KeyAt(3) == null || sourceHead.KeyAt(3 + duration) != null)
                    throw new InvalidOperationException("Cross-avatar material undo failed");
            }
            sourceHead.Write(3, null);
            ChooseMode(target.label);
            SetFrame(0);
        }
    }
}
