using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using Mono.Cecil;
using NUnit.Framework;

namespace CodegenLens.Editor.Tests
{
    public sealed class LegacyRegistrationTests : ElfImageFixture
    {
        private string path;

        [SetUp]
        public void SetupMetadata() => path = Path.GetTempFileName();

        [TearDown]
        public void DeleteMetadata() => File.Delete(path);

        [TestCase(27)]
        [TestCase(29)]
        [TestCase(31)]
        [TestCase(39)]
        public void MatchesReorderedTypesAndResolvesNativeSpecifications(int version)
        {
            CreateMetadata(version);
            ConfigureNativeTables();
            using var module = ModuleDefinition.CreateModule("Example.dll", ModuleKind.Dll);
            var method = Il2CppMetadataFixture.AddMethod(module, version == 27 ? 39u : 1u);
            method.GenericParameters.Add(new GenericParameter("T", method));
            using var metadata = new Il2CppMetadata(path);
            using var image = new ElfImage(library, debug);
            var resolver = new GenericMethodResolver(image, metadata);
            var row = resolver.Resolve(method).Single();

            Assert.That(row.registration.Definition, Is.Zero);
            Assert.That(row.registration.Slot, Is.EqualTo(2));
            Assert.That(row.registration.MethodArguments, Is.EqualTo(1));
            Assert.That(row.registration.TypeArguments, Is.Null);
            Assert.That(row.registration.AdjustorThunk, Is.Null);
            Assert.That(row.address, Is.EqualTo(0x8000));
            Assert.Throws<OperationCanceledException>(() => resolver.Resolve(method, new CancellationToken(true)).ToArray());
        }

        [Test]
        public void RejectsAnOverloadRemovedDuringLinking()
        {
            CreateMetadata(27);
            using var module = ModuleDefinition.CreateModule("Example.dll", ModuleKind.Dll);
            var first = Il2CppMetadataFixture.AddMethod(module, 39);
            var other = Il2CppMetadataFixture.AddMethod(module, 40);
            first.GenericParameters.Add(new GenericParameter("T", first));
            other.GenericParameters.Add(new GenericParameter("T", other));
            using var metadata = new Il2CppMetadata(path);

            Assert.Throws<InvalidDataException>(() => metadata.LinkedSlot(first));
        }

        [TestCase(0x220, -1)]
        [TestCase(0x280, 1)]
        [TestCase(0x284, 3)]
        [TestCase(0x290, 1)]
        [TestCase(0x298, 3)]
        public void RejectsInvalidTableCountsAndIndexes(int offset, int value)
        {
            ConfigureNativeTables();
            WriteInt(library, Registration + offset, value);
            using var image = new ElfImage(library, debug);
            Assert.Throws<InvalidDataException>(() =>
                NativeGenericTable.Read(image, 0x9200, 1, 3, 3, 4, default).ToArray());
        }

        [Test]
        public void UsesTheLastTwoFieldsForTheShorterCodeRegistration()
        {
            WriteInt(debug, Symbols + 5 * 24 + 16, 120);
            WriteInt(library, Registration + 104, 2);
            WriteInt(library, Relocations + 3 * 24, 0x9070);
            using var image = new ElfImage(library, debug);
            using var module = ModuleDefinition.CreateModule("Example.dll", ModuleKind.Dll);

            var resolver = new OrdinaryMethodResolver(image, module);
            Assert.That(resolver.Resolve(Il2CppMetadataFixture.AddMethod(module, 39), 0), Is.EqualTo(0x8000));
        }

        private void ConfigureNativeTables()
        {
            WriteInt(debug, Symbols + 6 * 24 + 16, 128);
            WriteInt(library, Sections + 5 * 64 + 32, 14 * 24);
            WriteInt(library, Relocations + 12 * 24, 0x9228);
            WriteInt(library, Relocations + 12 * 24 + 8, 1027);
            WriteInt(library, Relocations + 12 * 24 + 16, 0x9280);
            WriteInt(library, Relocations + 13 * 24, 0x9248);
            WriteInt(library, Relocations + 13 * 24 + 8, 1027);
            WriteInt(library, Relocations + 13 * 24 + 16, 0x9290);
            WriteInt(library, Registration + 0x220, 1);
            WriteInt(library, Registration + 0x240, 1);
            WriteInt(library, Registration + 0x284, 2);
            WriteInt(library, Registration + 0x28c, -1);
            WriteInt(library, Registration + 0x294, -1);
            WriteInt(library, Registration + 0x298, 1);
        }

        private void CreateMetadata(int version)
        {
            bool compact = version == 39;
            int header = compact ? 380 : 256;
            int stride = compact ? 28 : version == 31 ? 36 : 32;
            int typeSize = compact ? 76 : 88;
            int types = compact ? 256 : 2;
            const string names = "\0Example.dll\0Worker\0Demo\0Run\0";
            var data = new byte[header + names.Length + stride + types * typeSize + 40];
            void Put(int offset, int value) => BitConverter.GetBytes(value).CopyTo(data, offset);
            Put(0, unchecked((int)0xFAB11BAF));
            Put(4, version);
            Put(8, header);
            int start = header;
            int Section(int id, int count, int size)
            {
                int row = 8 + id * (compact ? 12 : 8);
                Put(row, start);
                Put(row + 4, size);
                if (compact)
                    Put(row + 8, count);
                start += size;
                return start - size;
            }

            Encoding.UTF8.GetBytes(names).CopyTo(data, Section(2, 5, names.Length));
            int method = Section(5, 1, stride);
            Put(method, names.IndexOf("Run", StringComparison.Ordinal));
            Put(method + 4, 1);
            Put(method + stride - 12, 0x06000001);
            int type = Section(19, types, typeSize * types) + typeSize;
            Put(type, names.IndexOf("Worker", StringComparison.Ordinal));
            Put(type + 4, names.IndexOf("Demo", StringComparison.Ordinal));
            Put(type + 12, -1);
            Put(type + 64, 1);
            Put(type + typeSize - 4, 0x02000001);
            int image = Section(20, 1, compact ? 36 : 40);
            Put(image, 1);
            Put(image + (compact ? 10 : 12), types);
            File.WriteAllBytes(path, data);
        }
    }
}
