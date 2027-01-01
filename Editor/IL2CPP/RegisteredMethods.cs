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
        public readonly int? Definition;
        public readonly int SlotCount;
        public readonly ulong[] Addresses;
        public readonly (ulong address, ulong size, string name)[] Functions;
        public readonly string[] Names;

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
                return new RegisteredMethods(image, reader, slots.Select(row => row.address),
                    slots.Length == 0 ? (int?)null : slots[0].registration.Definition);
            }

            var ordinary = new OrdinaryMethodResolver(image, method.Module);
            var selected = ordinary.Resolve(method);
            var overloads = new Dictionary<ulong, int>();
            foreach (var sibling in method.DeclaringType.Methods)
            {
                if (sibling == method || sibling.Name != method.Name || sibling.HasGenericParameters)
                    continue;
                var address = ordinary.Resolve(sibling);
                if (address.HasValue && address != selected)
                    overloads[address.Value] = sibling.Parameters.Count;
            }
            return new RegisteredMethods(image, reader, new[] { selected }, null, overloads);
        }

        public RegisteredMethods(IRegistrationImage image, Il2CppMethodReader reader, IEnumerable<ulong?> addresses,
            int? definition, Dictionary<ulong, int> overloads = null)
        {
            Definition = definition;
            var slots = addresses.Select(address => address.GetValueOrDefault()).Where(address => address != 0).ToArray();
            SlotCount = slots.Length;
            Addresses = slots.Distinct().ToArray();
            if (Addresses.Length == 0)
            {
                Functions = Array.Empty<(ulong, ulong, string)>();
                Names = Array.Empty<string>();
                return;
            }

            var requested = new HashSet<ulong>(Addresses);
            if (overloads != null)
                requested.UnionWith(overloads.Keys);
            var functions = image.Functions(requested).ToLookup(f => f.address);
            if (overloads != null)
                foreach (var pair in overloads)
                    if (functions[pair.Key].Count() == 1)
                        reader.RecordOverload(functions[pair.Key].First().name, pair.Value);

            Functions = Addresses.SelectMany(address => functions[address]).ToArray();
            Names = Functions.Select(f => f.name).Distinct().ToArray();
        }
    }
}
