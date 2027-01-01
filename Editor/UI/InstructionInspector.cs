using System;
using UnityEditor;
using UnityEngine;
using static CodegenLens.Editor.LensGUI;

namespace CodegenLens.Editor
{
    internal sealed class InstructionInspector
    {
        private static Color ResultColor => Theme(0x74e0d2, 0x006b65);
        private static Color Muted => Theme(0xb2b9c3, 0x50565f);
        private bool collapsed;
        private GUIStyle sentence;
        private CodegenTarget target;
        public InstructionGuide Guide { get; private set; }

        public void Bind(MethodPanes panes, CodegenTarget current)
        {
            var method = panes?.Native.Method;
            if (Guide?.Method != method || target != current)
            {
                target = current;
                Guide = method == null ? null : current.CreateGuide(method);
            }
            Guide?.Select(panes.SelectedNativeRow);
        }

        public Rect Reserve(ref Rect area)
        {
            float height = area.height < 57 ? 0 :
                collapsed || area.height < 136 ? 27 :
                area.height < 220 ? 74 :
                area.height < 302 ? 128 : 158;
            var dock = new Rect(area.x, area.yMax - height, area.width, height);
            area.yMax = dock.y;
            return dock;
        }

        public static Color OperandColor(NativeInstruction instruction, string line, int offset)
        {
            int arg = 0, depth = 0;
            for (int i = 0; i < offset; i++)
            {
                if (line[i] == '[' || line[i] == '{') depth++;
                if (line[i] == ']' || line[i] == '}') depth--;
                if (line[i] == ',' && depth == 0) arg++;
            }
            if (arg >= instruction.Args.Length) return Secondary;
            if (instruction is Arm64Instruction && instruction.Output.StartsWith("[", StringComparison.Ordinal))
                return instruction.Args[arg].StartsWith("[", StringComparison.Ordinal) ? ResultColor : arg == 0 ? Blue : Amber;
            int destinations = instruction.Destinations;
            return arg < destinations ? ResultColor : arg == destinations ? Blue : Amber;
        }

        public void DrawSummary(int index, Rect area, float codeWidth)
        {
            bool active = index == Guide.Index;
            float offset = Mathf.Max(Mathf.Max(245, area.width * 0.55f), codeWidth + 16);
            float available = area.width - offset - 18;
            if (available >= 92)
            {
                var instruction = Guide.At(index);
                if (instruction == null) return;
                Caption(new Rect(area.x + offset, area.y, available, area.height),
                    instruction.Summary, active ? Text : Muted, bold: active);
            }
            if (active && area.width - codeWidth >= 18)
                DrawIcon(area.xMax - 7, area.center.y, Icon.Inline, Blue);
        }

        public void Draw(Rect area, Action<int> jump)
        {
            if (area.height < 1 || area.width < 100) return;
            EditorGUI.DrawRect(area, Theme(0x2c3036, 0xe6e7e9));
            EditorGUI.DrawRect(new Rect(area.x, area.y, area.width, 1), Border);
            var item = Guide.Active;
            var inner = new Rect(area.x + 9, area.y + 2, area.width - 18, area.height - 2);
            var title = new Rect(inner.x, inner.y, inner.width, 23);
            if (collapsed || area.height > 27)
            {
                var toggle = new Rect(title.xMax - 22, title.y, 22, title.height);
                if (Tool(toggle, collapsed ? Icon.Up : Icon.Down, Secondary,
                    collapsed ? "Expand instruction details" : "Collapse instruction details"))
                    collapsed = !collapsed;
                title.xMax = toggle.x - 4;
            }

            if (item == null)
            {
                const string hint = "Click an instruction to see what it does and highlight related lines.";
                DrawIcon(title.x + 7, title.center.y, Icon.Info, Blue);
                title.xMin += 21;
                Caption(title, "Instruction help", Text, hint, true);
                if (area.height > 27) DrawSentence(new Rect(inner.x, title.yMax, inner.width, 44), hint);
                else if (title.width > 150)
                {
                    title.xMin += 106;
                    Caption(title, hint, Secondary, hint);
                }
                return;
            }

            string address = Guide.Method.LineLabel(Guide.Index);
            string full = address + "  " + Guide.Method.Lines[Guide.Index] + "\n" + Guide.Detail;
            float nameWidth = Width(item.Op, true);
            Caption(new Rect(title.x, title.y, Mathf.Min(title.width, nameWidth + 3), title.height), item.Op, Purple, full, true);
            title.xMin += nameWidth + 10;
            string label = area.height <= 27 ? Guide.Detail : item.Summary;
            Caption(title, label, Text, full, true);
            title.xMin += Width(label, true) + 12;
            if (title.width > 48)
                Caption(title, item.Format + (title.width > 178 ? "   ·   " + address : ""), Muted, full);
            if (area.height <= 27) return;

            DrawSentence(new Rect(inner.x, title.yMax, inner.width, 44), Guide.Detail);
            if (area.height < 128) return;
            var flow = new Rect(inner.x, title.yMax + 45, inner.width, 51);
            EditorGUI.DrawRect(flow, Background);
            DrawOperands(flow, item);
            if (area.height >= 158)
                DrawLinks(new Rect(inner.x, flow.yMax + 5, inner.width, 22), jump);
        }

