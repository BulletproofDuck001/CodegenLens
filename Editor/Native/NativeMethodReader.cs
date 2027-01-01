using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

namespace CodegenLens.Editor
{
    internal sealed class NativeMethodReader
    {
        public const string NoCode = "No native code found for this method. It may have been optimized away or stripped. " +
            "Supply matching debug symbols for inlined methods.";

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

        public NativeBinaryInfo Inspect(CancellationToken cancellation)
        {
            cancellation.ThrowIfCancellationRequested();
            var info = binary.Inspect(cancellation);
            BuildInfo = info.Description;
            return info;
        }

        public NativeCopy[] Discover(CancellationToken cancellation = default) =>
            Discover(Inspect(cancellation), cancellation);

        public NativeCopy[] Discover(NativeBinaryInfo info, CancellationToken cancellation)
        {
            var copies = info.HasDebugInfo ? FindDebugCopies(info, cancellation) : Array.Empty<NativeCopy>();
            if (copies.Length == 0 && info.HasSymbols)
                copies = FindStandalone(info, cancellation);
            if (copies.Length == 0)
                throw new InvalidDataException(NoCode);
            return copies;
        }

        public NativeCopy[] FindStandalone(NativeBinaryInfo info, CancellationToken cancellation) =>
            Prepare(binary.ReadSymbols(bodies, cancellation), info.HasLineInfo);

        public NativeCopy[] FindDebugCopies(NativeBinaryInfo info, CancellationToken cancellation) =>
            Prepare(debugInfo.FindCopies(bodies, cancellation), info.HasLineInfo);

        private NativeCopy[] Prepare(IEnumerable<NativeCopy> copies, bool hasLineInfo)
        {
            var valid = new List<NativeCopy>();
            foreach (var copy in copies)
            {
                copy.RemoveUnalignedRanges(disassembler);
                if (copy.Ranges.Count == 0)
                    continue;
                copy.SetReader(token => Read(copy, hasLineInfo, token), disassembler.FixedInstructionSize);
                valid.Add(copy);
            }
            return valid.OrderBy(copy => copy.Inlined).ThenBy(copy => copy.Address).ToArray();
        }

        public static NativeCopy[] Combine(NativeCopy[] standalone, NativeCopy[] debug)
        {
            if (standalone.Length == 0)
                return debug;
            if (debug.Length == 0)
                return standalone;

            var result = debug.ToList();
            foreach (var symbol in standalone)
            {
                int index = result.FindIndex(copy => !copy.Inlined && copy.Cpp == symbol.Cpp && copy.Address == symbol.Address);
                if (index < 0)
                    result.Add(symbol);
                else if (result[index].Ranges.SequenceEqual(symbol.Ranges))
                    result[index] = symbol;
            }
            return result.OrderBy(copy => copy.Inlined).ThenBy(copy => copy.Address).ToArray();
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
