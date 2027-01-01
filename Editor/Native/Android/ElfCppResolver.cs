using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading;
using Mono.Cecil;

namespace CodegenLens.Editor
{
    internal sealed class ElfCppResolver : IBinaryMethodResolver
    {
        public readonly ILlvmTools Tools;
        public string BuildId { get; private set; }
        public (ulong address, ulong size, string name)[] Functions { get; private set; }

        public ElfCppResolver(ILlvmTools tools)
        {
            Tools = tools;
        }

        public SourceMethod[] Resolve(Il2CppMethodReader reader, MethodDefinition method, CancellationToken cancellation)
        {
            BuildId = null;
            Functions = null;
            var build = reader.Build;
            build.RequireNativeFiles("Android ARM64");
            using var image = new ElfImage(build.Library, build.Symbols, cancellation);
            if (method.HasGenericParameters || method.DeclaringType.HasGenericParameters)
            {
                if (!File.Exists(build.Metadata))
                    throw new FileNotFoundException("Generic registration needs global-metadata.dat from this build.");

                using var metadata = new Il2CppMetadata(build.Metadata);
                var resolver = new GenericMethodResolver(image, metadata);
                var addresses = resolver.Resolve(method, cancellation).Select(row => row.address);
                return Resolve(image, addresses, reader, metadata.FindDefinition(method), cancellation);
            }

            var ordinary = new OrdinaryMethodResolver(image, method.Module);
            var overloads = new Dictionary<ulong, int>();
            foreach (var sibling in method.DeclaringType.Methods)
            {
                if (sibling == method || sibling.Name != method.Name || sibling.HasGenericParameters)
                    continue;
                var address = ordinary.Resolve(sibling);
                if (address.HasValue)
                    overloads[address.Value] = sibling.Parameters.Count;
            }
            return Resolve(image, new[] { ordinary.Resolve(method) }, reader, null, cancellation, overloads);
        }

        internal SourceMethod[] Resolve(ElfImage image, IEnumerable<ulong?> addresses, Il2CppMethodReader reader,
            int? definition = null, CancellationToken cancellation = default, Dictionary<ulong, int> overloads = null)
        {
            cancellation.ThrowIfCancellationRequested();
            var targets = addresses.Select(address => address.GetValueOrDefault())
                .Where(address => address != 0).Distinct().ToArray();
            if (targets.Length == 0)
                return Array.Empty<SourceMethod>();

            var requested = new HashSet<ulong>(targets);
            if (overloads != null)
                requested.UnionWith(overloads.Keys);
            var functions = image.Functions(requested).ToLookup(f => f.address);
            if (overloads != null)
                foreach (var pair in overloads)
                    foreach (var function in functions[pair.Key])
                        reader.RecordOverload(function.name, pair.Value);

            var selected = targets.SelectMany(address => functions[address]).ToArray();
            var symbols = selected.Select(f => f.name).Distinct().ToArray();
            if (symbols.Length == 0)
                return Array.Empty<SourceMethod>();

            var units = FindUnits(Tools, reader.Build.Symbols, targets, cancellation);
            var bodies = reader.ReadBySymbols(symbols, units, definition, cancellation);
            if (bodies.Length > 0)
            {
                BuildId = image.BuildId;
                Functions = selected;
            }
            return bodies;
        }

        private static ISet<string> FindUnits(ILlvmTools tools, string debug, ulong[] targets,
            CancellationToken cancellation)
        {
            var units = new HashSet<string>(StringComparer.Ordinal);
            if (tools == null)
                return units;

            const int batch = 1024;
            try
            {
                for (int start = 0; start < targets.Length; start += batch)
                {
                    cancellation.ThrowIfCancellationRequested();
                    var args = new List<string> { "-is", "-e", debug };
                    for (int i = start; i < Math.Min(start + batch, targets.Length); i++)
                        args.Add($"0x{targets[i]:x}");

                    foreach (string location in tools.Run("llvm-addr2line", cancellation, args.ToArray()))
                    {
                        int end = location.LastIndexOf(".cpp:", StringComparison.Ordinal);
                        if (end >= 0)
                            units.Add(location.Substring(0, end + 4));
                    }
                }
            }
            catch (Exception error) when (error is InvalidOperationException || error is FileNotFoundException ||
                error is Win32Exception || error is InvalidDataException || error is TimeoutException)
            {
                cancellation.ThrowIfCancellationRequested();
            }
            return units;
        }
    }
}
