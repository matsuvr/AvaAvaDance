using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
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
    }
}
