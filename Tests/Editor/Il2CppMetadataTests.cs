using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using Mono.Cecil;
using NUnit.Framework;

namespace CodegenLens.Editor.Tests
{
    public sealed class Il2CppMetadataTests
    {
        private string path;

        [SetUp]
        public void SetUp() => path = Path.GetTempFileName();

        [TearDown]
        public void TearDown() => File.Delete(path);

        [Test]
        public void UsesTheImageStartAndStrippedRowForOverloads()
        {
            CreateMetadata();
            using var metadata = new Il2CppMetadata(path);
            using var module = ModuleDefinition.CreateModule("Example.dll", ModuleKind.Dll);
            var first = AddMethod(module, 1);
            var second = AddMethod(module, 2);
            second.Parameters.Add(new ParameterDefinition(module.TypeSystem.Int32));

            Assert.That(metadata.FindDefinition(second), Is.EqualTo(2));
            Assert.That(metadata.FindDefinition(first), Is.EqualTo(1));
        }

        [TestCase("First.dll", 2u)]
        [TestCase("Example.dll", 3u)]
        [TestCase("Example.dll", 0u)]
        [TestCase("Missing.dll", 1u)]
        public void RejectsSlotsOutsideTheSelectedImage(string name, uint row)
        {
            CreateMetadata();
            using var metadata = new Il2CppMetadata(path);
            using var module = ModuleDefinition.CreateModule(name, ModuleKind.Dll);

            Assert.Throws<InvalidDataException>(() => metadata.FindDefinition(AddMethod(module, row)));
        }

        [Test]
        public void RejectsMismatchedTypeAndMethod()
        {
            CreateMetadata();
            using var metadata = new Il2CppMetadata(path);
            using var module = ModuleDefinition.CreateModule("Example.dll", ModuleKind.Dll);
            var method = AddMethod(module, 1);
            method.Name = "Renamed";
            Assert.Throws<InvalidDataException>(() => metadata.FindDefinition(method));
            method.Name = "Run";
            method.DeclaringType.Namespace = "Different";
            Assert.Throws<InvalidDataException>(() => metadata.FindDefinition(method));
        }

        [Test]
        public void PreservesSharedSlotsAndAllThreeKindsOfSpecification()
        {
            CreateMetadata();
            using var metadata = new Il2CppMetadata(path);
            var rows = metadata.ReadRegistrations(3, 3, 4).ToArray();

            Assert.That(rows.Select(r => r.Specification), Is.EqualTo(new[] { 0, 1, 2 }));
            Assert.That(rows.Select(r => r.Definition), Is.EqualTo(new[] { 1, 2, 1 }));
            Assert.That(rows.Select(r => r.Slot), Is.EqualTo(new[] { 1, 1, 2 }));
            Assert.That(rows.Select(r => r.TypeArguments), Is.EqualTo(new int?[] { 0, null, 0 }));
            Assert.That(rows.Select(r => r.MethodArguments), Is.EqualTo(new int?[] { null, 1, 2 }));
            Assert.That(rows.Select(r => r.Invoker), Is.EqualTo(new int?[] { null, 3, 2 }));
            Assert.That(rows.Select(r => r.AdjustorThunk), Is.EqualTo(new int?[] { null, null, 0 }));
        }

        [TestCase(255, 1)]
        [TestCase(256, 2)]
        [TestCase(65535, 2)]
        [TestCase(65536, 4)]
        public void ReadsVariableWidthIndexesAndMissingInvokers(int count, int width)
        {
            CreateMetadata(width, count - 1);
            using var metadata = new Il2CppMetadata(path);
            var rows = metadata.ReadRegistrations(3, 3, count).ToArray();

            Assert.That(rows[0].Invoker, Is.Null);
            Assert.That(rows[1].Invoker, Is.EqualTo(count - 1));
            Assert.That(rows[2].AdjustorThunk, Is.Zero);
        }

        [Test]
        public void RejectsUnknownVersionsAndTruncatedHeaders()
        {
            CreateMetadata();
            WriteInt(4, 111);
            Assert.Throws<NotSupportedException>(() => new Il2CppMetadata(path));
            File.WriteAllBytes(path, new byte[4]);
            Assert.Throws<InvalidDataException>(() => new Il2CppMetadata(path));
        }

        [TestCase(0, 0)]
        [TestCase(8, 100)]
        [TestCase(8 + 6 * 12, int.MaxValue)]
        [TestCase(8 + 6 * 12 + 4, 50)]
        [TestCase(8 + 20 * 12 + 8, -1)]
        [TestCase(8 + 23 * 12, 548)]
        public void RejectsInvalidHeadersAndSections(int offset, int value)
        {
            CreateMetadata();
            WriteInt(offset, value);
            Assert.Throws<InvalidDataException>(() => new Il2CppMetadata(path));
        }

