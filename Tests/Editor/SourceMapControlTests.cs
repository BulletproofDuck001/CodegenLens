using System;
using System.IO;
using System.Linq;
using NUnit.Framework;

namespace CodegenLens.Editor.Tests
{
    public sealed class SourceMapControlTests
    {
        private string project;
        private BuildLayout build;
        private SourceMapControl control;

        [SetUp]
        public void SetUp()
        {
            project = Path.Combine(Path.GetTempPath(), "CodegenLens-" + Guid.NewGuid().ToString("N"));
            build = CodegenTarget.Android.LocateBuild(project);
            control = new SourceMapControl(project);
            Directory.CreateDirectory(build.Cpp);
            File.WriteAllText(Path.Combine(build.Cpp, "Il2CppCodeRegistration.cpp"), "");
        }

        [TearDown]
        public void TearDown() => Directory.Delete(project, true);

        [Test]
        public void MissingBuildOutputDoesNotTriggerAMappingWarning()
        {
            control.Refresh(CodegenTarget.Android);
            Assert.That(control.ShouldWarn(null), Is.False);
        }

        [Test]
        public void MovedBuildUsesItsOwnMappingFile()
        {
            Directory.CreateDirectory(build.Stripped);
            var bee = Path.Combine(project, "Library", "Bee");
            File.WriteAllText(Path.Combine(bee, "Player-test.dag.json"),
                "{\"Action\":\"il2cpp --convert-to-cpp --generatedcppdir=/old/project/Library/Bee/artifacts/Android/il2cppOutput/cpp\"}");

            control.Refresh(CodegenTarget.Android);
            Assert.That(control.ShouldWarn(null), Is.True);

            var symbols = Directory.CreateDirectory(Path.Combine(build.Cpp, "Symbols"));
            File.WriteAllText(Path.Combine(symbols.FullName, "LineNumberMappings.json"), "{}");
            control.Refresh(CodegenTarget.Android);
            Assert.That(control.ShouldWarn(new SourceMethod("unmapped method", 1, "")), Is.False);
        }

        [Test]
        public void MappedMethodSuppressesWarningWhenMappingFileIsMissing()
        {
            Directory.CreateDirectory(build.Stripped);
            control.Refresh(CodegenTarget.Android);
            var method = new SourceMethod("method", 1, "return 1;");
            Assert.That(control.ShouldWarn(method), Is.True);

            method.LineMap = new[] { 1 }.ToLookup(line => line, line => 0);
            Assert.That(control.ShouldWarn(method), Is.False);
        }
    }
}
