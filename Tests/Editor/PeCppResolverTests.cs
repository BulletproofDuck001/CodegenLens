#if UNITY_EDITOR_WIN
using System;
using System.IO;
using System.Linq;
using System.Threading;
using NUnit.Framework;
using UnityEditor.Compilation;

namespace CodegenLens.Editor.Tests
{
    public sealed class PeCppResolverTests
    {
        private string project;
        private Il2CppMethodReader reader;

        [SetUp]
        public void CreateBuild()
        {
            project = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            var assembly = new Assembly("Example", "", Array.Empty<string>(), Array.Empty<string>(),
                Array.Empty<Assembly>(), Array.Empty<string>(), AssemblyFlags.None);
            var file = new SourceFile(assembly, "Assets/Worker.cs");
            var source = new SourceMethod("Worker.Run()", 1, "int Run() => 1;", "Run");
            reader = new Il2CppMethodReader(file, project, source, CodegenTarget.Windows);
            Directory.CreateDirectory(reader.Build.Cpp);
        }

        [TearDown]
        public void DeleteBuild() => Directory.Delete(project, true);

        private void WriteOrdinary(string rows)
        {
            File.WriteAllText(Path.Combine(reader.Build.Cpp, "Example_CodeGen.c"),
                "static Il2CppMethodPointer s_methodPointers[3] =\n{\n" + rows + "\n};\n");
        }

        [Test]
        public void MatchesTheSelectedSlotAndRecordsOnlyVerifiedOverloads()
        {
            WriteOrdinary("  Overload,\n  Selected,\n  Other,");
            var methods = new RegisteredMethods(new[] { (1, 0x1000UL) },
                overloads: new[] { (0, 0x2000UL, 2), (2, 0x3000UL, 3) });
            ulong? Size(string name, ulong address)
            {
                if (name == "Selected" && address == 0x1000) return 16;
                if (name == "Overload" && address == 0x2000) return 24;
                return null;
            }

            var functions = PeCppResolver.FindByName(reader, methods, Size, default);

            Assert.That(functions.Single(), Is.EqualTo((0x1000UL, 16UL, "Selected")));
            Assert.That(reader.OverloadParameterCount("Overload_inline"), Is.EqualTo(2));
            Assert.That(reader.OverloadParameterCount("Other"), Is.Null);
        }

        [TestCase(".c", false)]
        [TestCase(".cpp", true)]
        public void PreservesAllGenericNamesAtOneAddressInSlotRequestOrder(string extension, bool legacy)
        {
            File.WriteAllText(Path.Combine(reader.Build.Cpp, "Il2CppGenericMethodPointerTable" + extension),
                "extern const Il2CppMethodPointer g_Il2CppGenericMethodPointers[];\n" +
                "const Il2CppMethodPointer g_Il2CppGenericMethodPointers[4] =\n{\n" +
                " NULL,\n (Il2CppMethodPointer)&A, /* first */\n (Il2CppMethodPointer)&Unrelated,\n" +
                " (Il2CppMethodPointer)&B,\n};\n");
            var methods = new RegisteredMethods(new[] { (3, 0x1000UL), (1, 0x1000UL) }, 45, legacy);

            var functions = PeCppResolver.FindByName(reader, methods, (name, address) => 12, default);

            Assert.That(functions.Select(f => f.name), Is.EqualTo(new[] { "B", "A" }));
            Assert.That(functions.All(f => f.address == 0x1000 && f.size == 12), Is.True);
        }

        [TestCase(null)]
        [TestCase("Unused,")]
        [TestCase("Unused,\n NULL,")]
        [TestCase("Unused,\n nullptr,")]
        [TestCase("Unused,\n 0,")]
        public void RejectsUnavailableOrIncompleteTablesBeforeQueryingThePdb(string rows)
        {
            if (rows != null)
                WriteOrdinary(rows);
            var methods = new RegisteredMethods(new[] { (1, 0x1000UL) });

            var error = rows == null ? typeof(FileNotFoundException) : typeof(InvalidDataException);
            Assert.Throws(error, () => PeCppResolver.FindByName(reader, methods,
                (name, address) => throw new Exception("Unexpected PDB lookup."), default));
        }

        [Test]
        public void RejectsPartialMatchesWhenOneAddressDisagrees()
        {
            WriteOrdinary(" A,\n B,\n C,");
            var methods = new RegisteredMethods(new[] { (0, 0x1000UL), (2, 0x2000UL) });

            var error = Assert.Throws<InvalidOperationException>(() => PeCppResolver.FindByName(reader, methods,
                (name, address) => address == 0x1000 ? 32UL : (ulong?)null, default));

            StringAssert.Contains("slot 2", error.Message);
            StringAssert.Contains("0x2000", error.Message);
        }

        [Test]
        public void CancellationStopsBeforeQueryingThePdb()
        {
            WriteOrdinary(" A,\n B,\n C,");
            var methods = new RegisteredMethods(new[] { (0, 0x1000UL) });
            Assert.Throws<OperationCanceledException>(() =>
                PeCppResolver.FindByName(reader, methods, (name, address) => throw new Exception("Unexpected PDB lookup."),
                    new CancellationToken(true)));
        }
    }
}
#endif
