using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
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
            return ReadBodies(image, reader, methods, cancellation);
        }

        internal SourceMethod[] Resolve(ElfImage image, IEnumerable<ulong?> addresses, Il2CppMethodReader reader,
            int? definition = null, CancellationToken cancellation = default)
        {
            cancellation.ThrowIfCancellationRequested();
            return ReadBodies(image, reader, new RegisteredMethods(image, reader, addresses, definition), cancellation);
        }

        private SourceMethod[] ReadBodies(ElfImage image, Il2CppMethodReader reader, RegisteredMethods methods,
            CancellationToken cancellation)
        {
            if (methods.Names.Length == 0)
                return Array.Empty<SourceMethod>();

            var units = FindUnits(Tools, reader.Build.Symbols, methods.Addresses, cancellation);
            var bodies = reader.ReadBySymbols(methods.Names, units, methods.Definition, cancellation);
            if (bodies.Length > 0)
            {
                BuildId = image.BuildId;
                Functions = methods.Functions;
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
