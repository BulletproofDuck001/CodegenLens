using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading;

namespace CodegenLens.Editor
{
    internal static class ElfCppResolver
    {
        public static SourceMethod[] Resolve(ElfImage image, IEnumerable<ulong?> addresses,
            Il2CppMethodReader reader, ILlvmTools tools, int? definition = null, CancellationToken cancellation = default)
        {
            cancellation.ThrowIfCancellationRequested();
            var targets = addresses.Select(address => address.GetValueOrDefault())
                .Where(address => address != 0).Distinct().ToArray();
            if (targets.Length == 0)
                return Array.Empty<SourceMethod>();

            var functions = image.Functions(new HashSet<ulong>(targets)).ToLookup(f => f.address, f => f.name);
            var symbols = targets.SelectMany(address => functions[address]).Distinct().ToArray();
            if (symbols.Length == 0)
                return Array.Empty<SourceMethod>();

            var units = FindUnits(tools, reader.Build.Symbols, targets, cancellation);
            return reader.ReadBySymbols(symbols, units, definition, cancellation);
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
