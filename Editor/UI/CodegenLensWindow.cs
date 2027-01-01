using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Compilation;
using UnityEditor.IMGUI.Controls;
using UnityEngine;
using static CodegenLens.Editor.LensGUI;

namespace CodegenLens.Editor
{
    public sealed class CodegenLensWindow : EditorWindow
    {
        [SerializeField] private string selectedAssemblyName;
        [SerializeField] private string selectedFilePath;
        [SerializeField] private string selectedMethod;

        [SerializeField] private float sourceWidth = LensLayout.DefaultSourceWidth;
        [SerializeField] private float cppHeight = LensLayout.DefaultCppHeight;
        private SourceMethodView expandedPane;
        private CodegenTarget Target { get; set; }
        private readonly MethodPanes panes = new MethodPanes();
        private readonly InstructionInspector inspector = new InstructionInspector();
        private MethodInspection inspection;
        private DisplayPaths paths;
        private SourceMapControl sourceMap;
        private bool locationMenuOpen;

        private Assembly[] assemblies = Array.Empty<Assembly>();
        private Assembly selectedAssembly;
        private string[] sourceFiles = Array.Empty<string>();
        private SourceFile sourceFile;
        private SourceMethod[] methods = Array.Empty<SourceMethod>();
        private string methodError;

        [MenuItem("Window/Analysis/Codegen Lens")]
        private static void Open()
        {
            GetWindow<CodegenLensWindow>("Codegen Lens");
        }

        private void OnEnable()
        {
            minSize = new Vector2(320, 420);
            wantsMouseMove = true;
            Target = CodegenTarget.Current;
            string project = Directory.GetParent(Application.dataPath).FullName;
            paths = new DisplayPaths(project, EditorApplication.applicationContentsPath);
            panes.Cpp.FormatLine = paths.SourceMarker;
            inspection = new MethodInspection(panes, project, Repaint);
            sourceMap = new SourceMapControl(project);
            RefreshAssemblies();
            sourceMap.Refresh(Target);
        }

        private void OnFocus()
        {
            if (inspection == null)
                return;
            inspection.RefreshBuildStatus();
            sourceMap.Refresh(Target);
            Repaint();
        }

        private void Update()
        {
            if (inspection?.FindingInlines == true && (expandedPane == null || expandedPane == panes.Native))
                Repaint();
        }

        private void OnDisable()
        {
            inspection?.Cancel();
        }

        private void RefreshAssemblies()
        {
            assemblies = SourceFile.PlayerAssemblies()
                .OrderBy(assembly => assembly.name, StringComparer.OrdinalIgnoreCase)
                .ToArray();
            SelectAssembly(selectedAssemblyName);
        }

