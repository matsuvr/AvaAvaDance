using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace AvaAvaDance.Import
{
    internal sealed class ShaderKeywordSet
    {
        static readonly Regex Comments = new Regex(@"/\*[\s\S]*?\*/|//[^\r\n]*");
        static readonly Regex Declaration = new Regex(@"(?m)^[ \t]*#[ \t]*pragma[ \t]+(shader_feature|multi_compile|dynamic_branch)(_local)?(?:_(vertex|fragment|geometry|hull|domain))?[ \t]+([^\r\n]+)");
        static readonly Regex Identifier = new Regex(@"\A[A-Za-z_][A-Za-z0-9_]*\z");
        readonly List<(string stage,string[] choices,bool implicitOff)> groups = new();
        readonly SortedSet<string> branches = new(StringComparer.Ordinal);
        public readonly SortedDictionary<string,bool> Local = new(StringComparer.Ordinal);

        static readonly Regex PragmaInclude = new Regex(@"(?m)^([ \t]*#[ \t]*)include_with_pragmas([ \t]+)[""<]([^"">]+)["">]");
        internal static string ForCompiler(string source) => PragmaInclude.Replace(source, "$1include$2\"$3\"");

        internal static string WithPragmas(string source, string path, Dictionary<string,byte[]> files)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { path };
            var result = new System.Text.StringBuilder(source);
            void Visit(string code, string origin, int depth)
            {
                foreach (Match m in PragmaInclude.Matches(Comments.Replace(code," ")))
                {
                    if (depth >= 64) throw new InvalidDataException("Shader pragma include depth exceeds 64.");
                    string key = ShaderBytecode.ResolveInclude(origin, m.Groups[3].Value, files);
                    if (key == null || !seen.Add(key)) continue;
                    string include = System.Text.Encoding.UTF8.GetString(files[key]);
                    result.AppendLine().AppendLine(include);
                    Visit(include,key,depth+1);
                }
            }
            Visit(source,path,0);
            return result.ToString();
        }

        public ShaderKeywordSet(string source)
        {
            string code = Comments.Replace(source.Replace("\\\r\n", " ").Replace("\\\n"," "), m => m.Value.Contains("\n") ? "\n" : " ");
            foreach(Match m in Declaration.Matches(code))
            {
                var choices=m.Groups[4].Value.Split((char[])null,StringSplitOptions.RemoveEmptyEntries);
                if(choices.Any(k=>!Identifier.IsMatch(k)))throw new InvalidDataException("Invalid shader keyword pragma: "+m.Value);
                bool implicitOff=m.Groups[1].Value!="multi_compile" && choices.Length==1;
                groups.Add((m.Groups[3].Value,choices,implicitOff));
                foreach(var k in choices.Where(k=>k.Any(c=>c!='_')))
                {
                    if (m.Groups[1].Value == "dynamic_branch") branches.Add(k);
                    Local[k]=m.Groups[2].Success && (!Local.TryGetValue(k,out bool local) || local);
                }
            }
        }

        public string[] Select(string stage,ISet<string> material,string light)
        {
            var enabled=new SortedSet<string>(StringComparer.Ordinal);
            foreach(var group in groups)
            {
                if(group.stage.Length!=0 && group.stage!=stage)continue;
                var selected=group.choices.FirstOrDefault(material.Contains);
                selected??=group.choices.FirstOrDefault(k=>k==light);
                if(selected==null && !group.implicitOff)selected=group.choices[0];
                if(selected!=null && Local.ContainsKey(selected))enabled.Add(selected);
            }
            return enabled.ToArray();
        }

        internal string Declarations(string[] selected) =>
            string.Concat(selected.Where(k => !branches.Contains(k)).Select(k => "#define " + k + " 1\n")) +
            string.Concat(branches.Select(k => "static const bool " + k + " = " + (selected.Contains(k) ? "true" : "false") + ";\n"));
    }
}
