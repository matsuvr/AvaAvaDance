using System;
using System.Collections.Generic;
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
                var model = ReadModelFile(modelPath ?? path);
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
            void Toggle(Actor owner, Command command, bool apply)
            {
                ChooseMode(owner.label);
                Require(actor == owner && Available(command), "Select model with VRM constraints");
                Require(commands[command].Checked() != apply, "Previous menu check state");
                Require(Execute(command), "Execute constraint mode command");
                Require(commands[command].Checked() == apply,
                    "Apply constraint mode and update the menu check mark");
            }
            void ToggleContext(DesktopContext menu, Command command, bool nodesApplied, bool springLimitsApplied)
            {
                JToken Entry(Command id, bool applied)
                {
                    var entry = menu.entries.Single(node => (string)node["label"] == MenuEntryName(id));
                    Require(menu.Valid() && (bool)entry["enabled"] && (bool)entry["checked"] == applied,
                        "Context shows the targeted model's constraint state");
                    return entry;
                }
                var nodes = Entry(Command.VrmConstraints, nodesApplied);
                var springs = Entry(Command.SpringBoneLimits, springLimitsApplied);
                menu.actions[(int)(command == Command.VrmConstraints ? nodes : springs)["command"]]();
                Require(!menu.Valid(), "Context expires after its displayed constraint state changes");
            }

            Time.captureFramerate = 60;
            Require(!Available(Command.VrmConstraints) && !Available(Command.SpringBoneLimits), "No constraint commands without a model");
            var first = await Import();
            await CheckIncompleteAvatarImport(path, directory, first);
            WriteTestPose(first);
            await WaitForSimulation();
            Require(!first.ignoreVrmNodeConstraints && !first.ignoreSpringBoneLimits, "New VRM applies its authored constraints");
            NodePose(first, true, "Imported node constraints");
            SpringPose(first, true, "Imported cone");
            string project = Path.Combine(directory, "vrm-constraints.avaproject");
            await SaveProjectAsync(project, new RuntimeOnlyAwaitCaller());

            SelectSceneTracks(first.modelSwitch);
            Require(!vrmNodeConstraintsToggle.ClassListContains("hidden") && vrmNodeConstraintsToggle.value &&
                !springBoneLimitsToggle.ClassListContains("hidden") && springBoneLimitsToggle.value &&
                sharedBottom[2] == vrmNodeConstraintsToggle && sharedBottom[3] == springBoneLimitsToggle,
                "Both model settings appear directly below the property target");
            var at = frame;
            var revision = Bone(first, "ConstraintRotation").Track.Revision;
            var timelineMenu = new DesktopContext { element = timeline };
            AddDopeSheetContext(timelineMenu, new Vector2(NameWidth + FrameWidth * 7.5f, RowHeight / 2), null);
            ToggleContext(timelineMenu, Command.VrmConstraints, nodesApplied: true, springLimitsApplied: true);
            Require(frame == at && Bone(first, "ConstraintRotation").Track.Revision == revision &&
                first.ignoreVrmNodeConstraints && !vrmNodeConstraintsToggle.value && springBoneLimitsToggle.value,
                "Timeline toggle changes only the node constraints without seeking or editing keys");
            NodePose(first, false, "Ignoring constraints restores the key pose immediately");
            await WaitForSimulation();
            SpringPose(first, true, "Turning off node constraints keeps spring limits");
            springBoneLimitsToggle.value = false;
            vrmNodeConstraintsToggle.value = true;
            Require(commands[Command.VrmConstraints].Checked() && !commands[Command.SpringBoneLimits].Checked(),
                "Property toggles update the model menu independently");
            await WaitForSimulation();
            NodePose(first, true, "Turning off spring limits keeps node constraints");
            SpringPose(first, false, "Ignored cone permits a greater bend");
            vrmNodeConstraintsToggle.value = false;
            await WaitForSimulation();
            NodePose(first, false, "Node constraints stay disabled on later frames");
            Require(ProjectChanged(), "Mode change marks the project dirty");

            var unconstrained = await Import(unconstrainedPath);
            WriteTestPose(unconstrained);
            await WaitForSimulation();
            Require(!Available(Command.VrmConstraints) && !Available(Command.SpringBoneLimits), "VRM without authored limits has no constraint commands");
            SelectSceneTracks(unconstrained.modelSwitch);
            Require(vrmNodeConstraintsToggle.ClassListContains("hidden") && springBoneLimitsToggle.ClassListContains("hidden"),
                "Model without authored limits has neither constraint property");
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
            SelectSceneTracks(second.modelSwitch);
            var objectMenu = new DesktopContext();
            AddObjectContext(objectMenu, first.modelSwitch, first);
            ToggleContext(objectMenu, Command.SpringBoneLimits, nodesApplied: false, springLimitsApplied: false);
            Require(first.ignoreVrmNodeConstraints && !first.ignoreSpringBoneLimits && actor == second &&
                selectedTrack == second.modelSwitch && vrmNodeConstraintsToggle.value && springBoneLimitsToggle.value,
                "Object context affects only the clicked model and preserves selection");
            springBoneLimitsToggle.value = false;

            await SaveProjectAsync(project, new RuntimeOnlyAwaitCaller());
            await OpenProjectAsync(project);
            await WaitForSimulation();
            Require(!ProjectChanged() && drawOrder.Count == 2, "Reopen the saved modes");
            NodePose(drawOrder[0], false, "Reopened first model ignores node constraints");
            SpringPose(drawOrder[0], true, "Reopened first model applies its cone");
            NodePose(drawOrder[1], true, "Reopened second model applies node constraints");
            SpringPose(drawOrder[1], false, "Reopened second model ignores its cone");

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
            SpringPose(drawOrder[0], true, "First model cone after rollback");
            NodePose(drawOrder[1], true, "Second model after rollback");
            SpringPose(drawOrder[1], false, "Second model cone after rollback");

            Toggle(drawOrder[0], Command.VrmConstraints, true);
            Toggle(drawOrder[1], Command.SpringBoneLimits, true);
            await WaitForSimulation();
            NodePose(drawOrder[0], true, "Restored node constraints");
            SpringPose(drawOrder[1], true, "Restored authored cone");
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
            var hips = source.bones.Single(b => b.Joint == source.humanBones[HumanBodyBones.Hips]).Track;
            var move = BonePose.Rest;
            move.Position = Vector3.forward * .12f;
            hips.Write(3, move);
            RestoreModelPlacement(source, Vector3.right, new Vector3(0, 90, 0), 1.5f);
            string placed = Path.Combine(directory, "placed.vrma");
            SaveVrma(placed);
            RestoreModelPlacement(source, Vector3.zero, Vector3.zero, 1);
            hips.Write(3, null);
            ChooseMode(target.label);
            SetFrame(0);
            sourceHead.Preview(pose);
            var foreign = CaptureMotion(true);
            foreign.rigHash = source.rigProfile.sourceHash;
            int initialHistory = undo.Count;
            ExpectFileError<InvalidDataException>(() => OverwriteMotion(foreign, false));
            if (undo.Count != initialHistory || !sourceHead.HasDraft(0))
                throw new InvalidOperationException("Same-name model with a different rig changed the scene");
            string native = Path.Combine(directory, "target.avamotion");
            SaveMotion(native);
            targetHead.Write(3, pose);
            LoadMotion(native);
            if (!sourceHead.HasDraft(0) || targetHead.LastFrame != 0)
                throw new InvalidOperationException("Standalone motion changed another avatar's draft");
            ApplyHistory(false);
            if (!sourceHead.HasDraft(0) || targetHead.LastFrame != 3)
                throw new InvalidOperationException("Undo standalone motion changed another avatar's draft");
            targetHead.Write(3, null);
            var correction = LayerKey.Identity;
            correction.position = Vector3.right * .02f;
            correction.rotation = Quaternion.Euler(12, 0, 0);
            var layer = new MotionLayer { name = "Head offset" };
            layer.keys.Add(correction);
            targetHead.Layers.Add(layer);
            LoadVrma(placed);
            var targetHips = target.bones.Single(b => b.Joint == target.humanBones[HumanBodyBones.Hips]).Track.Sample(3);
            var head = targetHead.Sample(3);
            if (!sourceHead.HasDraft(0) || (head.Position - correction.position).magnitude > .0001f ||
                Quaternion.Angle(head.Rotation, pose.Rotation) > .2f || Quaternion.Angle(targetHips.Rotation, Quaternion.identity) > .2f ||
                (targetHips.Position - move.Position).magnitude > .001f)
                throw new InvalidOperationException("VRMA import combined model placement or layer corrections twice");
            ApplyHistory(false);
            if (!sourceHead.HasDraft(0) || targetHead.LastFrame != 0)
                throw new InvalidOperationException("Undo VRMA changed another avatar's draft");
            targetHead.Layers.Remove(layer);
            targetHead.Preview(pose);
            var initialPose = targetHead.Sample(0);
            CommitHumanoidMotion(new List<KeyChange> {
                new KeyChange { Track = targetHead, Frame = 0, After = initialPose },
                new KeyChange { Track = targetHead, Frame = 3, After = pose }
            }, new HashSet<Transform>(), 0, 3);
            ApplyHistory(false);
            if (targetHead.LastFrame != 0 || !targetHead.HasDraft(0) || Quaternion.Angle(targetHead.Current.Rotation, pose.Rotation) > .1f)
                throw new InvalidOperationException("Motion Undo lost a draft when the first imported key matched the base");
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
