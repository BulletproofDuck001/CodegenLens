#if UNITY_EDITOR_WIN
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;

namespace CodegenLens.Editor
{
    internal sealed class PeImage : IRegistrationImage
    {
        private readonly PeFile file;
        private readonly DiaSession symbols;
        private readonly CancellationToken cancellation;

        public PeImage(PeFile file, DiaSession symbols, CancellationToken cancellation)
        {
            this.file = file;
            this.symbols = symbols;
            this.cancellation = cancellation;
        }

        public ulong DataSymbol(string name, ulong? expectedSize = null)
        {
            const int data = 7;
            const int publicSymbol = 10;
            ulong address = 0;
            ulong size = 0;
            foreach (int tag in new[] { data, publicSymbol })
            {
                foreach (var symbol in symbols.Symbols(name, tag))
                {
                    cancellation.ThrowIfCancellationRequested();
                    uint rva = symbol.SymbolRva;
                    if (rva == 0 || symbol.SymbolName != name)
                        continue;
                    ulong candidate = file.Address(rva);
                    if (address != 0 && candidate != address)
                        throw new InvalidDataException($"Ambiguous PDB symbol for {name}.");
                    ulong length = symbol.Length;
                    if (length != 0)
                    {
                        if (size != 0 && size != length)
                            throw new InvalidDataException($"Conflicting PDB sizes for {name}.");
                        size = length;
                    }
                    address = candidate;
                }
            }
            if (address == 0)
                throw new InvalidDataException($"The native PDB has no address for {name}.");
            if (expectedSize.HasValue && size != expectedSize.Value)
                throw new NotSupportedException($"Unsupported Windows layout for {name}.");
            return address;
        }

        public IEnumerable<(ulong address, ulong size, string name)> Functions(ISet<ulong> addresses)
        {
            foreach (var symbol in symbols.Functions(null))
            {
                cancellation.ThrowIfCancellationRequested();
                uint rva = symbol.SymbolRva;
                if (rva == 0 || !addresses.Contains(file.ImageBase + rva))
                    continue;

                ulong size = symbol.Length;
                string name = symbol.SymbolName;
                if (size == 0 || name.Length == 0)
                    continue;
                ulong address = file.Address(rva);
                if (size > uint.MaxValue)
                    throw new InvalidDataException("Invalid PDB function length.");
                file.FileOffset(address, (long)size, true);
                yield return (address, size, name);
            }
        }

        public void ValidateFunction(ulong address) => file.FileOffset(address, 1, true);
        public long FileOffset(ulong address, long size, bool requireCode = false) => file.FileOffset(address, size, requireCode);
        public int ReadInt32(ulong address) => file.ReadInt32(address);
        public ulong ReadPointer(ulong address) => file.ReadPointer(address);
        public string ReadString(ulong address) => file.ReadString(address);
    }
}
#endif
