using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UniVRM10;
using UnityEngine;

namespace AvaAvaDance
{
    public sealed partial class DanceApp
    {
        sealed class VrmNodeConstraints
        {
            readonly Vrm10Runtime runtime;
            readonly IVrm10Constraint[] ordered;
            readonly Vrm10RotationConstraint bypass;
            bool ignoring;

            internal IEnumerable<Transform> Joints => ordered.SelectMany(c => new[] { c.ConstraintSource, c.ConstraintTarget });

            VrmNodeConstraints(Vrm10Instance instance, Vrm10Runtime runtime, IVrm10Constraint[] ordered)
            {
                this.runtime = runtime;
                this.ordered = ordered;
                // UniVRM skips a cache entry whose source is absent. Keep the imported components
                // intact and use a separate entry when the editor is bypassing their evaluation.
                bypass = instance.gameObject.AddComponent<Vrm10RotationConstraint>();
                UseOrderedConstraints();
                instance.UpdateType = Vrm10Instance.UpdateTypes.None;
            }

            internal static VrmNodeConstraints Bind(Vrm10Instance instance)
            {
                if (instance.GetComponentsInChildren<IVrm10Constraint>().Length == 0) return null;
                var runtime = instance.Runtime;
                var constraints = runtime.Constraints.Where(c => c.ConstraintSource != null).ToArray();
                if (constraints.Length == 0) return null;

                var byTarget = constraints.ToDictionary(c => c.ConstraintTarget);
                var dependent = constraints.ToDictionary(c => c, _ => new List<IVrm10Constraint>());
                var unresolved = new Dictionary<IVrm10Constraint, int>();
                var ready = new Queue<IVrm10Constraint>();
                var ordered = new List<IVrm10Constraint>(constraints.Length);

                foreach (var constraint in constraints)
                {
                    if (constraint.ConstraintSource == constraint.ConstraintTarget)
                        throw new InvalidDataException("VRMのノード制約が同じノードを参照しています。");
                    var dependencies = new HashSet<IVrm10Constraint>();
                    if (byTarget.TryGetValue(constraint.ConstraintSource, out var dependency)) dependencies.Add(dependency);
                    void AddAncestors(Transform node)
                    {
                        for (; node != null && node != instance.transform; node = node.parent)
                            if (byTarget.TryGetValue(node, out var ancestor) && ancestor != constraint) dependencies.Add(ancestor);
                    }
                    if (constraint is Vrm10AimConstraint)
                    {
                        // The source position and target parent rotation depend on their ancestors.
                        AddAncestors(constraint.ConstraintSource.parent);
                        AddAncestors(constraint.ConstraintTarget.parent);
                    }
                    foreach (var source in dependencies) dependent[source].Add(constraint);
                    unresolved.Add(constraint, dependencies.Count);
                    if (dependencies.Count == 0) ready.Enqueue(constraint);
                }

                while (ready.Count > 0)
                {
                    var constraint = ready.Dequeue();
                    ordered.Add(constraint);
                    foreach (var next in dependent[constraint])
                        if (--unresolved[next] == 0) ready.Enqueue(next);
                }
                if (ordered.Count != constraints.Length) throw new InvalidDataException("VRMのノード制約が循環しています。");
                return new VrmNodeConstraints(instance, runtime, ordered.ToArray());
            }

            void UseOrderedConstraints()
            {
                ordered.CopyTo(runtime.Constraints, 0);
                for (int i = ordered.Length; i < runtime.Constraints.Length; i++) runtime.Constraints[i] = bypass;
            }

            internal void Process(bool ignore)
            {
                if (ignore != ignoring)
                {
                    if (ignore) Array.Fill(runtime.Constraints, bypass);
                    else UseOrderedConstraints();
                    ignoring = ignore;
                }

                runtime.Process();
            }
        }

        static void BindVrmNodeConstraints(Actor owner) => owner.vrmNodeConstraints = VrmNodeConstraints.Bind(owner.vrm);

        static void ApplyVrmNodeConstraints(Actor owner) => owner.vrmNodeConstraints?.Process(owner.ignoreVrmConstraints);

        void UpdateVrmNodeConstraints()
        {
            foreach (var owner in drawOrder)
                if (owner.vrmNodeConstraints != null && owner.vrm.isActiveAndEnabled) ApplyVrmNodeConstraints(owner);
        }
    }
}
