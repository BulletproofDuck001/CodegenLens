using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;

namespace CodegenLens.Editor
{
    internal sealed class ElfBinaryReader : IBinaryReader
    {
        private readonly ILlvmTools tools;
        private readonly BuildLayout build;
        private readonly string elfClass;
        private readonly string machine;
        private readonly string target;
        private readonly ElfCppResolver resolver;

        public ElfBinaryReader(ILlvmTools tools, BuildLayout build, string elfClass, string machine, string target,
            ElfCppResolver resolver = null)
        {
            this.tools = tools;
            this.build = build;
            this.elfClass = elfClass;
            this.machine = machine;
            this.target = target;
            this.resolver = resolver;
        }

        public NativeBinaryInfo Inspect(CancellationToken cancellation)
        {
            string library = build.Library;
            string symbols = build.Symbols;
            build.RequireNativeFiles(target);
            var binary = ReadHeader(library, cancellation);
            var debug = ReadHeader(symbols, cancellation);
            if (binary.id != debug.id)
                throw new InvalidDataException($"ELF build IDs differ. Supply matching {Path.GetFileName(symbols)} and {Path.GetFileName(library)} in {Path.GetDirectoryName(library)}.");

            if (resolver?.BuildId != null && resolver.BuildId != binary.id)
                throw new InvalidDataException("The Android build changed. Reselect the method to refresh its native addresses.");

            string description = $"{library}\nSymbols: {Path.GetFileName(symbols)}\nELF build ID: {binary.id}";
            return new NativeBinaryInfo(description, debug.sections.Contains(".symtab"),
                debug.sections.Contains(".debug_info"), debug.sections.Contains(".debug_line"));
        }

        private (string id, string sections) ReadHeader(string path, CancellationToken cancellation)
        {
            string output = string.Join("\n", tools.Run("llvm-readelf", cancellation, "-h", "-n", "-S", path));
            if (Regex.Match(output, @"Class:\s+(\S+)").Groups[1].Value != elfClass ||
                Regex.Match(output, @"Machine:\s+([^\r\n]+)").Groups[1].Value.Trim() != machine)
                throw new InvalidDataException($"{path} is not a {target} ELF file.");
            string id = Regex.Match(output, @"Build ID:\s+([0-9a-fA-F]+)").Groups[1].Value;
            if (id.Length == 0)
                throw new InvalidDataException($"Cannot verify the ELF build ID of {path}.");
            return (id, output);
        }

        public IEnumerable<NativeCopy> ReadSymbols(SourceMethod[] bodies, CancellationToken cancellation)
        {
            if (resolver?.BuildId != null)
            {
                foreach (var function in resolver.Functions)
                {
                    cancellation.ThrowIfCancellationRequested();
                    var body = bodies.FirstOrDefault(item => item.Identifier == function.name);
                    if (body == null || function.size == 0)
                        continue;
                    var copy = new NativeCopy(body, false, null);
                    copy.Add(function.address, function.address + function.size);
                    yield return copy;
                }
                yield break;
            }

            var names = bodies.Select(body => body.Identifier + " ").ToArray();
            foreach (string line in tools.Run("llvm-nm", cancellation, "--no-sort", "--defined-only", "--format=posix", "-S", build.Symbols))
            {
                int index = 0;
                while (index < names.Length && !line.StartsWith(names[index], StringComparison.Ordinal))
                    index++;
                if (index == names.Length)
                    continue;

                string[] fields = line.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                if (fields.Length != 4 || !"tTwW".Contains(fields[1]))
                    continue;
                var copy = new NativeCopy(bodies[index], false, null);
                ulong start = Convert.ToUInt64(fields[2], 16);
                copy.Add(start, start + Convert.ToUInt64(fields[3], 16));
                if (copy.Ranges.Count > 0)
                    yield return copy;
            }
        }
    }
}
