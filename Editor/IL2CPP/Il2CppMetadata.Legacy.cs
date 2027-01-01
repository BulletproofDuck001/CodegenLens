using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Mono.Cecil;

namespace CodegenLens.Editor
{
    internal sealed partial class Il2CppMetadata
    {
        private int ReadLegacyHeader(long length)
        {
            if (Version != 27 && Version != 29 && Version != 31 && Version != 39)
                throw new NotSupportedException($"Unsupported IL2CPP metadata version {Version}.");

            int recordSize = Version == 39 ? 12 : 8;
            if (length < 8 + 31 * recordSize)
                throw new InvalidDataException("Truncated IL2CPP metadata header.");
            int headerSize = data.ReadInt32(8);
            if (headerSize != 8 + 31 * recordSize)
                throw new InvalidDataException("Invalid IL2CPP metadata header size.");

            Table ReadSection(int index, int stride)
            {
                int row = 8 + index * recordSize;
                int start = data.ReadInt32(row);
                int size = data.ReadInt32(row + 4);
                int count = Version == 39 ? data.ReadInt32(row + 8) : size / stride;
                if (start < headerSize || size <= 0 || start > length - size || count <= 0 ||
                    (stride != 1 && (size % count != 0 || (Version != 39 && size / count != stride))))
                    throw new InvalidDataException($"Invalid IL2CPP metadata section {index}.");
                return new Table(start, size, count);
            }

            sections[(int)Section.Strings] = ReadSection(2, 1);
            sections[(int)Section.Methods] = ReadSection(5, Version == 31 ? 36 : 32);
            sections[(int)Section.Types] = ReadSection(19, 88);
            var table = ReadSection(20, 40);
            sections[(int)Section.Images] = table;
            int width = Version == 39 ? Width(Types.Count) : 4;
            table.RequireStride(32 + 2 * width);
            if (Methods.Stride < 4 + width + 12 || Types.Stride < 8 ||
                Strings.Start + Strings.Size > Methods.Start || Methods.Start + Methods.Size > Types.Start ||
                Types.Start + Types.Size > table.Start)
                throw new InvalidDataException("Invalid legacy IL2CPP definition tables.");
            return width;
        }

        public int LinkedSlot(MethodDefinition method)
        {
            if (Version != 27)
                throw new NotSupportedException("Expected Unity 2020.3 metadata.");
            var image = images.SingleOrDefault(item => item.name == method.Module.Name);
            int owner = -1;
            int declaringType = -1;
            foreach (var type in DeclaringTypes(method.DeclaringType))
            {
                int match = -1;
                for (int i = image.firstType; i < image.firstType + image.typeCount; i++)
                {
                    long row = Types.Row(i);
                    if (data.ReadInt32(row + 12) != owner || Name(row) != type.Name || Name(row + 4) != type.Namespace)
                        continue;
                    if (match >= 0)
                        throw new InvalidDataException("Ambiguous declaring type in Unity 2020.3 metadata.");
                    match = i;
                }
                if (match < 0)
                    throw new InvalidDataException("The declaring type was stripped from this player.");
                declaringType = match;
                owner = data.ReadInt32(Types.Row(match) + 8);
            }

            var siblings = method.DeclaringType.Methods.Where(m => m.Name == method.Name &&
                m.Parameters.Count == method.Parameters.Count && m.HasGenericParameters == method.HasGenericParameters).ToList();
            int ordinal = siblings.IndexOf(method);
            int found = 0;
            int slot = -1;
            long typeRow = Types.Row(declaringType);
            int start = data.ReadInt32(typeRow + 36);
            int count = data.ReadUInt16(typeRow + 64);
            if (start < image.firstMethod || start > FirstMethod(image.firstType + image.typeCount) - count)
                throw new InvalidDataException("Invalid linked method range in Unity 2020.3 metadata.");
            for (int i = start; i < start + count; i++)
            {
                long row = Methods.Row(i);
                if (data.ReadInt32(row + 4) != declaringType || data.ReadUInt16(row + 30) != method.Parameters.Count ||
                    (data.ReadInt32(row + 16) >= 0) != method.HasGenericParameters || Name(row) != method.Name)
                    continue;
                uint token = data.ReadUInt32(row + 20);
                if (token != 0x06000001u + (i - image.firstMethod))
                    throw new InvalidDataException("Unexpected linked method token in Unity 2020.3 metadata.");
                if (found++ == ordinal)
                    slot = i - image.firstMethod;
            }
            if (found != siblings.Count || slot < 0)
                throw new InvalidDataException("The method was stripped or its overloads cannot be distinguished.");
            return slot;
        }

        private static IEnumerable<TypeDefinition> DeclaringTypes(TypeDefinition type)
        {
            if (type.DeclaringType != null)
                foreach (var parent in DeclaringTypes(type.DeclaringType))
                    yield return parent;
            yield return type;
        }

        private int FirstMethod(int firstType)
        {
            int low = 0;
            int high = Methods.Count;
            while (low < high)
            {
                int mid = low + (high - low) / 2;
                if (ReadIndex(Methods.Row(mid) + 4, typeWidth) < firstType)
                    low = mid + 1;
                else
                    high = mid;
            }
            return low;
        }
    }
}
