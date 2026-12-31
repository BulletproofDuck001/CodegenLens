using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;

namespace CodegenExplorer.Editor
{
    internal sealed class NativeCopy
    {
        public readonly SourceMethod Cpp;
        public readonly bool Inlined;
        public readonly string CallerSymbol;
        public readonly string Caller;
        public readonly string Via;
        public readonly int Depth;
        public readonly string Context;
        private readonly List<(ulong start, ulong end)> ranges = new List<(ulong, ulong)>();
        public IReadOnlyList<(ulong start, ulong end)> Ranges => ranges;
        public ulong Address => Ranges.Min(range => range.start);
        public string Label => $"{Context}{(Via == null ? "" : " via " + Via)}   0x{Address:x}";
        public ulong ByteCount { get; private set; }
        public ulong? InstructionCount { get; private set; }
        public string SizeLabel => InstructionCount.HasValue
            ? InstructionCount == 1 ? "1 instruction" : $"{InstructionCount} instructions"
            : ByteCount == 1 ? "1 byte" : $"{ByteCount} bytes";
        private Func<CancellationToken, SourceMethod> read;
        private SourceMethod cached;
        public bool IsLoaded => cached != null;

        public NativeCopy(SourceMethod cpp, bool inlined, List<string> callers)
        {
            Cpp = cpp;
            Inlined = inlined;
            Depth = inlined ? callers?.Count ?? 0 : 0;
            if (Depth > 0)
            {
                CallerSymbol = callers[0];
                Caller = DisplayName(CallerSymbol);
                if (Depth > 1)
                    Via = string.Join(" via ", callers.Skip(1).Select(DisplayName));
            }
            Context = !inlined ? "Standalone" : Caller == null ? "Inlined" : "Inlined in " + Caller;
        }

        private static string DisplayName(string symbol) =>
            Regex.Replace(symbol, @"_m[A-F0-9]{40}.*$", "").Replace('_', '.');

        internal void SetReader(Func<CancellationToken, SourceMethod> reader, int? instructionSize = null)
        {
            read = reader;
            MergeRanges();
            ByteCount = 0;
            foreach (var range in ranges)
                ByteCount += range.end - range.start;
            InstructionCount = instructionSize.HasValue ? ByteCount / (ulong)instructionSize.Value : (ulong?)null;
        }

        internal void RemoveUnalignedRanges(IDisassembler disassembler) =>
            ranges.RemoveAll(range => !disassembler.IsAligned(range.start) || !disassembler.IsAligned(range.end));

        private void MergeRanges()
        {
            ranges.Sort((a, b) => a.start.CompareTo(b.start));
            int kept = 0;
            for (int i = 0; i < ranges.Count; i++)
            {
                var range = ranges[i];
                if (kept > 0 && range.start <= ranges[kept - 1].end)
                {
                    var previous = ranges[kept - 1];
                    ranges[kept - 1] = (previous.start, Math.Max(previous.end, range.end));
                }
                else
                    ranges[kept++] = range;
            }
            ranges.RemoveRange(kept, ranges.Count - kept);
        }

        public SourceMethod Read(CancellationToken cancellation = default)
        {
            cancellation.ThrowIfCancellationRequested();
            if (cached != null) return cached;
            var method = read(cancellation);
            cancellation.ThrowIfCancellationRequested();
            InstructionCount = (ulong)method.Lines.Count(line => line.Length != 0);
            return cached = method;
        }

        public void Add(ulong start, ulong end)
        {
            if (start > 0 && end > start)
                ranges.Add((start, end));
        }
    }
}