        [TestCase(34, 0, 3)]
        [TestCase(35, 1, 255)]
        [TestCase(36, 2, 3)]
        [TestCase(37, 0, 3)]
        [TestCase(37, 1, 3)]
        [TestCase(37, 2, 4)]
        [TestCase(38, 3, 1)]
        public void RejectsOutOfRangeRegistrationFields(int section, int offset, byte value)
        {
            CreateMetadata();
            var bytes = File.ReadAllBytes(path);
            bytes[BitConverter.ToInt32(bytes, 8 + section * 12) + offset] = value;
            File.WriteAllBytes(path, bytes);
            using var metadata = new Il2CppMetadata(path);
            Assert.Throws<InvalidDataException>(() => metadata.ReadRegistrations(3, 3, 4).ToArray());
        }

        [Test]
        public void ChecksNativeCountsAndCancellation()
        {
            CreateMetadata();
            using var metadata = new Il2CppMetadata(path);
            Assert.Throws<InvalidDataException>(() => metadata.ReadRegistrations(256, 3, 4).ToArray());
            Assert.Throws<InvalidDataException>(() => metadata.ReadRegistrations(3, -1, 4).ToArray());
            using var source = new CancellationTokenSource();
            using var rows = metadata.ReadRegistrations(3, 3, 4, source.Token).GetEnumerator();
            Assert.That(rows.MoveNext(), Is.True);
            source.Cancel();
            Assert.Throws<OperationCanceledException>(() => rows.MoveNext());
        }

        private static MethodDefinition AddMethod(ModuleDefinition module, uint row)
        {
            var type = module.GetType("Demo.Worker");
            if (type == null)
            {
                type = new TypeDefinition("Demo", "Worker", TypeAttributes.Public, module.TypeSystem.Object)
                {
                    MetadataToken = new MetadataToken(TokenType.TypeDef, 1)
                };
                module.Types.Add(type);
            }
            var method = new MethodDefinition("Run", MethodAttributes.Public, module.TypeSystem.Void)
            {
                MetadataToken = new MetadataToken(TokenType.Method, row)
            };
            type.Methods.Add(method);
            return method;
        }

        private void WriteInt(int offset, int value)
        {
            using var writer = new BinaryWriter(File.OpenWrite(path));
            writer.BaseStream.Position = offset;
            writer.Write(value);
        }

        private void CreateMetadata(int invokerWidth = 1, int invoker = 3)
        {
            using var stream = File.Create(path);
            using var writer = new BinaryWriter(stream);
            writer.Write(0xFAB11BAFu);
            writer.Write(112);
            writer.Write(548);
            stream.Position = 548;

            void Table(int section, int count, params byte[] bytes)
            {
                int start = (int)stream.Position;
                stream.Position = 8 + 12 * section;
                writer.Write(start);
                writer.Write(bytes.Length);
                writer.Write(count);
                stream.Position = start;
                writer.Write(bytes);
            }

            const string names = "\0First.dll\0Example.dll\0Worker\0Demo\0Run\0";
            byte Name(string value) => (byte)names.IndexOf(value, StringComparison.Ordinal);
            Table(2, 6, Encoding.UTF8.GetBytes(names));
            var methods = new byte[3 * 17];
            methods[0] = methods[17] = methods[34] = Name("Run");
            methods[17 + 4] = methods[34 + 4] = 1;
            Table(6, 3, methods);
            var types = new byte[2 * 47];
            types[0] = types[47] = Name("Worker");
            types[4] = types[47 + 4] = Name("Demo");
            Table(20, 2, types);
            var images = new byte[2 * 61];
            images[0] = Name("First.dll");
            images[9] = 1;
            images[61] = Name("Example.dll");
            images[61 + 8] = images[61 + 9] = images[61 + 60] = 1;
            Table(23, 2, images);
            Table(34, 1, 1, 0);
            Table(35, 1, 2, 1);
            Table(36, 1, 1, 0, 2);

            var regular = new byte[2 * (2 + invokerWidth)];
            regular[1] = 1;
            Array.Copy(BitConverter.GetBytes(-1), 0, regular, 2, invokerWidth);
            regular[2 + invokerWidth] = regular[3 + invokerWidth] = 1;
            Array.Copy(BitConverter.GetBytes(invoker), 0, regular, 4 + invokerWidth, invokerWidth);
            Table(37, 2, regular);
            var adjusted = new byte[3 + invokerWidth];
            adjusted[0] = adjusted[1] = adjusted[2] = 2;
            Table(38, 1, adjusted);
        }
    }
}
