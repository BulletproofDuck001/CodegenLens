using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace CodegenExplorer.Editor
{
    internal interface IBinaryReader
    {
        NativeBinaryInfo Inspect(CancellationToken cancellation);
        IEnumerable<NativeCopy> ReadSymbols(SourceMethod[] bodies, CancellationToken cancellation);
    }

    internal readonly struct NativeBinaryInfo
    {
        public readonly string Description;
        public readonly bool HasSymbols;
        public readonly bool HasDebugInfo;
        public readonly bool HasLineInfo;

        public NativeBinaryInfo(string description, bool hasSymbols, bool hasDebugInfo, bool hasLineInfo)
        {
            Description = description;
            HasSymbols = hasSymbols;
            HasDebugInfo = hasDebugInfo;
            HasLineInfo = hasLineInfo;
        }
    }

    internal interface IDebugInfoReader
    {
        IEnumerable<NativeCopy> FindCopies(SourceMethod[] bodies, CancellationToken cancellation);
        ILookup<int, int> MapLines(NativeCopy copy, IReadOnlyList<ulong?> addresses, CancellationToken cancellation);
    }

    internal interface IDisassembler
    {
        int? FixedInstructionSize { get; }
        bool IsAligned(ulong address);
        IEnumerable<(ulong address, string text)> ReadRange(ulong start, ulong end, CancellationToken cancellation);
    }
}
