using System.Linq;
using UniGLTF.SpringBoneJobs;
using UniGLTF.SpringBoneJobs.Blittables;
using UniVRM10.FastSpringBones;

namespace AvaAvaDance
{
    public sealed partial class DanceApp
    {
        FastSpringBoneCombinedBuffer springBoneLimitBuffer;

        static void BindSpringBoneLimits(Actor owner)
        {
            foreach (var spring in owner.vrm.SpringBone.Springs)
                for (int i = 0; i + 1 < spring.Joints.Count; i++) {
                    var joint = spring.Joints[i];
                    if (joint != null && joint.m_anglelimitType != AnglelimitTypes.None)
                        owner.constrainedSpringJoints.Add(joint);
                }
        }

        void SyncSpringBoneLimits()
        {
            if (!drawOrder.Any(owner => owner.constrainedSpringJoints.Count > 0 &&
                    (owner.ignoreVrmConstraints || owner.springBoneLimitsIgnored))) {
                springBoneLimitBuffer = null;
                return;
            }

            var combiner = FastSpringBoneService.Instance.BufferCombiner;
            // The combined solver buffer starts with the model settings each time it is rebuilt.
            combiner.ReconstructIfDirty(default).Complete();
            var combined = combiner.Combined;
            if (combined == null) return;

            bool rebuilt = !ReferenceEquals(springBoneLimitBuffer, combined);
            foreach (var owner in drawOrder) {
                if (owner.constrainedSpringJoints.Count == 0) continue;
                bool ignore = owner.ignoreVrmConstraints;
                if (rebuilt ? ignore : ignore != owner.springBoneLimitsIgnored) {
                    foreach (var joint in owner.constrainedSpringJoints) {
                        if (joint == null) continue;
                        var settings = joint.Blittable;
                        if (ignore) settings = new BlittableJointMutable(
                            stiffnessForce: settings.stiffnessForce,
                            gravityPower: settings.gravityPower,
                            gravityDir: settings.gravityDir,
                            dragForce: settings.dragForce,
                            radius: settings.radius,
                            angleLimitType: (float)AnglelimitTypes.None,
                            angleLimit1: settings.anglelimit1,
                            angleLimit2: settings.anglelimit2,
                            angleLimitOffset: settings.anglelimitOffset);
                        combined.SetJointLevel(joint.transform, settings);
                    }
                }
                owner.springBoneLimitsIgnored = ignore;
            }
            springBoneLimitBuffer = combined;
        }
    }
}
