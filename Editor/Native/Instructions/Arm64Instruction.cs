using System;
using System.Globalization;

namespace CodegenLens.Editor
{
    internal sealed partial class Arm64Instruction : NativeInstruction
    {
        public override int Destinations => Op == "ldp" || Op == "ldpsw" ? 2 : Output == Flags || Transfer ? 0 : 1;

        public static Arm64Instruction Parse(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
                return null;
            int comment = text.IndexOf("//", StringComparison.Ordinal);
            if (comment >= 0)
                text = text.Substring(0, comment);
            int symbol = text.IndexOf(" <", StringComparison.Ordinal);
            if (symbol >= 0)
                text = text.Substring(0, symbol);

            text = text.Trim().ToLowerInvariant();
            int split = 0;
            while (split < text.Length && !char.IsWhiteSpace(text[split]))
                split++;
            if (split == 0 || text == "…")
                return null;
            return new Arm64Instruction(text.Substring(0, split), Split(text.Substring(split).Trim()));
        }

        private Arm64Instruction(string op, string[] args) : base(op, args)
        {
            Supported = DescribeMemory() || DescribeControl() || DescribeArithmetic() || DescribeVector();
        }

        private static int Bits(string arg)
        {
            if (arg.Length == 0) return 0;
            switch (arg[0])
            {
                case 'b': return 8;
                case 'h': return 16;
                case 'w': case 's': return arg == "sp" ? 64 : 32;
                case 'x': case 'd': return 64;
                case 'q': return 128;
                default: return 0;
            }
        }

        private static string WidthOf(string arg)
        {
            int dot = arg.IndexOf('.');
            if (dot > 0 && arg[0] == 'v')
            {
                string arrangement = arg.Substring(dot + 1);
                int end = arrangement.IndexOf('[');
                if (end >= 0) arrangement = arrangement.Substring(0, end);
                if (arrangement.Length > 1)
                    return arrangement.Substring(0, arrangement.Length - 1) + " × " +
                        Bits(arrangement.Substring(arrangement.Length - 1)) + "-bit";
                return "Vector lane";
            }
            int bits = Bits(arg);
            return bits > 0 ? bits + "-bit" : "";
        }

        private static string Value(string operand)
        {
            if (operand == "xzr" || operand == "wzr") return "zero";
            if (!operand.StartsWith("#", StringComparison.Ordinal)) return operand;
            var number = operand.Substring(1);
            bool negative = number.StartsWith("-", StringComparison.Ordinal);
            string digits = negative ? number.Substring(1) : number;
            if (digits.StartsWith("0x", StringComparison.Ordinal) &&
                ulong.TryParse(digits.Substring(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var val) && val < 65536)
                return (negative ? "-" : "") + val.ToString(CultureInfo.InvariantCulture);
            return number;
        }

        private static string Modified(string operand, string modifier)
        {
            string value = Value(operand);
            if (modifier.Length == 0) return value;
            var parts = modifier.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            string shift = parts.Length > 1 ? Value(parts[1]) : "0";
            switch (parts[0])
            {
                case "lsl": return $"({value} << {shift})";
                case "lsr": return $"({value} shifted right {shift} with zeros)";
                case "asr": return $"({value} shifted right {shift} with its sign)";
                case "ror": return $"({value} rotated right {shift})";
                case "msl": return $"({value} shifted left {shift} with low bits set)";
            }
            if (parts[0].Length == 4 && (parts[0].StartsWith("uxt") || parts[0].StartsWith("sxt")))
            {
                var type = parts[0][0] == 'u' ? "unsigned" : "signed";
                string extended = $"{type} {Bits(parts[0].Substring(3))}-bit {value}";
                return shift == "0" ? extended : $"({extended} << {shift})";
            }
            return operand + ", " + modifier;
        }
    }
}
