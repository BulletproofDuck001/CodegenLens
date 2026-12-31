using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using UnityEngine;
using static CodegenLens.Editor.LensGUI;

namespace CodegenLens.Editor
{
    internal sealed class CodeRow
    {
        public readonly int Line;
        public readonly int Indent;
        public readonly string Value;
        private readonly bool comment;
        private readonly int start;
        private List<(int offset, GUIContent text, Color color)> tokens;

        private static readonly Regex Token = new Regex(
            @"//.*|""(?:\\.|[^""\\])*""|'(?:\\.|[^'\\])*'|0[xX][\da-fA-F]+|\d[\da-fA-F]*[hH]\b|\d+(?:\.\d+)?[fFuUlL]*|[a-zA-Z_]\w*");
        private static readonly Regex Register = new Regex(
            @"^(?:[wsxvdqbh]\d+|[wx]zr|sp|" + X64Operand.RegisterPattern + ")$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly HashSet<string> Keywords = new HashSet<string>
        {
            "public", "private", "protected", "internal", "static", "const", "readonly", "override", "virtual",
            "async", "unsafe", "fixed", "bool", "void", "float", "double", "int", "uint", "long", "short",
            "int32_t", "int64_t", "uint32_t", "uint64_t", "intptr_t", "char", "string", "byte", "false",
            "true", "NULL", "var", "ref", "in", "out", "default", "new", "null", "this", "sizeof", "using"
        };

        private CodeRow(int line, int indent, string value, bool comment, int start)
        {
            Line = line;
            Indent = indent;
            Value = value;
            this.comment = comment;
            this.start = start;
        }

        public static void Wrap(List<CodeRow> rows, int line, int indent, string text, int columns)
        {
            int offset = 0;
            int commentStart = text.IndexOf("//", StringComparison.Ordinal);
            do
            {
                int inset = Math.Min(indent + (offset == 0 ? 0 : 2), columns / 2);
                int length = Math.Min(text.Length - offset, columns - inset);
                if (offset + length < text.Length)
                {
                    int space = text.LastIndexOf(' ', offset + length - 1, length);
                    if (space >= offset + length / 2)
                        length = space + 1 - offset;
                    if (length > 1 && char.IsHighSurrogate(text[offset + length - 1]))
                        length--;
                }
                rows.Add(new CodeRow(line, inset, text.Substring(offset, length), commentStart >= 0 && offset >= commentStart, offset));
                offset += length;
            } while (offset < text.Length);
        }

        public void Draw(Rect area, float columnWidth, GUIStyle style, bool native, NativeInstruction active, string line)
        {
            if (tokens == null)
                Tokenize(native);

            float left = area.x + Indent * columnWidth;
            foreach (var token in tokens)
            {
                area.x = left + token.offset * columnWidth;
                var color = active != null && Register.IsMatch(token.text.text)
                    ? InstructionInspector.OperandColor(active, line, start + token.offset) : token.color;
                style.normal.textColor = style.hover.textColor = color;
                GUI.Label(area, token.text, style);
            }
        }

        private void Tokenize(bool native)
        {
            tokens = new List<(int, GUIContent, Color)>();
            var plain = Theme(0xd0d0d0, 0x24272a);
            var muted = Theme(0x91ac99, 0x577562);
            int start = 0;
            if (!comment)
            {
                foreach (Match token in Token.Matches(Value))
                {
                    int end = token.Index + token.Length;
                    string word = token.Value;
                    Color color;
                    if (word.StartsWith("//", StringComparison.Ordinal))
                        color = muted;
                    else if (char.IsDigit(word[0]) || word[0] == '"' || word[0] == '\'')
                        color = Theme(0xeeb387, 0x964914);
                    else if (native && token.Index == 0 && Indent == 0)
                        color = Purple;
                    else if (!native && Keywords.Contains(word))
                        color = Theme(0x8cbeff, 0x1358ad);
                    else if (!native && (word == "return" || word == "if" || word == "else" || word == "goto" ||
                        word == "for" || word == "while" || word == "throw"))
                        color = Purple;
                    else if (!native && end < Value.Length && Value[end] == '(')
                        color = Theme(0xeacc8c, 0x82500e);
                    else if (native ? Register.IsMatch(word) : char.IsUpper(word[0]) && !word.StartsWith("L_") && !word.StartsWith("V_"))
                        color = Theme(0x73d6cc, 0x007074);
                    else
                        continue;

                    AddText(start, token.Index, plain);
                    tokens.Add((token.Index, new GUIContent(word), color));
                    start = end;
                }
            }
            AddText(start, Value.Length, comment ? muted : plain);
        }

        private void AddText(int start, int end, Color color)
        {
            while (start < end && Value[start] == ' ')
                start++;
            if (start < end)
                tokens.Add((start, new GUIContent(Value.Substring(start, end - start)), color));
        }
    }
}
