#if UNITY_EDITOR_WIN
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Text;

namespace CodegenLens.Editor
{
    internal sealed class PeFile : IDisposable
    {
        private const int SectionSize = 40;
        private const int DebugEntrySize = 28;
        private const uint Executable = 0x20000000;

        private readonly MemoryMappedViewAccessor data;
        private readonly List<(uint rva, uint offset, uint size, bool code)> sections =
            new List<(uint, uint, uint, bool)>();
        private readonly uint imageSize;

        public readonly ulong ImageBase;
        public readonly Guid PdbGuid;
        public readonly uint PdbAge;

        public PeFile(string path)
        {
            using var stream = File.OpenRead(path);
            if (stream.Length < 64)
                throw new InvalidDataException("Truncated Windows image header.");
            using var mapping = MemoryMappedFile.CreateFromFile(stream, null, 0, MemoryMappedFileAccess.Read,
                HandleInheritability.None, true);
            data = mapping.CreateViewAccessor(0, stream.Length, MemoryMappedFileAccess.Read);
            try
            {
                long pe = data.ReadUInt32(0x3c);
                CheckRange(pe, 24);
                if (data.ReadUInt16(0) != 0x5a4d || data.ReadUInt32(pe) != 0x4550 ||
                    data.ReadUInt16(pe + 4) != 0x8664)
                    throw new InvalidDataException("Expected a Windows x86-64 GameAssembly.dll.");

                int count = data.ReadUInt16(pe + 6);
                int optionalSize = data.ReadUInt16(pe + 20);
                long optional = pe + 24;
                CheckRange(optional, optionalSize + count * SectionSize);
                if (optionalSize < 168 || data.ReadUInt16(optional) != 0x20b || data.ReadUInt32(optional + 108) < 7)
                    throw new InvalidDataException("Expected a PE32+ image with a debug directory.");
                ImageBase = data.ReadUInt64(optional + 24);
                imageSize = data.ReadUInt32(optional + 56);
                if (imageSize == 0 || ImageBase > ulong.MaxValue - imageSize)
                    throw new InvalidDataException("Invalid PE image address range.");

                for (int i = 0; i < count; i++)
                {
                    long header = optional + optionalSize + i * SectionSize;
                    uint rva = data.ReadUInt32(header + 12);
                    uint size = data.ReadUInt32(header + 16);
                    uint offset = data.ReadUInt32(header + 20);
                    if (size == 0)
                        continue;
                    CheckRange(offset, size);
                    if ((ulong)rva + size > imageSize)
                        throw new InvalidDataException("PE section extends beyond the image.");
                    sections.Add((rva, offset, size, (data.ReadUInt32(header + 36) & Executable) != 0));
                }

                long debug = optional + 112 + 6 * 8;
                (PdbGuid, PdbAge) = ReadIdentity(data.ReadUInt32(debug), data.ReadUInt32(debug + 4));
            }
            catch
            {
                data.Dispose();
                throw;
            }
        }

        public void Dispose() => data.Dispose();

        private void CheckRange(long start, long size)
        {
            if (start < 0 || size < 0 || start > data.Capacity - size)
                throw new InvalidDataException("PE data extends beyond the file.");
        }

        private (Guid guid, uint age) ReadIdentity(uint rva, uint size)
        {
            long start = FileOffset(Address(rva), size);
            for (long entry = start; entry + DebugEntrySize <= start + size; entry += DebugEntrySize)
            {
                if (data.ReadUInt32(entry + 12) != 2 || data.ReadUInt32(entry + 16) < 24)
                    continue;
                long record = data.ReadUInt32(entry + 24);
                CheckRange(record, 24);
                if (data.ReadUInt32(record) != 0x53445352)
                    continue;
                var bytes = new byte[16];
                data.ReadArray(record + 4, bytes, 0, bytes.Length);
                return (new Guid(bytes), data.ReadUInt32(record + 20));
            }
            throw new InvalidDataException("GameAssembly.dll has no CodeView PDB identity.");
        }

        public ulong Address(uint rva)
        {
            if (rva >= imageSize)
                throw new InvalidDataException("PDB address is outside GameAssembly.dll.");
            return ImageBase + rva;
        }

        public long FileOffset(ulong address, long size, bool requireCode = false) =>
            Locate(address, size, requireCode).offset;

        private (long offset, long available) Locate(ulong address, long size, bool requireCode)
        {
            foreach (var section in sections)
            {
                ulong start = ImageBase + section.rva;
                if (address < start || size < 0 || size > section.size || (requireCode && !section.code))
                    continue;
                ulong delta = address - start;
                if (delta <= (ulong)(section.size - size))
                    return (section.offset + (long)delta, section.size - (long)delta);
            }
            throw new InvalidDataException($"Address 0x{address:x} is outside the expected PE sections.");
        }

        public int ReadInt32(ulong address) => data.ReadInt32(FileOffset(address, 4));

        public ulong ReadPointer(ulong address)
        {
            ulong value = data.ReadUInt64(FileOffset(address, 8));
            if (value != 0 && (value < ImageBase || value - ImageBase >= imageSize))
                throw new InvalidDataException("Pointer outside GameAssembly.dll.");
            return value;
        }

        public string ReadString(ulong address)
        {
            var (offset, available) = Locate(address, 1, false);
            int length = 0;
            while (length < Math.Min(available, 4096))
            {
                if (data.ReadByte(offset + length) == 0)
                {
                    var bytes = new byte[length];
                    data.ReadArray(offset, bytes, 0, length);
                    return Encoding.UTF8.GetString(bytes);
                }
                length++;
            }
            throw new InvalidDataException("Unterminated IL2CPP module name in GameAssembly.dll.");
        }
    }
}
#endif
