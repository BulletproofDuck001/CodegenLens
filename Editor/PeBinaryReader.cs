#if UNITY_EDITOR_WIN
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;

namespace CodegenExplorer.Editor
{
    internal sealed class PeBinaryReader : IBinaryReader
    {
        private readonly BuildLayout build;
        private Guid pdbGuid;
        private uint pdbAge;

        public string Library => build.Library;
        public ulong ImageBase { get; private set; }
        public VisualCppTools Tools { get; private set; }

        public PeBinaryReader(BuildLayout build)
        {
            this.build = build;
        }

        public NativeBinaryInfo Inspect(CancellationToken cancellation)
        {
            build.RequireNativeFiles(CodegenTarget.Windows.Label);
            using var stream = File.OpenRead(build.Library);
            using var reader = new BinaryReader(stream);
            ReadHeaders(reader);
            Tools = VisualCppTools.Locate(cancellation);
            string description = $"{Library}\nSymbols: {Path.GetFileName(build.Symbols)}\nPDB GUID: {pdbGuid}, age {pdbAge}";
            return new NativeBinaryInfo(description, false, true, true);
        }

        public DiaSession OpenSymbols() => new DiaSession(Tools.Dia, build.Symbols, pdbGuid, pdbAge);

        private void ReadHeaders(BinaryReader reader)
        {
            var stream = reader.BaseStream;
            if (reader.ReadUInt16() != 0x5a4d)
                throw new InvalidDataException("GameAssembly.dll is not a Windows executable image.");
            stream.Position = 0x3c;
            long pe = reader.ReadUInt32();
            stream.Position = pe;
            if (reader.ReadUInt32() != 0x4550 || reader.ReadUInt16() != 0x8664)
                throw new InvalidDataException("Expected a Windows x86-64 GameAssembly.dll. Rebuild this project for Windows with Intel 64-bit and IL2CPP.");

            int count = reader.ReadUInt16();
            stream.Position = pe + 20;
            int optionalSize = reader.ReadUInt16();
            long optional = pe + 24;
            stream.Position = optional;
            if (reader.ReadUInt16() != 0x20b || optionalSize < 168)
                throw new InvalidDataException("Invalid PE32+ optional header.");
            stream.Position = optional + 24;
            ImageBase = reader.ReadUInt64();
            stream.Position = optional + 112 + 6 * 8;
            uint debugRva = reader.ReadUInt32();
            uint debugSize = reader.ReadUInt32();
            for (int i = 0; i < count; i++)
            {
                stream.Position = optional + optionalSize + i * 40 + 12;
                uint rva = reader.ReadUInt32();
                uint size = reader.ReadUInt32();
                uint raw = reader.ReadUInt32();
                if (debugRva < rva || (long)debugRva - rva + debugSize > size)
                    continue;

                long offset = (long)raw + debugRva - rva;
                for (long entry = offset; entry + 28 <= offset + debugSize; entry += 28)
                {
                    stream.Position = entry + 12;
                    if (reader.ReadUInt32() != 2 || reader.ReadUInt32() < 24)
                        continue;
                    stream.Position = entry + 24;
                    stream.Position = reader.ReadUInt32();
                    if (reader.ReadUInt32() != 0x53445352)
                        continue;
                    pdbGuid = new Guid(reader.ReadBytes(16));
                    pdbAge = reader.ReadUInt32();
                    return;
                }
            }
            throw new InvalidDataException("GameAssembly.dll has no CodeView PDB identity.");
        }

        public IEnumerable<NativeCopy> ReadSymbols(SourceMethod[] bodies, CancellationToken cancellation) =>
            Array.Empty<NativeCopy>();
    }
}
#endif
