using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using NUnit.Framework;
using UnityEditor.Compilation;

namespace CodegenLens.Editor.Tests
{
    public sealed class ElfCppResolverTests : ElfImageFixture
    {
        private string project;
        private Il2CppMethodReader reader;

        [SetUp]
        public void CreateOutput()
        {
            project = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            var assembly = new Assembly("Example", "", Array.Empty<string>(), Array.Empty<string>(),
                Array.Empty<Assembly>(), Array.Empty<string>(), AssemblyFlags.None);
            var file = new SourceFile(assembly, "Assets/Worker.cs");
            var source = new SourceMethod("Worker.Run()", 7, "int Run() {\n    return 1;\n}", "Run");
            reader = new Il2CppMethodReader(file, project, source, new AndroidArm64Target(new Tools()));
            Directory.CreateDirectory(reader.Build.Cpp);
        }

        [TearDown]
        public void DeleteOutput()
        {
            if (Directory.Exists(project))
                Directory.Delete(project, true);
        }

        private void Write(string name, string code) => File.WriteAllText(Path.Combine(reader.Build.Cpp, name), code);

        private static string Body(string name, int definition = 42) =>
            $"// Method Definition Index: {definition}\nIL2CPP_EXTERN_C int {name} ()\n{{\n    return 1;\n}}\n";

        private static RegisteredMethods Slots(params ulong[] addresses) =>
            new RegisteredMethods(addresses.Select((address, index) => (index, address)).ToArray(), 42);

        [Test]
        public void UsesDwarfFilesFirstAndReadsEveryAliasOnlyOnce()
        {
            Write("Example.cpp", "IL2CPP_EXTERN_C void run ()\n{\n");
            Write("GenericMethods__5.cpp", "IL2CPP_EXTERN_C int run ();\n" + Body("run_extra") +
                "// Method Definition Index: 42\nIL2CPP_EXTERN_C int run ()\n{\n" +
                "    //<source_info:Assets/Worker.cs:8>\n    return 1;\n}\n" + Body("run_inline"));
            Write("Generics.cpp", Body("alias"));
            var tools = new Tools("GenericMethods__5.cpp:9", "Generics.cpp:3");
            using var image = new ElfImage(library, debug);

            var bodies = new ElfCppResolver(tools).Resolve(image, Slots(0x8000, 0x8000), reader);

            Assert.That(tools.Calls, Is.EqualTo(1));
            Assert.That(tools.Arguments, Is.EqualTo(new[] { "-is", "-e", reader.Build.Symbols, "0x8000" }));
            Assert.That(bodies.Select(b => b.Identifier), Is.EqualTo(new[] { "run", "run_inline", "alias" }));
            Assert.That(bodies[0].FirstLine, Is.EqualTo(8));
            Assert.That(bodies[0].CppFileName, Is.EqualTo("GenericMethods__5.cpp"));
            Assert.That(bodies[0].LineMap[8], Is.EqualTo(new[] { 3 }));
            Assert.That(bodies[0].Origins[3], Is.EqualTo(new[] { 8 }));
            Assert.That(bodies[2].LineMap, Is.Null);
        }

        [Test]
        public void SkipsWrongDefinitionsAndSearchesOtherUnitsWhenHintsAreIncomplete()
        {
            Write("Wrong.cpp", Body("run", 41).Replace("IL2CPP_EXTERN_C",
                "#if UNITY_TEST\nIL2CPP_DISABLE_OPTIMIZATIONS\n#endif\nIL2CPP_EXTERN_C") + Body("alias", 99));
            Write("Example__7.cpp", Body("run"));
            Write("Other.cpp", Body("run_inline"));
            var tools = new Tools("Wrong.cpp:2", "Missing.cpp:1", "??:0");
            using var image = new ElfImage(library, debug);

            var bodies = new ElfCppResolver(tools).Resolve(image, Slots(0x8000), reader);

            Assert.That(bodies.Single(b => b.Identifier == "run").CppFileName, Is.EqualTo("Example__7.cpp"));
            Assert.That(bodies.Any(b => b.Identifier == "alias"), Is.False);
            Assert.That(reader.ReadInlineBody("Other.cpp", "run_inline", default).FirstLine, Is.EqualTo(2));
        }

