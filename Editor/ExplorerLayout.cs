using UnityEngine;

namespace CodegenExplorer.Editor
{
    internal static class ExplorerLayout
    {
        public const float DefaultSourceWidth = 0.44f;
        public const float DefaultCppHeight = 0.52f;
        public const int HeaderHeight = 34;
        public const int Divider = 5;

        public readonly struct Toolbar
        {
            public const int ButtonHeight = 26;
            private const int FieldHeight = 18 + ButtonHeight;
            private const int Top = 5;

            public readonly Rect Target, Assembly, File, Method, SourceMap;
            public readonly bool ShowFieldIcons;
            public float Height => Method.yMax + 7;

            public Toolbar(float width)
            {
                ShowFieldIcons = width > 850;
                float pad = width > 1120 ? 8 : 6;
                float available = width - 2 * pad;
                if (width <= 705)
                {
                    bool narrow = width <= 474;
                    float gap = narrow ? 4 : 6;
                    float size = narrow ? 36 : 38;
                    SourceMap = MapField(width - pad, size);
                    float space = SourceMap.x - pad - (narrow ? 2 : 3) * gap;
                    float first = Mathf.Floor(space * (narrow ? 1 / 2.1f : 1.06f / 3.26f));
                    float second = narrow ? space - first : Mathf.Floor(space * 1.2f / 3.26f);
                    Target = new Rect(pad, Top, first, FieldHeight);
                    Assembly = new Rect(Target.xMax + gap, Top, second, FieldHeight);
                    float y = Target.yMax + (narrow ? 4 : 5);
                    File = narrow ? new Rect(pad, y, first, FieldHeight) :
                        new Rect(Assembly.xMax + gap, Top, space - first - second, FieldHeight);
                    float x = narrow ? File.xMax + gap : pad;
                    Method = new Rect(x, y, width - pad - x, FieldHeight);
                    return;
                }

                var sizes = ColumnWidths(available, width);
                SourceMap = MapField(width - pad, sizes.map);
                Target = new Rect(pad, Top, sizes.target, FieldHeight);
                Assembly = new Rect(Target.xMax + sizes.gap, Top, sizes.assembly, FieldHeight);
                File = new Rect(Assembly.xMax + sizes.gap, Top, sizes.file, FieldHeight);
                float start = File.xMax + sizes.gap;
                Method = new Rect(start, Top, SourceMap.x - sizes.gap - start, FieldHeight);
            }

            private static Rect MapField(float right, float width)
            {
                int height = width < 44 ? ButtonHeight : FieldHeight;
                return new Rect(right - width, Top + FieldHeight - height, width, height);
            }

            private static (float target, float assembly, float file, float map, float gap)
                ColumnWidths(float available, float width)
            {
                if (width <= 850) return (126, 130, 104, 33, 4);
                if (width <= 1120) return (135, 145, 119, 106, 5);
                return (Mathf.Round(Mathf.Clamp(available * 0.125f, 138, 188)),
                    Mathf.Round(Mathf.Clamp(available * 0.15f, 146, 240)),
                    Mathf.Round(Mathf.Clamp(available * 0.13f, 125, 216)), 106, 6);
            }
        }

        public readonly struct MappingNotice
        {
            public readonly Rect Bar, Title, Message, Action;

            public MappingNotice(float top, float width, float titleWidth, float messageWidth, float actionWidth)
            {
                const float left = 34, gap = 12;
                float right = width - 10;
                float start = left + titleWidth + gap;
                bool wrap = start + messageWidth + (actionWidth > 0 ? gap + actionWidth : 0) > right;
                Bar = new Rect(0, top, width, wrap ? 46 : 30);
                Title = new Rect(left, top + (wrap ? 3 : 4), titleWidth, wrap ? 20 : 22);
                Message = wrap ? new Rect(left, Title.yMax, right - left, 20) :
                    new Rect(start, Title.y, messageWidth, Title.height);
                Action = actionWidth > 0
                    ? new Rect(wrap ? right - actionWidth : Message.xMax + gap, Title.y, actionWidth, Title.height)
                    : default;
            }
        }

        public readonly struct LocationHeader
        {
            public readonly Rect Title, Size, Status, Button;
            public readonly bool Compact, StatusIcon;

            public LocationHeader(Rect area, float title, float size, float status, float fullButton, float compactButton, bool icon)
            {
                float end = area.xMax;
                Compact = area.width < fullButton + status + 80;
                float button = Compact ? compactButton : fullButton;
                Button = new Rect(end - button, area.center.y - 13, button, 26);
                if (button > 0)
                    end -= button + 8;
                float available = Mathf.Max(0, end - area.x);
                status = Mathf.Min(status, available);
                Status = new Rect(end - status, area.y, status, area.height);
                StatusIcon = icon && available - status >= 96;
                if (status > 0)
                    end -= status + (StatusIcon ? 30 : 10);
                Title = new Rect(area.x, area.y, Mathf.Clamp(title, 0, Mathf.Max(0, end - area.x)), area.height);
                Size = size > 0 && Title.xMax + size + 12 <= end
                    ? new Rect(Title.xMax + 12, area.y, size, area.height)
                    : default;
            }
        }

        public static void Panes(Rect area, float sourceWidth, float cppHeight,
            out Rect source, out Rect cpp, out Rect native)
        {
            if (area.width <= 590)
            {
                float height = Mathf.Floor(Mathf.Max(0, area.height - 2 * Divider) / 3.15f);
                source = new Rect(area.x, area.y, area.width, Mathf.Max(0, area.height - 2 * (height + Divider)));
                cpp = new Rect(area.x, source.yMax + Divider, area.width, height);
            }
            else
            {
                float width = Mathf.Clamp(Mathf.Floor((area.width - Divider) * sourceWidth), 194, area.width - Divider - 222);
                source = new Rect(area.x, area.y, width, area.height);
                float height = Mathf.Max(0, area.height - Divider);
                float minimum = Mathf.Min(74, height / 2);
                cpp = new Rect(source.xMax + Divider, area.y, area.width - width - Divider,
                    Mathf.Clamp(Mathf.Floor(height * cppHeight), minimum, height - minimum));
            }
            native = new Rect(cpp.x, cpp.yMax + Divider, cpp.width, Mathf.Max(0, area.yMax - cpp.yMax - Divider));
        }
    }
}
