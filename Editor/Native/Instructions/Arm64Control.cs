namespace CodegenLens.Editor
{
    internal sealed partial class Arm64Instruction
    {
        public const string Flags = "NZCV";
        public override bool ReadsFlags => Condition != null || Op == "adc";

        public string DescribeCondition(Arm64Instruction comparison)
        {
            if (Condition == null || comparison == null) return Detail;
            bool floats = comparison.Op == "fcmp";
            if (!floats && comparison.Op != "cmp") return Detail;
            string left = comparison.A, right = Modified(comparison.B, comparison.C);
            string signed = floats ? "" : " (signed)";
            string unsigned = floats ? "" : " (unsigned)";
            string unordered = floats ? " or the comparison was unordered (NaN)" : "";
            string test;
            switch (Condition)
            {
                case "eq": test = $"{left} = {right}"; break;
                case "ne": test = $"{left} ≠ {right}" + unordered; break;
                case "lo": case "cc": test = $"{left} < {right}" + unsigned; break;
                case "ls": test = $"{left} ≤ {right}" + unsigned; break;
                case "hs": case "cs": test = $"{left} ≥ {right}" + unsigned + unordered; break;
                case "hi": test = $"{left} > {right}" + unsigned + unordered; break;
                case "gt": test = $"{left} > {right}" + signed; break;
                case "ge": test = $"{left} ≥ {right}" + signed; break;
                case "lt": test = $"{left} < {right}" + signed + unordered; break;
                case "le": test = $"{left} ≤ {right}" + signed + unordered; break;
                case "mi" when floats: test = $"{left} < {right}"; break;
                case "pl" when floats: test = $"{left} ≥ {right}" + unordered; break;
                case "vs" when floats: test = $"{left} or {right} was NaN"; break;
                case "vc" when floats: test = $"neither {left} nor {right} was NaN"; break;
                default: return Detail;
            }
            return Transfer ? $"Jump to {Target} if {test}. Otherwise continue in sequence." :
                Detail + $" Here the condition means {test}.";
        }

        private static string Test(string code)
        {
            switch (code)
            {
                case "eq": return "Z = 1";
                case "ne": return "Z = 0";
                case "hs": case "cs": return "C = 1";
                case "lo": case "cc": return "C = 0";
                case "mi": return "N = 1";
                case "pl": return "N = 0";
                case "vs": return "V = 1";
                case "vc": return "V = 0";
                case "hi": return "C = 1 and Z = 0";
                case "ls": return "C = 0 or Z = 1";
                case "ge": return "N = V";
                case "lt": return "N ≠ V";
                case "gt": return "Z = 0 and N = V";
                case "le": return "Z = 1 or N ≠ V";
                case "al": case "nv": return "true";
                default: return null;
            }
        }

        private bool DescribeControl()
        {
            if (Op.StartsWith("b.", System.StringComparison.Ordinal) && Args.Length == 1)
            {
                string code = Op.Substring(2);
                if (Test(code) == null) return false;
                Condition = code;
                return Jump("Branch if " + Test(code), $"Jump to {A} if {Test(code)}. Otherwise continue in sequence.", A, Flags);
            }
            switch (Op)
            {
                case "nop":
                    return Args.Length == 0 && Explain("No operation", "Continue to the next instruction without changing data or flags.", "", "");
                case "ret":
                    string link = A == "" ? "x30" : A;
                    return Args.Length <= 1 && Jump("Return to caller", $"Return to the address held in {link}.", "", link);
                case "b": case "br": case "bl": case "blr":
                    if (Args.Length != 1) return false;
                    bool call = Op == "bl" || Op == "blr";
                    bool indirect = Op == "br" || Op == "blr";
                    string where = indirect ? "the address in " + A : A;
                    return Jump(call ? "Call function" : "Jump unconditionally",
                        call ? $"Call {where}, saving the return address in x30." : $"Jump to {where} without saving a return address.",
                        indirect ? "" : A, A, call ? "PC, x30" : "PC");
                case "cbz": case "cbnz":
                    string zero = Op == "cbz" ? "zero" : "nonzero";
                    return Args.Length == 2 && Jump("Branch if " + zero, $"Jump to {B} if {A} is {zero}. Flags stay unchanged.", B, A);
                case "tbz": case "tbnz":
                    string bit = Op == "tbz" ? "clear" : "set";
                    return Args.Length == 3 && Jump("Branch if bit is " + bit,
                        $"Jump to {C} if bit {Value(B)} of {A} is {bit}. Bit 0 is the lowest bit.", C, A);
                case "cmp": case "cmn": case "tst": case "fcmp":
                    if (Args.Length < 2 || Args.Length > 3) return false;
                    string right = Modified(B, C);
                    string compare = Op == "cmn" ? $"Add {A} and {right}" : Op == "tst" ? $"Test {A} AND {right}" :
                        $"Compare {A} with {right}";
                    return Explain(Op == "tst" ? "Test bits" : Op == "cmn" ? "Set flags from sum" :
                        Op == "fcmp" ? "Compare two floats" : "Compare integers",
                        compare + " and set the NZCV flags. Neither input changes.", Tail(0), Flags, WidthOf(A));
                case "ccmp": case "ccmn": case "fccmp":
                    if (Args.Length != 4 || Test(D) == null) return false;
                    Condition = D;
                    string action = Op == "ccmn" ? $"add {A} and {Value(B)}" : $"compare {A} with {Value(B)}";
                    return Explain("Conditional comparison",
                        $"If {Test(D)}, {action} to set the flags. Otherwise set NZCV to {C}.", $"{A}, {B}, NZCV", Flags, WidthOf(A));
                case "csel": case "fcsel": case "csinc": case "csinv": case "csneg":
                case "cinc": case "cinv": case "cneg": case "cset": case "csetm":
                    int count = Op == "cset" || Op == "csetm" ? 2 : Op == "cinc" || Op == "cinv" || Op == "cneg" ? 3 : 4;
                    if (Args.Length != count || Test(Args[count - 1]) == null) return false;
                    Condition = Args[count - 1];
                    string yes = Value(B), no = Value(C);
                    switch (Op)
                    {
                        case "cinc": no = yes; yes += " + 1"; break;
                        case "cinv": no = yes; yes = "bitwise NOT " + yes; break;
                        case "cneg": no = yes; yes = "−" + yes; break;
                        case "csinc": no += " + 1"; break;
                        case "csinv": no = "bitwise NOT " + no; break;
                        case "csneg": no = "−" + no; break;
                        case "cset": yes = "1"; no = "0"; break;
                        case "csetm": yes = "all ones"; no = "0"; break;
                    }
                    return Explain("Choose using flags", $"Set {A} to {yes} if {Test(Condition)}, otherwise to {no}.",
                        count == 2 ? Flags : count == 3 ? B + ", NZCV" : $"{B}, {C}, NZCV", A, WidthOf(A));
                default: return false;
            }
        }

        private bool Jump(string summary, string detail, string target, string inputs, string output = "PC")
        {
            Transfer = true;
            Target = target;
            return Explain(summary, detail, inputs, output, "Control flow");
        }
    }
}
