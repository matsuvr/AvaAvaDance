using Ava.Extensions;

namespace UnityEngine
{
    static class Debug
    {
        public static void LogWarning(string message) { }
    }
}

namespace AvaAvaDance
{
    public sealed partial class DanceApp
    {
        sealed class Registration(Action remove) : IDisposable
        {
            public void Dispose() => Interlocked.Exchange(ref remove, null)?.Invoke();
        }

        internal IEnumerable<int> ProbeHooks(int dep2, int dep3, int priority, int before, int during)
        {
            var registrations = new IDisposable[4];
            var calls = new List<int>();
            var stage = EvaluationStage.AfterSceneAndAccessories;
            for (int i = 1; i <= 3; i++)
            {
                int hook = i;
                int mask = i == 2 ? dep2 : i == 3 ? dep3 : 0;
                var after = Enumerable.Range(1, 2).Where(d => (mask & (1 << (d - 1))) != 0)
                    .Select(d => d.ToString()).ToArray();
                registrations[i] = ObserveStage(i.ToString(), stage, priority == 0 ? 0 : -i, after, _ => {
                    calls.Add(hook);
                    if (calls.Count == 1)
                    {
                        registrations[during]?.Dispose();
                        throw new InvalidOperationException("probe callback");
                    }
                });
            }
            registrations[before]?.Dispose();
            EmitEvaluation(stage, 12);
            return calls;
        }
    }
}
