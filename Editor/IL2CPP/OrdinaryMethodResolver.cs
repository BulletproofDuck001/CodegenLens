using System;
using System.IO;
using Mono.Cecil;

namespace CodegenLens.Editor
{
    internal sealed class OrdinaryMethodResolver
    {
        private const int CodeRegistrationSize = 136;
        private const int ModulesOffset = 120;
        private const int MethodsOffset = 8;
        private const int PointerSize = 8;

        private readonly ElfImage image;
        private readonly ModuleDefinition strippedModule;
        private readonly PointerTable methods;

        public OrdinaryMethodResolver(ElfImage image, ModuleDefinition strippedModule)
        {
            this.image = image;
            this.strippedModule = strippedModule;
            ulong registration = image.DataSymbol("g_CodeRegistration", CodeRegistrationSize);
            image.FileOffset(registration, CodeRegistrationSize);
            var modules = new PointerTable(image, registration + ModulesOffset);
            ulong module = FindModule(modules, strippedModule.Name);
            methods = new PointerTable(image, module + MethodsOffset);
        }

        public ulong? Resolve(MethodDefinition strippedMethod)
        {
            if (strippedMethod.Module != strippedModule)
                throw new ArgumentException("The method belongs to a different module.", nameof(strippedMethod));
            if (strippedMethod.HasGenericParameters || strippedMethod.DeclaringType.HasGenericParameters)
                throw new NotSupportedException("Generic methods and methods on generic types require generic registration.");

            int slot = ManagedMethodResolver.MethodSlot(strippedMethod);
            ulong address = methods.Read(slot);
            if (address == 0)
                return null;
            if (address % 4 != 0)
                throw new InvalidDataException($"Unaligned ARM64 function address 0x{address:x}.");
            image.FileOffset(address, 4, requireCode: true);
            return address;
        }

        private ulong FindModule(PointerTable modules, string name)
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

        private readonly struct PointerTable
        {
            private readonly ElfImage image;
            private readonly ulong start;
            public readonly int Count;

            public PointerTable(ElfImage image, ulong countField)
            {
                this.image = image;
                Count = image.ReadInt32(countField);
                start = image.ReadPointer(countField + PointerSize);
                if (Count < 0 || (Count > 0 && start == 0))
                    throw new InvalidDataException("Invalid IL2CPP pointer table.");
                if (Count > 0)
                    image.FileOffset(start, (long)Count * PointerSize);
            }

            public ulong Read(int slot)
            {
                if (slot < 0 || slot >= Count)
                    throw new InvalidDataException($"Slot {slot} is outside the IL2CPP table of {Count} entries.");
                return image.ReadPointer(start + (ulong)slot * PointerSize);
            }
        }
    }
}
