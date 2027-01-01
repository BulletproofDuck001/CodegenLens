using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Mono.Cecil;

namespace CodegenLens.Editor
{
    internal sealed class RegisteredMethods
    {
        public readonly (int slot, ulong address)[] Slots;
        public readonly (int slot, ulong address, int parameters)[] Overloads;
        public readonly int? Definition;
        public readonly bool UsesNativeTables;

        internal RegisteredMethods((int slot, ulong address)[] slots, int? definition = null,
            bool usesNativeTables = false, (int slot, ulong address, int parameters)[] overloads = null)
        {
            Slots = slots;
            Definition = definition;
            UsesNativeTables = usesNativeTables;
            Overloads = overloads ?? Array.Empty<(int, ulong, int)>();
        }

        public static RegisteredMethods Read(IRegistrationImage image, Il2CppMethodReader reader,
            MethodDefinition method, CancellationToken cancellation)
        {
            if (method.HasGenericParameters || method.DeclaringType.HasGenericParameters)
            {
                if (!File.Exists(reader.Build.Metadata))
                    throw new FileNotFoundException("Generic registration needs global-metadata.dat from this build.");

                using var metadata = new Il2CppMetadata(reader.Build.Metadata);
                var resolver = new GenericMethodResolver(image, metadata);
                var slots = resolver.Resolve(method, cancellation).Where(row => row.address.HasValue)
                    .GroupBy(row => row.registration.Slot).Select(group => group.First()).ToArray();
                return new RegisteredMethods(slots.Select(row => (row.registration.Slot, row.address.Value)).ToArray(),
                    slots.Length == 0 ? (int?)null : slots[0].registration.Definition, metadata.UsesNativeTables);
            }

            var ordinary = new OrdinaryMethodResolver(image, method.Module);
            var selected = ordinary.Resolve(method, reader.LinkedSlot);
            if (!selected.HasValue)
                return new RegisteredMethods(Array.Empty<(int, ulong)>());

            int slot = reader.LinkedSlot ?? ManagedMethodResolver.MethodSlot(method);
            var overloads = new List<(int, ulong, int)>();
            foreach (var sibling in method.DeclaringType.Methods)
            {
                if (reader.LinkedSlot.HasValue || sibling == method || sibling.Name != method.Name || sibling.HasGenericParameters)
                    continue;
                var address = ordinary.Resolve(sibling);
                if (address.HasValue && address != selected)
                    overloads.Add((ManagedMethodResolver.MethodSlot(sibling), address.Value, sibling.Parameters.Count));
            }
            return new RegisteredMethods(new[] { (slot, selected.Value) }, overloads: overloads.ToArray());
        }

        public (ulong address, ulong size, string name)[] ScanFunctions(IRegistrationImage image, Il2CppMethodReader reader)
        {
            if (Slots.Length == 0)
                return Array.Empty<(ulong, ulong, string)>();

            var addresses = Slots.Select(s => s.address).Distinct().ToArray();
            var requested = new HashSet<ulong>(addresses);
            requested.UnionWith(Overloads.Select(o => o.address));
            var functions = image.Functions(requested).ToLookup(f => f.address);
            foreach (var overload in Overloads)
                if (functions[overload.address].Count() == 1)
                    reader.RecordOverload(functions[overload.address].First().name, overload.parameters);

            return addresses.SelectMany(address => functions[address]).ToArray();
        }
    }
}
