#if UNITY_EDITOR_WIN
using System;
using System.IO;
using System.Threading;
using UnityEditor;

namespace CodegenLens.Editor
{
    internal sealed class WindowsX64Target : CodegenTarget
    {
        public override BuildTarget PlayerTarget => BuildTarget.StandaloneWindows64;
        public override string Name => "Windows";
        public override string Architecture => "x86-64";
        public override string DebugFormat => "native PDB";
        public override InstructionGuide CreateGuide(SourceMethod method) => new X64Guide(method);

        public override IBinaryMethodResolver CreateMethodResolver() => new PeCppResolver();

        public override BuildLayout LocateBuild(string project)
        {
            const string dll = "GameAssembly.dll";
            const string pdb = "GameAssembly.pdb";
            var bee = BuildLayout.FromBee(project, "WinPlayerBuildProgram", "x64", dll, pdb, "data");
            if (Directory.Exists(bee.Cpp))
                return bee;

            string cache = Path.Combine(project, "Library", "Il2cppBuildCache", "Windows", "x64");
            string cpp = Path.Combine(cache, "il2cppOutput");
#if !UNITY_2020_3
            if (!Directory.Exists(cpp))
                return bee;
#endif
            string managed = Path.Combine(project, "Library", "PlayerDataCache", "Win64", "Data", "Managed");
            string native = Path.Combine(cache, "Native");
            return new BuildLayout(project, cpp, null, managed, Path.Combine(native, dll), Path.Combine(native, pdb));
        }

        public override NativeMethodReader CreateNativeReader(BuildLayout build, SourceMethod[] bodies,
            Il2CppMethodReader inlineReader = null)
        {
            var binary = new PeBinaryReader(build, inlineReader?.Resolver as PeCppResolver);
            return new NativeMethodReader(bodies, binary, new PdbDebugInfoReader(binary, inlineReader),
                new X64Disassembler(binary));
        }
    }

    internal sealed class VisualCppTools
    {
        public readonly string Dia;
        public readonly string Dumpbin;

        private VisualCppTools(string dia, string dumpbin)
        {
            Dia = dia;
            Dumpbin = dumpbin;
        }

        public static VisualCppTools Locate(CancellationToken cancellation)
        {
            string installer = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                "Microsoft Visual Studio", "Installer", "vswhere.exe");
            if (File.Exists(installer))
            {
                foreach (string root in ToolProcess.Run(installer, cancellation, "-products", "*", "-requires",
                    "Microsoft.VisualStudio.Component.VC.Tools.x86.x64", "-prerelease", "-sort", "-property", "installationPath"))
                {
                    if (!Path.IsPathRooted(root))
                        continue;
                    string version = Path.Combine(root, "VC", "Auxiliary", "Build", "Microsoft.VCToolsVersion.default.txt");
                    string dia = Path.Combine(root, "DIA SDK", "bin", "amd64", "msdia140.dll");
                    if (!File.Exists(version) || !File.Exists(dia))
                        continue;
                    string dumpbin = Path.Combine(root, "VC", "Tools", "MSVC", File.ReadAllText(version).Trim(),
                        "bin", "Hostx64", "x64", "dumpbin.exe");
                    if (File.Exists(dumpbin))
                        return new VisualCppTools(dia, dumpbin);
                }
            }

            throw new InvalidOperationException("Windows x86-64 inspection needs Visual Studio with the MSVC x64 tools and DIA SDK. Install Desktop development with C++.");
        }
    }
}
#endif
