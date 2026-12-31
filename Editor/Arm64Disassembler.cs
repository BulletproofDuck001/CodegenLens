using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading;

namespace CodegenExplorer.Editor
{
    internal sealed class Arm64Disassembler : IDisassembler
    {
        private const int InstructionSize = 4;
        private readonly ILlvmTools tools;
        private readonly string library;

        public Arm64Disassembler(ILlvmTools tools, string library)
        {
            this.tools = tools;
            this.library = library;
        }

        public int? FixedInstructionSize => InstructionSize;
        public bool IsAligned(ulong address) => address % InstructionSize == 0;

        public IEnumerable<(ulong address, string text)> ReadRange(ulong start, ulong end, CancellationToken cancellation)
        {
            var lines = tools.Run("llvm-objdump", cancellation, "-d", "--no-show-raw-insn", "--disassemble-zeroes",
                $"--start-address=0x{start:x}", $"--stop-address=0x{end:x}", library);
            foreach (string line in lines)
            {
                var instruction = Regex.Match(line, @"^\s*([0-9a-fA-F]+):\s+(\S+)\s*(.*)$");
                if (!instruction.Success || Convert.ToUInt64(instruction.Groups[1].Value, 16) != start)
                    continue;
                string mnemonic = instruction.Groups[2].Value;
                string operands = Regex.Replace(instruction.Groups[3].Value, @"\s+<.*>$", "");
                yield return (start, operands.Length == 0 ? mnemonic : mnemonic.PadRight(10) + operands);
                start += InstructionSize;
            }
            if (start != end)
                throw new InvalidDataException($"Incomplete ARM64 disassembly at 0x{start:x} in {library}.");
        }
    }
}
