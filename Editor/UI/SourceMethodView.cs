using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;
using static CodegenLens.Editor.LensGUI;

namespace CodegenLens.Editor
{
    internal sealed class SourceMethodView
    {
        private const int Padding = 8;
        private const int TabSize = 4;
        private (string number, int indent, string text)[] lines = Array.Empty<(string, int, string)>();
        private Vector2 scroll;
        private GUIStyle codeStyle;
        private GUIStyle numberStyle;
        private float columnWidth;
        private int columns;
        private readonly List<CodeRow> rows = new List<CodeRow>();
        private int[] rowStarts = Array.Empty<int>();
        private float gutterWidth;
        private readonly HashSet<int> highlights = new HashSet<int>();
        private bool revealHighlights;
        private int revealRow = -1;
        private float previousHeight;
        private bool dark;

        public SourceMethod Method { get; private set; }
        public Func<string, string> FormatLine { private get; set; }
        public int MatchCount => highlights.Count;
        public IEnumerable<int> HighlightedLines => highlights.Select(row => Method.FirstLine + row);

        public void ClearSelection()
        {
            revealHighlights = false;
            highlights.Clear();
        }

        public void SelectLine(int line)
        {
            ClearSelection();
            AddStatement(line);
        }

        private void AddStatement(int line)
        {
            if (Method == null || !Method.ContainsLine(line))
                return;

            var (first, last) = Method.StatementAt(line);
            for (int number = first; number <= last; number++)
                highlights.Add(number - Method.FirstLine);
        }

        public void HighlightOutputOf(SourceMethodView input)
        {
            highlights.Clear();
            var map = Method?.LineMap;
            if (map != null)
                foreach (int line in input.HighlightedLines)
                    highlights.UnionWith(map[line]);
            revealHighlights = highlights.Count > 0;
        }

        public void HighlightOriginsOf(SourceMethodView output)
        {
            highlights.Clear();
            var origins = output.Method?.Origins;
            if (origins != null)
                foreach (int row in output.highlights)
                    foreach (int line in origins[row])
                        AddStatement(line);
            revealHighlights = highlights.Count > 0;
        }

        public void SetMethod(SourceMethod method)
        {
            var previous = Method;
            Method = method;
            if (previous == method || (previous != null && method != null &&
                previous.Label == method.Label && previous.FirstLine == method.FirstLine && previous.Code == method.Code))
                return;

            ClearSelection();
            scroll = Vector2.zero;
            revealRow = -1;
            columns = 0;
            rows.Clear();
            rowStarts = Array.Empty<int>();
            if (method == null)
            {
                lines = Array.Empty<(string, int, string)>();
                return;
            }

            var source = method.Lines;
            lines = new (string, int, string)[source.Count];
            for (int i = 0; i < source.Count; i++)
            {
                string line = ExpandTabs(FormatLine?.Invoke(source[i]) ?? source[i]);
                string text = line.TrimStart(' ');
                lines[i] = (method.LineLabel(i), line.Length - text.Length, text);
            }
        }

        private static string ExpandTabs(string line)
        {
            if (!line.Contains('\t'))
                return line;

            var result = new StringBuilder();
            foreach (char c in line)
            {
                if (c == '\t')
                    result.Append(' ', TabSize - result.Length % TabSize);
                else
                    result.Append(c);
            }
            return result.ToString();
        }

        private void PrepareLayout(float width, float height, float lineHeight)
        {
            int count = Mathf.Max(8, Mathf.FloorToInt((width - gutterWidth - 2 * Padding) / columnWidth));
            if (previousHeight != height || count != columns)
                revealHighlights = highlights.Count > 0;
            previousHeight = height;
            if (columns == count)
                return;

            int top = rows.Count == 0 ? 0 : rows[Mathf.Clamp(Mathf.FloorToInt(scroll.y / lineHeight), 0, rows.Count - 1)].Line;
            columns = count;
            rows.Clear();
            rowStarts = new int[lines.Length + 1];
            for (int i = 0; i < lines.Length; i++)
            {
                rowStarts[i] = rows.Count;
                CodeRow.Wrap(rows, i, lines[i].indent, lines[i].text, count);
            }
            rowStarts[lines.Length] = rows.Count;
            scroll.y = rowStarts[top] * lineHeight;
        }

        private void PrepareStyle()
        {
            if (codeStyle != null && dark == EditorGUIUtility.isProSkin)
                return;

            dark = EditorGUIUtility.isProSkin;
            codeStyle = new GUIStyle(EditorStyles.label)
            {
                font = EditorGUIUtility.Load("Fonts/RobotoMono/RobotoMono-Regular.ttf") as Font,
                fontSize = 13,
                alignment = TextAnchor.MiddleLeft,
                padding = new RectOffset(),
                wordWrap = false,
                richText = false,
                clipping = TextClipping.Clip
            };
            numberStyle = new GUIStyle(codeStyle) { alignment = TextAnchor.MiddleRight };
            columnWidth = codeStyle.CalcSize(new GUIContent("0000000000")).x / 10;
            columns = 0;
        }

        public void Reveal(int row) => revealRow = row;

