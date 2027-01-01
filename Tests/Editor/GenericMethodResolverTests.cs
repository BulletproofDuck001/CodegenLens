using System;
using System.IO;
using System.Linq;
using System.Threading;
using Mono.Cecil;
using NUnit.Framework;
using static CodegenLens.Editor.Tests.Il2CppMetadataFixture;

namespace CodegenLens.Editor.Tests
{
    public sealed class GenericMethodResolverTests : ElfImageFixture
    {
        private string path;

        [SetUp]
        public void SetUp()
        {
            path = Path.GetTempFileName();
            CreateMetadata(path);
        }

        [TearDown]
        public void TearDown() => File.Delete(path);

        [Test]
        public void KeepsNullSlotsAndTheAdjustorIndex()
        {
            using var image = new ElfImage(library, debug);
            using var metadata = new Il2CppMetadata(path);
            using var module = ModuleDefinition.CreateModule("Example.dll", ModuleKind.Dll);
            var method = AddMethod(module, 1);
            var type = method.DeclaringType;
            type.GenericParameters.Add(new GenericParameter("T", type));

            var rows = new GenericMethodResolver(image, metadata).Resolve(method).ToArray();

            Assert.That(rows.Length, Is.EqualTo(2));
            Assert.That(rows[0].registration.Specification, Is.Zero);
            Assert.That(rows[0].address, Is.Null);
            Assert.That(rows[1].registration.Specification, Is.EqualTo(2));
            Assert.That(rows[1].registration.AdjustorThunk, Is.Zero);
            Assert.That(rows[1].address, Is.EqualTo(0x8000));
        }

        [Test]
        public void PreservesDistinctSpecificationsSharingOneFunction()
        {
            CreateMetadata(path, sharedSlot: 2);
            using var image = new ElfImage(library, debug);
            using var metadata = new Il2CppMetadata(path);
            using var module = ModuleDefinition.CreateModule("Example.dll", ModuleKind.Dll);
            var method = AddMethod(module, 1);
            method.GenericParameters.Add(new GenericParameter("U", method));
            var type = method.DeclaringType;
            type.GenericParameters.Add(new GenericParameter("T", type));

            var rows = new GenericMethodResolver(image, metadata).Resolve(method).ToArray();

            Assert.That(rows.Select(row => row.registration.Specification), Is.EqualTo(new[] { 0, 2 }));
            Assert.That(rows.Select(row => row.address), Is.EqualTo(new ulong?[] { 0x8000, 0x8000 }));
        }

        [TestCase(1, null)]
        [TestCase(2, 0x8000)]
        public void FiltersByDefinitionEvenWhenMethodsShareASlot(byte slot, int? address)
        {
            CreateMetadata(path, sharedSlot: slot);
            using var image = new ElfImage(library, debug);
            using var metadata = new Il2CppMetadata(path);
            using var module = ModuleDefinition.CreateModule("Example.dll", ModuleKind.Dll);
            var method = AddMethod(module, 2);
            var resolver = new GenericMethodResolver(image, metadata);
            Assert.Throws<ArgumentException>(() => resolver.Resolve(method).ToArray());

            method.GenericParameters.Add(new GenericParameter("T", method));
            var row = resolver.Resolve(method).Single();

            Assert.That(row.registration.Specification, Is.EqualTo(1));
            Assert.That(row.registration.MethodArguments, Is.EqualTo(1));
            Assert.That(row.address, Is.EqualTo(address));
            Assert.Throws<OperationCanceledException>(() => resolver.Resolve(method, new CancellationToken(true)).ToArray());
        }

        [Test]
        public void ReturnsNoEntriesForAnUnregisteredDefinition()
        {
            using var image = new ElfImage(library, debug);
            using var metadata = new Il2CppMetadata(path);
            using var module = ModuleDefinition.CreateModule("First.dll", ModuleKind.Dll);
            var method = AddMethod(module, 1);
            method.GenericParameters.Add(new GenericParameter("T", method));

            Assert.That(new GenericMethodResolver(image, metadata).Resolve(method), Is.Empty);
        }

        [Test]
        public void RequiresTheExpectedMetadataRegistrationLayout()
        {
            WriteInt(debug, Symbols + 6 * 24 + 16, 104);
            using var image = new ElfImage(library, debug);
            using var metadata = new Il2CppMetadata(path);

            Assert.Throws<NotSupportedException>(() => new GenericMethodResolver(image, metadata));
        }

        [TestCase(Registration + 16, 2)]
        [TestCase(Registration + 40, 3)]
        [TestCase(Registration + 0x210, 2)]
        [TestCase(Relocations + 11 * 24 + 16, 0x4000)]
        public void ValidatesNativeCountsAndFunctionAddresses(int offset, int value)
        {
            WriteInt(library, offset, value);
            using var image = new ElfImage(library, debug);
            using var metadata = new Il2CppMetadata(path);
            using var module = ModuleDefinition.CreateModule("Example.dll", ModuleKind.Dll);
            var method = AddMethod(module, 1);
            method.GenericParameters.Add(new GenericParameter("T", method));
            var resolver = new GenericMethodResolver(image, metadata);

            Assert.Throws<InvalidDataException>(() => resolver.Resolve(method).ToArray());
        }
    }
}
