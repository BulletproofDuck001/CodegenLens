#if UNITY_EDITOR_WIN
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

namespace CodegenLens.Editor
{
    internal sealed class PeBinaryReader : IBinaryReader
    {
        private readonly BuildLayout build;
        private readonly PeCppResolver resolver;
        private Guid pdbGuid;
        private uint pdbAge;

        public string Library => build.Library;
        public ulong ImageBase { get; private set; }
        public VisualCppTools Tools { get; private set; }

        public PeBinaryReader(BuildLayout build, PeCppResolver resolver = null)
        {
            this.build = build;
            this.resolver = resolver;
        }

        public NativeBinaryInfo Inspect(CancellationToken cancellation)
        {
            build.RequireNativeFiles(CodegenTarget.Windows.Label);
            using var file = new PeFile(build.Library);
            ImageBase = file.ImageBase;
            pdbGuid = file.PdbGuid;
            pdbAge = file.PdbAge;
            if (resolver?.Functions != null && (resolver.PdbGuid != pdbGuid || resolver.PdbAge != pdbAge ||
                resolver.ImageBase != ImageBase))
                throw new InvalidDataException("The Windows build changed during lookup. Reselect the method.");

            Tools = resolver?.Tools ?? VisualCppTools.Locate(cancellation);
            string description = $"{Library}\nSymbols: {Path.GetFileName(build.Symbols)}\nPDB GUID: {pdbGuid}, age {pdbAge}";
            if (resolver?.SharedAddresses == true)
                description += "\nMultiple methods share native code. The PDB may only record lines for one of them.";
            return new NativeBinaryInfo(description, false, true, true);
        }

        public DiaSession OpenSymbols() => new DiaSession(Tools.Dia, build.Symbols, pdbGuid, pdbAge);

        public bool MatchesRegistration(string name, uint rva)
        {
            var functions = resolver?.Functions;
            return functions == null || Il2CppMethodReader.IsInline(name) ||
                functions.Any(function => function.name == name && function.address == ImageBase + rva);
        }

        public IEnumerable<NativeCopy> ReadSymbols(SourceMethod[] bodies, CancellationToken cancellation) =>
            Array.Empty<NativeCopy>();
    }
}
#endif
