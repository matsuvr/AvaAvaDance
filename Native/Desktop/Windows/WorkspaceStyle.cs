using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;

namespace AvaAvaDance.Desktop;

// The host resolves layout rules against application controls; no engine measurements or styles are required.
internal sealed class WorkspaceStyle
{
    private sealed record Token(string Type, string Name, string[] Classes);
    private sealed record Rule(Token[] Tokens, bool[] Direct, int Priority, Dictionary<string, string> Values)
    {
        internal bool Matches(WorkspaceStyle style)
        {
            bool Match(int index, WorkspaceStyle? at)
            {
                if (at == null) return false;
                Token token = Tokens[index];
                if (token.Type.Length > 0 && token.Type != "*" && token.Type != at.type ||
                    token.Name.Length > 0 && token.Name != at.name ||
                    !token.Classes.All(at.classes.Contains)) return false;
                if (index == 0) return true;
                for (var ancestor = at.Parent; ancestor != null; ancestor = ancestor.Parent)
                {
                    if (Match(index - 1, ancestor)) return true;
                    if (Direct[index]) break;
                }
                return false;
            }
            return Match(Tokens.Length - 1, style);
        }
    }

    private static readonly string[] edgeNames = ["top", "right", "bottom", "left"];
    private static readonly Rule[] rules = LoadRules();
    private static Rule[] LoadRules()
    {
        using var stream = typeof(WorkspaceStyle).Assembly.GetManifestResourceStream("WorkspaceTheme.css")
            ?? throw new InvalidOperationException("WPF workspace theme is missing.");
        using var reader = new StreamReader(stream);
        var sheet = Regex.Replace(reader.ReadToEnd(), @"/\*.*?\*/", "", RegexOptions.Singleline);
        var list = new List<Rule>();
        foreach (Match block in Regex.Matches(sheet, @"([^{}]+)\{([^{}]+)\}"))
        {
            var values = new Dictionary<string, string>();
            foreach (string decl in block.Groups[2].Value.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                var pair = decl.Split(':', 2, StringSplitOptions.TrimEntries);
                if (pair.Length == 2) Put(values, pair[0], pair[1]);
            }
            foreach (string selector in block.Groups[1].Value.Split(',', StringSplitOptions.TrimEntries))
            {
                var tokens = new List<Token>(); var direct = new List<bool>();
                bool requireParent = false;
                int priority = 0;
                foreach (string part in selector.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                {
                    if (part == ">") { requireParent = true; continue; }
                    string typeName = "", name = ""; var classes = new List<string>();
                    foreach (Match m in Regex.Matches(part, @"([#.])?([\w*-]+)"))
                    {
                        var key = m.Groups[2].Value;
                        switch (m.Groups[1].Value)
                        {
                            case "#": name = key; priority += 100; break;
                            case ".": classes.Add(key); priority += 10; break;
                            default: typeName = key; if (key != "*") priority++; break;
                        }
                    }
                    tokens.Add(new Token(typeName, name, classes.ToArray()));
                    direct.Add(requireParent); requireParent = false;
                }
                if (tokens.Count > 0) list.Add(new Rule(tokens.ToArray(), direct.ToArray(), priority, values));
            }
        }
        return list.OrderBy(rule => rule.Priority).ToArray();
    }



    private static void Put(Dictionary<string, string> values, string key, string value)
    {
        if (key is "margin" or "padding" or "border-width" or "border-color")
        {
            string[] parts = value.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length is < 1 or > 4) return;
            string[] expanded = [parts[0], parts.Length > 1 ? parts[1] : parts[0], parts.Length > 2 ? parts[2] : parts[0],
                parts.Length == 4 ? parts[3] : parts.Length > 1 ? parts[1] : parts[0]];
            for (int i = 0; i < 4; i++)
            {
                string edge = key.StartsWith("border-") ? "border-" + edgeNames[i] + key[6..] : key + "-" + edgeNames[i];
                values[edge] = expanded[i];
            }
        }
        else values[key] = value;
    }

    // Computed at construction for fast lookup during Measure/Arrange.
    private readonly Dictionary<string, string> values = new();
    private readonly string type, name;
    private readonly HashSet<string> classes;
    internal WorkspaceStyle? Parent { get; }
    internal WorkspaceStyle(JsonElement row, WorkspaceStyle? parent)
    {
        Parent = parent;
        type = row.GetProperty("type").GetString() ?? "";
        name = row.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
        classes = row.TryGetProperty("classes", out var names)
            ? names.EnumerateArray().Select(entry => entry.GetString() ?? "").ToHashSet() : [];
        foreach (var rule in rules)
            if (rule.Matches(this)) foreach (var pair in rule.Values) values[pair.Key] = pair.Value;
        if (row.TryGetProperty("style", out var inline))
            foreach (var prop in inline.EnumerateObject()) Put(values, prop.Name, prop.Value.ToString());
        if (name == "workspace" && classes.Contains("scroll-content"))
        {
            // ScrollContentPresenter stretches its content to the current WPF viewport.
            // The initial engine dimensions may still describe the previous monitor.
            values.Remove("width");
            values.Remove("min-height");
            values["flex-grow"] = "1";
        }
    }

    internal string? Get(string key) => values.GetValueOrDefault(key);
    internal string? Inherit(string key) => Get(key) ?? Parent?.Inherit(key);
    internal bool Absolute => Get("position") == "absolute";
    internal bool Row => Get("flex-direction")?.StartsWith("row") == true;
    internal bool Reverse => Get("flex-direction")?.EndsWith("reverse") == true;
    internal bool Wrap => Get("flex-wrap") == "wrap";
    internal double Metric(string key, double basis = double.NaN, double fallback = double.NaN) =>
        Length(Get(key), basis, fallback);
    internal static double Length(string? value, double basis, double fallback)
    {
        if (value == null) return fallback;
        bool percent = value.EndsWith('%');
        string digits = percent ? value[..^1] : value.EndsWith("px") ? value[..^2] : value;
        if (!double.TryParse(digits, NumberStyles.Float, CultureInfo.InvariantCulture, out double n) || !double.IsFinite(n)) return fallback;
        return percent ? double.IsFinite(basis) ? basis * n / 100 : fallback : n;
    }
    internal Thickness Edges(string key) => new(EdgeMetric(key, "left"), EdgeMetric(key, "top"), EdgeMetric(key, "right"), EdgeMetric(key, "bottom"));
    private double EdgeMetric(string key, string edge) => Math.Max(0, Metric(key == "border" ? $"border-{edge}-width" : $"{key}-{edge}", fallback: 0));
}
