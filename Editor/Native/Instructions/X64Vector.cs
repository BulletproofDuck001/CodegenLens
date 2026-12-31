using System;
using static CodegenLens.Editor.X64Operand;

namespace CodegenLens.Editor
{
    internal sealed partial class X64Instruction
    {
        private bool DescribeVector()
        {
            if (Args.Length < 2 || Args.Length > 3) return false;
            if (Args.Length == 2)
            {
                switch (Op)
                {
                    case "movaps": case "movapd": case "movdqa":
                        return Move(128, Memory(A) || Memory(B) ? " The address must be 16-byte aligned." : "");
                    case "movups": case "movupd": case "movdqu":
                        return Move(128, Memory(A) || Memory(B) ? " The address can be unaligned." : "");
                    case "movd": case "movq": case "movsd": case "movss":
                        return ScalarMove();
                    case "xorps": case "xorpd": case "pxor":
                        if (A == B)
                            return Explain("Clear vector", $"Set all 128 bits of {A} to zero. Integer flags stay unchanged.", "", A, "128-bit");
                        return PackedLogic("XOR");
                    case "andps": case "andpd": case "pand": return PackedLogic("AND");
                    case "orps": case "orpd": case "por": return PackedLogic("OR");
                    case "unpcklps": case "unpcklpd": case "unpckhps": case "unpckhpd":
                        string half = Op[5] == 'l' ? "low" : "high";
                        return Explain($"Interleave {half} lanes", $"Alternate the {half} lanes of {A} and {B}, starting with {A}. Write them to {A}.",
                            Tail(0), A, Op.EndsWith("ps", StringComparison.Ordinal) ? "4 × 32-bit" : "2 × 64-bit");
                    case "psrldq": case "pslldq":
                        string direction = Op == "psrldq" ? "right" : "left";
                        return Explain("Shift whole vector", $"Shift {A} {direction} by {Value(B)} bytes and fill with zeros.", Tail(0), A, "128-bit");
                    case "cvtdq2ps": return ConvertValues("four signed 32-bit integers", "four float32 values");
                    case "cvtdq2pd": return ConvertValues("the low two signed 32-bit integers", "two float64 values");
                    case "cvtps2pd": return ConvertValues("the low two float32 values", "two float64 values");
                    case "cvtpd2ps": return ConvertValues("two float64 values", "two float32 values", " Clear the high 64 bits.");
                    case "cvtss2sd": return ConvertValues("the low float32 value", "a float64 value");
                    case "cvtsd2ss": return ConvertValues("the low float64 value", "a float32 value");
                    case "cvtsi2ss": case "cvtsi2sd":
                        return ConvertValues($"the signed {Bits(B)}-bit integer", Op == "cvtsi2ss" ? "a float32 value" : "a float64 value");
                    case "cvttss2si": case "cvttsd2si": case "cvtss2si": case "cvtsd2si":
                        string type = Op.Contains("ss") ? "float32" : "float64";
                        return ConvertValues($"the low {type} value", $"a signed {Bits(A)}-bit integer",
                            Op.StartsWith("cvtt", StringComparison.Ordinal) ? " Truncate toward zero." : " Use the current rounding mode.");
                }
            }

            if (Op == "shufps" && Args.Length == 3 && Immediate(C, out ulong mask))
            {
                return Explain("Shuffle lanes",
                    $"Build {A} from lanes {mask & 3}, {(mask >> 2) & 3} of {A} and {(mask >> 4) & 3}, {(mask >> 6) & 3} of {B}. Lane 0 is the lowest.",
                    Tail(0), A, "4 × 32-bit");
            }
            return FloatMath();
        }

        private bool ScalarMove()
        {
            int bits = Op == "movss" || Op == "movd" ? 32 : 64;
            if (Memory(A)) return Move(bits, $" Only the low {bits} bits are stored.");
            if (Memory(B)) return Move(bits, Bits(A) == 128 ? " Clear the remaining bits of the XMM register." : "");
            bool preserve = Op == "movss" || Op == "movsd";
            string upper = Bits(A) == 128 ? (preserve ? $" Keep the upper bits of {A}." : $" Clear the upper bits of {A}.") : "";
            return Explain("Copy low bits", $"Copy the low {bits} bits of {B} into {A} without converting them." + upper,
                preserve ? Tail(0) : B, A, bits + "-bit");
        }

        private bool PackedLogic(string op) => Explain("Bitwise " + op,
            $"Apply {op} to corresponding bits of {A} and {B} and put the result in {A}.", Tail(0), A, "128-bit");

        private bool ConvertValues(string source, string destination, string note = "") =>
            Explain("Convert values", $"Convert {source} in {B} to {destination} in {A}." + note, B, A);

        private bool FloatMath()
        {
            if (Op.Length < 5) return false;
            string suffix = Op.Substring(Op.Length - 2);
            if (suffix != "ss" && suffix != "sd" && suffix != "ps" && suffix != "pd") return false;
            bool packed = suffix[0] == 'p';
            bool single = suffix[1] == 's';
            bool avx = Op[0] == 'v';
            int start = avx ? 1 : 0;
            string operation = Op.Substring(start, Op.Length - start - 2);
            bool sqrt = operation == "sqrt";
            if (Args.Length != (avx && (!sqrt || !packed) ? 3 : 2)) return false;
            string x = Args.Length == 3 ? B : A, y = Args[Args.Length - 1];
            string action;
            switch (operation)
            {
                case "add": action = $"Add {x} and {y}"; break;
                case "sub": action = $"Subtract {y} from {x}"; break;
                case "mul": action = $"Multiply {x} by {y}"; break;
                case "div": action = $"Divide {x} by {y}"; break;
                case "min": action = $"Choose the smaller of {x} and {y}"; break;
                case "max": action = $"Choose the larger of {x} and {y}"; break;
                case "sqrt": action = $"Take the square root of {y}"; break;
                default: return false;
            }
            string format = single ? "float32" : "float64";
            if (packed) format = Bits(A) / (single ? 32 : 64) + " × " + format;
            string detail = packed ? $"{action} lane by lane and write the result to {A}." :
                $"{action} using the low {format} values. Write the result to the low part of {A}.";
            string name = operation switch
            {
                "sub" => "subtraction", "mul" => "multiplication", "div" => "division",
                "add" => "addition", "min" => "minimum", "max" => "maximum", _ => "square root"
            };
            return Explain((packed ? "Packed " : "Scalar ") + name, detail, sqrt ? y : $"{x}, {y}", A, format);
        }
    }
}
