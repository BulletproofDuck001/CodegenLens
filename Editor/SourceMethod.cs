using System;
using System.Collections.Generic;
using System.Linq;

namespace CodegenExplorer.Editor
{
    internal sealed class SourceMethod
    {
        public readonly string Label;
        public readonly int FirstLine;
        public readonly string Code;
        public readonly string Identifier;
        public readonly int FirstColumn;
        public readonly string CppFileName;

        private ILookup<int, int> lineMap;
        public ILookup<int, int> LineMap
        {
            get => lineMap;
            set
            {
                lineMap = value;
                Origins = value?.SelectMany(group => group, (group, row) => (row, line: group.Key))
                    .ToLookup(link => link.row, link => link.line);
            }
        }
        public ILookup<int, int> Origins { get; private set; }

        private readonly Lazy<string[]> lines;
        private readonly IReadOnlyList<string> addresses;
        private readonly IReadOnlyDictionary<int, (int first, int last)> statements;
        public IReadOnlyList<string> Lines => lines.Value;

        public SourceMethod(string label, int firstLine, string code, string identifier = null, int firstColumn = 1,
            IReadOnlyList<string> addresses = null, IReadOnlyDictionary<int, (int first, int last)> statements = null,
            string cppFileName = null)
        {
            Label = label;
            FirstLine = firstLine;
            Code = code;
            Identifier = identifier;
            CppFileName = cppFileName;
            FirstColumn = firstColumn;
            this.addresses = addresses;
            this.statements = statements;
            lines = new Lazy<string[]>(() => code.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'));
        }

        public string LineLabel(int index) => addresses?[index] ?? (FirstLine + index).ToString();

        public bool ContainsLine(int line) => line >= FirstLine && line - FirstLine < Lines.Count;

        public (int first, int last) StatementAt(int line)
        {
            if (statements != null && statements.TryGetValue(line, out var range) &&
                ContainsLine(range.first) && ContainsLine(range.last))
                return range;
            return (line, line);
        }

        public bool Contains(int line, int column)
        {
            if (!ContainsLine(line))
                return false;

            int index = line - FirstLine;
            int first = index == 0 ? FirstColumn : 1;
            return column >= first && (index < Lines.Count - 1 || column < first + Lines[index].Length);
        }

        public SourceMethod WithLocationLabel()
        {
            int column = FirstColumn + Code.TakeWhile(char.IsWhiteSpace).Count();
            string label = $"{Label} (line {FirstLine}, column {column})";
            return new SourceMethod(label, FirstLine, Code, Identifier, FirstColumn, addresses, statements, CppFileName)
            {
                LineMap = LineMap
            };
        }
    }
}
