using System;
using System.IO;
using UnityEditor.Compilation;
using UnityEditor.PackageManager;

namespace CodegenExplorer.Editor
{
    internal sealed class SourceFile
    {
        public readonly string AssemblyName;
        public readonly string[] Defines;
        public readonly string PhysicalPath;
        public readonly string RelativePath;

        public static Assembly[] PlayerAssemblies() =>
            CompilationPipeline.GetAssemblies(AssembliesType.Player);

        public bool Matches(string document)
        {
            string path = document.Replace('\\', '/');
            return path.Equals(RelativePath, StringComparison.OrdinalIgnoreCase) ||
                path.EndsWith("/" + RelativePath, StringComparison.OrdinalIgnoreCase);
        }

        public SourceFile(Assembly assembly, string path)
        {
            AssemblyName = assembly.name;
            Defines = assembly.defines;
            RelativePath = path.Replace('\\', '/');
            if (Path.IsPathRooted(path))
            {
                var root = new Uri(Directory.GetCurrentDirectory() + Path.DirectorySeparatorChar);
                RelativePath = Uri.UnescapeDataString(root.MakeRelativeUri(new Uri(path)).ToString());
            }

            PhysicalPath = path;
            if (!File.Exists(path) && RelativePath.StartsWith("Packages/", StringComparison.Ordinal))
            {
                var package = PackageInfo.FindForAssetPath(RelativePath);
                if (package != null && RelativePath.StartsWith(package.assetPath + "/", StringComparison.Ordinal))
                    PhysicalPath = Path.Combine(package.resolvedPath, RelativePath.Substring(package.assetPath.Length + 1));
            }
        }
    }
}
