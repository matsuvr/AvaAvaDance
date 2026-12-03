using System.Collections.Frozen;
using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Markup;

namespace AvaAvaDance.Desktop;

internal sealed class WorkspaceLocale
{
    private static readonly Lazy<FrozenDictionary<string, WorkspaceLocale>> Catalog = new(Load);
    private readonly FrozenDictionary<string, string> text;
    private readonly (Regex Match, string Translation)[] patterns;

    internal XmlLanguage Language { get; }
    internal FlowDirection Direction { get; }

    private WorkspaceLocale(string code, Dictionary<string, string> text,
        (Regex Match, string Translation)[] patterns)
    {
        Language = XmlLanguage.GetLanguage(code);
        Direction = code == "ar" ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
        this.text = text.ToFrozenDictionary(StringComparer.Ordinal);
        this.patterns = patterns;
    }

    internal static WorkspaceLocale For(string? code) =>
        code != null && Catalog.Value.TryGetValue(code, out var locale) ? locale : Catalog.Value[WorkspaceLanguages.Startup];

    internal string Text(string source)
    {
        if (source.Length == 0 || text.Count == 0) return source;
        if (text.TryGetValue(source, out var translation)) return translation;
        if (source.Length > 3 && source[^3] == '(' && source[^1] == ')' && char.IsAsciiLetter(source[^2]))
        {
            string title = source[..^3].TrimEnd();
            if (text.TryGetValue(title, out translation)) return translation + " " + source[^3..];
        }
        return source;
    }

    internal string Message(string source)
    {
        string translation = Text(source);
        if (translation != source || source.Length == 0 || source.Length > 2048) return translation;
        const string separator = "　｜　";
        if (source.Contains(separator, StringComparison.Ordinal))
            return string.Join(separator, source.Split(separator, StringSplitOptions.None).Select(Message));
        foreach (var entry in patterns)
        {
            var match = entry.Match.Match(source);
            if (match.Success) return match.Result(entry.Translation);
        }
        return source;
    }

    internal string ChoiceLabel(string source) =>
        source.Contains(" → ", StringComparison.Ordinal)
            ? string.Join(" → ", source.Split(" → ", StringSplitOptions.None).Select(Text))
            : Text(source);

    private static FrozenDictionary<string, WorkspaceLocale> Load()
    {
        using var stream = typeof(WorkspaceLocale).Assembly.GetManifestResourceStream("WorkspaceStrings.json")
            ?? throw new InvalidDataException("WorkspaceStrings.json");
        using var json = JsonDocument.Parse(stream);
        var root = json.RootElement;
        string[] languages = root.GetProperty("languages").EnumerateArray().Select(item => item.GetString()!).ToArray();
        var strings = languages.ToDictionary(code => code, _ => new Dictionary<string, string>(StringComparer.Ordinal));
        var patterns = languages.ToDictionary(code => code, _ => new List<(Regex, string)>());
        foreach (var row in root.GetProperty("text").EnumerateObject())
        {
            int index = 0;
            foreach (var value in row.Value.EnumerateArray())
            {
                string translation = value.GetString()!;
                if (translation != row.Name) strings[languages[index]][row.Name] = translation;
                index++;
            }
        }
        foreach (var row in root.GetProperty("patterns").EnumerateObject().OrderByDescending(row => row.Name.Length))
        {
            var pattern = "\\A" + string.Join("(.+?)", Regex.Split(row.Name, @"\{\d+\}").Select(Regex.Escape)) + "\\z";
            var match = new Regex(pattern, RegexOptions.CultureInvariant | RegexOptions.Singleline,
                TimeSpan.FromMilliseconds(50));
            int index = 0;
            foreach (var value in row.Value.EnumerateArray())
            {
                string translation = value.GetString()!.Replace("$", "$$");
                translation = Regex.Replace(translation, @"\{(\d+)\}", item => "$" + (int.Parse(item.Groups[1].Value) + 1));
                patterns[languages[index++]].Add((match, translation));
            }
        }
        return languages.ToFrozenDictionary(code => code,
            code => new WorkspaceLocale(code, strings[code], patterns[code].ToArray()), StringComparer.OrdinalIgnoreCase);
    }
}
