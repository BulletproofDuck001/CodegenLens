using System;
using static CodegenLens.Editor.X64Operand;

namespace CodegenLens.Editor
{
    internal sealed partial class X64Instruction : NativeInstruction
    {
        private const string Status = "CZPSO";
        public string FlagReads { get; private set; } = "";
        public string FlagWrites { get; private set; } = "";
        public string UndefinedFlags { get; private set; } = "";
        public override bool ReadsFlags => FlagReads.Length > 0;
        public override int Destinations => A.Length > 0 && !Memory(A) &&
            (Output == A || Output.StartsWith(A + ",", StringComparison.Ordinal)) ? 1 : 0;
        public bool Store => Memory(A) && Args.Length == 2 && Output == A && Op.StartsWith("mov", StringComparison.Ordinal);
        private bool FloatCompare => Op == "comiss" || Op == "ucomiss" || Op == "comisd" || Op == "ucomisd";
        private int Width => Bits(A) != 0 ? Bits(A) : Bits(B);
        private string Size => Width > 0 ? Width + "-bit" : "";

        public static X64Instruction Parse(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return null;
            int comment = text.IndexOf(';');
            if (comment >= 0) text = text.Substring(0, comment);
            text = text.Trim();
            if (text.Length == 0 || text == "…") return null;
            string op = TakeWord(ref text);
            if (op == "lock" || op == "rep" || op == "repe" || op == "repne")
                op += " " + TakeWord(ref text);
            var args = Split(text);
            for (int i = 0; i < args.Length; i++)
                if (Alias(args[i]) != null) args[i] = args[i].ToLowerInvariant();
            return new X64Instruction(op, args, text.Length == 0 || args.Length > 0);
        }

        private static string TakeWord(ref string text)
        {
            int end = 0;
            while (end < text.Length && !char.IsWhiteSpace(text[end])) end++;
            string word = text.Substring(0, end).ToLowerInvariant();
            text = text.Substring(end).TrimStart();
            return word;
        }

        private X64Instruction(string op, string[] args, bool valid) : base(op, args)
        {
            Supported = valid && (DescribeMove() || DescribeControl() || DescribeInteger() || DescribeVector());
        }

        private bool DescribeMove()
        {
            if (Args.Length == 1)
            {
                switch (Op)
                {
                    case "push":
                        int bytes = Width == 16 ? 2 : 8;
                        return Explain("Push onto the stack", $"Lower rsp by {bytes} bytes and save {A} at the new stack top.",
                            A + ", rsp", "rsp, [rsp]", bytes + " bytes");
                    case "pop":
                        bytes = Width == 16 ? 2 : 8;
                        return Explain("Pop from the stack", $"Read {bytes} bytes at rsp, advance rsp by {bytes} and write the value to {A}.",
                            "[rsp]", A + ", rsp", bytes + " bytes");
                    case "rep stos":
                        string source = Accumulator(Width);
                        return source != "" && Explain("Fill memory", $"Store {source} at [rdi] once per element until rcx is zero. Each step moves rdi by {Width / 8} bytes in the direction set by DF.",
                            $"{source}, rdi, rcx, DF", "[rdi], rdi, rcx", Size);
                }
            }
            if (Args.Length != 2) return false;
            switch (Op)
            {
                case "lea":
                    return Memory(B) && Explain("Calculate an address",
                        $"Compute {Address(B)} and put the {Size} result in {A}. No memory is read.", Address(B), A, Size);
                case "movsx": case "movsxd": case "movzx":
                    bool sign = Op != "movzx";
                    string extend = sign ? "copying the sign bit" : "filling the upper bits with zeros";
                    return Explain(sign ? "Sign-extend" : "Zero-extend",
                        $"Widen {B} into {A} by {extend}.", B, A, $"{Bits(B)} → {Bits(A)} bits");
                case "mov":
                    return Move(Width, "");
                case "xchg":
                    return Explain("Exchange values", $"Swap the contents of {A} and {B}.", Tail(0), Tail(0), Size);
                case "cmpxchg": case "lock cmpxchg":
                    string acc = Accumulator(Width);
                    if (acc == "") return false;
                    FlagWrites = Status;
                    return Explain(Op == "cmpxchg" ? "Compare and exchange" : "Atomic compare and exchange",
                        $"If {A} equals {acc}, store {B} in {A} and set ZF. Otherwise copy {A} into {acc} and clear ZF.",
                        $"{A}, {B}, {acc}", $"{A}, {acc}, flags", Size);
            }
            return false;
        }

        private bool Move(int bits, string note)
        {
            if (bits == 0) return false;
            string summary = Memory(B) ? "Load from memory" : Memory(A) ? "Store to memory" : "Copy a value";
            string bytes = bits == 8 ? "1 byte" : bits / 8 + " bytes";
            string detail = Memory(B) ? $"Read {bytes} at {Address(B)} into {A}." :
                Memory(A) ? $"Write {bytes} from {Value(B)} to memory at {Address(A)}." :
                $"Copy {Value(B)} into {A}.";
            if (Op == "mov" && Bits(A) == 32 && !Memory(A))
                note = $" This also clears the upper 32 bits of {Alias(A)}.";
            return Explain(summary, detail + note, B, A, bits + "-bit");
        }

        private static string Accumulator(int bits)
        {
            switch (bits)
            {
                case 8: return "al";
                case 16: return "ax";
                case 32: return "eax";
                case 64: return "rax";
                default: return "";
            }
        }
    }
}
