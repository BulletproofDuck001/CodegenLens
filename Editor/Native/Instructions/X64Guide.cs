using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using static CodegenLens.Editor.X64Operand;

namespace CodegenLens.Editor
{
    internal sealed class X64Guide : InstructionGuide
    {
        public X64Guide(SourceMethod method) : base(method, X64Instruction.Parse,
            line => line.TrimStart().StartsWith("j", StringComparison.OrdinalIgnoreCase))
        {
        }

        protected override int FindSource()
        {
            var item = (X64Instruction)Active;
            if (item.ReadsFlags)
            {
                int writer = PreviousWriter(Index, item.FlagReads[0].ToString());
                if (writer < 0) return -1;
                var previous = (X64Instruction)At(writer);
                foreach (char flag in item.FlagReads)
                    if (previous.FlagWrites.IndexOf(flag) < 0 ||
                        (flag != item.FlagReads[0] && PreviousWriter(Index, flag.ToString()) != writer))
                        return -1;
                Detail = item.DescribeCondition(previous);
                return writer;
            }
            if (!item.Store) return -1;
            string value = item.Args[1];
            string key = Alias(value);
            if (key == null) return -1;
            int source = PreviousWriter(Index, HighByte(value) ? key + ".high" : key);
            if (source < 0 || (HasHighByte(value) && PreviousWriter(Index, key + ".high") != source)) return -1;
            var operation = At(source);
            if (operation.Args.Length == 0) return -1;
            string written = operation.Args[0];
            if (written != value && !(Bits(value) == 64 && Bits(written) == 32 && Alias(written) == key)) return -1;
            return source;
        }

        protected override HashSet<string> Written(NativeInstruction instruction, bool includeClobbers = true)
        {
            var item = (X64Instruction)instruction;
            var result = new HashSet<string>();
            foreach (char flag in item.FlagWrites) result.Add(flag.ToString());
            if (includeClobbers)
                foreach (char flag in item.UndefinedFlags) result.Add(flag.ToString());
            foreach (Match match in Registers.Matches(item.Output))
            {
                if (InAddress(item.Output, match.Index)) continue;
                string name = match.Value;
                string alias = Alias(name);
                if (!HighByte(name)) result.Add(alias);
                if (HighByte(name) || HasHighByte(name)) result.Add(alias + ".high");
            }
            return result;
        }

        protected override bool Reads(NativeInstruction instruction, HashSet<string> names)
        {
            var item = (X64Instruction)instruction;
            foreach (char flag in item.FlagReads)
                if (names.Contains(flag.ToString())) return true;
            foreach (Match match in Registers.Matches(item.Inputs))
                if (Overlaps(names, match.Value)) return true;
            if (Memory(item.Output))
                foreach (Match match in Registers.Matches(item.Output))
                    if (InAddress(item.Output, match.Index) && Overlaps(names, match.Value)) return true;
            return false;
        }

        private static bool HighByte(string name) => name.Length == 2 && (name[1] == 'h' || name[1] == 'H');

        private static bool HasHighByte(string name) => Bits(name) >= 16 && Alias(name)?.EndsWith("x", StringComparison.Ordinal) == true;

        private static bool Overlaps(HashSet<string> names, string name)
        {
            string alias = Alias(name);
            if (!HighByte(name) && names.Contains(alias)) return true;
            return (HighByte(name) || HasHighByte(name)) && names.Contains(alias + ".high");
        }

        private static bool InAddress(string value, int index) =>
            value.LastIndexOf('[', index) > value.LastIndexOf(']', index);
    }
}
