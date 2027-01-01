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
        public bool UsedNameLookup { get; private set; }
        public bool SharedAddresses { get; private set; }
        public (ulong address, ulong size, string name)[] Functions { get; private set; }

        public SourceMethod[] Resolve(Il2CppMethodReader reader, MethodDefinition method, CancellationToken cancellation)
        {
            Tools = null;
            Functions = null;
            SharedAddresses = false;
            UsedNameLookup = false;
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
                if (methods.Slots.Length == 0)
                    return Array.Empty<SourceMethod>();

                var functions = FindByName(reader, methods, image.FunctionSize, cancellation);
                bool named = functions != null;
                if (!named)
                    functions = methods.ScanFunctions(image, reader);

                var groups = functions.ToLookup(function => function.address);
                string[] names = functions.Select(f => f.name).Distinct().ToArray();
                if (methods.Slots.Any(s => !groups.Contains(s.address)) || names.Length < methods.Slots.Length)
                    throw new InvalidDataException("The native PDB is missing registered function symbols.");

                bool shared = groups.Any(group => group.Select(f => f.name).Distinct().Skip(1).Any());
                int? definition = methods.Definition;
                bool legacy = methods.UsesNativeTables;
                if (!definition.HasValue && (shared || (named && File.Exists(build.Metadata))))
                {
                    using var metadata = new Il2CppMetadata(build.Metadata);
                    legacy = metadata.UsesNativeTables;
                    if (!legacy)
                        definition = metadata.FindDefinition(method);
                }

                if (shared && legacy)
                {
                    if (!named)
                    {
                        var pointers = reader.ReadPointerNames(methods, cancellation);
                        names = methods.Slots.Select(s => pointers[s.slot]).ToArray();
                        foreach (var slot in methods.Slots)
                            if (!groups[slot.address].Any(f => f.name == pointers[slot.slot]))
                                throw new InvalidDataException("The generated pointer table disagrees with native symbols.");
                    }
                    definition = null;
                }

                var units = FindUnits(symbols, file.ImageBase, groups, cancellation);
                var bodies = reader.ReadBySymbols(names, units, definition, cancellation,
                    shared ? methods.Slots.Length : (int?)null);
                if (named && names.Any(name => !bodies.Any(body => body.Identifier == name)))
                    throw new InvalidDataException("The generated C++ does not match all registered functions.");
                if (shared)
                    bodies = bodies.OrderBy(b => b.CppFileName, StringComparer.Ordinal).ThenBy(b => b.FirstLine).ToArray();
                if (bodies.Length > 0)
                {
                    PdbGuid = file.PdbGuid;
                    PdbAge = file.PdbAge;
                    ImageBase = file.ImageBase;
                    Tools = tools;
                    SharedAddresses = shared || (named &&
                        image.HasSharedAddress(new HashSet<ulong>(functions.Select(f => f.address))));
                    Functions = functions;
                    UsedNameLookup = named;
                }
                return bodies;
            }
        }

        internal static (ulong address, ulong size, string name)[] FindByName(Il2CppMethodReader reader,
            RegisteredMethods methods, Func<string, ulong, ulong?> findSize, CancellationToken cancellation)
        {
            try
            {
                var names = reader.ReadPointerNames(methods, cancellation);
                var result = new (ulong, ulong, string)[methods.Slots.Length];
                for (int i = 0; i < methods.Slots.Length; i++)
                {
                    cancellation.ThrowIfCancellationRequested();
                    var (slot, address) = methods.Slots[i];
                    string name = names[slot];
                    ulong? size = findSize(name, address);
                    if (!size.HasValue)
                        return null;
                    result[i] = (address, size.Value, name);
                }

                foreach (var overload in methods.Overloads)
                {
                    cancellation.ThrowIfCancellationRequested();
                    string name = names[overload.slot];
                    if (findSize(name, overload.address).HasValue)
                        reader.RecordOverload(name, overload.parameters);
                }
                return result;
            }
            catch (Exception error) when (error is IOException || error is InvalidDataException ||
                error is UnauthorizedAccessException)
            {
                cancellation.ThrowIfCancellationRequested();
                return null;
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
