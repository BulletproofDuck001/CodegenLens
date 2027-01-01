using System;
using System.Collections.Generic;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Text;

namespace CodegenLens.Editor
{
    internal sealed class ElfFile : IDisposable
    {
        private const uint ElfMagic = 0x464C457F;
        private const ushort SharedObject = 3;
        private const ushort Aarch64 = 183;
        private const int HeaderSize = 64;
        private const int ProgramHeaderSize = 56;
        private const int SectionHeaderSize = 64;
        private const uint LoadSegment = 1;
        private const uint Executable = 1;
        private const uint SymbolTable = 2;
        private const uint StringTable = 3;
        private const uint Rela = 4;
        private const uint Note = 7;
        private const uint PackedRelocations = 19;
        private const uint AndroidRel = 0x60000001;
        private const uint AndroidRela = 0x60000002;
        private const uint AndroidRelr = 0x6fffff00;

        private readonly long length;
        private readonly long sectionHeaders;
        private readonly int sectionCount;
        private readonly Section sectionNames;
        private readonly List<(ulong address, long offset, long size, bool executable)> segments =
            new List<(ulong, long, long, bool)>();

        public readonly MemoryMappedViewAccessor Data;
        public readonly string BuildId;

        public ElfFile(string path)
        {
            using var stream = File.OpenRead(path);
            length = stream.Length;
            CheckRange(0, HeaderSize);
            using var mapping = MemoryMappedFile.CreateFromFile(stream, null, 0, MemoryMappedFileAccess.Read,
                HandleInheritability.None, true);
            Data = mapping.CreateViewAccessor(0, length, MemoryMappedFileAccess.Read);
            try
            {
                ValidateHeader();
                sectionHeaders = Data.ReadInt64(40);
                sectionCount = Data.ReadUInt16(60);
                CheckRange(sectionHeaders, sectionCount * SectionHeaderSize);
                sectionNames = ReadSection(Data.ReadUInt16(62), StringTable);
                BuildId = ReadBuildId();
                ReadSegments();
            }
            catch
            {
                Data.Dispose();
                throw;
            }
        }

        public void Dispose() => Data.Dispose();

        private void ValidateHeader()
        {
            if (!BitConverter.IsLittleEndian || Data.ReadUInt32(0) != ElfMagic ||
                Data.ReadByte(4) != 2 || Data.ReadByte(5) != 1 || Data.ReadByte(6) != 1 ||
                Data.ReadUInt16(16) != SharedObject || Data.ReadUInt16(18) != Aarch64)
                throw new InvalidDataException("Expected a little-endian ARM64 ELF64 shared library.");
            if (Data.ReadUInt32(20) != 1 || Data.ReadUInt16(52) != HeaderSize ||
                Data.ReadUInt16(54) != ProgramHeaderSize || Data.ReadUInt16(58) != SectionHeaderSize)
                throw new InvalidDataException("Unexpected ELF version or header size.");
        }

        private void CheckRange(long offset, long size)
        {
            if (offset < 0 || size < 0 || offset > length - size)
                throw new InvalidDataException("ELF data extends beyond the file.");
        }

        private void ReadSegments()
        {
            long header = Data.ReadInt64(32);
            int count = Data.ReadUInt16(56);
            CheckRange(header, count * ProgramHeaderSize);
            for (int i = 0; i < count; i++, header += ProgramHeaderSize)
            {
                if (Data.ReadUInt32(header) != LoadSegment)
                    continue;
                long offset = Data.ReadInt64(header + 8);
                ulong address = Data.ReadUInt64(header + 16);
                long size = Data.ReadInt64(header + 32);
                CheckRange(offset, size);
                if ((ulong)size > Data.ReadUInt64(header + 40) || address > ulong.MaxValue - (ulong)size)
                    throw new InvalidDataException("Invalid ELF load segment.");
                segments.Add((address, offset, size, (Data.ReadUInt32(header + 4) & Executable) != 0));
            }
        }

        public long FileOffset(ulong address, long size, bool requireCode) =>
            Locate(address, size, requireCode).offset;

        private (long offset, long available) Locate(ulong address, long size, bool requireCode)
        {
            foreach (var segment in segments)
            {
                if (requireCode && !segment.executable)
                    continue;
                if (address < segment.address || address - segment.address >= (ulong)segment.size)
                    continue;
                long distance = (long)(address - segment.address);
                long available = segment.size - distance;
                if (size > 0 && size <= available)
                    return (segment.offset + distance, available);
            }
            throw new InvalidDataException($"Address 0x{address:x} is outside the file-backed ELF segments.");
        }

