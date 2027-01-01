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
            var methods = RegisteredMethods.Read(image, reader, method, cancellation);
            return Resolve(image, methods, reader, cancellation);
        }

        internal SourceMethod[] Resolve(ElfImage image, RegisteredMethods methods, Il2CppMethodReader reader,
            CancellationToken cancellation = default)
        {
            cancellation.ThrowIfCancellationRequested();
            if (methods.Slots.Length == 0)
                return Array.Empty<SourceMethod>();

            var addresses = methods.Slots.Select(s => s.address).Distinct().ToArray();
            var requested = new HashSet<ulong>(addresses);
            requested.UnionWith(methods.Overloads.Select(o => o.address));
            var symbols = image.Functions(requested).ToLookup(f => f.address);
            foreach (var overload in methods.Overloads)
                if (symbols[overload.address].Count() == 1)
                    reader.RecordOverload(symbols[overload.address].First().name, overload.parameters);

            var functions = addresses.SelectMany(address => symbols[address]).ToArray();
            if (functions.Length == 0)
                return Array.Empty<SourceMethod>();

            var names = functions.Select(f => f.name).Distinct().ToArray();
            var units = FindUnits(Tools, reader.Build.Symbols, addresses.Where(symbols.Contains).ToArray(), cancellation);
            var bodies = reader.ReadBySymbols(names, units, methods.Definition, cancellation);
            if (bodies.Length > 0)
            {
                BuildId = image.BuildId;
                Functions = functions;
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
