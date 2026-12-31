using System.Linq;

namespace CodegenLens.Editor
{
    internal enum PaneStatusKind { Text, Mapped, Warning }

    internal readonly struct PaneStatus
    {
        public readonly string Label;
        public readonly string Tooltip;
        public readonly PaneStatusKind Kind;

        public PaneStatus(string label, string tooltip, PaneStatusKind kind = PaneStatusKind.Text)
        {
            Label = label;
            Tooltip = tooltip;
            Kind = kind;
        }
    }

    internal sealed class MethodPanes
    {
        public readonly SourceMethodView Source = new SourceMethodView();
        public readonly SourceMethodView Cpp = new SourceMethodView();
        public readonly SourceMethodView Native = new SourceMethodView();
        private (SourceMethodView pane, int line) selection;
        public bool HasSelection => selection.pane != null;
        public int SelectedNativeRow => selection.pane == Native && Native.Method != null
            ? selection.line - Native.Method.FirstLine : -1;
        public bool IsOrigin(SourceMethodView pane) => selection.pane == pane;

        public void SetSource(SourceMethod method, bool keepSelection = false)
        {
            if (!keepSelection)
                selection = default;
            Source.SetMethod(method);
            if (!HasSelection)
                Source.ClearSelection();
        }

        public void SetCpp(SourceMethod method)
        {
            if (selection.pane == Cpp || selection.pane == Native)
                KeepMatches(Source);
            Cpp.SetMethod(method);
            Cpp.HighlightOutputOf(Source);
        }

        public void SetNative(SourceMethod method)
        {
            if (selection.pane == Native)
                KeepMatches(Cpp);
            Native.SetMethod(method);
            Native.HighlightOutputOf(Cpp);
        }

        private void KeepMatches(SourceMethodView pane)
        {
            selection = pane.MatchCount == 0 ? default :
                (pane, pane.MatchCount == 1 ? pane.HighlightedLines.Single() : 0);
        }

        public void SelectLine(SourceMethodView pane, int line)
        {
            if (selection == (pane, line))
            {
                selection = default;
                Source.ClearSelection();
                Cpp.ClearSelection();
                Native.ClearSelection();
                return;
            }

            selection = (pane, line);
            pane.SelectLine(line);

            if (pane == Source)
                Cpp.HighlightOutputOf(Source);
            else if (pane == Native)
                Cpp.HighlightOriginsOf(Native);

            if (pane != Source)
                Source.HighlightOriginsOf(Cpp);
            if (pane != Native)
                Native.HighlightOutputOf(Cpp);
        }

        public PaneStatus HeaderStatus(SourceMethodView pane, string tooltip)
        {
            if (pane.Method == null)
                return new PaneStatus("", tooltip);
            if (!HasSelection)
            {
                if (pane != Cpp)
                    return new PaneStatus("", tooltip);
                return pane.Method.LineMap != null ? new PaneStatus("Unity map", tooltip) :
                    new PaneStatus("No Unity map", tooltip, PaneStatusKind.Warning);
            }
            if (selection.pane == Native && pane == Native)
                return new PaneStatus(Native.Method.LineLabel(SelectedNativeRow), tooltip);
            if (Cpp.Method != null && Cpp.Method.LineMap == null &&
                (pane == Source) != (selection.pane == Source))
                return new PaneStatus("No Unity map", tooltip, PaneStatusKind.Warning);
            if ((pane == Native || selection.pane == Native) && Native.Method?.LineMap == null)
                return new PaneStatus("No line data", tooltip, PaneStatusKind.Warning);
            if (pane.MatchCount == 0)
                return new PaneStatus("No match", NoMatchReason(pane) + "\n\n" + tooltip, PaneStatusKind.Warning);
            if (selection.pane != pane)
                return new PaneStatus($"{pane.MatchCount} mapped", tooltip, PaneStatusKind.Mapped);

            int first = pane.HighlightedLines.Min();
            int last = pane.HighlightedLines.Max();
            if (first == last)
                return new PaneStatus($"Line {first}", tooltip);
            string label = last - first + 1 == pane.MatchCount ? $"Lines {first}–{last}" : $"{pane.MatchCount} lines";
            return new PaneStatus(label, tooltip);
        }

        private string NoMatchReason(SourceMethodView pane)
        {
            if (Cpp.MatchCount == 0)
            {
                if (selection.pane == Source)
                    return "Unity's source map has no C++ lines for this C# selection.\n" +
                        "IL2CPP may have skipped it or grouped it with another statement.";
                return "This instruction has no matching line in the selected C++ method.\n" +
                    "The compiler may have omitted its location or assigned it to another function.";
            }

            if (pane == Source)
                return "Unity's source map has no C# line for this C++ code.\n" +
                    "Generated setup code, comments and braces can lack a source mapping.";
            return "No instructions in this native copy map to the selected C++ code.\n" +
                "The compiler may have removed it, combined it with other code,\n" +
                "or attributed it to another line or function.";
        }
    }
}