        public readonly struct Section
        {
            public readonly long Start;
            public readonly long End;
            public readonly uint Link;

            public Section(long start, long size, uint link)
            {
                Start = start;
                End = start + size;
                Link = link;
            }
        }

        public Section Relocations(int entrySize)
        {
            for (int i = 1; i < sectionCount; i++)
            {
                uint type = Data.ReadUInt32(sectionHeaders + i * SectionHeaderSize + 4);
                if (type == PackedRelocations || type == AndroidRel || type == AndroidRela || type == AndroidRelr)
                    throw new NotSupportedException("Packed ELF relocations are unsupported.");
            }
            return FindSection(".rela.dyn", Rela, entrySize);
        }

        public Section Symbols(int entrySize) => FindSection(".symtab", SymbolTable, entrySize);

        private Section FindSection(string name, uint type, int entrySize = 0)
        {
            for (uint i = 1; i < sectionCount; i++)
            {
                long header = sectionHeaders + i * SectionHeaderSize;
                if (ReadString(sectionNames, Data.ReadUInt32(header)) == name)
                    return ReadSection(i, type, entrySize);
            }
            throw new InvalidDataException($"Missing ELF section {name}.");
        }

        public Section LinkedStrings(Section symbols) => ReadSection(symbols.Link, StringTable);

        private Section ReadSection(uint index, uint type, int entrySize = 0)
        {
            if (index >= sectionCount)
                throw new InvalidDataException("Invalid ELF section index.");
            long header = sectionHeaders + index * SectionHeaderSize;
            long start = Data.ReadInt64(header + 24);
            long size = Data.ReadInt64(header + 32);
            CheckRange(start, size);
            if (Data.ReadUInt32(header + 4) != type ||
                (entrySize != 0 && (Data.ReadInt64(header + 56) != entrySize || size % entrySize != 0)))
                throw new InvalidDataException("Unexpected ELF section type or entry size.");
            return new Section(start, size, Data.ReadUInt32(header + 40));
        }

        private string ReadBuildId()
        {
            var note = FindSection(".note.gnu.build-id", Note);
            long start = note.Start;
            if (note.End - start < 16 || Data.ReadUInt32(start) != 4 || Data.ReadUInt32(start + 8) != 3 ||
                Data.ReadUInt32(start + 12) != 0x00554E47)
                throw new InvalidDataException("Missing GNU build ID.");
            int size = Data.ReadInt32(start + 4);
            if (size <= 0 || size > 128 || size > note.End - start - 16)
                throw new InvalidDataException("Invalid ELF build ID size.");
            return BitConverter.ToString(Bytes(start + 16, size)).Replace("-", "").ToLowerInvariant();
        }

        public bool MatchesString(Section table, uint offset, byte[] name)
        {
            long start = StringOffset(table, offset);
            if (name.Length >= table.End - start)
                return false;
            for (int i = 0; i < name.Length; i++)
                if (Data.ReadByte(start + i) != name[i])
                    return false;
            return Data.ReadByte(start + name.Length) == 0;
        }

        private static long StringOffset(Section table, uint offset)
        {
            if (offset >= table.End - table.Start)
                throw new InvalidDataException("Invalid ELF string offset.");
            return table.Start + offset;
        }

        public string ReadString(Section table, uint offset)
        {
            long start = StringOffset(table, offset);
            return ReadString(start, table.End - start);
        }

        public string ReadString(ulong address)
        {
            var location = Locate(address, 1, false);
            return ReadString(location.offset, location.available);
        }

        private string ReadString(long start, long available)
        {
            int limit = (int)Math.Min(available, 65536);
            for (int i = 0; i < limit; i++)
                if (Data.ReadByte(start + i) == 0)
                    return Encoding.UTF8.GetString(Bytes(start, i));
            throw new InvalidDataException("Unterminated ELF string.");
        }

        private byte[] Bytes(long start, int count)
        {
            var bytes = new byte[count];
            if (count > 0 && Data.ReadArray(start, bytes, 0, count) != count)
                throw new EndOfStreamException();
            return bytes;
        }
    }
}
