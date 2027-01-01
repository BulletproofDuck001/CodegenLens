using System;
using System.IO;
using Mono.Cecil;
using NUnit.Framework;

namespace CodegenLens.Editor.Tests
{
    public sealed class OrdinaryMethodResolverTests : ElfImageFixture
    {
        [Test]
        public void FindsTheSecondModuleAndSelectsOverloadsByRow()
        {
            using var image = new ElfImage(library, debug);
            using var module = ModuleDefinition.CreateModule("Example.dll", ModuleKind.Dll);
            var first = AddMethod(module, 1);
            var empty = AddMethod(module, 2);
            var last = AddMethod(module, 3);
            last.Parameters.Add(new ParameterDefinition(module.TypeSystem.Int32));

            var resolver = new OrdinaryMethodResolver(image, module);

            Assert.That(resolver.Resolve(last), Is.EqualTo(0x8008));
            Assert.That(resolver.Resolve(empty), Is.Null);
            Assert.That(resolver.Resolve(first), Is.EqualTo(0x8000));
        }

        [Test]
        public void RejectsAnotherModuleAndRowsOutsideTheTable()
        {
            using var image = new ElfImage(library, debug);
            using var module = ModuleDefinition.CreateModule("Example.dll", ModuleKind.Dll);
            using var other = ModuleDefinition.CreateModule("Other.dll", ModuleKind.Dll);
            var resolver = new OrdinaryMethodResolver(image, module);

            Assert.Throws<ArgumentException>(() => resolver.Resolve(AddMethod(other, 1)));
            Assert.Throws<InvalidDataException>(() => resolver.Resolve(AddMethod(module, 0)));
            Assert.Throws<InvalidDataException>(() => resolver.Resolve(AddMethod(module, 4)));
        }

        [Test]
        public void GenericDefinitionsCannotUseAnOrdinarySlot()
        {
            using var image = new ElfImage(library, debug);
            using var module = ModuleDefinition.CreateModule("Example.dll", ModuleKind.Dll);
            var resolver = new OrdinaryMethodResolver(image, module);
            var genericMethod = AddMethod(module, 1);
            genericMethod.GenericParameters.Add(new GenericParameter("T", genericMethod));
            Assert.Throws<NotSupportedException>(() => resolver.Resolve(genericMethod));

            var member = AddMethod(module, 3);
            var type = member.DeclaringType;
            type.GenericParameters.Add(new GenericParameter("T", type));
            Assert.Throws<NotSupportedException>(() => resolver.Resolve(member));
        }

        [Test]
        public void RejectsMissingAndDuplicateModuleNames()
        {
            using var module = ModuleDefinition.CreateModule("Example.dll", ModuleKind.Dll);
            using var missing = ModuleDefinition.CreateModule("Example", ModuleKind.Dll);
            using (var image = new ElfImage(library, debug))
                Assert.Throws<InvalidDataException>(() => new OrdinaryMethodResolver(image, missing));

            WriteInt(library, Relocations + 6 * 24 + 16, 0x91d0);
            using var duplicate = new ElfImage(library, debug);
            Assert.Throws<InvalidDataException>(() => new OrdinaryMethodResolver(duplicate, module));
        }

        [Test]
        public void RejectsAnUnknownRegistrationLayout()
        {
            WriteInt(debug, Symbols + 5 * 24 + 16, 128);
            using var image = new ElfImage(library, debug);
            using var module = ModuleDefinition.CreateModule("Example.dll", ModuleKind.Dll);
            Assert.Throws<NotSupportedException>(() => new OrdinaryMethodResolver(image, module));
        }

        [TestCase(Registration + 120, -1)]
        [TestCase(Registration + 0x108, int.MaxValue)]
        [TestCase(Relocations + 3 * 24 + 16, 0)]
        [TestCase(Relocations + 5 * 24 + 16, 0)]
        [TestCase(Relocations + 7 * 24 + 16, 0)]
        [TestCase(Relocations + 8 * 24 + 16, 0)]
        public void RejectsInvalidCountsAndMissingPointers(int offset, int value)
        {
            WriteInt(library, offset, value);
            using var image = new ElfImage(library, debug);
            using var module = ModuleDefinition.CreateModule("Example.dll", ModuleKind.Dll);
            Assert.Throws<InvalidDataException>(() => new OrdinaryMethodResolver(image, module));
        }

        [TestCase(0x4000)]
        [TestCase(0x8002)]
        [TestCase(0x8010)]
        public void RequiresAnAlignedFunctionInExecutableBytes(int address)
        {
            WriteInt(library, Relocations + 9 * 24 + 16, address);
            using var image = new ElfImage(library, debug);
            using var module = ModuleDefinition.CreateModule("Example.dll", ModuleKind.Dll);
            var resolver = new OrdinaryMethodResolver(image, module);
            Assert.Throws<InvalidDataException>(() => resolver.Resolve(AddMethod(module, 1)));
        }

        private static MethodDefinition AddMethod(ModuleDefinition module, uint row)
        {
            var type = module.GetType("Example.Worker");
            if (type == null)
            {
                type = new TypeDefinition("Example", "Worker", TypeAttributes.Public, module.TypeSystem.Object);
                module.Types.Add(type);
            }
            var method = new MethodDefinition("Run", MethodAttributes.Public, module.TypeSystem.Void)
            {
                MetadataToken = new MetadataToken(TokenType.Method, row)
            };
            type.Methods.Add(method);
            return method;
        }
    }
}