        [Test]
        public void SharedAddressesRequireTheSelectedDefinitionEvenWhenTheFileHintIsWrong()
        {
            Write("Hint.cpp", Body("other", 12) + Body("unknown").Replace("// Method Definition Index: 42", ""));
            Write("Example.cpp", Body("run") + Body("alias"));
            var names = new[] { "unknown", "other", "run", "alias" };
            var hints = new HashSet<string> { "Hint.cpp" };

            var bodies = reader.ReadBySymbols(names, hints, 42, default, requireDefinition: true);

            Assert.That(bodies.Select(b => b.Identifier), Is.EqualTo(new[] { "run", "alias" }));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void RequiresEveryRegisteredBodyEvenIfAnInlineCopyExists(bool shared)
        {
            Write("Example.cpp", Body("run") + Body("alias_inline") + Body("alias", 40));

            Assert.Throws<InvalidDataException>(() => reader.ReadBySymbols(
                new[] { "run", "alias" }, new HashSet<string>(), 42, default,
                requireAll: true, requireDefinition: shared));
        }

        [Test]
        public void SharedNamesMustMatchTheDefinitionWhenAvailable()
        {
            Write("Example.cpp", Body("alias") + Body("run").Replace("// Method Definition Index: 42", ""));
            var names = new[] { "run", "alias" };
            var units = new HashSet<string>();

            Assert.Throws<InvalidDataException>(() => reader.ReadBySymbols(names, units, 42, default,
                requireAll: true, requireDefinition: true));
            var legacy = reader.ReadBySymbols(names, units, null, default, requireAll: true, requireDefinition: true);
            Assert.That(legacy.Select(body => body.Identifier), Is.EqualTo(names));
        }

        [Test]
        public void KeepsAnInlineBodyInAnotherHintedUnit()
        {
            Write("Main.cpp", Body("run") + Body("alias"));
            Write("Caller.cpp", Body("run_inline"));
            using var image = new ElfImage(library, debug);
            var tools = new Tools("Main.cpp:3", "Caller.cpp:1");

            var bodies = new ElfCppResolver(tools).Resolve(image, Slots(0x8000), reader);

            Assert.That(bodies.Single(b => b.Identifier == "run_inline").CppFileName, Is.EqualTo("Caller.cpp"));
        }

        [Test]
        public void UsesOnlyGeneratedFilesInsideTheBuildWhenDebugInfoIsUnavailable()
        {
            File.WriteAllText(Path.Combine(reader.Build.Cpp, "..", "Outside.cpp"), Body("run"));
            Write("Generics__4.cpp", Body("alias"));
            using var image = new ElfImage(library, debug);
            var methods = Slots(0x8000);
            var unavailable = new Tools { Failure = new InvalidOperationException("Missing NDK") };

            foreach (var tools in new[] { null, unavailable, new Tools("../Outside.cpp:2", "??:0") })
            {
                var body = new ElfCppResolver(tools).Resolve(image, methods, reader).Single();
                Assert.That(body.Identifier, Is.EqualTo("alias"));
                Assert.That(body.CppFileName, Is.EqualTo("Generics__4.cpp"));
            }
        }

        [Test]
        public void DoesNotGuessFromSourceNamesWhenNoAddressesHaveSymbols()
        {
            Write("Example.cpp", Body("run"));
            var tools = new Tools();
            using var image = new ElfImage(library, debug);

            Assert.That(new ElfCppResolver(tools).Resolve(image, Slots(), reader), Is.Empty);
            Assert.That(new ElfCppResolver(tools).Resolve(image, Slots(0x8008), reader), Is.Empty);
            Assert.That(tools.Calls, Is.Zero);
        }

        [Test]
        public void DoesNotFallBackAfterCancellation()
        {
            Write("Example.cpp", Body("run"));
            var tools = new Tools { Failure = new OperationCanceledException() };
            using var image = new ElfImage(library, debug);

            Assert.Throws<OperationCanceledException>(() =>
                new ElfCppResolver(tools).Resolve(image, Slots(0x8000), reader));
        }

        private sealed class Tools : ILlvmTools
        {
            private readonly string[] lines;
            public int Calls;
            public string[] Arguments;
            public Exception Failure;

            public Tools(params string[] lines) => this.lines = lines;

            public IEnumerable<string> Run(string tool, CancellationToken cancellation, params string[] arguments)
            {
                Assert.That(tool, Is.EqualTo("llvm-addr2line"));
                Calls++;
                Arguments = arguments;
                if (Failure != null)
                    throw Failure;
                return lines;
            }
        }
    }
}
