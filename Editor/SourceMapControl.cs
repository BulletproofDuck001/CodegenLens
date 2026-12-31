using System;
using System.IO;
using UnityEditor;
using UnityEngine;
using static CodegenExplorer.Editor.ExplorerGUI;

namespace CodegenExplorer.Editor
{
    internal sealed class SourceMapControl
    {
        private readonly string project;
        private readonly EditorLookup check;
        private CodegenTarget target;
        private bool builtWithoutMapping;

        public SourceMapControl(string project, Action repaint)
        {
            this.project = project;
            check = new EditorLookup(repaint);
        }

        public void Refresh(CodegenTarget selectedTarget)
        {
            if (target != selectedTarget)
                builtWithoutMapping = false;
            target = selectedTarget;
            var build = target.LocateBuild(project);
            check.Run(token => SourceMappingSettings.BuiltWithoutMapping(build, token),
                missing => builtWithoutMapping = missing, _ => builtWithoutMapping = false);
        }

        public void Cancel() => check.Cancel();

        public float Draw(Rect field, SourceMethod cpp, float top, float width)
        {
            bool missing = builtWithoutMapping && cpp?.LineMap == null;
            DrawSelector(field, cpp, missing);
            return missing ? DrawMappingNotice(top, width) : 0;
        }

        internal static string MappingWarning(string target, bool enabled) =>
            enabled ? $"Rebuild the {target} player to apply EmitSourceMapping." :
                $"Enable EmitSourceMapping and rebuild the {target} player.";

        private string MissingMapSummary => $"This {target.Label} build was made without EmitSourceMapping.";

        private float DrawMappingNotice(float top, float width)
        {
            const string title = "C# highlighting unavailable";
            const string action = "Configure…";
            bool enabled = SourceMappingSettings.Enabled;
            string message = MappingWarning(target.Label, enabled);
            float messageWidth = Width(message);
            var notice = new ExplorerLayout.MappingNotice(top, width, Width(title, true), messageWidth,
                enabled ? 0 : Width(action));
            EditorGUI.DrawRect(notice.Bar, Theme(0x3c3730, 0xeee3ce));
            EditorGUI.DrawRect(new Rect(0, notice.Bar.yMax - 1, width, 1), Border);
            DrawIcon(18, notice.Title.center.y, Icon.Warning, Amber);
            Caption(notice.Title, title, Amber, MissingMapSummary, true);
            if (messageWidth > notice.Message.width)
                message = enabled ? "Rebuild to apply EmitSourceMapping." : "Enable EmitSourceMapping and rebuild.";
            Caption(notice.Message, message, Text, MissingMapSummary);

            if (!enabled)
            {
                Rect link = notice.Action;
                EditorGUIUtility.AddCursorRect(link, MouseCursor.Link);
                if (EditorGUI.DropdownButton(link, new GUIContent("", "Open source map settings"), FocusType.Keyboard, GUIStyle.none))
                    PopupWindow.Show(link, new MappingPopup(MissingMapSummary, Path.GetFileName(project)));
                Caption(link, action, Blue, "Open source map settings");
                if (link.Contains(Event.current.mousePosition))
                    EditorGUI.DrawRect(new Rect(link.x, link.yMax - 3, link.width, 1), Blue);
            }
            return notice.Bar.height;
        }

        private void DrawSelector(Rect rect, SourceMethod cpp, bool missingMap)
        {
            bool projectSetting = cpp == null && !missingMap;
            bool ready = projectSetting ? SourceMappingSettings.Enabled : cpp?.LineMap != null;
            string status = projectSetting ? (ready ? "Enabled" : "Disabled") : (ready ? "Available" : "Missing");
            string summary = missingMap ? MissingMapSummary : projectSetting
                ? $"EmitSourceMapping is {(ready ? "enabled" : "disabled")} for this project."
                : ready ? "This method has a Unity source map." : "This method has no Unity source map.";
            if (Selector(rect, "Source map", status, ready ? Icon.Check : Icon.Info, ready ? Green : Amber,
                true, out var map, "Source map\n" + summary + "\nConfigure EmitSourceMapping"))
                PopupWindow.Show(map, new MappingPopup(summary, Path.GetFileName(project)));
        }

        private sealed class MappingPopup : PopupWindowContent
        {
            private readonly GUIContent message;

            public MappingPopup(string summary, string project)
            {
                message = new GUIContent(summary + "\n\nThis setting affects future IL2CPP builds of " + project +
                    ". Rebuild the player to update C# line highlighting.");
            }

            public override Vector2 GetWindowSize() =>
                new Vector2(300, EditorStyles.wordWrappedLabel.CalcHeight(message, 276) + 74);

            public override void OnGUI(Rect rect)
            {
                GUI.Label(new Rect(12, 8, 276, 18), "Unity source mapping", EditorStyles.boldLabel);
                GUI.Label(new Rect(12, 32, 276, rect.height - 72), message, EditorStyles.wordWrappedLabel);
                using (new EditorGUI.DisabledScope(BuildPipeline.isBuildingPlayer))
                {
                    bool enabled = SourceMappingSettings.Enabled;
                    var label = new GUIContent("Enable EmitSourceMapping", SourceMappingSettings.Argument);
                    bool value = EditorGUI.ToggleLeft(new Rect(12, rect.height - 30, 276, 20), label, enabled);
                    if (enabled != value)
                        SourceMappingSettings.Enabled = value;
                }
            }
        }
    }
}
