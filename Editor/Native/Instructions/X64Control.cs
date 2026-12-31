using System;
using System.Globalization;
using static CodegenLens.Editor.X64Operand;

namespace CodegenLens.Editor
{
    internal sealed partial class X64Instruction
    {
        private bool DescribeControl()
        {
            if ((Op == "cmp" || Op == "test" || FloatCompare) && Args.Length == 2)
            {
                FlagWrites = Status;
                if (FloatCompare)
                {
                    bool single = Op.EndsWith("ss", StringComparison.Ordinal);
                    return Explain("Compare floating-point values",
                        $"Compare the low values of {A} and {B}. For an unordered result (NaN), ZF, PF and CF are all set.",
                        Tail(0), "flags", single ? "float32" : "float64");
                }
                if (Op == "cmp")
                    return Explain("Compare integers", $"Set flags as if computing {A} − {Value(B)}. Both operands stay unchanged.",
                        Tail(0), "flags", Size);
                return Explain(A == B ? "Check for zero" : "Test bits",
                    A == B ? $"Set ZF if {A} is zero. Leave {A} unchanged." :
                    $"Set ZF if {A} AND {B} is zero. Neither operand changes.", Tail(0), "flags", Size);
            }

            switch (Op)
            {
                case "nop":
                    return Explain("No operation", "Continue at the next instruction without changing registers or reading memory.", "", "");
                case "int3": case "int" when Args.Length == 1:
                    Transfer = true;
                    return Op == "int3" || A == "3" ? Explain("Breakpoint", "Raise a breakpoint exception. Compilers also use this byte as padding.", "", "") :
                        Explain("Software interrupt", $"Invoke interrupt {A}.", A, "");
                case "ret" when Args.Length <= 1:
                    Transfer = true;
                    return Explain("Return to caller", "Pop the return address from the stack and continue there." +
                        (A == "" || A == "0" ? "" : $" Release another {Value(A)} stack bytes."), "[rsp]", "rip, rsp");
                case "call" when Args.Length == 1:
                    Transfer = true;
                    return Explain("Call a function", $"Push the return address and transfer control to {A}.",
                        A + ", rsp", "rip, rsp, [rsp]");
                case "jmp" when Args.Length == 1:
                    Transfer = true;
                    Target = Destination(A);
                    return Explain("Jump", $"Continue execution at {Target}.", A, "rip");
            }

            bool jump = Op.StartsWith("j", StringComparison.Ordinal);
            bool move = Op.StartsWith("cmov", StringComparison.Ordinal);
            bool set = Op.StartsWith("set", StringComparison.Ordinal);
            if ((!jump && !move && !set) || Args.Length != (move ? 2 : 1)) return false;
            string code = Op.Substring(jump ? 1 : move ? 4 : 3);
            var condition = DecodeCondition(code);
            if (condition.flags == null) return false;
            Condition = condition.code;
            FlagReads = condition.flags;
            string action = jump ? "Jump" : move ? "Copy" : "Set byte";
            if (jump)
            {
                Target = Destination(A);
                Transfer = true;
            }
            return Explain(action + " if " + condition.name, ActionFor(condition.test),
                move ? $"{A}, {B}, flags" : "flags", jump ? "rip" : A, jump ? "" : Size);
        }

        private static string Destination(string text)
        {
            string hex = text.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? text.Substring(2) : text;
            return ulong.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out ulong address)
                ? $"0x{address:x}" : text;
        }

        private string ActionFor(string test)
        {
            if (Transfer) return $"Jump to {Target} if {test}. Otherwise continue in sequence.";
            if (Args.Length == 1) return $"Write 1 to {A} if {test}, or 0 otherwise.";
            return $"Copy {B} into {A} if {test}. Otherwise keep the previous value of {A}.";
        }

        private static (string code, string name, string test, string flags) DecodeCondition(string code)
        {
            switch (code)
            {
                case "e": case "z": return ("e", "zero", "ZF = 1", "Z");
                case "ne": case "nz": return ("ne", "nonzero", "ZF = 0", "Z");
                case "a": case "nbe": return ("a", "above", "CF = 0 and ZF = 0", "CZ");
                case "ae": case "nb": case "nc": return ("ae", "above or equal", "CF = 0", "C");
                case "b": case "c": case "nae": return ("b", "below", "CF = 1", "C");
                case "be": case "na": return ("be", "below or equal", "CF = 1 or ZF = 1", "CZ");
                case "g": case "nle": return ("g", "greater", "ZF = 0 and SF = OF", "ZSO");
                case "ge": case "nl": return ("ge", "greater or equal", "SF = OF", "SO");
                case "l": case "nge": return ("l", "less", "SF ≠ OF", "SO");
                case "le": case "ng": return ("le", "less or equal", "ZF = 1 or SF ≠ OF", "ZSO");
                case "s": return ("s", "negative", "SF = 1", "S");
                case "ns": return ("ns", "sign clear", "SF = 0", "S");
                case "o": return ("o", "overflow", "OF = 1", "O");
                case "no": return ("no", "no overflow", "OF = 0", "O");
                case "p": case "pe": return ("p", "even parity", "PF = 1", "P");
                case "np": case "po": return ("np", "odd parity", "PF = 0", "P");
                default: return default;
            }
        }

        public string DescribeCondition(X64Instruction previous)
        {
            if (Condition == null || previous == null) return Detail;
            string left = previous.A, right = Value(previous.B);
            if (previous.Op == "test")
            {
                if (Condition != "e" && Condition != "ne") return Detail;
                string mask = left == right ? left : $"({left} AND {right})";
                return ActionFor(mask + (Condition == "e" ? " is zero" : " is nonzero"));
            }
            bool fp = previous.FloatCompare;
            if (!fp && previous.Op != "cmp") return Detail;
            string unordered = fp ? " or either value is NaN" : "";
            string unsigned = fp ? "" : " (unsigned)";
            const string signed = " (signed)";
            switch (Condition)
            {
                case "e": return ActionFor($"{left} = {right}" + unordered);
                case "ne": return ActionFor($"{left} ≠ {right}" + (fp ? " and neither is NaN" : ""));
                case "a": return ActionFor($"{left} > {right}" + unsigned);
                case "ae": return ActionFor($"{left} ≥ {right}" + unsigned);
                case "b": return ActionFor($"{left} < {right}" + unsigned + unordered);
                case "be": return ActionFor($"{left} ≤ {right}" + unsigned + unordered);
                case "g" when !fp: return ActionFor($"{left} > {right}" + signed);
                case "ge" when !fp: return ActionFor($"{left} ≥ {right}" + signed);
                case "l" when !fp: return ActionFor($"{left} < {right}" + signed);
                case "le" when !fp: return ActionFor($"{left} ≤ {right}" + signed);
                case "p" when fp: return ActionFor($"{left} or {right} is NaN");
                case "np" when fp: return ActionFor($"neither {left} nor {right} is NaN");
                default: return Detail;
            }
        }
    }
}
