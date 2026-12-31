using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;

namespace CodegenLens.Editor
{
    internal static class X64Operand
    {
        public const string RegisterPattern = @"(?:[er]?(?:[abcd]x|[sb]p|[sd]i)|[abcd][lh]|(?:[sb]p|[sd]i)l|r(?:[89]|1[0-5])[bdw]?|[xyz]mm(?:[12]?\d|3[01]))";
        public static readonly Regex Registers = new Regex(@"\b" + RegisterPattern + @"\b",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly Dictionary<string, (string alias, int bits)> Names =
            new Dictionary<string, (string, int)>(StringComparer.OrdinalIgnoreCase);

        static X64Operand()
        {
            foreach (string name in new[] { "ax", "bx", "cx", "dx", "si", "di", "sp", "bp" })
            {
                string full = "r" + name;
                Names[full] = (full, 64);
                Names["e" + name] = (full, 32);
                Names[name] = (full, 16);
                if (name[1] == 'x')
                {
                    Names[name[0] + "h"] = (full, 8);
                    Names[name[0] + "l"] = (full, 8);
                }
                else Names[name + "l"] = (full, 8);
            }
            for (int i = 8; i <= 15; i++)
            {
                string full = "r" + i;
                Names[full] = (full, 64);
                Names[full + "d"] = (full, 32);
                Names[full + "w"] = (full, 16);
                Names[full + "b"] = (full, 8);
            }
            for (int i = 0; i < 32; i++)
            {
                Names["xmm" + i] = ("xmm" + i, 128);
                Names["ymm" + i] = ("xmm" + i, 256);
                Names["zmm" + i] = ("xmm" + i, 512);
            }
        }

        public static bool Memory(string arg) => arg.IndexOf('[') >= 0;
        public static string Alias(string arg) => Names.TryGetValue(arg, out var reg) ? reg.alias : null;

        public static int Bits(string arg)
        {
            if (Names.TryGetValue(arg, out var reg)) return reg.bits;
            if (!Memory(arg)) return 0;
            int space = arg.IndexOf(' ');
            if (space < 0) return 0;
            switch (arg.Substring(0, space).ToLowerInvariant())
            {
                case "byte": return 8;
                case "word": return 16;
                case "dword": return 32;
                case "qword": case "mmword": return 64;
                case "xmmword": case "oword": return 128;
                case "ymmword": return 256;
                case "zmmword": return 512;
                default: return 0;
            }
        }

        public static string Address(string arg)
        {
            int start = arg.IndexOf('['), end = arg.LastIndexOf(']');
            if (start < 0 || end <= start) return arg;
            string address = arg.Substring(start + 1, end - start - 1);
            int offset = Math.Max(address.LastIndexOf('+'), address.LastIndexOf('-'));
            if (offset <= 0 || !Registers.IsMatch(address)) return address;
            string displacement = address.Substring(offset + 1).Trim();
            if (!Immediate(displacement, out _)) return address;
            return address.Substring(0, offset).TrimEnd() + " " + address[offset] + " " + Value(displacement);
        }

        public static bool Immediate(string arg, out ulong value)
        {
            var style = NumberStyles.Integer;
            if (arg.EndsWith("h", StringComparison.OrdinalIgnoreCase) && !Names.ContainsKey(arg))
            {
                arg = arg.Substring(0, arg.Length - 1);
                style = NumberStyles.HexNumber;
            }
            else if (arg.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
            {
                arg = arg.Substring(2);
                style = NumberStyles.HexNumber;
            }
            bool negative = arg.StartsWith("-", StringComparison.Ordinal);
            if (negative) arg = arg.Substring(1);
            if (!ulong.TryParse(arg, style, CultureInfo.InvariantCulture, out value)) return false;
            if (negative) value = unchecked(0UL - value);
            return true;
        }

        public static string Value(string arg) => Immediate(arg, out ulong n) && n <= 65535
            ? n.ToString(CultureInfo.InvariantCulture) : arg;
    }
}
