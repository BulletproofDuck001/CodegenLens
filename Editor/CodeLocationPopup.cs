using System;
using System.Linq;
using UnityEditor;
using UnityEditor.IMGUI.Controls;
using UnityEngine;
using static CodegenExplorer.Editor.ExplorerGUI;

namespace CodegenExplorer.Editor
{
    internal readonly struct CodeLocation
    {
        public readonly NativeCopy Copy;
        public readonly string Title, Detail, Address, Tooltip;

        public CodeLocation(NativeCopy copy, string method, int parameters, int? overload)
        {
            Copy = copy;
            Address = $"0x{copy.Address:x}";
            Title = copy.Inlined ? copy.Caller ?? "Unknown caller" : method;
            string context = null;
            if (!copy.Inlined)
                context = parameters == 1 ? "1 parameter" : $"{parameters} parameters";
            else if (copy.Via != null)
                context = "Via " + copy.Via;
            else if (overload.HasValue)
                context = $"{overload}-parameter overload";
            Detail = context == null ? copy.SizeLabel : context + " · " + copy.SizeLabel;
            Tooltip = $"{Title}\n{Detail}\n{copy.Label}\n{copy.Cpp.CppFileName}";
        }

        public bool Matches(string filter) => Tooltip.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0;

        public static CodeLocation[] Create(NativeCopy[] copies, SourceMethod source, Il2CppMethodReader reader)
        {
            int paren = source.Label.IndexOf('(');
            string method = paren < 0 ? source.Label : source.Label.Substring(0, paren);
            return copies.OrderBy(copy => copy.Inlined).ThenBy(copy => copy.Depth).ThenBy(copy => copy.Address)
                .Select(copy => new CodeLocation(copy, method, reader.ParameterCount, reader.OverloadParameterCount(copy.CallerSymbol)))
                .ToArray();
        }
    }

    internal sealed class CodeLocationPopup : PopupWindowContent
    {
        private const int MaxVisible = 6;
        private const int RowHeight = 54;
        private const int GroupHeight = 28;
        private readonly CodeLocation[] locations;
        private readonly NativeCopy selected;
        private readonly Action<NativeCopy> select;
        private readonly Action<bool> setOpen;
        private readonly SearchField search;
        private readonly Vector2 size;
        private CodeLocation[] visible;
        private int firstInline;
        private int active;
        private bool keyboard;
        private bool reveal;
        private string filter = "";
        private Vector2 scroll;
        private GUIStyle addressStyle;

        public CodeLocationPopup(CodeLocation[] locations, NativeCopy selected, Action<NativeCopy> select,
            Action<bool> setOpen, float width)
        {
            this.locations = locations;
            this.selected = selected;
            this.select = select;
            this.setOpen = setOpen;
            if (locations.Length > MaxVisible)
                search = new SearchField();
            Filter("");
            size = new Vector2(width, 8 + (search == null ? 0 : 30) + GroupCount * GroupHeight +
                Mathf.Min(locations.Length, MaxVisible) * RowHeight);
        }

        private int GroupCount => firstInline > 0 && firstInline < visible.Length ? 2 : 1;
        private int RowTop(int index) => index * RowHeight + (firstInline > 0 && index >= firstInline ? 2 : 1) * GroupHeight;

        public override Vector2 GetWindowSize() => size;

        public override void OnOpen()
        {
            editorWindow.wantsMouseMove = true;
            search?.SetFocus();
            setOpen(true);
        }

        public override void OnClose() => setOpen(false);

        private void Filter(string value)
        {
            filter = value;
            visible = value.Length == 0 ? locations : locations.Where(row => row.Matches(value)).ToArray();
            firstInline = Array.FindIndex(visible, row => row.Copy.Inlined);
            if (firstInline < 0)
                firstInline = visible.Length;
            active = Math.Max(0, Array.FindIndex(visible, row => row.Copy == selected));
            scroll = Vector2.zero;
            reveal = true;
        }

        private void Choose(int index)
        {
            var copy = visible[index].Copy;
            editorWindow.Close();
            select(copy);
            GUIUtility.ExitGUI();
        }

