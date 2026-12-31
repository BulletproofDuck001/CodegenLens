#if UNITY_EDITOR_WIN
using System;
using System.IO;
using NUnit.Framework;

namespace CodegenLens.Editor.Tests
{
    public sealed class WindowsBuildDiscoveryTests
    {
        private string project;
        private string bee;
        private string legacy;

        [SetUp]
        public void SetUp()
        {
            project = Path.Combine(Path.GetTempPath(), "CodegenLens-" + Guid.NewGuid().ToString("N"));
            bee = Path.Combine(project, "Library", "Bee", "artifacts", "WinPlayerBuildProgram");
            legacy = Path.Combine(project, "Library", "Il2cppBuildCache", "Windows", "x64");
            Directory.CreateDirectory(project);
        }

        [TearDown]
        public void TearDown() => Directory.Delete(project, true);

        [Test]
        public void LegacyBuildUsesWin64ManagedAssembliesAndNativeFiles()
        {
            string cpp = Directory.CreateDirectory(Path.Combine(legacy, "il2cppOutput")).FullName;
            string managed = Directory.CreateDirectory(Path.Combine(project, "Library", "PlayerDataCache", "Win64", "Data", "Managed")).FullName;
            Directory.CreateDirectory(Path.Combine(project, "Library", "Bee", "PlayerScriptAssemblies"));

            var build = CodegenTarget.Windows.LocateBuild(project);

            Assert.That(build.MissingOutputMessage(CodegenTarget.Windows.Label), Is.Null);
            Assert.That(build.Cpp, Is.EqualTo(cpp));
            Assert.That(build.Stripped, Is.EqualTo(managed));
            Assert.That(build.Player, Is.Null);
            Assert.That(build.Library, Is.EqualTo(Path.Combine(legacy, "Native", "GameAssembly.dll")));
            Assert.That(build.Symbols, Is.EqualTo(Path.Combine(legacy, "Native", "GameAssembly.pdb")));
        }

        [Test]
        public void BeeBuildKeepsItsOwnPathsWhenBothCachesExist()
        {
            Directory.CreateDirectory(Path.Combine(legacy, "il2cppOutput"));
            string output = Path.Combine(bee, "il2cppOutput");
            Directory.CreateDirectory(Path.Combine(output, "cpp"));
            Directory.CreateDirectory(Path.Combine(bee, "ManagedStripped", "x64"));

            var build = CodegenTarget.Windows.LocateBuild(project);

            Assert.That(build.Cpp, Is.EqualTo(Path.Combine(output, "cpp")));
            Assert.That(build.Stripped, Is.EqualTo(Path.Combine(bee, "ManagedStripped", "x64")));
            Assert.That(build.Library, Is.EqualTo(Path.Combine(output, "build", "GameAssembly.dll")));
            Assert.That(build.Symbols, Is.EqualTo(Path.Combine(output, "build", "GameAssembly.pdb")));
        }

        [Test]
        public void MissingBuildReportsTheExpectedFolder()
        {
            var build = CodegenTarget.Windows.LocateBuild(project);
#if UNITY_2020_3
            string expected = Path.Combine(legacy, "il2cppOutput");
#else
            string expected = Path.Combine(bee, "il2cppOutput", "cpp");
#endif
            Assert.That(build.MissingOutputMessage(CodegenTarget.Windows.Label), Does.Contain(expected));
        }
    }
}
#endif
