using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace CodegenLens.Editor
{
    internal static class UnitySourceMap
    {
        private const string Prefix = "//<source_info:";
        private static readonly Regex Marker = new Regex(@"^//<source_info:(.+):(\d+)>$");

        public static string MarkerPath(string line)
        {
            if (!line.Contains(Prefix))
                return null;
            var match = Marker.Match(line.Trim());
            return match.Success ? match.Groups[1].Value : null;
        }

        public static void Apply(SourceFile file, SourceMethod source, SourceMethod cpp)
        {
            if (!cpp.Code.Contains(Prefix))
                return;

            var active = new HashSet<int>();
            var matches = new List<(int line, int row)>();
            bool previousMarker = false;
            for (int row = 1; row < cpp.Lines.Count - 1; row++)
            {
                string code = cpp.Lines[row].Trim();
                if (code.StartsWith(Prefix, StringComparison.Ordinal))
                {
                    if (!previousMarker)
                        active.Clear();
                    previousMarker = true;
                    var match = Marker.Match(code);
                    if (match.Success && file.Matches(match.Groups[1].Value) &&
                        int.TryParse(match.Groups[2].Value, out int line) &&
                        source.ContainsLine(line))
                        active.Add(line);
                    continue;
                }

                previousMarker = false;
                if (code.Length == 0 || code == "{" || code == "}" || code.StartsWith("//") ||
                    code.StartsWith("#") || (code.StartsWith("IL_") && code.EndsWith(":")))
                    continue;
                foreach (int line in active)
                    matches.Add((line, row));
            }

            if (matches.Count > 0)
                cpp.LineMap = matches.ToLookup(pair => pair.line, pair => pair.row);
        }
    }
}
