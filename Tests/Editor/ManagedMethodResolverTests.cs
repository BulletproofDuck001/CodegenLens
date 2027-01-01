using System.IO;
using Mono.Cecil;
using NUnit.Framework;

namespace CodegenLens.Editor.Tests
{
    public sealed class ManagedMethodResolverTests
    {
        [Test]
        public void UsesStrippedRowEvenWhenPlayerRowNowNamesAnotherOverload()
        {
            using var player = CreateModule();
            using var stripped = CreateModule();
            AddMethod(player, 1, player.TypeSystem.String);
            var selected = AddMethod(player, 2, player.TypeSystem.Int32);
            var retained = AddMethod(stripped, 1, stripped.TypeSystem.Int32);
            AddMethod(stripped, 2, stripped.TypeSystem.Single);

            var method = ManagedMethodResolver.FindStrippedMethod(selected, stripped);

            Assert.That(method, Is.SameAs(retained));
            Assert.That(ManagedMethodResolver.MethodSlot(method), Is.Zero);
        }

        [Test]
        public void MatchesGenericArityWhenParameterTypesAreIdentical()
        {
            using var player = CreateModule();
            using var stripped = CreateModule();
            var selected = AddMethod(player, 1, player.TypeSystem.Int32);
            selected.GenericParameters.Add(new GenericParameter("T", selected));
            AddMethod(stripped, 1, stripped.TypeSystem.Int32);
            var retained = AddMethod(stripped, 2, stripped.TypeSystem.Int32);
            retained.GenericParameters.Add(new GenericParameter("T", retained));

            Assert.That(ManagedMethodResolver.FindStrippedMethod(selected, stripped), Is.SameAs(retained));
        }

        [Test]
        public void RejectsMissingOverloadEvenWhenItsRowExists()
        {
            using var player = CreateModule();
            using var stripped = CreateModule();
            var selected = AddMethod(player, 1, player.TypeSystem.Int32);
            AddMethod(stripped, 1, stripped.TypeSystem.String);

            Assert.Throws<InvalidDataException>(() => ManagedMethodResolver.FindStrippedMethod(selected, stripped));
        }

        [Test]
        public void UsesMetadataRowWhenOneModuleProvidesBothSymbolsAndMethods()
        {
            using var module = CreateModule();
            var selected = AddMethod(module, 22, module.TypeSystem.Int32);

            var method = ManagedMethodResolver.FindStrippedMethod(selected, module);

            Assert.That(method, Is.SameAs(selected));
            Assert.That(ManagedMethodResolver.MethodSlot(method), Is.EqualTo(21));
        }

        [Test]
        public void RejectsUnassignedMetadataRow()
        {
            using var module = CreateModule();
            var method = AddMethod(module, 0, module.TypeSystem.Int32);

            Assert.Throws<InvalidDataException>(() => ManagedMethodResolver.MethodSlot(method));
        }

        private static ModuleDefinition CreateModule()
        {
            var module = ModuleDefinition.CreateModule("Example.dll", ModuleKind.Dll);
            module.Types.Add(new TypeDefinition("Example", "Worker", TypeAttributes.Public, module.TypeSystem.Object));
            return module;
        }

        private static MethodDefinition AddMethod(ModuleDefinition module, uint row, TypeReference parameter)
        {
            var method = new MethodDefinition("Run", MethodAttributes.Public, module.TypeSystem.Void)
            {
                MetadataToken = new MetadataToken(TokenType.Method, row)
            };
            method.Parameters.Add(new ParameterDefinition(parameter));
            module.GetType("Example.Worker").Methods.Add(method);
            return method;
        }
    }
}
