using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;

namespace CodegenLens.Editor
{
    internal sealed class ElfImage : IRegistrationImage, IDisposable
    {
        private const int SymbolSize = 24;
        private const int RelocationSize = 24;
        private const int ObjectSymbol = 1;
        private const int FunctionSymbol = 2;
        private const int Arm64Relative = 1027;

        private readonly ElfFile library;
        private readonly ElfFile debug;
        private readonly ElfFile.Section symbols;
        private readonly ElfFile.Section strings;
        private readonly ElfFile.Section relocations;
        private readonly long relativeCount;
        private readonly CancellationToken cancellation;

        public string BuildId => library.BuildId;

        public ElfImage(string libraryPath, string debugPath, CancellationToken cancellation = default)
        {
            this.cancellation = cancellation;
            cancellation.ThrowIfCancellationRequested();
            library = new ElfFile(libraryPath);
            try
            {
                debug = new ElfFile(debugPath);
                if (library.BuildId != debug.BuildId)
                    throw new InvalidDataException("The library and debug file have different ELF build IDs.");

                symbols = debug.Symbols(SymbolSize);
                strings = debug.LinkedStrings(symbols);
                relocations = library.Relocations(RelocationSize);
                relativeCount = CountRelativeRelocations();
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        public void Dispose()
        {
            debug?.Dispose();
            library.Dispose();
        }

        public long FileOffset(ulong address, long size, bool requireCode = false) =>
            library.FileOffset(address, size, requireCode);

        public void ValidateFunction(ulong address)
        {
            if (address % 4 != 0)
                throw new InvalidDataException($"Unaligned ARM64 function address 0x{address:x}.");
            FileOffset(address, 4, requireCode: true);
        }

        public int ReadInt32(ulong address) => library.Data.ReadInt32(FileOffset(address, 4));

        public string ReadString(ulong address) => library.ReadString(address);

        public ulong DataSymbol(string name, ulong? expectedSize = null)
        {
            if (string.IsNullOrEmpty(name))
                throw new ArgumentException("Expected an ELF data symbol name.", nameof(name));

            byte[] bytes = Encoding.UTF8.GetBytes(name);
            ulong? match = null;
            foreach (long row in SymbolRows(ObjectSymbol))
            {
                if (!debug.MatchesString(strings, debug.Data.ReadUInt32(row), bytes))
                    continue;

                if (expectedSize.HasValue && debug.Data.ReadUInt64(row + 16) != expectedSize.Value)
                    throw new NotSupportedException($"Unexpected ELF size for {name}. Check the IL2CPP layout.");
                ulong address = debug.Data.ReadUInt64(row + 8);
                if (match.HasValue && match.Value != address)
                    throw new InvalidDataException($"Ambiguous ELF data symbol {name}.");
                match = address;
            }
            return match ?? throw new InvalidDataException($"Missing ELF data symbol {name}.");
        }

        public IEnumerable<(ulong address, ulong size, string name)> Functions(ISet<ulong> addresses) =>
            FindFunctions(addresses ?? throw new ArgumentNullException(nameof(addresses)), null);

        public IEnumerable<(ulong address, ulong size, string name)> Functions(string name) =>
            FindFunctions(null, Encoding.UTF8.GetBytes(name));

        private IEnumerable<(ulong address, ulong size, string name)> FindFunctions(ISet<ulong> addresses, byte[] name)
        {
            foreach (long row in SymbolRows(FunctionSymbol))
            {
                ulong address = debug.Data.ReadUInt64(row + 8);
                if (addresses != null && !addresses.Contains(address))
                    continue;
                uint offset = debug.Data.ReadUInt32(row);
                if (name != null && !debug.MatchesString(strings, offset, name))
                    continue;
                long size = debug.Data.ReadInt64(row + 16);
                FileOffset(address, size == 0 ? 1 : size, true);
                yield return (address, (ulong)size, debug.ReadString(strings, offset));
            }
        }

        private IEnumerable<long> SymbolRows(int type)
        {
            for (long row = symbols.Start; row < symbols.End; row += SymbolSize)
            {
                cancellation.ThrowIfCancellationRequested();
                if ((debug.Data.ReadByte(row + 4) & 15) == type && debug.Data.ReadUInt16(row + 6) != 0)
                    yield return row;
            }
        }

        private long CountRelativeRelocations()
        {
            ulong previous = 0;
            long count = 0;
            for (long row = relocations.Start; row < relocations.End; row += RelocationSize)
            {
                cancellation.ThrowIfCancellationRequested();
                if (library.Data.ReadUInt64(row + 8) != Arm64Relative)
                    break;
                ulong address = library.Data.ReadUInt64(row);
                if (count > 0 && address <= previous)
                    throw new NotSupportedException("Expected sorted ARM64 relative relocations.");
                previous = address;
                count++;
            }
            if (count == 0)
                throw new NotSupportedException("Missing leading ARM64 relative relocations.");
            return count;
        }

        public ulong ReadPointer(ulong address)
        {
            cancellation.ThrowIfCancellationRequested();
            long offset = FileOffset(address, 8);
            long low = 0;
            long high = relativeCount - 1;
            while (low <= high)
            {
                long middle = low + (high - low) / 2;
                long row = relocations.Start + middle * RelocationSize;
                ulong location = library.Data.ReadUInt64(row);
                if (location < address)
                    low = middle + 1;
                else if (location > address)
                    high = middle - 1;
                else
                    return library.Data.ReadUInt64(row + 16);
            }

            long remaining = relocations.Start + relativeCount * RelocationSize;
            for (long row = remaining; row < relocations.End; row += RelocationSize)
            {
                cancellation.ThrowIfCancellationRequested();
                if (library.Data.ReadUInt64(row) == address)
                    throw new NotSupportedException($"Unsupported ARM64 relocation at 0x{address:x}.");
            }
            if (library.Data.ReadUInt64(offset) != 0)
                throw new InvalidDataException($"Missing ELF pointer relocation at 0x{address:x}.");
            return 0;
        }
    }
}
