using System;
using System.Collections.Generic;

namespace CodegenLens.Editor
{
    internal abstract class InstructionGuide
    {
        private readonly Func<string, NativeInstruction> parse;
        private readonly NativeInstruction[] instructions;
        private readonly HashSet<string> targets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        public readonly SourceMethod Method;
        public readonly List<int> Uses = new List<int>();
        public int Index { get; private set; } = -1;
        public int From { get; private set; } = -1;
        public NativeInstruction Active => At(Index);
        public string Detail { get; protected set; }

        protected InstructionGuide(SourceMethod method, Func<string, NativeInstruction> parse, Func<string, bool> isBranch)
        {
            this.parse = parse;
            Method = method;
            instructions = new NativeInstruction[method.Lines.Count];
            for (int i = 0; i < instructions.Length; i++)
            {
                string line = method.Lines[i];
                if (line.Length == 0 || !isBranch(line)) continue;
                var instruction = At(i);
                if (!string.IsNullOrEmpty(instruction?.Target))
                    targets.Add(instruction.Target);
            }
        }

        public NativeInstruction At(int index)
        {
            if (index < 0 || index >= instructions.Length || Method.Lines[index].Length == 0) return null;
            return instructions[index] ?? (instructions[index] = parse(Method.Lines[index]));
        }

        public void Select(int index)
        {
            if (index == Index) return;
            var instruction = At(index);
            Index = instruction == null ? -1 : index;
            Detail = instruction?.Detail;
            Uses.Clear();
            From = -1;
            if (instruction?.Supported != true) return;

            FindUses();
            From = FindSource();
        }

        protected abstract int FindSource();
        protected abstract HashSet<string> Written(NativeInstruction instruction, bool includeClobbers = true);
        protected abstract bool Reads(NativeInstruction instruction, HashSet<string> names);

        private bool Connected(int row)
        {
            if (row <= 0 || row >= instructions.Length || targets.Contains(Method.LineLabel(row))) return false;
            var last = At(row - 1);
            return last != null && last.Supported && !last.Transfer && At(row)?.Supported == true;
        }

        protected int PreviousWriter(int row, string key)
        {
            for (int i = row; i > row - 32 && Connected(i); i--)
                if (Written(At(i - 1)).Contains(key)) return i - 1;
            return -1;
        }

        private void FindUses()
        {
            if (Active.Transfer) return;
            var pending = Written(Active, false);
            for (int i = Index + 1; pending.Count > 0 && Uses.Count < 3 && i <= Index + 32 && Connected(i); i++)
            {
                var next = At(i);
                if (Reads(next, pending)) Uses.Add(i);
                pending.ExceptWith(Written(next));
            }
        }
    }
}
