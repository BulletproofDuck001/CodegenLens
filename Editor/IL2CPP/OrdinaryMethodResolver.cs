using System;
using System.IO;
using Mono.Cecil;

namespace CodegenLens.Editor
{
    internal sealed class OrdinaryMethodResolver
    {
        private const int MethodsOffset = 8;
        private const int PointerSize = 8;

        private readonly IRegistrationImage image;
        private readonly ModuleDefinition strippedModule;
        private readonly Il2CppPointerTable methods;

        public OrdinaryMethodResolver(IRegistrationImage image, ModuleDefinition strippedModule)
        {
            this.image = image;
            this.strippedModule = strippedModule;
            var registration = new Il2CppCodeRegistration(image);
            ulong module = FindModule(registration.Modules, strippedModule.Name);
            methods = new Il2CppPointerTable(image, module + MethodsOffset);
        }

        public ulong? Resolve(MethodDefinition strippedMethod, int? linkedSlot = null)
        {
            if (strippedMethod.Module != strippedModule)
                throw new ArgumentException("The method belongs to a different module.", nameof(strippedMethod));
            if (strippedMethod.HasGenericParameters || strippedMethod.DeclaringType.HasGenericParameters)
                throw new NotSupportedException("Generic methods and methods on generic types require generic registration.");

            int slot = linkedSlot ?? ManagedMethodResolver.MethodSlot(strippedMethod);
            return methods.ReadFunction(slot);
        }

        private ulong FindModule(Il2CppPointerTable modules, string name)
        {
            ulong match = 0;
            for (int i = 0; i < modules.Count; i++)
            {
                ulong module = modules.Read(i);
                if (module == 0)
                    throw new InvalidDataException("Null IL2CPP code generation module.");
                image.FileOffset(module, MethodsOffset + 2 * PointerSize);
                ulong moduleName = image.ReadPointer(module);
                if (moduleName == 0)
                    throw new InvalidDataException("Missing IL2CPP module name.");
                if (image.ReadString(moduleName) != name)
                    continue;
                if (match != 0 && match != module)
                    throw new InvalidDataException($"Multiple IL2CPP modules match {name}.");
                match = module;
            }
            if (match == 0)
                throw new InvalidDataException($"No IL2CPP code generation module for {name}.");
            return match;
        }
    }
}
