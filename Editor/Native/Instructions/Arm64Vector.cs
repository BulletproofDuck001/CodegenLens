namespace CodegenLens.Editor
{
    internal sealed partial class Arm64Instruction
    {
        private bool DescribeVector()
        {
            if (Args.Length < 2 || Args.Length > 4) return false;
            string each = Vector ? " in each lane" : "";
            string half = Op.EndsWith("2") ? "upper" : "lower";
            switch (Op)
            {
                case "fabs": case "fneg": case "fsqrt":
                    string operation = Op == "fabs" ? "absolute value" : Op == "fsqrt" ? "square root" : "negative";
                    return Write(Op == "fabs" ? "Absolute value" : Op == "fsqrt" ? "Square root" : "Negate float",
                        $"Put the {operation} of {B} into {A}{each}.");
                case "frintm": case "frintp":
                    string direction = Op == "frintm" ? "down" : "up";
                    return Write("Round " + direction, $"Round {B} {direction} to a whole number{each}. Keep the result in {A} as floating point.");
                case "fcvt": case "fcvtl": case "fcvtl2": case "fcvtn":
                    string precision = Op == "fcvtl2" ? "the upper half of " : Op == "fcvtl" ? "the lower half of " : "";
                    return Write("Change float precision", $"Convert {precision}{B} ({WidthOf(B)}) to {A} ({WidthOf(A)}) as floating point.");
                case "fcvtms": case "fcvtmu": case "fcvtps": case "fcvtzs": case "fcvtzu":
                    string round = Op[4] == 'm' ? "down" : Op[4] == 'p' ? "up" : "toward zero";
                    string type = Op[5] == 'u' ? "unsigned" : "signed";
                    string value = C == "" ? B : $"{B} × 2^{Value(C)}";
                    return Write("Float to integer", $"Round {value} {round}{each} and store the {type} result in {A}.");
                case "scvtf": case "ucvtf":
                    string sign = Op == "scvtf" ? "signed" : "unsigned";
                    string scale = C == "" ? "" : $" divided by 2^{Value(C)}";
                    return Write("Integer to float", $"Convert the {sign} integer in {B}{scale} to floating point in {A}{each}.");
                case "faddp":
                    return Write("Add adjacent floats", C == "" ? $"Sum the two floats in {B} into {A}." :
                        $"Add adjacent pairs in {B} and {C}. Pack their sums into {A} in that order.");
                case "addv": case "uaddlv": case "saddlv":
                    string kind = Op == "addv" ? "" : Op == "saddlv" ? "sign-extended " : "zero-extended ";
                    return Write("Sum across lanes", $"Sum all {kind}lanes of {B} into {A}.");
                case "uaddlp":
                    return Write("Pairwise widening sum", $"Add adjacent pairs of unsigned lanes in {B}. Store each sum in a double-width lane of {A}.");
                case "umaxv": case "uminv":
                    string size = Op == "umaxv" ? "largest" : "smallest";
                    return Write("Find " + size + " lane", $"Write the {size} unsigned value across all lanes of {B} to {A}.");
                case "dup":
                    return Write("Broadcast value", $"Copy {B} into every lane of {A}.");
                case "umov":
                    return Write("Read vector lane", $"Copy {B} into {A} and fill any remaining high bits with zeros.");
                case "cnt":
                    return Write("Count set bits", $"Count the 1 bits in each byte of {B}. Write the counts to the corresponding bytes of {A}.");
                case "xtn": case "xtn2":
                    return Write("Narrow integers", $"Keep the low half of each lane in {B} and pack into " +
                        (Op == "xtn2" ? $"the upper half of {A}, preserving its lower half." : $"{A}."), accumulate: Op == "xtn2");
            }

            if (Args.Length < 3) return false;
            switch (Op)
            {
                case "fadd": return Write("Add floats", $"Add {B} and {C}{each} into {A}.");
                case "fsub":
                    string left = A == B ? "the old " + B : B;
                    string right = A == C ? "the old " + C : C;
                    return Write("Subtract floats", $"Subtract {right} from {left}{each}. The result replaces {A}.");
                case "fabd": return Write("Absolute difference", $"Take the absolute value of {B} − {C}{each} into {A}.");
                case "fmul": return Write("Multiply floats", $"Multiply {B} by {C}{each} into {A}.");
                case "fnmul": return Write("Negate product", $"Multiply {B} by {C}, negate the result and write it to {A}.");
                case "fdiv": return Write("Divide floats", $"Divide {B} by {C}{each} into {A}.");
                case "fmaxnm": case "fminnm":
                    string which = Op == "fmaxnm" ? "larger" : "smaller";
                    return Write("Select " + which + " number", $"Put the {which} of {B} and {C} in {A}{each}. Prefer the numeric input over a quiet NaN.");
                case "cmeq": case "cmgt": case "cmhi": case "cmhs": case "cmlt":
                case "fcmeq": case "fcmge": case "fcmgt": case "fcmle": case "fcmlt":
                    string condition = Op.Substring(Op.Length - 2);
                    string relation = condition == "eq" ? "=" : condition == "ge" || condition == "hs" ? "≥" :
                        condition == "le" ? "≤" : condition == "lt" ? "<" : ">";
                    string mode = Op[0] == 'f' ? "floats" : condition[0] == 'h' ? "unsigned integers" :
                        condition == "eq" ? "integers" : "signed integers";
                    return Write("Compare lanes", $"Compare {mode} lane by lane. Set each lane in {A} to all ones if {B} {relation} {Value(C)}, otherwise zero.");
                case "smin": case "smax":
                    string pick = Op == "smin" ? "smaller" : "larger";
                    return Write("Pick " + pick + " integer", $"For each lane, put the {pick} signed value of {B} and {C} in {A}.");
                case "mla":
                    return Write("Multiply and accumulate", $"Add {B} × {C} to the old {A}, lane by lane.", accumulate: true);
                case "bit": case "bif":
                    string bit = Op == "bit" ? "one" : "zero";
                    return Write("Insert selected bits", $"Copy bits from {B} into {A} where {C} has a {bit}. Keep the other bits.", accumulate: true);
                case "bsl":
                    return Write("Select bits with mask", $"Use the old {A} as a mask. Write bits from {B} for ones and {C} for zeros into {A}.", accumulate: true);
                case "shl": case "sshr": case "ushr": case "usra":
                    string action = Op == "shl" ? "left with zero fill" : Op == "sshr" ? "right with sign fill" : "right with zero fill";
                    string assign = Op == "usra" ? $"Add each result to the old {A}." : $"Store the results in {A}.";
                    return Write("Shift lanes", $"Shift each lane of {B} {action} by {Value(C)} bits. {assign}", accumulate: Op == "usra");
                case "ushl":
                    return Write("Variable shift", $"Shift unsigned lanes of {B} into {A} using each signed low byte of {C}. Positive shifts go left, negative shifts go right.");
                case "sshll": case "ushll": case "ushll2":
                    string expand = Op == "sshll" ? "Sign-extend" : "Zero-extend";
                    return Write("Widen and shift", $"{expand} the {half} lanes of {B} to double width. Shift left {Value(C)} bits into {A}.");
                case "uaddl": case "uaddl2":
                    return Write("Widen and add", $"Zero-extend the {half} lanes of {B} and {C}. Add corresponding lanes into {A} at double width.");
                case "ext":
                    return D != "" && Write("Extract byte range", $"Read bytes from {B} followed by {C}, starting at byte {Value(D)}. Fill {A} in order.");
                case "zip1": case "zip2":
                    return Write("Interleave lanes", $"Interleave the {half} halves of {B} and {C} into {A}, starting with {B}.");
                case "uzp1": case "uzp2": case "trn1": case "trn2":
                    string parity = Op.EndsWith("1") ? "even" : "odd";
                    string order = Op.StartsWith("trn") ? "alternate between the two inputs" : $"take {B} first, then {C}";
                    return Write("Pick " + parity + " lanes", $"Select {parity}-numbered lanes of {B} and {C} into {A} (counting from zero). For the output, {order}.");
                default: return false;
            }
        }
    }
}
