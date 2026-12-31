using System;

namespace CodegenLens.Editor
{
    internal sealed partial class Arm64Instruction
    {
        private bool DescribeMemory()
        {
            int bytes;
            switch (Op)
            {
                case "adr": case "adrp":
                    if (Args.Length != 2) return false;
                    bool page = Op == "adrp";
                    string kind = page ? "4 KiB page address" : "address";
                    return Explain(page ? "Get page address" : "Get address",
                        $"Calculate the PC-relative {kind} {B} in {A}. This does not read memory.", B, A, "64-bit");
                case "mrs":
                    if (Args.Length != 2) return false;
                    string info = B == "tpidr_el0" ? " (thread-local storage pointer on Android)" : "";
                    return Explain("Read system register", $"Copy {B.ToUpperInvariant()}{info} into {A}.", B, A, "64-bit");
                case "dmb":
                    if (Args.Length != 1) return false;
                    return Explain("Order memory accesses", A == "ish" ?
                        "Order earlier loads and stores before later loads and stores in the inner shareable domain." :
                        $"Enforce memory ordering across this barrier using the {A} scope and access type.", "", "", A);
                case "ldrb": case "ldurb": case "ldrsb": case "ldursb": case "strb": case "sturb":
                    bytes = 1;
                    break;
                case "ldrh": case "ldurh": case "ldrsh": case "ldursh": case "strh": case "sturh":
                    bytes = 2;
                    break;
                case "ldrsw": case "ldursw": case "ldpsw":
                    bytes = 4;
                    break;
                case "ldr": case "ldur": case "ldp": case "str": case "stur": case "stp":
                    bytes = Bits(A) / 8;
                    break;
                case "ld1": case "ld1r": case "st1":
                    int end = A.IndexOf('}');
                    if (end < 1 || A.Contains(",") || (Op != "ld1r" && !A.Contains("}["))) return false;
                    var vector = A.Substring(0, end).TrimEnd();
                    bytes = Bits(vector.Substring(vector.Length - 1)) / 8;
                    break;
                default: return false;
            }

            bool pair = Op == "ldp" || Op == "stp" || Op == "ldpsw";
            bool load = Op[0] == 'l';
            bool signed = Op.StartsWith("ld", StringComparison.Ordinal) && Op.Length > 3 && Op[Op.Length - 2] == 's';
            int index = pair ? 2 : 1;
            string memory = Arg(index);
            if (bytes == 0 || memory.Length == 0 || Args.Length > index + 2) return false;
            bool pre = memory.EndsWith("]!", StringComparison.Ordinal);
            string post = Arg(index + 1);
            bool update = pre || post != "";
            string destination = pair ? A + " and " + B : A;
            string address = memory;
            string baseReg = "";
            string adjustment = "";
            if (memory[0] == '[')
            {
                if (!pre && !memory.EndsWith("]", StringComparison.Ordinal)) return false;
                string[] parts = Split(memory.TrimEnd('!', ']').Substring(1));
                if (parts.Length == 0 || parts.Length > 3 || (pre && (parts.Length != 2 || post != ""))) return false;
                baseReg = parts[0];
                address = baseReg;
                if (parts.Length >= 2)
                {
                    string offset = Modified(parts[1], parts.Length > 2 ? parts[2] : "");
                    address += offset.StartsWith("-", StringComparison.Ordinal) ? " − " + offset.Substring(1) : " + " + offset;
                }
                if (pre) adjustment = $" First set {baseReg} to {address}.";
                if (post != "")
                {
                    string offset = Value(post);
                    adjustment = offset.StartsWith("-", StringComparison.Ordinal) ?
                        $" Then subtract {offset.Substring(1)} from {baseReg}." : $" Then add {offset} to {baseReg}.";
                }
            }
            else if (update || !load || !memory.StartsWith("0x", StringComparison.Ordinal)) return false;

            string size = bytes == 1 ? "1 byte" : bytes + " bytes";
            string amount = pair ? $"two consecutive {bytes}-byte values" : size;
            string summary = (load ? "Load " : "Store ") + (pair ? "a pair" : size);
            string place = pre ? $"the updated {baseReg}" : address;
            string detail;
            if (Op == "ld1r")
            {
                summary = "Load and broadcast";
                detail = $"Read {size} at {place} and copy the value into every lane of {A}.";
            }
            else if (load)
            {
                string extension = signed ? " and sign-extend" :
                    (bytes * 8 < Bits(A) ? " and zero-extend" : "");
                if (extension.Length > 0)
                    detail = $"Read {amount} at {place}{extension} into {destination}.";
                else
                    detail = $"Load {amount} from {place} into {destination}.";
                if (A == "xzr" || A == "wzr")
                    detail = $"Read {size} at {place} and discard the value in the zero register.";
            }
            else
            {
                string from = pair ? $"{Value(A)} and {Value(B)}" : Value(A);
                string part = bytes * 8 < Bits(A) ? "the low " : "";
                detail = $"Store {part}{amount} from {from} at {place}.";
            }

            string data = pair ? A + ", " + B : A;
            string written = load ? data : memory;
            if (load && !pair && (A == "wzr" || A == "xzr")) written = "";
            if (update) written = written == "" ? baseReg : written + ", " + baseReg;
            string input = load ? memory : data;
            if (post != "") input += ", " + post;
            return Explain(summary, pre ? adjustment.TrimStart() + " " + detail : detail + adjustment,
                input, written, pair ? (bytes * 2) + " bytes" : size);
        }
    }
}
