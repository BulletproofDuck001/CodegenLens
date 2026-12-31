using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace CodegenLens.Editor
{
    internal sealed class Arm64Guide : InstructionGuide
    {
        private static readonly Regex Register = new Regex(@"\b(?:[xwvbhsdq]\d+|w?sp|NZCV)\b");

        public Arm64Guide(SourceMethod method) : base(method, Arm64Instruction.Parse,
            line => (line[0] == 'b' || line[0] == 'c' || line[0] == 't') && line.IndexOf("0x", StringComparison.Ordinal) >= 0)
        {
        }

        protected override int FindSource()
        {
            var instruction = (Arm64Instruction)Active;
            if (instruction.ReadsFlags)
            {
                int writer = PreviousWriter(Index, Arm64Instruction.Flags);
                Detail = instruction.DescribeCondition((Arm64Instruction)At(writer));
                return writer;
            }

            switch (instruction.Op)
            {
                case "fcmp":
                case "str":
                case "stur":
                    return PreviousWriter(Index, Alias(instruction.Args[0]));
                default:
                    return -1;
            }
        }

        protected override HashSet<string> Written(NativeInstruction instruction, bool includeClobbers = true)
        {
            var result = new HashSet<string>();
            string output = instruction.Output;
            int end = output.StartsWith("[", StringComparison.Ordinal) ? output.IndexOf(']') + 1 : 0;
            for (Match m = Register.Match(output, end); m.Success; m = m.NextMatch())
                result.Add(Alias(m.Value));
            return result;
        }

        protected override bool Reads(NativeInstruction instruction, HashSet<string> names)
        {
            if (instruction.ReadsFlags && names.Contains(Arm64Instruction.Flags)) return true;
            foreach (Match match in Register.Matches(instruction.Inputs))
                if (names.Contains(Alias(match.Value))) return true;
            if (instruction.Output.StartsWith("[", StringComparison.Ordinal))
                foreach (Match match in Register.Matches(instruction.Output))
                    if (names.Contains(Alias(match.Value))) return true;
            return false;
        }

        private static string Alias(string name)
        {
            if (name == "sp" || name == "wsp") return "sp";
            if (name.Length < 2 || !char.IsDigit(name[1])) return name;
            return (name[0] == 'w' || name[0] == 'x' ? "x" : "v") + name.Substring(1);
        }
    }
}
