using System.IO;
using UnityEditor;

namespace CodegenLens.Editor
{
    internal sealed class AndroidArm64Target : CodegenTarget
    {
        public override BuildTarget PlayerTarget => BuildTarget.Android;
        public override string Architecture => "ARM64";
        public override InstructionGuide CreateGuide(SourceMethod method) => new Arm64Guide(method);
        public override string DebugFormat => "DWARF";

        public override BuildLayout LocateBuild(string project)
        {
            var build = BuildLayout.FromBee(project, "Android", "arm64",
                "arm64-v8a/libil2cpp.so", "arm64-v8a/libil2cpp.dbg.so",
                Path.Combine("build", "arm64-v8a", "Data"));
            string legacy = Path.Combine(project, "Library", "Il2cppBuildCache/Android/arm64-v8a");
            string cpp = Path.Combine(legacy, "il2cppOutput");
            if (Directory.Exists(build.Cpp) || !Directory.Exists(cpp))
                return build;

            string native = Path.Combine(legacy, "Native/arm64-v8a");
            return new BuildLayout(project, cpp, null,
                Path.Combine(project, "Library", "PlayerDataCache/Android/Data/Managed"),
                Path.Combine(native, "libil2cpp.so"), Path.Combine(native, "libil2cpp.dbg.so"));
        }

        public override NativeMethodReader CreateNativeReader(BuildLayout build, SourceMethod[] bodies,
            Il2CppMethodReader inlineReader = null)
        {
            string player = BuildPipeline.IsBuildTargetSupported(BuildTargetGroup.Android, PlayerTarget)
                ? BuildPipeline.GetPlaybackEngineDirectory(PlayerTarget, BuildOptions.None)
                : null;
            var tools = new NdkTools(player);
            return new NativeMethodReader(bodies,
                new ElfBinaryReader(tools, build, "ELF64", "AArch64", Label),
                new DwarfDebugInfoReader(tools, build.Symbols, inlineReader),
                new Arm64Disassembler(tools, build.Library));
        }
    }
}
