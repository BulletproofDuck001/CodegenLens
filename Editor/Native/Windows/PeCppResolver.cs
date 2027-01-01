#if UNITY_EDITOR_WIN
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading;
using Mono.Cecil;

namespace CodegenLens.Editor
{
    internal sealed class PeCppResolver : IBinaryMethodResolver
    {
        public VisualCppTools Tools { get; private set; }
        public Guid PdbGuid { get; private set; }
        public uint PdbAge { get; private set; }
        public ulong ImageBase { get; private set; }
        public bool SharedAddresses { get; private set; }
        public (ulong address, ulong size, string name)[] Functions { get; private set; }

        public SourceMethod[] Resolve(Il2CppMethodReader reader, MethodDefinition method, CancellationToken cancellation)
        {
            Tools = null;
            Functions = null;
            SharedAddresses = false;
            var build = reader.Build;
            build.RequireNativeFiles("Windows x86-64");
            using var file = new PeFile(build.Library);
            VisualCppTools tools;
            DiaSession symbols;
            try
            {
                tools = VisualCppTools.Locate(cancellation);
                symbols = new DiaSession(tools.Dia, build.Symbols, file.PdbGuid, file.PdbAge);
            }
            catch (Exception error) when (error is InvalidOperationException || error is Win32Exception ||
                error is TimeoutException)
            {
                cancellation.ThrowIfCancellationRequested();
                throw new NotSupportedException(error.Message, error);
            }

            using (symbols)
            {
                var image = new PeImage(file, symbols, cancellation);
                var methods = RegisteredMethods.Read(image, reader, method, cancellation);
                if (methods.Names.Length == 0)
                    return Array.Empty<SourceMethod>();

                var groups = methods.Functions.ToLookup(function => function.address);
                if (groups.Count != methods.Addresses.Length || methods.Names.Length < methods.SlotCount)
                    throw new InvalidDataException("The native PDB is missing registered function symbols.");

                bool shared = groups.Any(group => group.Select(f => f.name).Distinct().Skip(1).Any());
                string[] names = methods.Names;
                int? definition = methods.Definition;
                bool usePointerTable = methods.Definition.HasValue && methods.NativeSlots != null;
                if (shared && !definition.HasValue)
                {
                    if (!File.Exists(build.Metadata))
                        throw new FileNotFoundException("Shared native addresses require global-metadata.dat from this build.");
                    using var metadata = new Il2CppMetadata(build.Metadata);
                    usePointerTable = metadata.UsesNativeTables;
                    if (!usePointerTable)
                        definition = metadata.FindDefinition(method);
                }

                if (shared && usePointerTable)
                {
                    names = reader.ReadSharedSymbols(methods, cancellation);
                    definition = null;
                }

                var units = FindUnits(symbols, file.ImageBase, groups, cancellation);
                var bodies = reader.ReadBySymbols(names, units, definition, cancellation,
                    shared ? methods.SlotCount : (int?)null);
                if (shared)
                    bodies = bodies.OrderBy(b => b.CppFileName, StringComparer.Ordinal).ThenBy(b => b.FirstLine).ToArray();
                if (bodies.Length > 0)
                {
                    PdbGuid = file.PdbGuid;
                    PdbAge = file.PdbAge;
                    ImageBase = file.ImageBase;
                    Tools = tools;
                    SharedAddresses = shared;
                    Functions = methods.Functions;
                }
                return bodies;
            }
        }

        private static ISet<string> FindUnits(DiaSession symbols, ulong imageBase,
            ILookup<ulong, (ulong address, ulong size, string name)> groups, CancellationToken cancellation)
        {
            var units = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var group in groups)
            {
                uint rva = (uint)(group.Key - imageBase);
                foreach (var line in symbols.Lines(rva, (uint)group.Max(f => f.size)))
                {
                    cancellation.ThrowIfCancellationRequested();
                    string name = line.SourceFile;
                    if (name.EndsWith(".cpp", StringComparison.OrdinalIgnoreCase))
                        units.Add(name);
                }
            }
            return units;
        }
    }
}
#endif
