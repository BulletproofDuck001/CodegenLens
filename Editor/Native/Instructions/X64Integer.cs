using static CodegenLens.Editor.X64Operand;

namespace CodegenLens.Editor
{
    internal sealed partial class X64Instruction
    {
        private bool DescribeInteger()
        {
            switch (Op)
            {
                case "cdq" when Args.Length == 0:
                    return Explain("Extend signed dividend", "Fill edx with the sign of eax to form the 64-bit dividend edx:eax.", "eax", "edx");
                case "cqo" when Args.Length == 0:
                    return Explain("Extend signed dividend", "Fill rdx with the sign of rax to form the 128-bit dividend rdx:rax.", "rax", "rdx");
                case "cdqe" when Args.Length == 0:
                    return Explain("Sign-extend", "Widen eax to rax by copying its sign bit into the upper 32 bits.", "eax", "rax");
                case "imul" when Args.Length == 2 || Args.Length == 3:
                    string left = Args.Length == 3 ? B : A;
                    string right = Args.Length == 3 ? C : B;
                    FlagWrites = "CO";
                    UndefinedFlags = "ZPS";
                    return Explain("Signed multiply", $"Multiply {left} by {Value(right)} and keep the low {Width} bits in {A}.",
                        $"{left}, {right}", A + ", CF, OF", Size);
                case "imul": case "mul": case "idiv": case "div":
                    return WideArithmetic();
            }

            if (Args.Length == 1)
            {
                switch (Op)
                {
                    case "inc": case "dec":
                        bool add = Op == "inc";
                        FlagWrites = "ZPSO";
                        return Explain(add ? "Increment" : "Decrement",
                            (add ? $"Add 1 to {A}." : $"Subtract 1 from {A}.") + " The carry flag stays unchanged.",
                            A, A + ", flags except CF", Size);
                    case "neg":
                        FlagWrites = Status;
                        return Explain("Negate", $"Replace {A} with 0 − {A} and update the flags.", A, A + ", flags", Size);
                    case "not":
                        return Explain("Invert bits", $"Flip every bit of {A}. Flags stay unchanged.", A, A, Size);
                    case "bswap":
                        return Explain("Reverse bytes", $"Reverse the order of the {Width / 8} bytes in {A}.", A, A, Size);
                }
            }

            if (Args.Length != 2) return false;
            switch (Op)
            {
                case "add": return Binary("Add", "+");
                case "sub": return Binary("Subtract", "−");
                case "adc": return Binary("Add with carry", "+", " + CF");
                case "sbb": return Binary("Subtract with borrow", "−", " − CF");
                case "and": return Binary("Keep masked bits", "AND");
                case "or": return Binary("Combine bits", "OR");
                case "xor": return Binary("Exclusive OR", "XOR");
                case "shl": case "sal": return Shift("left", "fill with zeros");
                case "shr": return Shift("right", "fill with zeros");
                case "sar": return Shift("right", "copy the sign bit");
                case "rol": return Shift("left", "wrap discarded bits around", true);
                case "ror": return Shift("right", "wrap discarded bits around", true);
                case "bt": case "btr": case "bts": case "btc":
                    FlagWrites = "C";
                    UndefinedFlags = "PSO";
                    string action = Op == "btr" ? "clear" : Op == "bts" ? "set" : "invert";
                    string test = $"Copy bit {Value(B)} of {A} into the carry flag.";
                    if (Op != "bt") test += $" Then {action} that bit in {A}.";
                    return Explain(Op == "bt" ? "Test bit" : $"Test and {action} bit", test,
                        Tail(0), Op == "bt" ? "CF" : A + ", CF", Size);
            }
            return false;
        }

        private bool Binary(string summary, string symbol, string carry = "")
        {
            FlagWrites = Status;
            if (carry.Length > 0) FlagReads = "C";
            if (A == B && (Op == "xor" || Op == "sub"))
                return Explain("Clear register", $"Set {A} to zero and set ZF. The previous value cancels out.", "", A + ", flags", Size);
            return Explain(summary, $"Compute {A} {symbol} {Value(B)}{carry}, write the result back to {A} and update the flags.",
                Tail(0) + (ReadsFlags ? ", CF" : ""), A + ", flags", Size);
        }

        private bool Shift(string direction, string fill, bool rotate = false)
        {
            string count = Value(B);
            string flags = rotate ? "CO" : Status;
            if (Immediate(B, out var n))
            {
                n &= Width == 64 ? 63UL : 31UL;
                if (n == 0) return Explain("Zero shift count", $"Keep {A} and the flags unchanged.", A, "", Size);
                count = n.ToString();
                FlagWrites = n == 1 ? flags : flags.Replace("O", "");
                if (n > 1) UndefinedFlags = "O";
                if (!rotate && Op != "sar" && n >= (ulong)Width)
                {
                    FlagWrites = FlagWrites.Replace("C", "");
                    UndefinedFlags += "C";
                }
            }
            else UndefinedFlags = flags;
            string action = rotate ? "Rotate" : "Shift";
            return Explain($"{action} {direction}", $"{action} {A} {direction} by {count} bits and {fill}.",
                Tail(0), A + ", flags", Size);
        }

        private bool WideArithmetic()
        {
            if (Args.Length != 1 && Args.Length != 2) return false;
            string value = Args[Args.Length - 1];
            int bits = Bits(value);
            string low = Accumulator(bits);
            if (low.Length == 0 || (Args.Length == 2 && A != low)) return false;
            string high = bits == 8 ? "ah" : bits == 16 ? "dx" : bits == 32 ? "edx" : "rdx";
            string pair = bits == 8 ? "ax" : high + ":" + low;
            string sign = Op[0] == 'i' ? "Signed" : "Unsigned";
            if (Op == "div" || Op == "idiv")
            {
                UndefinedFlags = Status;
                return Explain(sign + " divide", $"Divide {pair} by {value}. Write the quotient to {low} and remainder to {high}.",
                    $"{pair}, {value}", $"{low}, {high}", Size);
            }
            FlagWrites = "CO";
            UndefinedFlags = "ZPS";
            return Explain(sign + " multiply", $"Multiply {low} by {value} and write the full product to {pair}.",
                $"{low}, {value}", pair + ", CF, OF", Size);
        }
    }
}
