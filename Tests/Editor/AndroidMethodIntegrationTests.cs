using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using Mono.Cecil;
using Mono.Cecil.Cil;
using NUnit.Framework;
using UnityEditor.Compilation;

namespace CodegenLens.Editor.Tests
{
    public sealed class AndroidMethodIntegrationTests : ElfImageFixture
    {
        private string project;
        private AndroidArm64Target target;
        private Il2CppMethodReader reader;
        private BuildLayout build;
        private Tools tools;

        [SetUp]
        public void CreateBuild()
        {
            project = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(project);
            tools = new Tools();
            target = new AndroidArm64Target(tools);
            build = target.LocateBuild(project);
            Directory.CreateDirectory(build.Cpp);
            Directory.CreateDirectory(build.Stripped);
            Directory.CreateDirectory(Path.GetDirectoryName(build.Library));
            File.Copy(library, build.Library);
            File.Copy(debug, build.Symbols);

            var assembly = new Assembly("Example", "", Array.Empty<string>(), Array.Empty<string>(),
                Array.Empty<Assembly>(), Array.Empty<string>(), AssemblyFlags.None);
            var path = Path.Combine(project, "Worker.cs");
            var source = new SourceMethod("Worker.Run()", 1, "void Run() { }", "Run");
            File.WriteAllText(path, source.Code);
            var file = new SourceFile(assembly, path);
            reader = new Il2CppMethodReader(file, project, source, target);

            using var module = ModuleDefinition.CreateModule("Example.dll", ModuleKind.Dll);
            var method = Il2CppMetadataFixture.AddMethod(module, 1);
            var ret = Instruction.Create(OpCodes.Ret);
            method.Body.Instructions.Add(ret);
            using var hash = SHA256.Create();
            var document = new Document(file.RelativePath)
            {
                HashAlgorithm = DocumentHashAlgorithm.SHA256,
                Hash = hash.ComputeHash(File.ReadAllBytes(path))
            };
            method.DebugInformation.SequencePoints.Add(new SequencePoint(ret, document)
                { StartLine = 1, StartColumn = 1, EndLine = 1, EndColumn = 15 });
            module.Write(Path.Combine(build.Stripped, module.Name), new WriterParameters
            {
                WriteSymbols = true,
                SymbolWriterProvider = new PortablePdbWriterProvider()
            });
            File.WriteAllText(Path.Combine(build.Cpp, "Example.cpp"), "IL2CPP_EXTERN_C void run ()\n{\n}\n");
        }

        [TearDown]
        public void DeleteBuild()
        {
            if (Directory.Exists(project))
                Directory.Delete(project, true);
        }

        [Test]
        public void ReadsAndReusesTheRegisteredRangeWithoutGeneratedTables()
        {
            var bodies = reader.Read();
            Assert.That(bodies.Single().Identifier, Is.EqualTo("run"));
            var copy = DiscoverCopy(bodies);
            Assert.That(copy.Address, Is.EqualTo(0x8000));
            Assert.That(copy.ByteCount, Is.EqualTo(8));
            Assert.That(tools.SymbolScans, Is.Zero);
        }

        [Test]
        public void RejectsACachedAddressAfterTheBuildChanges()
        {
            var bodies = reader.Read();
            tools.BuildId = "87654321";
            var native = target.CreateNativeReader(build, bodies, reader);

            Assert.Throws<InvalidDataException>(() => native.Inspect(default));
        }

        [Test]
        public void MissingSymbolsFallBackToGeneratedTablesAndClearThePreviousRange()
        {
            reader.Read();
            File.Delete(build.Symbols);
            File.WriteAllText(Path.Combine(build.Cpp, "Example_CodeGen.c"),
                "static Il2CppMethodPointer s_methodPointers[1] =\n{\nrun,\n};\n");

            var bodies = reader.Read();

            Assert.That(bodies.Single().Identifier, Is.EqualTo("run"));
            Assert.That(reader.LookupInfo, Does.Contain("libil2cpp.dbg.so"));
            Assert.That(((ElfCppResolver)reader.Resolver).BuildId, Is.Null);
        }

        [Test]
        public void UnsupportedRegistrationLayoutKeepsTheGeneratedAndNativeReadersWorking()
        {
            WriteInt(build.Symbols, Symbols + 5 * 24 + 16, 128);
            File.WriteAllText(Path.Combine(build.Cpp, "Example_CodeGen.c"),
                "static Il2CppMethodPointer s_methodPointers[1] =\n{\nrun,\n};\n");

            var bodies = reader.Read();
            var copy = DiscoverCopy(bodies);

            Assert.That(reader.LookupInfo, Does.Contain("g_CodeRegistration"));
            Assert.That(copy.Address, Is.EqualTo(0x8000));
            Assert.That(tools.SymbolScans, Is.EqualTo(1));
        }

        [Test]
        public void ResolvesAGenericMemberWithMetadataAndNoGeneratedTable()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(build.Metadata));
            Il2CppMetadataFixture.CreateMetadata(build.Metadata);
            using var module = ModuleDefinition.CreateModule("Example.dll", ModuleKind.Dll);
            var method = Il2CppMetadataFixture.AddMethod(module, 1);
            method.DeclaringType.GenericParameters.Add(new GenericParameter("T", method.DeclaringType));

            var bodies = reader.Resolver.Resolve(reader, method, default);

            Assert.That(bodies.Single().Identifier, Is.EqualTo("run"));
            Assert.That(DiscoverCopy(bodies).Address, Is.EqualTo(0x8000));
        }

        private NativeCopy DiscoverCopy(SourceMethod[] bodies)
        {
            var native = target.CreateNativeReader(build, bodies, reader);
            return native.Discover(native.Inspect(default), default).Single();
        }

        private sealed class Tools : ILlvmTools
        {
            public string BuildId = "12345678";
            public int SymbolScans;

            public IEnumerable<string> Run(string tool, CancellationToken cancellation, params string[] arguments)
            {
                if (tool == "llvm-addr2line")
                    return new[] { "Example.cpp:2" };
                if (tool == "llvm-readelf")
                    return new[] { "Class: ELF64", "Machine: AArch64", "Build ID: " + BuildId, ".symtab" };
                if (tool == "llvm-nm")
                {
                    SymbolScans++;
                    return new[] { "run t 8000 8" };
                }
                throw new InvalidOperationException("Unexpected tool: " + tool);
            }
        }
    }
}
