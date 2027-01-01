using System.IO;
using UnityEditor;

namespace CodegenLens.Editor
{
    internal abstract class CodegenTarget
    {
        public static readonly CodegenTarget Android = new AndroidArm64Target();
#if UNITY_EDITOR_WIN
        public static readonly CodegenTarget Windows = new WindowsX64Target();
        public static CodegenTarget Current =>
            EditorUserBuildSettings.activeBuildTarget == BuildTarget.StandaloneWindows64 ? Windows : Android;
#else
        public static CodegenTarget Current => Android;
#endif
        public virtual string Name => PlayerTarget.ToString();
        public string Label => $"{Name} {Architecture}";

        public abstract BuildTarget PlayerTarget { get; }
        public abstract string Architecture { get; }
        public abstract string DebugFormat { get; }
        public abstract InstructionGuide CreateGuide(SourceMethod method);
        public abstract BuildLayout LocateBuild(string project);
        public virtual IBinaryMethodResolver CreateMethodResolver() => null;

        public abstract NativeMethodReader CreateNativeReader(BuildLayout build, SourceMethod[] bodies,
            Il2CppMethodReader inlineReader = null);
    }

    internal sealed class BuildLayout
    {
        public readonly string Root;
        public readonly string Cpp;
        public readonly string Player;
        public readonly string Stripped;
        public readonly string Library;
        public readonly string Symbols;
        public readonly string Metadata;
        public readonly bool RequiresLinkedSlot;

        public BuildLayout(string root, string cpp, string player, string stripped, string library, string symbols,
            string metadata = null, bool requiresLinkedSlot = false)
        {
            Root = root;
            Cpp = cpp;
            Player = player;
            Stripped = stripped;
            Library = library;
            Symbols = symbols;
            Metadata = metadata;
            RequiresLinkedSlot = requiresLinkedSlot;
        }

        public static BuildLayout FromLegacyCache(string project, string cpp, string managed, string native,
            string library, string symbols)
        {
            string relative = Path.Combine("Data", "Metadata", "global-metadata.dat");
            string metadata = Path.Combine(cpp, relative);
            if (!File.Exists(metadata))
                metadata = Path.Combine(native, relative);
            return new BuildLayout(project, cpp, null, managed, Path.Combine(native, library),
                Path.Combine(native, symbols), metadata, requiresLinkedSlot: true);
        }

        public static BuildLayout FromBee(string project, string platform, string architecture,
            string library, string symbols, string dataFolder)
        {
            string bee = Path.Combine(project, "Library", "Bee");
            string artifacts = Path.Combine(bee, "artifacts", platform);
            string output = Path.Combine(artifacts, "il2cppOutput");
            string native = Path.Combine(output, "build");
            string player = Path.Combine(bee, "PlayerScriptAssemblies");
            string stripped = Path.Combine(artifacts, "ManagedStripped");
            string specific = Path.Combine(stripped, architecture);
            return new BuildLayout(project, Path.Combine(output, "cpp"),
                Directory.Exists(player) ? player : null, Directory.Exists(specific) ? specific : stripped,
                Path.Combine(native, library), Path.Combine(native, symbols),
                Path.Combine(output, dataFolder, "Metadata", "global-metadata.dat"));
        }

        public bool MissingSourceMapFile =>
            Directory.Exists(Stripped) &&
            File.Exists(Path.Combine(Cpp, "Il2CppCodeRegistration.cpp")) &&
            !File.Exists(Path.Combine(Cpp, "Symbols", "LineNumberMappings.json"));

        public void RequireNativeFiles(string target)
        {
            if (!File.Exists(Library))
                throw new FileNotFoundException($"No {target} library found. Rebuild this project for {target} with IL2CPP.\n\nMissing file\n{Library}");
            if (!File.Exists(Symbols))
                throw new FileNotFoundException($"Missing {Path.GetFileName(Symbols)}. Rebuild the {target} player and keep its debug symbols with {Path.GetFileName(Library)}.\n\nMissing file\n{Symbols}");
        }

        public string MissingOutputMessage(string target)
        {
            if (!Directory.Exists(Cpp))
                return $"No {target} IL2CPP output found in this project's Library. " +
                    $"Build the player for this target, then select a method.\n\nExpected folder\n{Cpp}";
            if (!Directory.Exists(Stripped))
                return $"The {target} IL2CPP build is missing its managed assemblies. " +
                    $"Rebuild the player, then select a method.\n\nExpected folder\n{Stripped}";
            return null;
        }
    }
}
