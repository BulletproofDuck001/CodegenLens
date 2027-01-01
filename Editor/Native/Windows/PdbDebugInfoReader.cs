#if UNITY_EDITOR_WIN
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace CodegenLens.Editor
{
    internal sealed class PdbDebugInfoReader : IDebugInfoReader
    {
        private readonly PeBinaryReader binary;
        private readonly Il2CppMethodReader inlineReader;
        private readonly Dictionary<NativeCopy, List<Line>> mappings = new Dictionary<NativeCopy, List<Line>>();

        private readonly struct Line
        {
            public readonly ulong Start;
            public readonly ulong End;
            public readonly string File;
            public readonly int Number;

            public Line(ulong imageBase, DiaSession.Handle row)
            {
                Start = imageBase + row.LineRva;
                End = Start + row.LineLength;
                File = row.SourceFile;
                Number = (int)row.LineNumber;
            }
        }

        public PdbDebugInfoReader(PeBinaryReader binary, Il2CppMethodReader inlineReader)
        {
            this.binary = binary;
            this.inlineReader = inlineReader;
        }

        public IEnumerable<NativeCopy> FindCopies(SourceMethod[] bodies, CancellationToken cancellation)
        {
            using var session = binary.OpenSymbols();
            var additional = new Dictionary<(string file, string name), SourceMethod>();
            foreach (string name in Il2CppMethodReader.NativeSymbols(bodies, inlineReader != null))
            {
                cancellation.ThrowIfCancellationRequested();
                var body = bodies.FirstOrDefault(b => b.Identifier == name);
                if (body != null)
                {
                    foreach (var symbol in session.Functions(name))
                    {
                        uint rva = symbol.SymbolRva;
                        uint length = checked((uint)symbol.Length);
                        if (symbol.SymbolName != name || rva == 0 || length == 0 ||
                            !binary.MatchesRegistration(name, rva))
                            continue;
                        var copy = new NativeCopy(body, false, null);
                        ulong start = binary.ImageBase + rva;
                        var rows = ReadLines(session.Lines(rva, length), cancellation);
                        ulong end = start + length;
                        foreach (uint dataRva in session.StaticData(symbol))
                        {
                            ulong data = binary.ImageBase + dataRva;
                            if (data > start && data < end && !rows.Any(row => row.Start > data && row.Start < end))
                                end = data;
                        }
                        copy.Add(start, end);
                        mappings[copy] = rows;
                        yield return copy;
                    }
                }

                foreach (var site in session.Inlinees(name))
                {
                    cancellation.ThrowIfCancellationRequested();
                    if (site.SymbolName != name)
                        continue;
                    var lines = ReadLines(session.InlineLines(site), cancellation);
                    if (lines.Count == 0)
                        continue;
                    var cpp = body;
                    if (inlineReader != null && Il2CppMethodReader.IsInline(name))
                    {
                        string file = lines.Select(line => line.File).FirstOrDefault(f => f.EndsWith(".cpp", StringComparison.Ordinal));
                        if (file != null && file != body?.CppFileName)
                        {
                            if (!additional.TryGetValue((file, name), out cpp))
                                additional[(file, name)] = cpp = inlineReader.ReadInlineBody(file, name, cancellation);
                        }
                    }
                    if (cpp == null)
                        continue;

                    var copy = new NativeCopy(cpp, true, Callers(site));
                    foreach (var line in lines)
                        copy.Add(line.Start, line.End);
                    mappings[copy] = lines;
                    yield return copy;
                }
            }
        }

        private static List<string> Callers(DiaSession.Handle site)
        {
            var callers = new List<string>();
            AddParent(site);
            callers.Reverse();
            return callers;

            void AddParent(DiaSession.Handle child)
            {
                const int symTagFunction = 5;
                const int symTagBlock = 6;
                const int symTagInlineSite = 32;
                using var parent = child.LexicalParent;
                uint tag = parent.SymbolTag;
                if (tag == symTagFunction || tag == symTagInlineSite)
                {
                    string name = parent.SymbolName;
                    if (!string.IsNullOrEmpty(name))
                        callers.Add(name);
                }
                if (tag == symTagInlineSite || tag == symTagBlock)
                    AddParent(parent);
            }
        }

        private List<Line> ReadLines(IEnumerable<DiaSession.Handle> rows, CancellationToken cancellation)
        {
            var lines = new List<Line>();
            foreach (var row in rows)
            {
                cancellation.ThrowIfCancellationRequested();
                if (row.LineRva != 0 && row.LineLength > 0)
                    lines.Add(new Line(binary.ImageBase, row));
            }
            return lines;
        }

        public ILookup<int, int> MapLines(NativeCopy copy, IReadOnlyList<ulong?> addresses, CancellationToken cancellation)
        {
            var cpp = copy.Cpp;
            var lines = mappings[copy];
            if (lines.Count == 0)
                return null;

            var links = new HashSet<(int line, int row)>();
            int first = 0;
            foreach (var line in lines.OrderBy(l => l.Start))
            {
                cancellation.ThrowIfCancellationRequested();
                if (!string.Equals(line.File, cpp.CppFileName, StringComparison.OrdinalIgnoreCase) ||
                    !cpp.ContainsLine(line.Number))
                    continue;
                while (first < addresses.Count && (!addresses[first].HasValue || addresses[first] < line.Start))
                    first++;
                for (int i = first; i < addresses.Count && addresses[i] < line.End; i++)
                    links.Add((line.Number, i));
            }
            return links.ToLookup(link => link.line, link => link.row);
        }
    }
}
#endif
