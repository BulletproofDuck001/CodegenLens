using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

namespace CodegenExplorer.Editor
{
    internal sealed class NativeMethodReader
    {
        private readonly SourceMethod[] bodies;
        private readonly IBinaryReader binary;
        private readonly IDebugInfoReader debugInfo;
        private readonly IDisassembler disassembler;
        public string BuildInfo { get; private set; }

        public NativeMethodReader(SourceMethod[] bodies, IBinaryReader binary, IDebugInfoReader debugInfo,
            IDisassembler disassembler)
        {
            this.bodies = bodies;
            this.binary = binary;
            this.debugInfo = debugInfo;
            this.disassembler = disassembler;
        }

        public NativeCopy[] Discover(CancellationToken cancellation = default)
        {
            cancellation.ThrowIfCancellationRequested();
            var info = binary.Inspect(cancellation);
            BuildInfo = info.Description;
            var copies = new List<NativeCopy>();
            if (info.HasDebugInfo)
                copies.AddRange(ValidCopies(debugInfo.FindCopies(bodies, cancellation)));
            if (copies.Count == 0 && info.HasSymbols)
                copies.AddRange(ValidCopies(binary.ReadSymbols(bodies, cancellation)));
            if (copies.Count == 0)
                throw new InvalidDataException("No native code found for this method. It may have been optimized away or stripped. Supply matching debug symbols for inlined methods.");

            foreach (var copy in copies)
                copy.SetReader(token => Read(copy, info.HasLineInfo, token), disassembler.FixedInstructionSize);
            return copies.OrderBy(copy => copy.Inlined).ThenBy(copy => copy.Address).ToArray();
        }

        private IEnumerable<NativeCopy> ValidCopies(IEnumerable<NativeCopy> copies)
        {
            foreach (var copy in copies)
            {
                copy.RemoveUnalignedRanges(disassembler);
                if (copy.Ranges.Count > 0)
                    yield return copy;
            }
        }

        private SourceMethod Read(NativeCopy copy, bool hasLineInfo, CancellationToken cancellation)
        {
            var addresses = new List<ulong?>();
            var instructions = new List<string>();
            foreach (var range in copy.Ranges)
            {
                if (addresses.Count > 0)
                {
                    addresses.Add(null);
                    instructions.Add("");
                }

                foreach (var instruction in disassembler.ReadRange(range.start, range.end, cancellation))
                {
                    addresses.Add(instruction.address);
                    instructions.Add(instruction.text);
                }
            }

            var labels = addresses.Select(address => address.HasValue ? $"0x{address.Value:x}" : "…").ToArray();
            var method = new SourceMethod(copy.Label, 1, string.Join("\n", instructions),
                copy.Cpp.Identifier, addresses: labels);
            if (hasLineInfo)
            {
                try
                {
                    method.LineMap = debugInfo.MapLines(copy, addresses, cancellation);
                }
                catch (Exception error) when (error is IOException || error is InvalidDataException || error is TimeoutException)
                {
                    BuildInfo += "\nLine mapping unavailable. " + error.Message;
                }
            }
            return method;
        }
    }
}
