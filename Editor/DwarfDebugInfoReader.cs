using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;

namespace CodegenExplorer.Editor
{
    internal sealed class DwarfDebugInfoReader : IDebugInfoReader
    {
        private readonly ILlvmTools tools;
        private readonly string symbols;
        private readonly Il2CppMethodReader inlineReader;

        public DwarfDebugInfoReader(ILlvmTools tools, string symbols, Il2CppMethodReader inlineReader)
        {
            this.tools = tools;
            this.symbols = symbols;
            this.inlineReader = inlineReader;
        }

        public IEnumerable<NativeCopy> FindCopies(SourceMethod[] bodies, CancellationToken cancellation)
        {
            var names = Il2CppMethodReader.NativeSymbols(bodies, inlineReader != null);
            var args = names.Select(symbol => "--name=" + symbol)
                .Concat(new[] { "--show-parents", symbols }).ToArray();
            var entries = tools.Run("llvm-dwarfdump", cancellation, args);
            return ReadDebugEntries(string.Join("\n", entries), bodies, cancellation);
        }

        private IEnumerable<NativeCopy> ReadDebugEntries(string dump, SourceMethod[] bodies, CancellationToken cancellation)
        {
            var callers = new List<string>();
            var additional = new Dictionary<(string unit, string symbol), SourceMethod>();
            string unit = null;
            const string entry = @"(?ms)^0x[0-9a-fA-F]+: +DW_TAG_(\w+)(.*?)(?=^0x[0-9a-fA-F]+:|\z)";
            foreach (Match match in Regex.Matches(dump, entry))
            {
                cancellation.ThrowIfCancellationRequested();
                string tag = match.Groups[1].Value;
                if (tag == "compile_unit" || tag == "subprogram")
                    callers.Clear();
                string attributes = match.Groups[2].Value;
                const string nameAttribute = @"DW_AT_(?:name|abstract_origin|linkage_name)\s+\([^""\n]*""([^""]+)""";
                if (tag == "compile_unit")
                {
                    unit = Path.GetFileName(Regex.Match(attributes, nameAttribute).Groups[1].Value.Replace('\\', '/'));
                    continue;
                }
                bool inlined = tag == "inlined_subroutine";
                if (!inlined && tag != "subprogram")
                    continue;

                string name = Regex.Match(attributes, nameAttribute).Groups[1].Value;
                var cpp = bodies.FirstOrDefault(body => MatchesFunction(name, body.Identifier) &&
                    (!Il2CppMethodReader.IsInline(body.Identifier) || string.IsNullOrEmpty(unit) ||
                    unit == body.CppFileName));
                if (cpp == null && inlineReader != null && !string.IsNullOrEmpty(unit))
                {
                    foreach (var body in bodies)
                    {
                        string symbol = Il2CppMethodReader.InlineSymbol(body.Identifier);
                        if (!MatchesFunction(name, symbol)) continue;
                        if (!additional.TryGetValue((unit, symbol), out cpp))
                            additional[(unit, symbol)] = cpp = inlineReader.ReadInlineBody(unit, symbol, cancellation);
                        break;
                    }
                }
                if (cpp == null)
                {
                    if (name.Length > 0)
                        callers.Add(name);
                    continue;
                }

                var copy = new NativeCopy(cpp, inlined, callers);
                const string hex = @"(0x[0-9a-fA-F]+)";
                foreach (Match pair in Regex.Matches(attributes, @"\[" + hex + @",\s*" + hex + @"\)"))
                    copy.Add(Convert.ToUInt64(pair.Groups[1].Value, 16), Convert.ToUInt64(pair.Groups[2].Value, 16));
                if (copy.Ranges.Count == 0)
                {
                    var low = Regex.Match(attributes, @"DW_AT_low_pc\s+\(" + hex);
                    var high = Regex.Match(attributes, @"DW_AT_high_pc\s+\(" + hex);
                    if (low.Success && high.Success)
                        copy.Add(Convert.ToUInt64(low.Groups[1].Value, 16), Convert.ToUInt64(high.Groups[1].Value, 16));
                }
                if (copy.Ranges.Count > 0)
                    yield return copy;
            }
        }

        private static bool MatchesFunction(string name, string symbol) =>
            name == symbol || (name.StartsWith("_Z", StringComparison.Ordinal) &&
                (name.StartsWith("_Z" + symbol.Length + symbol, StringComparison.Ordinal) ||
                 name.StartsWith("_ZL" + symbol.Length + symbol, StringComparison.Ordinal)));

        public ILookup<int, int> MapLines(NativeCopy copy, IReadOnlyList<ulong?> addresses,
            CancellationToken cancellation)
        {
            var cpp = copy.Cpp;
            string file = cpp.CppFileName;
            var links = new HashSet<(int line, int row)>();
            const int batch = 1024;
            for (int start = 0; start < addresses.Count; start += batch)
            {
                var args = new List<string> { "-afis", "-e", symbols };
                var rows = new Dictionary<ulong, int>();
                for (int i = start; i < Math.Min(start + batch, addresses.Count); i++)
                {
                    if (!addresses[i].HasValue)
                        continue;
                    ulong address = addresses[i].Value;
                    rows.Add(address, i);
                    args.Add($"0x{address:x}");
                }
                if (rows.Count == 0)
                    continue;

                int row = -1;
                bool selectedFrame = false;
                foreach (var line in tools.Run("llvm-addr2line", cancellation, args.ToArray()))
                {
                    if (line.StartsWith("0x", StringComparison.Ordinal))
                    {
                        row = rows.TryGetValue(Convert.ToUInt64(line, 16), out int index) ? index : -1;
                    }
                    else if (selectedFrame && row >= 0 && line.StartsWith(file + ":", StringComparison.Ordinal))
                    {
                        var location = Regex.Match(line.Substring(file.Length), @"^:(\d+)");
                        if (int.TryParse(location.Groups[1].Value, out int number) &&
                            cpp.ContainsLine(number))
                            links.Add((number, row));
                    }
                    selectedFrame = MatchesFunction(line, cpp.Identifier);
                }
            }
            return links.ToLookup(link => link.line, link => link.row);
        }
    }
}
