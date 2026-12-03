using System;

namespace UnityEngine
{
    static class Debug
    {
        internal static Action<object> Warning = message => throw new Exception(message.ToString());
        public static void LogWarning(object message) => Warning(message);
    }
}

namespace AvaAvaDance.Import
{
    public sealed class ShaderPackManifest { public ShaderPackEntry[] shaders; }
    public sealed class ShaderPackEntry
    {
        public string name;
        public GrabProfile[] grabPasses;
        public ShaderPassProfile[] passes;
    }
    public sealed class GrabProfile { public int beforePass; public string texture; }
    public sealed class ShaderPassProfile { public string name, lightMode, usePass; public bool grab; }
    public sealed partial class ShaderLibrary
    {
        partial void ReadCompiledPasses(ShaderPackManifest manifest, byte[] data);
        public void Read(ShaderPackManifest manifest, byte[] data) => ReadCompiledPasses(manifest, data);
    }
}