        private void SelectAssembly(string name)
        {
            selectedAssembly = assemblies.FirstOrDefault(candidate => candidate.name == name);
            bool changed = selectedAssemblyName != selectedAssembly?.name;
            selectedAssemblyName = selectedAssembly?.name;
            sourceFiles = (selectedAssembly?.sourceFiles ?? Array.Empty<string>())
                .Where(path => path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
                .OrderBy(path => Path.GetFileName(path), StringComparer.OrdinalIgnoreCase)
                .ThenBy(path => path, StringComparer.OrdinalIgnoreCase)
                .ToArray();

            SelectFile(!changed && sourceFiles.Contains(selectedFilePath) ? selectedFilePath : null);
        }

        private void SelectFile(string path)
        {
            if (path != selectedFilePath)
                selectedMethod = null;

            selectedFilePath = path;
            sourceFile = null;
            methods = Array.Empty<SourceMethod>();
            methodError = null;
            if (!string.IsNullOrEmpty(path))
            {
                try
                {
                    sourceFile = new SourceFile(selectedAssembly, path);
                    methods = new CSharpMethodReader(sourceFile).Read();
                }
                catch (Exception exception)
                {
                    methodError = paths.InMessage(exception.GetBaseException().Message, sourceFile?.PhysicalPath ?? path);
                }
            }

            SelectMethod(selectedMethod);
        }

        private void SelectMethod(string label)
        {
            var method = methods.FirstOrDefault(candidate => candidate.Label == label);
            panes.SetSource(method, keepSelection: method != null && method.Label == selectedMethod);
            selectedMethod = method?.Label;
            if (method == null)
                expandedPane = null;
            inspection.Load(sourceFile, Target);
        }

        private void SelectLine(SourceMethodView pane, int line)
        {
            panes.SelectLine(pane, line);
            Repaint();
        }

        private void OnGUI()
        {
            var evt = Event.current;
            if (evt.type == EventType.MouseMove)
                Repaint();
            if (evt.type == EventType.KeyDown && evt.keyCode == KeyCode.Escape && expandedPane != null)
            {
                expandedPane = null;
                evt.Use();
                Repaint();
            }

            float width = position.width;
            var toolbar = new LensLayout.Toolbar(width);
            float top = toolbar.Height;
            EditorGUI.DrawRect(new Rect(0, 0, width, top - 1), Panel);
            EditorGUI.DrawRect(new Rect(0, top - 1, width, 1), Border);
            DrawSelectors(toolbar);
            float warningHeight = sourceMap.Draw(toolbar.SourceMap, panes.Cpp.Method, top, width);
            top += warningHeight;
            if (EditorUserBuildSettings.activeBuildTarget != Target.PlayerTarget)
                top += DrawNotice(top, width, MessageType.Info,
                    $"Source uses the active player target. Switch Unity to {Target.Label} to include its platform-specific declarations.");

            var area = new Rect(0, top, width, Mathf.Max(0, position.height - top));
            EditorGUI.DrawRect(area, Border);
            if (string.IsNullOrEmpty(selectedMethod))
            {
                string hint = inspection.CppStatus == null ? "Choose an assembly, a C# file and a method to inspect." :
                    inspection.CppStatus + "\n\nYou can still browse C# methods using the toolbar.";
                if (warningHeight == 0 && !SourceMappingSettings.Enabled)
                    hint += "\n\nFor C# line highlighting in future builds, enable EmitSourceMapping under Source map before building the player.";
                DrawStatus(area, methodError ?? hint);
            }
            else
                DrawSourcePanes(area);
        }

        private static float DrawNotice(float top, float width, MessageType type, string message)
        {
            float height = EditorStyles.helpBox.CalcHeight(new GUIContent(message), Mathf.Max(80, width - 54)) + 6;
            EditorGUI.HelpBox(new Rect(8, top, width - 16, height), message, type);
            return height + 5;
        }

        private void DrawSelectors(LensLayout.Toolbar toolbar)
        {
#if UNITY_EDITOR_WIN
            if (Selector(toolbar.Target, "Target", Target.Label, Target == CodegenTarget.Windows ? Icon.Desktop : Icon.Phone,
                Secondary, true, out var targetButton, showIcon: toolbar.ShowFieldIcons))
            {
                var menu = new GenericMenu();
                foreach (var target in new[] { CodegenTarget.Android, CodegenTarget.Windows })
                    menu.AddItem(new GUIContent(target.Label), Target == target, () =>
                    {
                        if (target == Target)
                            return;
                        Target = target;
                        sourceMap.Refresh(Target);
                        SelectMethod(selectedMethod);
                        Repaint();
                    });
                menu.DropDown(targetButton);
            }
#else
            Selector(toolbar.Target, "Target", Target.Label, Icon.Phone, Secondary, false, out _,
                "Only Android ARM64 is available on this host.", toolbar.ShowFieldIcons);
#endif
            var label = string.IsNullOrEmpty(selectedAssemblyName) ? "Select assembly…" : selectedAssemblyName;
            if (Selector(toolbar.Assembly, "Assembly", label, Icon.Assembly, Blue, true, out var rect,
                showIcon: toolbar.ShowFieldIcons))
            {
                RefreshAssemblies();
                var menu = CreateDropdown("Player Assemblies", SelectAssembly);
                foreach (var assembly in assemblies)
                    menu.Add(assembly.name);
                menu.Show(rect);
            }

            string filePath = paths.Relative(selectedFilePath);
            var fileLabel = string.IsNullOrEmpty(filePath) ? "Select C# file…" : Path.GetFileName(filePath);
            if (selectedAssembly == null)
                fileLabel = "Select an assembly first";
            else if (sourceFiles.Length == 0)
                fileLabel = "No C# source files available";

            if (Selector(toolbar.File, "C# file", fileLabel, Icon.File, Green, sourceFiles.Length > 0, out rect,
                filePath, toolbar.ShowFieldIcons))
            {
                var menu = CreateDropdown("C# Files", SelectFile);
                foreach (var group in sourceFiles.GroupBy(path => Path.GetFileName(path), StringComparer.OrdinalIgnoreCase))
                {
                    bool showFolder = group.Count() > 1;
                    foreach (var path in group)
                    {
                        string folder = showFolder ? Path.GetDirectoryName(paths.Relative(path)) : null;
                        menu.Add(path, string.IsNullOrEmpty(folder) ? group.Key : $"{Path.GetFileName(path)}  ({folder})");
                    }
                }
                menu.Show(rect);
            }

            var methodLabel = string.IsNullOrEmpty(selectedMethod) ? "Select method…" : selectedMethod;
            if (string.IsNullOrEmpty(selectedFilePath))
                methodLabel = "Select a C# file first";
            else if (methodError != null)
                methodLabel = "Could not read methods";
            else if (methods.Length == 0)
                methodLabel = "No methods in this file";

            if (Selector(toolbar.Method, "Method", methodLabel, Icon.Method, Purple, methods.Length > 0, out rect,
                methodError ?? selectedMethod))
            {
                var menu = CreateDropdown("Methods", SelectMethod);
                foreach (var method in methods)
                    menu.Add(method.Label);
                menu.Show(rect);
            }
        }

        private void DrawSourcePanes(Rect area)
        {
            if (expandedPane != null)
            {
                DrawPane(area, expandedPane);
                return;
            }

            LensLayout.Panes(area, sourceWidth, cppHeight, out var source, out var cpp, out var native);
            if (area.width > 590)
            {
                Splitter(new Rect(source.xMax, area.y, LensLayout.Divider, area.height),
                    area, true, ref sourceWidth, LensLayout.DefaultSourceWidth);
                if (panes.Cpp.Method != null)
                    Splitter(new Rect(cpp.x, cpp.yMax, cpp.width, LensLayout.Divider),
                        area, false, ref cppHeight, LensLayout.DefaultCppHeight);
            }
            DrawPane(source, panes.Source);
            if (panes.Cpp.Method == null)
                cpp.yMax = area.yMax;
            DrawPane(cpp, panes.Cpp);
            if (panes.Cpp.Method != null)
                DrawPane(native, panes.Native);
        }

        private void Splitter(Rect grip, Rect area, bool vertical, ref float ratio, float initial)
        {
            int id = GUIUtility.GetControlID(FocusType.Keyboard, grip);
            var evt = Event.current;
            EditorGUIUtility.AddCursorRect(grip, vertical ? MouseCursor.ResizeHorizontal : MouseCursor.ResizeVertical);
            bool active = GUIUtility.hotControl == id;
            if (grip.Contains(evt.mousePosition) || active || GUIUtility.keyboardControl == id)
                EditorGUI.DrawRect(grip, LensGUI.Focus);
            else
            {
                var handle = vertical ? new Rect(0, 0, 2, 28) : new Rect(0, 0, 28, 2);
                handle.center = grip.center;
                EditorGUI.DrawRect(handle, Theme(0x909090, 0x575757));
            }

            float min = vertical ? 0.30f : 0.27f;
            float max = vertical ? 0.65f : 0.73f;
            switch (evt.GetTypeForControl(id))
            {
                case EventType.MouseDown when evt.button == 0 && grip.Contains(evt.mousePosition):
                    GUIUtility.keyboardControl = id;
                    if (evt.clickCount == 2)
                        ratio = initial;
                    else
                        GUIUtility.hotControl = id;
                    break;
                case EventType.MouseDrag when active:
                    float offset = vertical ? evt.mousePosition.x - area.x : evt.mousePosition.y - area.y;
                    float length = vertical ? area.width : area.height;
                    ratio = Mathf.Clamp((offset - LensLayout.Divider / 2f) / (length - LensLayout.Divider), min, max);
                    break;
                case EventType.MouseUp when active:
                    GUIUtility.hotControl = 0;
                    break;
                case EventType.KeyDown when GUIUtility.keyboardControl == id:
                    if (evt.keyCode == (vertical ? KeyCode.LeftArrow : KeyCode.UpArrow))
                        ratio = Mathf.Max(min, ratio - 0.02f);
                    else if (evt.keyCode == (vertical ? KeyCode.RightArrow : KeyCode.DownArrow))
                        ratio = Mathf.Min(max, ratio + 0.02f);
                    else if (evt.keyCode == KeyCode.Return || evt.keyCode == KeyCode.Space)
                        ratio = initial;
                    else
                        return;
                    break;
                default:
                    return;
            }
            evt.Use();
            Repaint();
        }

        private void DrawPane(Rect area, SourceMethodView pane)
        {
            if (area.height < LensLayout.HeaderHeight)
                return;

            bool source = pane == panes.Source;
            bool cpp = pane == panes.Cpp;
            string language = source ? "C#" : cpp ? "C++" : Target.Architecture;
            string title, tooltip;
            bool choices = false;
            if (source)
            {
                string filePath = paths.Relative(selectedFilePath);
                title = Path.GetFileName(filePath);
                tooltip = filePath + "\nClick a line in any pane to see related code. Click the same line again to clear.";
            }
            else if (cpp)
            {
                title = pane.Method?.Label;
                choices = inspection.Bodies.Length > 1;
                tooltip = pane.Method == null ? inspection.CppStatus : pane.Method.LineMap != null
                    ? "C# ↔ C++ uses IL2CPP source_info comments."
                    : "Unity can omit mappings for individual methods. Check EmitSourceMapping under Source map and rebuild this project.";
                if (pane.Method != null && inspection.CppLookupInfo != null)
                    tooltip += "\n" + inspection.CppLookupInfo;
                tooltip = title + "\n" + tooltip;
                if (choices)
                    tooltip += "\nChoose a generated body or generic specialization.";
            }
            else
            {
                choices = inspection.ShowLocationPicker;
                title = choices ? inspection.SelectedLocation?.Context ?? "Choose location…" : inspection.SelectedLocation?.Label ?? "";
                tooltip = inspection.SelectedLocation?.Label + "\n" + inspection.NativeBuildInfo +
                    $"\nC++ ↔ {Target.Architecture} uses {Target.DebugFormat} line information for this location.";
                tooltip += "\nClick an instruction to explain it and highlight related lines. Click again to clear.";
                if (choices)
                    tooltip += "\nChoose where to inspect this method in the compiled player.";
            }

            tooltip = paths.InMessage(tooltip);
            var status = panes.HeaderStatus(pane, tooltip);
            var header = new Rect(area.x, area.y, area.width, LensLayout.HeaderHeight);
            EditorGUI.DrawRect(header, Theme(0x3c3c3c, 0xcbcbcb));
            var zoom = new Rect(area.xMax - 30, area.y + 4, 26, 26);
            bool expanded = expandedPane == pane;
            if (Tool(zoom, expanded ? Icon.Restore : Icon.Expand, Secondary, expanded ? "Restore panes (Esc)" : "Maximize " + language))
            {
                expandedPane = expanded ? null : pane;
                Repaint();
            }

            float x = header.x + 10;
            if (!source && !cpp && header.width > 310)
            {
                DrawIcon(x + 7, header.center.y, Icon.Cpu, Purple);
                x += 21;
            }
            float labelWidth = Width(language, true);
            Caption(new Rect(x, header.y, labelWidth, header.height), language,
                source ? Green : cpp ? Blue : Purple, tooltip, true);
            x += labelWidth + 8;

            float end = zoom.x - 6;
            if (pane == panes.Native)
            {
                DrawLocationHeader(new Rect(x, header.y, end - x, header.height), title, tooltip, status, choices);
            }
            else
            {
                if (!string.IsNullOrEmpty(status.Label))
                {
                    float size = Mathf.Clamp(Width(status.Label), 0, Mathf.Max(0, end - x - (choices ? 28 : 0)));
                    end -= size;
                    end -= DrawHeaderStatus(new Rect(end, header.y, size, header.height), status, end - x > 75) + 6;
                }
                var caption = new Rect(x, header.y + 2, Mathf.Max(0, end - x), header.height - 4);
                if (choices)
                {
                    if (Tool(caption, Icon.Down, Secondary, tooltip, title))
                        ShowCppBodies(caption);
                }
                else
                    Caption(caption, title, Text, tooltip);
            }

            area.yMin = header.yMax;
            if (pane == panes.Native)
                inspector.Bind(panes, Target);
            if (pane.Method == null)
                DrawStatus(area, cpp || panes.Cpp.Method == null ? inspection.CppStatus : inspection.NativeStatus);
            else if (pane == panes.Native)
            {
                var dock = inspector.Reserve(ref area);
                pane.Draw(area, SelectLine, panes.IsOrigin(pane), true, inspector);
                inspector.Draw(dock, row =>
                {
                    if (panes.SelectedNativeRow != row)
                        SelectLine(pane, pane.Method.FirstLine + row);
                    pane.Reveal(row);
                    Repaint();
                });
            }
            else
                pane.Draw(area, SelectLine, panes.IsOrigin(pane), !source && !cpp);
        }

        private static int DrawHeaderStatus(Rect rect, PaneStatus status, bool showIcon)
        {
            bool warning = status.Kind == PaneStatusKind.Warning;
            var color = warning ? Amber : Blue;
            Caption(rect, status.Label, color, status.Tooltip);
            if (!showIcon || status.Kind == PaneStatusKind.Text)
                return 0;
            DrawIcon(rect.x - 12, rect.center.y, warning ? Icon.Info : Icon.Link, color);
            return 21;
        }

        private void DrawLocationHeader(Rect area, string title, string tooltip, PaneStatus status, bool choices)
        {
            if (inspection.FindingInlines)
            {
                const string loading = "Finding inlined copies…";
                float labelWidth = area.width > 380 ? Width(loading) : 0;
                var spinner = new Rect(area.xMax - labelWidth - 20, area.y, 20, area.height);
                DrawIcon(spinner.center.x, spinner.center.y, Icon.Spinner, Blue);
                GUI.Label(spinner, new GUIContent("", loading), GUIStyle.none);
                Caption(new Rect(spinner.xMax, area.y, labelWidth, area.height), loading, Blue, loading);
                area.xMax = spinner.x - 6;
            }

            string count = inspection.LocationCount.ToString();
            string label = count + (inspection.LocationCount == 1 ? " location" : " locations");
            string size = inspection.SelectedLocation?.SizeLabel ?? "";
            var layout = new LensLayout.LocationHeader(area, Width(title), Width(size), Width(status.Label),
                choices ? Width(label, true) + 50 : 0, choices ? Width(count, true) + 50 : 0,
                status.Kind != PaneStatusKind.Text);
            Caption(layout.Title, title, Text, tooltip);
            Caption(layout.Size, size, Secondary, tooltip);
            if (layout.Status.width > 0)
                DrawHeaderStatus(layout.Status, status, layout.StatusIcon);
            if (!choices)
                return;

            string hint = "Code locations\n" + label + " for " + selectedMethod +
                "\nChoose the standalone function or a caller where the compiler inlined it.";
            if (!LocationButton(layout.Button, layout.Compact ? count : label, locationMenuOpen, hint))
                return;

            var rows = inspection.LocationRows();
            float width = Mathf.Clamp(position.width - 16, 300, 366);
            var popup = new CodeLocationPopup(rows, inspection.SelectedLocation, copy =>
            {
                if (this != null)
                    inspection.SelectLocation(copy);
            }, open =>
            {
                if (this == null)
                    return;
                locationMenuOpen = open;
                Repaint();
            }, width);
            Rect anchor = layout.Button;
            anchor.xMin = Mathf.Max(0, anchor.xMax - width);
            PopupWindow.Show(anchor, popup);
        }

        private void ShowCppBodies(Rect rect)
        {
            var menu = CreateDropdown("C++ bodies", label =>
                inspection.SelectBody(inspection.Bodies.First(candidate => candidate.Label == label)));
            foreach (var candidate in inspection.Bodies)
                menu.Add(candidate.Label);
            menu.Show(rect);
        }

        private void DrawStatus(Rect area, string message)
        {
            message = paths.InMessage(message);
            EditorGUI.DrawRect(area, Background);
            var rect = new Rect(area.x + 12, area.y + 10, Mathf.Max(0, area.width - 24), Mathf.Max(0, area.height - 10));
            GUI.Label(rect, new GUIContent(message, message), EditorStyles.wordWrappedLabel);
        }

        private SearchDropdown CreateDropdown(string title, Action<string> select)
        {
            return new SearchDropdown(title, value =>
            {
                select(value);
                Repaint();
            });
        }

        private sealed class SearchDropdown : AdvancedDropdown
        {
            private readonly AdvancedDropdownItem root;
            private readonly Action<string> select;

            public SearchDropdown(string title, Action<string> select) : base(new AdvancedDropdownState())
            {
                root = new AdvancedDropdownItem(title);
                this.select = select;
                minimumSize = new Vector2(title == "Player Assemblies" ? 300 : title == "C# Files" ? 360 : 465, 360);
            }

            public void Add(string value, string label = null)
            {
                root.AddChild(new Choice(label ?? value, value));
            }

            protected override AdvancedDropdownItem BuildRoot() => root;

            protected override void ItemSelected(AdvancedDropdownItem item)
            {
                if (item is Choice choice)
                    select(choice.Value);
            }

            private sealed class Choice : AdvancedDropdownItem
            {
                public readonly string Value;

                public Choice(string label, string value) : base(label)
                {
                    Value = value;
                }
            }
        }
    }
}
