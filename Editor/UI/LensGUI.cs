using UnityEditor;
using UnityEngine;

namespace CodegenLens.Editor
{
    internal static class LensGUI
    {
        public enum Icon { Phone, Desktop, Assembly, File, Method, Cpu, Check, Info, Warning, Link, Down, Up, Expand, Restore, Layers, Inline, Tick, Spinner }

        public static Color Theme(int dark, int light)
        {
            int rgb = EditorGUIUtility.isProSkin ? dark : light;
            return new Color32((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb, 255);
        }

        public static Color Background => Theme(0x212429, 0xf5f5f5);
        public static Color Panel => Theme(0x383838, 0xc8c8c8);
        public static Color Border => Theme(0x1e1e1e, 0x969696);
        public static Color Text => Theme(0xdadada, 0x161616);
        public static Color Secondary => Theme(0xc7c7c7, 0x252525);
        public static Color Blue => Theme(0xa4ccf3, 0x125ca9);
        public static Color Green => Theme(0xa3dcb8, 0x127151);
        public static Color Purple => Theme(0xd1b5ef, 0x77429f);
        public static Color Amber => Theme(0xf0ba72, 0x925100);
        public static Color Focus => Theme(0x5999da, 0x1875d2);

        private static readonly GUIStyle Label = new GUIStyle(EditorStyles.label)
        {
            padding = new RectOffset(), fontSize = 12, alignment = TextAnchor.MiddleLeft,
            wordWrap = false, clipping = TextClipping.Clip
        };

        private static readonly GUIStyle Bold = new GUIStyle(Label) { fontStyle = FontStyle.Bold };

        private static readonly GUIStyle Field = new GUIStyle(EditorStyles.popup)
        {
            fixedHeight = 0, fontSize = 12, alignment = TextAnchor.MiddleLeft,
            padding = new RectOffset(25, 17, 0, 0), clipping = TextClipping.Clip
        };

        private static readonly GUIStyle SmallField = new GUIStyle(Field) { padding = new RectOffset(6, 17, 0, 0) };
        private static readonly GUIStyle IconField = new GUIStyle(EditorStyles.miniButton) { fixedHeight = 0 };

        public static float Width(string text, bool bold = false) =>
            Mathf.Ceil((bold ? Bold : Label).CalcSize(new GUIContent(text)).x);

        private static string Fit(string text, float width, bool bold = false)
        {
            if (string.IsNullOrEmpty(text) || Width(text, bold) <= width)
                return text;

            int start = 0, end = text.Length;
            while (start + 1 < end)
            {
                int middle = (start + end) / 2;
                if (Width(text.Substring(0, middle) + "…", bold) <= width)
                    start = middle;
                else
                    end = middle;
            }
            return text.Substring(0, start) + "…";
        }

        public static void Caption(Rect rect, string text, Color color, string tooltip = null, bool bold = false)
        {
            if (rect.width <= 0)
                return;

            var style = bold ? Bold : Label;
            style.normal.textColor = style.hover.textColor = color;
            GUI.Label(rect, new GUIContent(Fit(text, rect.width, bold), tooltip), style);
        }

        public static bool LocationButton(Rect rect, string label, bool open, string tooltip)
        {
            bool hover = rect.Contains(Event.current.mousePosition);
            EditorGUI.DrawRect(rect, Focus);
            EditorGUI.DrawRect(new Rect(rect.x + 1, rect.y + 1, rect.width - 2, rect.height - 2),
                open || hover ? Theme(0x294d70, 0xc9e1fb) : Theme(0x2f4e6b, 0xdcecfe));
            DrawIcon(rect.x + 15, rect.center.y, Icon.Layers, Blue);
            DrawIcon(rect.xMax - 13, rect.center.y, open ? Icon.Up : Icon.Down, Blue);
            Caption(new Rect(rect.x + 28, rect.y, rect.width - 50, rect.height), label, Text, tooltip, true);
            return EditorGUI.DropdownButton(rect, new GUIContent("", tooltip), FocusType.Keyboard, GUIStyle.none);
        }

        public static bool Selector(Rect rect, string name, string value, Icon icon, Color color,
            bool enabled, out Rect button, string tooltip = null, bool showIcon = true)
        {
            bool iconOnly = rect.height == LensLayout.Toolbar.ButtonHeight;
            if (!iconOnly)
                Caption(new Rect(rect.x + 2, rect.y, rect.width - 2, 15), name, Secondary);
            button = rect;
            button.yMin = rect.yMax - LensLayout.Toolbar.ButtonHeight;
            var style = iconOnly ? IconField : showIcon ? Field : SmallField;
            string text = iconOnly ? "" : Fit(value, rect.width - style.padding.horizontal);
            var content = new GUIContent(text, tooltip ?? value);
            using (new EditorGUI.DisabledScope(!enabled))
            {
                bool clicked = EditorGUI.DropdownButton(button, content, FocusType.Keyboard, style);
                if (showIcon)
                    DrawIcon(iconOnly ? button.center.x : button.x + 13, button.center.y, icon, enabled ? color : Secondary);
                return clicked;
            }
        }

        public static bool Tool(Rect rect, Icon icon, Color color, string tooltip, string label = null)
        {
            if (rect.Contains(Event.current.mousePosition))
                EditorGUI.DrawRect(rect, Theme(0x474747, 0xd8d8d8));

            bool clicked = GUI.Button(rect, new GUIContent("", tooltip), GUIStyle.none);
            if (label == null)
                DrawIcon(rect.center.x, rect.center.y, icon, color);
            else
            {
                Caption(new Rect(rect.x + 2, rect.y, rect.width - 24, rect.height), label, Text, tooltip);
                DrawIcon(rect.xMax - 12, rect.center.y, icon, color);
            }
            return clicked;
        }

        private static readonly Vector3[] SpinnerArc = new Vector3[25];

        public static void DrawIcon(float x, float y, Icon icon, Color color)
        {
            if (Event.current.type != EventType.Repaint)
                return;

            void Stroke(params (int x, int y)[] points)
            {
                var vertices = new Vector3[points.Length];
                for (int i = 0; i < points.Length; i++)
                    vertices[i] = new Vector3(x + points[i].x, y + points[i].y);
                Handles.DrawAAPolyLine(2, vertices);
            }

            using (new Handles.DrawingScope(color))
            {
                switch (icon)
                {
                    case Icon.Spinner:
                        float rotation = (float)(EditorApplication.timeSinceStartup % 1.0) * 2 * Mathf.PI;
                        for (int i = 0; i < SpinnerArc.Length; i++)
                        {
                            float angle = rotation + 1.5f * Mathf.PI * i / (SpinnerArc.Length - 1);
                            SpinnerArc[i] = new Vector3(x + 6 * Mathf.Cos(angle), y + 6 * Mathf.Sin(angle));
                        }
                        Handles.DrawAAPolyLine(2, SpinnerArc);
                        break;
                    case Icon.Phone:
                        Stroke((-4,-7), (4,-7), (4,7), (-4,7), (-4,-7));
                        Stroke((-1,5), (1,5));
                        break;
                    case Icon.Desktop:
                        Stroke((-7,-5), (7,-5), (7,4), (-7,4), (-7,-5));
                        Stroke((0,4), (0,7));
                        Stroke((-3,7), (3,7));
                        break;
                    case Icon.Assembly:
                        Stroke((-6,-3), (0,-7), (6,-3), (6,4), (0,7), (-6,4), (-6,-3), (0,0), (6,-3));
                        Stroke((0,0), (0,7));
                        break;
                    case Icon.File:
                        Stroke((-5,-7), (1,-7), (5,-3), (5,7), (-5,7), (-5,-7));
                        Stroke((1,-7), (1,-3), (5,-3));
                        Stroke((-3,1), (3,1));
                        Stroke((-3,4), (3,4));
                        break;
                    case Icon.Method:
                        Stroke((-7,3), (-5,-3), (-3,3), (-1,-3));
                        Stroke((6,-5), (3,-5), (2,-4), (1,5), (0,6), (-2,6));
                        Stroke((-1,-1), (5,-1));
                        break;
                    case Icon.Cpu:
                        Stroke((-5,-5), (5,-5), (5,5), (-5,5), (-5,-5));
                        for (int i = -2; i <= 2; i += 4)
                        {
                            Stroke((i,-7), (i,-5));
                            Stroke((i,5), (i,7));
                            Stroke((-7,i), (-5,i));
                            Stroke((5,i), (7,i));
                        }
                        break;
                    case Icon.Check:
                    case Icon.Info:
                        Stroke((-6,-2), (-3,-6), (3,-6), (6,-2), (6,2), (3,6), (-3,6), (-6,2), (-6,-2));
                        if (icon == Icon.Check)
                            Stroke((-3,0), (-1,2), (3,-2));
                        else
                        {
                            Stroke((0,-3), (0,-2));
                            Stroke((0,0), (0,4));
                        }
                        break;
                    case Icon.Link:
                        Stroke((-2,-2), (-6,2), (-6,4), (-4,6), (-2,6), (2,2));
                        Stroke((2,2), (6,-2), (6,-4), (4,-6), (2,-6), (-2,-2));
                        Stroke((-2,2), (2,-2));
                        break;
                    case Icon.Warning:
                        Stroke((-7,6), (0,-7), (7,6), (-7,6));
                        Stroke((0,-2), (0,1));
                        Stroke((0,3), (0,4));
                        break;
                    case Icon.Down:
                        Stroke((-3,-1), (0,2), (3,-1));
                        break;
                    case Icon.Up:
                        Stroke((-3,1), (0,-2), (3,1));
                        break;
                    case Icon.Layers:
                        Stroke((-7,-4), (0,-7), (7,-4), (0,-1), (-7,-4));
                        Stroke((-7,0), (0,3), (7,0));
                        Stroke((-7,4), (0,7), (7,4));
                        break;
                    case Icon.Inline:
                        Stroke((-5,-6), (-5,0), (-3,2), (6,2));
                        Stroke((2,-2), (6,2), (2,6));
                        break;
                    case Icon.Tick:
                        Stroke((-5,0), (-1,4), (6,-4));
                        break;
                    case Icon.Expand:
                    case Icon.Restore:
                        int a = icon == Icon.Expand ? 5 : 2;
                        int b = 7 - a;
                        Stroke((-a,-b), (-a,-a), (-b,-a));
                        Stroke((a,-b), (a,-a), (b,-a));
                        Stroke((a,b), (a,a), (b,a));
                        Stroke((-a,b), (-a,a), (-b,a));
                        break;
                }
            }
        }
    }
}
