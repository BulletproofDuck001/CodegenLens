using System.IO;

namespace CodegenLens.Editor
{
    internal readonly struct Il2CppPointerTable
    {
        private const int PointerSize = 8;

        private readonly ElfImage image;
        private readonly ulong start;
        public readonly int Count;

        public Il2CppPointerTable(ElfImage image, ulong countField)
        {
            this.image = image;
            Count = image.ReadInt32(countField);
            start = image.ReadPointer(countField + PointerSize);
            if (Count < 0 || (Count > 0 && start == 0))
                throw new InvalidDataException("Invalid IL2CPP pointer table.");
            if (Count > 0)
                image.FileOffset(start, (long)Count * PointerSize);
        }

        public ulong Read(int slot)
        {
            if (slot < 0 || slot >= Count)
                throw new InvalidDataException($"Slot {slot} is outside the IL2CPP table of {Count} entries.");
            return image.ReadPointer(start + (ulong)slot * PointerSize);
        }

        public ulong? ReadFunction(int slot)
        {
            ulong address = Read(slot);
            if (address == 0)
                return null;
            if (address % 4 != 0)
                throw new InvalidDataException($"Unaligned ARM64 function address 0x{address:x}.");
            image.FileOffset(address, 4, requireCode: true);
            return address;
        }
    }
}
