namespace CodegenLens.Editor
{
    internal sealed partial class Arm64Instruction
    {
        private bool Vector => A.Length > 0 && A[0] == 'v' && !A.Contains("[");

        private bool Write(string summary, string detail, bool flags = false, bool accumulate = false, string extra = "")
        {
            string inputs = (accumulate ? A + ", " : "") + Tail(1) + extra;
            string output = A;
            if (A == "wzr" || A == "xzr")
            {
                output = "";
                detail += " The zero register discards the result.";
            }
            if (flags)
            {
                output = output == "" ? Flags : output + ", NZCV";
                detail += " Update NZCV.";
            }
            return Explain(summary, detail, inputs, output, WidthOf(A));
        }

        private bool DescribeArithmetic()
        {
            if (Args.Length < 2 || Args.Length > 4) return false;
            switch (Op)
            {
                case "mov": case "fmov":
                    if (Args.Length != 2) return false;
                    if (B == "wzr" || B == "xzr")
                    {
                        string high = A.StartsWith("w") && !A.Contains("[") ? $" This clears x{A.Substring(1)} too." : "";
                        return Write(A.Contains("[") ? "Clear one lane" : "Clear register",
                            $"Copy zero from {B} into {A}." + high, accumulate: A.Contains("["));
                    }
                    if (A.Contains("[")) return Write("Replace one lane", $"Copy {B} into {A}, preserving the other lanes.", accumulate: true);
                    if (B.StartsWith("#"))
                        return Write("Load constant", Vector ? $"Fill every lane of {A} with {Value(B)}." : $"Set {A} to {Value(B)}.");
                    return Write("Copy register", $"Copy the bits of {B} into {A} without converting the value.");
                case "movk":
                    return Args.Length <= 3 && Write("Replace 16 bits",
                        $"Insert {B} into {A} at bit {(C == "" ? "0" : Value(C.Substring(C.LastIndexOf(' ') + 1)))}. Keep the other bits.", accumulate: true);
                case "movi": case "mvni":
                    string constant = (Op == "mvni" ? "bitwise NOT of " : "") + Modified(B, C);
                    return Args.Length <= 3 && Write("Fill with constant", Vector ?
                        $"Fill each lane in {A} with {constant}." : $"Set {A} to {constant}.");
                case "mvn": case "neg": case "negs":
                    string unary = Op == "mvn" ? "Invert all bits of" : "Negate";
                    return Args.Length <= 3 && Write(Op == "mvn" ? "Invert bits" : "Negate value",
                        $"{unary} {Modified(B, C)} into {A}.", Op == "negs");
                case "sxtb": case "sxth": case "sxtw":
                    return Args.Length == 2 && Write("Sign-extend integer",
                        $"Copy the low {Bits(Op.Substring(3))} bits of {B} to {A} and fill higher bits with the sign bit.");
                case "rev": case "rev16": case "rev64": case "rbit":
                    string action = Op == "rev16" ? "Reverse bytes within each 16-bit halfword" :
                        Op == "rev64" ? "Reverse the lanes within each 64-bit block" :
                        Op == "rbit" ? "Reverse the bit order" : "Reverse the byte order";
                    return Args.Length == 2 && Write(Op == "rbit" ? "Reverse bits" : Op == "rev64" ? "Reverse lanes" : "Reverse bytes",
                        $"{action} of {B} into {A}.");
                case "bic": case "orr":
                    if (Vector && B.StartsWith("#"))
                        return Write(Op == "bic" ? "Clear bits" : "Set bits",
                            $"{(Op == "bic" ? "Clear" : "Set")} the bits selected by {Modified(B, C)} in each lane of {A}.", accumulate: true);
                    break;
                case "bfi": case "bfxil": case "ubfx": case "sbfx": case "ubfiz": case "sbfiz": case "extr":
                    if (Args.Length != 4) return false;
                    string start = Value(C), count = Value(D);
                    if (Op == "extr")
                        return Write("Extract from register pair", $"Join {B} (high) and {C} (low). Shift right {count} bits and copy the low {Bits(A)} bits to {A}.");
                    if (Op == "bfi" || Op == "bfxil")
                    {
                        string src = Op == "bfi" ? "0" : start, dst = Op == "bfi" ? start : "0";
                        return Write("Insert bit field", $"Copy {count} bits from bit {src} of {B} to bit {dst} of {A}. Preserve all other bits.", accumulate: true);
                    }
                    string extend = Op[0] == 's' ? "sign-extend" : "zero-extend";
                    return Op.EndsWith("iz") ? Write("Shift bit field", $"Take the low {count} bits of {B}, shift left {start}, then {extend} into {A}.") :
                        Write("Extract bit field", $"Extract {count} bits starting at bit {start} of {B} and {extend} into {A}.");
                case "madd": case "msub": case "smaddl": case "smsubl": case "umaddl":
                    if (Args.Length != 4) return false;
                    bool subtract = Op.Contains("sub");
                    string type = Op[0] == 'm' ? "" : Op[0] == 's' ? "signed 32-bit " : "unsigned 32-bit ";
                    return Write(subtract ? "Multiply and subtract" : "Multiply and add",
                        $"Multiply {type}{B} by {C}. {(subtract ? "Subtract the product from" : "Add the product to")} {Value(D)} and put the result in {A}.");
            }

            if (Args.Length < 3) return false;
            string left = Value(B), right = Modified(C, D);
            string lanes = Vector ? " per lane" : "";
            switch (Op)
            {
                case "add": case "adds": case "adc":
                    return Write(Op == "adc" ? "Add with carry" : "Add integers",
                        $"Add {left} and {right}{(Op == "adc" ? " plus the carry flag" : "")}{lanes} into {A}.",
                        Op == "adds", extra: Op == "adc" ? ", NZCV" : "");
                case "sub": case "subs":
                    return Write("Subtract integers", $"Subtract {right} from {left}{lanes} into {A}.", Op == "subs");
                case "and": case "ands": case "orr": case "orn": case "eor": case "bic": case "bics":
                    string op = Op == "eor" ? "XOR" : Op == "orr" || Op == "orn" ? "OR" : "AND";
                    if (Op == "orn" || Op == "bic" || Op == "bics") right = "NOT " + right;
                    if (Op == "eor" && B == C && D == "") return Write("Clear by XOR", $"XOR {B} with itself. All bits of {A} become zero.");
                    return Write("Bitwise " + op, $"Set {A} to {left} {op} {right}, bit by bit.", Op == "ands" || Op == "bics");
                case "mul": case "mneg": case "smull": case "umull": case "smulh": case "umulh":
                    string product = Op == "smulh" || Op == "umulh" ? "the high 64 bits of the 128-bit product" :
                        Op == "mneg" ? "the negated product" : "the product";
                    string sign = Op[0] == 's' ? "signed " : Op[0] == 'u' ? "unsigned " : "";
                    return Write("Multiply integers", $"Multiply {sign}{left} by {right}{lanes}. Write {product} to {A}.");
                case "sdiv": case "udiv":
                    return Write(Op == "sdiv" ? "Signed division" : "Unsigned division",
                        $"Divide {left} by {right} and truncate toward zero into {A}. A zero divisor gives zero.");
                case "asr": case "lsl": case "lsr": case "ror":
                    string shift = Op == "lsl" ? "Shift left" : Op == "ror" ? "Rotate right" : "Shift right";
                    string fill = Op == "ror" ? "wrap around" : Op == "asr" ? "copy the sign bit" : "fill with zeros";
                    string amount = C.StartsWith("#") ? right : $"{right} modulo {Bits(A)}";
                    return Write(shift, $"{shift} by {amount} bits from {left} into {A} and {fill}.");
                default: return false;
            }
        }
    }
}