        private void HandleInput()
        {
            var evt = Event.current;
            if (evt.type == EventType.MouseMove)
            {
                keyboard = false;
                editorWindow.Repaint();
            }
            if (evt.type != EventType.KeyDown)
                return;
            if (evt.keyCode == KeyCode.Escape)
            {
                evt.Use();
                editorWindow.Close();
                GUIUtility.ExitGUI();
            }
            if (visible.Length == 0)
                return;
            switch (evt.keyCode)
            {
                case KeyCode.DownArrow: active = (active + 1) % visible.Length; break;
                case KeyCode.UpArrow: active = (active + visible.Length - 1) % visible.Length; break;
                case KeyCode.Return:
                case KeyCode.KeypadEnter:
                    Choose(active);
                    return;
                default: return;
            }
            keyboard = reveal = true;
            evt.Use();
            editorWindow.Repaint();
        }

        public override void OnGUI(Rect rect)
        {
            HandleInput();
            EditorGUI.DrawRect(rect, Theme(0x383838, 0xefefef));
            var view = new Rect(1, 4, rect.width - 2, rect.height - 8);
            if (search != null)
            {
                string value = search.OnGUI(new Rect(9, 8, rect.width - 18, 20), filter);
                if (value != filter)
                {
                    Filter(value);
                    keyboard = true;
                }
                view.yMin += 30;
            }
            if (visible.Length == 0)
            {
                Caption(new Rect(12, view.y, view.width - 24, GroupHeight), "No matching code locations", Secondary);
                return;
            }

            float height = RowHeight * visible.Length + GroupHeight * GroupCount;
            float width = view.width - (height > view.height ? 17 : 0);
            if (reveal)
            {
                float top = RowTop(active);
                scroll.y = Mathf.Clamp(scroll.y, top + RowHeight - view.height,
                    active == 0 || active == firstInline ? top - GroupHeight : top);
                reveal = false;
            }
            int clicked = -1;
            using (var list = new GUI.ScrollViewScope(view, scroll, new Rect(0, 0, width, height)))
            {
                scroll = list.scrollPosition;
                for (int i = 0; i < visible.Length; i++)
                {
                    float top = RowTop(i);
                    if (top + RowHeight < scroll.y || top - GroupHeight > scroll.y + view.height)
                        continue;
                    if (i == 0 || i == firstInline)
                        DrawGroup(new Rect(0, top - GroupHeight, width, GroupHeight), visible[i].Copy.Inlined);
                    if (DrawRow(new Rect(0, top, width, RowHeight), i))
                        clicked = i;
                }
            }
            if (clicked >= 0)
                Choose(clicked);
        }

        private static void DrawGroup(Rect rect, bool inline)
        {
            if (rect.y > 0)
                EditorGUI.DrawRect(new Rect(0, rect.y, rect.width, 1), Theme(0x525252, 0xb3b3b3));
            DrawIcon(18, rect.center.y, inline ? Icon.Inline : Icon.Method, inline ? Green : Blue);
            rect.xMin += 34;
            Caption(rect, inline ? "Inlined into callers" : "Standalone function", Secondary, bold: true);
        }

        private bool DrawRow(Rect rect, int index)
        {
            var row = visible[index];
            bool current = row.Copy == selected;
            bool hover = keyboard ? active == index : rect.Contains(Event.current.mousePosition);
            if (current)
            {
                EditorGUI.DrawRect(rect, Theme(0x294d70, 0xc9e1fb));
                EditorGUI.DrawRect(new Rect(0, rect.y, 3, rect.height), Focus);
                DrawIcon(18, rect.center.y, Icon.Tick, Blue);
            }
            else if (hover)
                EditorGUI.DrawRect(rect, Theme(0x484b4e, 0xe1e8f0));

            addressStyle ??= new GUIStyle(EditorStyles.label)
            {
                font = EditorGUIUtility.Load("Fonts/RobotoMono/RobotoMono-Regular.ttf") as Font,
                fontSize = 12, alignment = TextAnchor.MiddleRight, padding = new RectOffset()
            };
            addressStyle.normal.textColor = addressStyle.hover.textColor = Secondary;
            var address = new GUIContent(row.Address, row.Tooltip);
            float addressWidth = Mathf.Ceil(addressStyle.CalcSize(address).x);
            float right = rect.xMax - 12;
            float textWidth = right - 34 - addressWidth - 12;
            bool longDetail = Width(row.Detail) > textWidth;
            Caption(new Rect(34, rect.y + 7, textWidth, 19), row.Title, Text, row.Tooltip, true);
            Caption(new Rect(34, rect.y + 27, longDetail ? right - 34 : textWidth, 19), row.Detail, Secondary, row.Tooltip);
            GUI.Label(new Rect(right - addressWidth, rect.y + (longDetail ? 7 : 17), addressWidth, 19), address, addressStyle);
            return GUI.Button(rect, new GUIContent("", row.Tooltip), GUIStyle.none);
        }
    }
}
