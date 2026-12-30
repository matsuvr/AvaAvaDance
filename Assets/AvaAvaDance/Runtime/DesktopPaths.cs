using System;
using System.IO;

namespace AvaAvaDance
{
    internal static class DesktopPaths
    {
        static readonly string Root = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".avaavadance");
        static readonly string LegacyRoot = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AvaAvaDance");

        internal static string McpDirectory => Path.Combine(Root, "Mcp");
        internal static string LegacyMcpDirectory => Path.Combine(LegacyRoot, "Mcp");
        internal static string WindowDirectory => Path.Combine(Root, "Windows");

        internal static string WindowPathForRead(string path)
        {
            if (Path.GetDirectoryName(path) != WindowDirectory || File.Exists(path))
                return path;
            return Path.Combine(LegacyRoot, "Windows", Path.GetFileName(path));
        }
    }
}
