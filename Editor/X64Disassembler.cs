#if UNITY_EDITOR_WIN
using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading;

namespace CodegenExplorer.Editor
{
    internal sealed class X64Disassembler : IDisassembler
    {
        private static readonly Regex Instruction = new Regex(@"^\s*([0-9A-Fa-f]{16}):\s+((?:[0-9A-Fa-f]{2} ){1,6})\s+(\S.*)$");
        private static readonly Regex Continuation = new Regex(@"^\s{10,}((?:[0-9A-Fa-f]{2} ){0,5}[0-9A-Fa-f]{2})\s*$");
        private readonly PeBinaryReader binary;

        public X64Disassembler(PeBinaryReader binary)
        {
            this.binary = binary;
        }

        public int? FixedInstructionSize => null;
        public bool IsAligned(ulong address) => true;

        public IEnumerable<(ulong address, string text)> ReadRange(ulong start, ulong end, CancellationToken cancellation)
        {
            var lines = ToolProcess.Run(binary.Tools.Dumpbin, cancellation, "/nologo", "/disasm",
                $"/range:0x{start:x},0x{end - 1:x}", binary.Library);
            ulong next = start;
            foreach (string line in lines)
            {
                var match = Instruction.Match(line);
                if (match.Success)
                {
                    ulong address = Convert.ToUInt64(match.Groups[1].Value, 16);
                    if (address != next || address >= end)
                        throw new InvalidDataException($"Unexpected x86-64 instruction address at 0x{next:x}.");
                    next += (ulong)(match.Groups[2].Length / 3);
                    yield return (address, match.Groups[3].Value.TrimEnd());
                }
                else if (next > start)
                {
                    var extra = Continuation.Match(line);
                    if (extra.Success)
                        next += (ulong)((extra.Groups[1].Length + 1) / 3);
                }
            }
            if (next != end)
                throw new InvalidDataException($"Incomplete x86-64 disassembly at 0x{next:x} in {binary.Library}.");
        }
    }
}
#endif
