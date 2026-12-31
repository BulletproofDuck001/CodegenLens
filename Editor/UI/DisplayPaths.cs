using System;

namespace CodegenLens.Editor
{
    internal sealed class DisplayPaths
    {
        private readonly string root;
        private readonly string editorRoot;
        private readonly StringComparison comparison;

        public DisplayPaths(string project, string editorContents = null)
        {
            root = project.Replace('\\', '/').TrimEnd('/') + "/";
            if (!string.IsNullOrEmpty(editorContents))
                editorRoot = editorContents.Replace('\\', '/').TrimEnd('/') + "/";
            comparison = IsWindowsPath(root) ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        }

        private static bool IsWindowsPath(string path) =>
            (path.Length > 1 && path[1] == ':') || path.StartsWith("//", StringComparison.Ordinal);

        public string Relative(string path)
        {
            if (string.IsNullOrEmpty(path))
                return path;

            path = path.Replace('\\', '/');
            if (path.StartsWith(root, comparison))
                path = path.Substring(root.Length);
            else if (path.StartsWith("/", StringComparison.Ordinal) || IsWindowsPath(path))
            {
                int index = path.LastIndexOf("/Library/PackageCache/", StringComparison.OrdinalIgnoreCase);
                if (index < 0)
                    index = path.LastIndexOf("/Assets/", StringComparison.OrdinalIgnoreCase);
                if (index < 0)
                    index = path.LastIndexOf("/Packages/", StringComparison.OrdinalIgnoreCase);
                path = path.Substring((index < 0 ? path.LastIndexOf('/') : index) + 1);
            }

            if (path.StartsWith("../", StringComparison.Ordinal) || path.Contains("/../"))
                return path.Substring(path.LastIndexOf('/') + 1);
            return path.StartsWith("./", StringComparison.Ordinal) ? path.Substring(2) : path;
        }

        public string SourceMarker(string line)
        {
            string path = UnitySourceMap.MarkerPath(line);
            return path == null ? line : line.Replace(path, Relative(path));
        }

        public string InMessage(string message, string sourcePath = null)
        {
            if (string.IsNullOrEmpty(message))
                return message;

            string normalized = message.Replace('\\', '/');
            if (editorRoot != null)
                normalized = normalized.Replace(editorRoot, "<Unity>/");
            if (!string.IsNullOrEmpty(sourcePath))
            {
                string file = sourcePath.Replace('\\', '/');
                if (file.StartsWith("/", StringComparison.Ordinal) || IsWindowsPath(file))
                    normalized = normalized.Replace(file, Relative(file));
            }

            int start = 0;
            while ((start = normalized.IndexOf(root, start, comparison)) >= 0)
                normalized = normalized.Remove(start, root.Length);
            return normalized;
        }
    }
}