        public void Draw(Rect area, Action<SourceMethodView, int> selectLine, bool origin, bool native,
            InstructionInspector inspector = null)
        {
            if (lines.Length == 0 || area.width <= 0 || area.height <= 0)
                return;

            PrepareStyle();
            if (columns == 0)
                gutterWidth = Mathf.Max(40, lines.Max(line => line.number.Length) * columnWidth + 2 * Padding);
            float lineHeight = Mathf.Max(EditorGUIUtility.singleLineHeight, codeStyle.lineHeight + 4);
            float viewport = Mathf.Max(1, area.width - GUI.skin.verticalScrollbar.fixedWidth - GUI.skin.verticalScrollbar.margin.left);
            PrepareLayout(viewport, area.height, lineHeight);
            var content = new Rect(0, 0, viewport, rows.Count * lineHeight + 2 * Padding);
            if ((revealRow >= 0 || revealHighlights) && Event.current.type == EventType.Repaint)
            {
                float top = Padding + rowStarts[revealRow >= 0 ? revealRow : highlights.Min()] * lineHeight;
                float bottom = Padding + rowStarts[(revealRow >= 0 ? revealRow : highlights.Max()) + 1] * lineHeight;
                if (top < scroll.y || bottom > scroll.y + area.height)
                {
                    float margin = Mathf.Clamp((area.height - (bottom - top)) / 2, 0, area.height * 0.3f);
                    scroll.y = Mathf.Clamp(top - margin, 0, Mathf.Max(0, content.height - area.height));
                }
                revealHighlights = false;
                revealRow = -1;
            }

            EditorGUI.DrawRect(area, Background);
            EditorGUI.DrawRect(new Rect(area.x, area.y, gutterWidth, area.height), Theme(0x282b30, 0xeaeaea));
            var mouse = Event.current.mousePosition;
            bool inside = area.Contains(mouse) && (content.height <= area.height || mouse.x < area.x + viewport);
            scroll = GUI.BeginScrollView(area, scroll, content);
            var evt = Event.current;
            int hovered = inside ? Mathf.FloorToInt((mouse.y - area.y + scroll.y - Padding) / lineHeight) : -1;
            if (evt.type == EventType.MouseDown && evt.button == 0 && GUIUtility.hotControl == 0 &&
                hovered >= 0 && hovered < rows.Count)
            {
                int line = rows[hovered].Line;
                if (lines[line].number != "…")
                {
                    if (inspector != null) GUI.FocusControl(null);
                    selectLine(this, Method.FirstLine + line);
                    evt.Use();
                }
            }
            if (evt.type == EventType.Repaint)
                DrawRows(area, lineHeight, origin, native, hovered, inspector, viewport);
            GUI.EndScrollView();
        }

        private void DrawRows(Rect area, float lineHeight, bool origin, bool native, int hovered,
            InstructionInspector inspector, float viewport)
        {
            int first = Mathf.Max(0, Mathf.FloorToInt((scroll.y - Padding) / lineHeight));
            int end = Mathf.Min(rows.Count, Mathf.CeilToInt((scroll.y + area.height) / lineHeight));
            Color highlight = origin ? Theme(0x264b70, 0xc3d9f1) : Theme(0x263d54, 0xd4e4f5);
            for (int i = first; i < end; i++)
            {
                var row = rows[i];
                float y = Padding + i * lineHeight;
                bool selected = highlights.Contains(row.Line);
                bool active = inspector != null && inspector.Guide.Index == row.Line;
                if (active)
                {
                    EditorGUI.DrawRect(new Rect(0, y, viewport, lineHeight), Theme(0x2c4d70, 0xbddbfc));
                    EditorGUI.DrawRect(new Rect(0, y, 3, lineHeight), Focus);
                }
                else if (selected)
                {
                    EditorGUI.DrawRect(new Rect(0, y, area.width, lineHeight), highlight);
                    EditorGUI.DrawRect(new Rect(0, y, origin ? 3 : 2, lineHeight), Focus);
                }
                else if (hovered >= 0 && hovered < rows.Count && rows[hovered].Line == row.Line)
                    EditorGUI.DrawRect(new Rect(0, y, area.width, lineHeight), Theme(0x292f37, 0xe4ebf2));

                if (i == rowStarts[row.Line])
                {
                    numberStyle.normal.textColor = numberStyle.hover.textColor = selected ? Blue : Theme(0x91a4bc, 0x54677c);
                    GUI.Label(new Rect(0, y, gutterWidth - Padding, lineHeight), lines[row.Line].number, numberStyle);
                }
                var rowArea = new Rect(gutterWidth + Padding, y, area.width, lineHeight);
                row.Draw(rowArea, columnWidth, codeStyle, native, active ? inspector.Guide.Active : null, lines[row.Line].text);
                if (inspector != null && i == rowStarts[row.Line] && rowStarts[row.Line + 1] == i + 1)
                {
                    rowArea.width = viewport - gutterWidth - 2 * Padding;
                    inspector.DrawSummary(row.Line, rowArea, columnWidth * row.Value.Length);
                }
            }
        }
    }
}
