using System.Collections.Generic;
using System.Linq;

namespace AvaAvaDance
{
    internal static class PasteFeedback
    {
        internal static string Message<TTrack>(IEnumerable<(TTrack Track, string Layer, string Source, int Frame)> changes,
            IReadOnlyList<string> missing)
        {
            var keys = changes.Distinct().ToArray();
            var messages = new List<string> { keys.Length == 0 ? "貼り付け　変更なし" : $"貼り付け　{keys.Length} 個のキー" };
            foreach (var group in keys.GroupBy(key => key.Layer != null).OrderBy(group => group.Key))
            {
                int first = group.Min(key => key.Frame);
                int last = group.Max(key => key.Frame);
                string range = first == last ? first.ToString() : $"{first}～{last}";
                messages.Add(group.Key ? $"ソース内フレーム {range}" : $"フレーム {range}");
            }
            if (missing?.Count > 0)
                messages.Add("貼付先を特定できなかった行　" + missing.Count + "件　" + string.Join("、", missing));
            return string.Join("　｜　", messages);
        }
    }
}
