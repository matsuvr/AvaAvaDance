#nullable enable
using System;
using System.Globalization;

namespace AvaAvaDance
{
    internal static class WorkspaceLanguages
    {
        internal const string OverrideVariable = "AVA_UI_LANGUAGE";
        internal const string HostVariable = "AVA_DESKTOP_LANGUAGE";
        internal static readonly string[] Codes = { "ja", "zh-Hans", "zh-Hant", "ko", "en", "es", "fr", "de", "ar", "ru" };

        internal static string Startup { get; } = Resolve(Environment.GetEnvironmentVariable(OverrideVariable),
            CultureInfo.CurrentUICulture.Name);

        internal static string Resolve(string? requested, string? windows) =>
            Match(requested) ?? Match(windows) ?? "en";

        static string? Match(string? locale)
        {
            if (string.IsNullOrWhiteSpace(locale)) return null;
            var parts = locale!.Trim().ToLowerInvariant().Replace('_', '-').Split('-');
            if (parts[0] != "zh") return Array.IndexOf(Codes, parts[0]) >= 0 ? parts[0] : null;
            if (Array.IndexOf(parts, "hans") >= 0) return "zh-Hans";
            return Array.IndexOf(parts, "hant") >= 0 || Array.IndexOf(parts, "tw") >= 0 ||
                Array.IndexOf(parts, "hk") >= 0 || Array.IndexOf(parts, "mo") >= 0 ? "zh-Hant" : "zh-Hans";
        }
    }
}
