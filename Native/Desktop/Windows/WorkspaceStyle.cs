using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;

namespace AvaAvaDance.Desktop;

internal sealed class WorkspaceStyle
{
    private sealed record Token(string Type, string Name, string[] Classes, bool DirectParent)
    {
        internal bool Matches(WorkspaceStyle style)
        {
            if (Type.Length > 0 && Type != "*" && Type != style.type) return false;
            if (Name.Length > 0 && Name != style.name) return false;
            foreach (string required in Classes)
                if (!style.classes.Contains(required)) return false;
            return true;
        }
    }

    private sealed record Rule(Token[] Tokens, int Priority, Dictionary<string, string> Values)
    {
        internal bool Matches(WorkspaceStyle style) => Matches(Tokens.Length - 1, style);

        private bool Matches(int index, WorkspaceStyle style)
        {
            var token = Tokens[index];
            if (!token.Matches(style)) return false;
            if (index == 0) return true;
            if (token.DirectParent) return style.Parent != null && Matches(index - 1, style.Parent);
            for (var ancestor = style.Parent; ancestor != null; ancestor = ancestor.Parent)
                if (Matches(index - 1, ancestor)) return true;
            return false;
        }
    }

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
                var tokens = new List<Token>();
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
                    tokens.Add(new Token(typeName, name, classes.ToArray(), requireParent));
                    requireParent = false;
                }
                if (tokens.Count > 0) list.Add(new Rule(tokens.ToArray(), priority, values));
            }
        }
        return list.OrderBy(rule => rule.Priority).ToArray();
    }
    private sealed record EdgeKeys(string Top, string Right, string Bottom, string Left);
    private static readonly EdgeKeys margin = new("margin-top", "margin-right", "margin-bottom", "margin-left");
    private static readonly EdgeKeys padding = new("padding-top", "padding-right", "padding-bottom", "padding-left");
    private static readonly EdgeKeys borderWidth = new("border-top-width", "border-right-width", "border-bottom-width", "border-left-width");
    private static readonly EdgeKeys borderColor = new("border-top-color", "border-right-color", "border-bottom-color", "border-left-color");
    private static readonly Rule[] rules = LoadRules();

    private static void Put(Dictionary<string, string> values, string key, string value)
    {
        var edges = key switch
        {
            "margin" => margin, "padding" => padding,
            "border-width" => borderWidth, "border-color" => borderColor,
            _ => null
        };
        if (edges == null)
        {
            values[key] = value;
            return;
        }
        string[] parts = value.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length is < 1 or > 4) return;
        string right = parts.Length > 1 ? parts[1] : parts[0];
        values[edges.Top] = parts[0];
        values[edges.Right] = right;
        values[edges.Bottom] = parts.Length > 2 ? parts[2] : parts[0];
        values[edges.Left] = parts.Length == 4 ? parts[3] : right;
    }

    private readonly Dictionary<string, string> values = new();
    private readonly string type, name;
    private readonly HashSet<string> classes;
    internal bool HasClass(string name) => classes.Contains(name);
    internal bool Selected => HasClass("active-tool") || HasClass("selected") || HasClass("selected-track") || HasClass("channel-selected");
    internal bool Invalid => HasClass("invalid-output-field");
    internal bool Draft => HasClass("channel-draft");
    internal bool Keyed => HasClass("channel-key");
    internal bool Locked => HasClass("channel-locked");
    internal string Marker => Invalid ? "! " : Draft ? "* " : Locked ? "× " : Keyed ? "◆ " : "";
    internal System.Windows.Media.Color Backdrop { get; set; }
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
        var digits = value.AsSpan();
        if (percent) digits = digits[..^1];
        else if (value.EndsWith("px")) digits = digits[..^2];
        if (!double.TryParse(digits, NumberStyles.Float, CultureInfo.InvariantCulture, out double n) || !double.IsFinite(n)) return fallback;
        return percent ? double.IsFinite(basis) ? basis * n / 100 : fallback : n;
    }
    internal Thickness Margin => Edges(margin);
    internal Thickness Padding => Edges(padding);
    internal Thickness BorderThickness => Edges(borderWidth);
    private Thickness Edges(EdgeKeys keys) => new(EdgeMetric(keys.Left), EdgeMetric(keys.Top), EdgeMetric(keys.Right), EdgeMetric(keys.Bottom));
    private double EdgeMetric(string key) => Math.Max(0, Metric(key, fallback: 0));
}