        private void DrawSentence(Rect rect, string text)
        {
            if (sentence == null)
                sentence = new GUIStyle(EditorStyles.wordWrappedLabel)
                {
                    fontSize = 12, clipping = TextClipping.Clip, padding = new RectOffset(), alignment = TextAnchor.MiddleLeft
                };
            sentence.normal.textColor = sentence.hover.textColor = Text;
            var content = new GUIContent(text, text);
            if (sentence.CalcHeight(content, rect.width) > rect.height)
                Caption(rect, text, Text, text);
            else
                GUI.Label(rect, content, sentence);
        }

        private static void DrawOperands(Rect area, NativeInstruction item)
        {
            if (item.Inputs.Length == 0 && item.Output.Length == 0)
            {
                area.xMin += 8;
                Caption(area, item.Supported ? "No register value changes" : "Operand details unavailable", Muted);
                return;
            }
            float width = (area.width - 42) / 2;
            var input = new Rect(area.x + 9, area.y + 4, width, 18);
            var output = new Rect(area.center.x + 13, input.y, width, 18);
            Caption(input, "Inputs", Muted);
            Caption(output, "Writes", Muted);
            input.y += 21;
            output.y += 21;
            DrawIcon(area.center.x, area.center.y, Icon.Inline, Secondary);
            Caption(input, item.Inputs.Length == 0 ? "None" : item.Inputs, Blue, item.Inputs, true);
            Caption(output, item.Output.Length == 0 ? "Discarded" : item.Output, ResultColor, item.Output, true);
        }

        private void DrawLinks(Rect rect, Action<int> jump)
        {
            if (Guide.From >= 0)
            {
                Caption(rect, Guide.Active.ReadsFlags ? "Flags from" : "Value from", Muted);
                rect.xMin += 66;
                if (Link(ref rect, Guide.From, jump)) return;
                rect.xMin += 7;
            }
            if (Guide.Uses.Count == 0 || rect.width < 100) return;
            Caption(rect, "Used by", Muted);
            rect.xMin += 51;
            foreach (int index in Guide.Uses)
                if (Link(ref rect, index, jump)) return;
        }

        private bool Link(ref Rect rect, int index, Action<int> jump)
        {
            string op = Guide.At(index).Op;
            float width = Width(op) + 22;
            if (rect.width < width) return false;
            string tooltip = Guide.Method.LineLabel(index) + "  " + Guide.Method.Lines[index];
            var style = EditorStyles.miniButton;
            float height = style.fixedHeight > 0 ? style.fixedHeight : EditorGUIUtility.singleLineHeight;
            var button = new Rect(rect.x, rect.center.y - height * 0.5f, width, height);
            bool clicked = GUI.Button(button, new GUIContent(op, tooltip), style);
            rect.xMin += width + 5;
            if (clicked) jump(index);
            return clicked;
        }
    }
}
