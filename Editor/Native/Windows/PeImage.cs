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

        public (ulong address, ulong size) DataSymbolInfo(string name)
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
            return (address, size);
        }

        public ulong? FunctionSize(string name, ulong address)
        {
            ulong? size = null;
            foreach (var symbol in symbols.Functions(name))
            {
                cancellation.ThrowIfCancellationRequested();
                uint rva = symbol.SymbolRva;
                if (rva == 0 || file.ImageBase + rva != address || symbol.SymbolName != name)
                    continue;
                if (size.HasValue)
                    return null;
                size = symbol.Length;
                if (size == 0)
                    return null;
                ValidateRange(address, size.Value);
            }
            return size;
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
                ValidateRange(address, size);
                yield return (address, size, name);
            }
        }

        public bool HasSharedAddress(ISet<ulong> addresses)
        {
            var registration = new Il2CppCodeRegistration(this);
            var seen = new HashSet<ulong>();
            var modules = registration.Modules;
            for (int i = 0; i < modules.Count; i++)
                if (ContainsDuplicate(registration.ModuleMethods(modules.Read(i))))
                    return true;
            return ContainsDuplicate(registration.GenericMethods);

            bool ContainsDuplicate(Il2CppPointerTable pointers)
            {
                for (int i = 0; i < pointers.Count; i++)
                {
                    if ((i & 1023) == 0)
                        cancellation.ThrowIfCancellationRequested();
                    ulong address = pointers.Read(i);
                    if (addresses.Contains(address) && !seen.Add(address))
                        return true;
                }
                return false;
            }
        }

        private void ValidateRange(ulong address, ulong size)
        {
            if (size > uint.MaxValue)
                throw new InvalidDataException("Invalid PDB function length.");
            file.FileOffset(address, (long)size, true);
        }

        public void ValidateFunction(ulong address) => file.FileOffset(address, 1, true);
        public long FileOffset(ulong address, long size, bool requireCode = false) => file.FileOffset(address, size, requireCode);
        public int ReadInt32(ulong address) => file.ReadInt32(address);
        public ulong ReadPointer(ulong address) => file.ReadPointer(address);
        public string ReadString(ulong address) => file.ReadString(address);
    }
}
#endif
