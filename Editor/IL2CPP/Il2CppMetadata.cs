using System;
using System.Collections.Generic;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Text;
using System.Threading;
using Mono.Cecil;

namespace CodegenLens.Editor
{
    internal sealed partial class Il2CppMetadata : IDisposable
    {
        private const int CurrentVersion = 112;
        public readonly int Version;
        public bool UsesNativeTables => Version != CurrentVersion;
        public int MethodCount => Methods.Count;
        private const int SectionCount = 45;
        private const int SectionSize = 12;
        private const int HeaderSize = 8 + SectionCount * SectionSize;
        private const int FixedMethodBytes = 14;
        private const int FixedImageBytes = 56;

        private enum Section
        {
            Strings = 2,
            Methods = 6,
            Parameters = 11,
            GenericContainers = 15,
            Types = 20,
            Images = 23,
            TypeSpecs = 34,
            MethodSpecs = 35,
            CombinedSpecs = 36,
            Registrations = 37,
            RegistrationsWithAdjustor = 38
        }

        private readonly MemoryMappedViewAccessor data;
        private readonly Table[] sections = new Table[SectionCount];
        private readonly (string name, int firstType, int typeCount, int firstMethod)[] images;
        private readonly int typeWidth;
        private readonly int methodWidth;

        private Table Strings => sections[(int)Section.Strings];
        private Table Methods => sections[(int)Section.Methods];
        private Table Types => sections[(int)Section.Types];

        public Il2CppMetadata(string path)
        {
            using var stream = File.OpenRead(path);
            if (stream.Length < 8)
                throw new InvalidDataException("Truncated IL2CPP metadata header.");
            using var mapping = MemoryMappedFile.CreateFromFile(stream, null, 0, MemoryMappedFileAccess.Read,
                HandleInheritability.None, true);
            data = mapping.CreateViewAccessor(0, stream.Length, MemoryMappedFileAccess.Read);
            try
            {
                if (!BitConverter.IsLittleEndian || data.ReadUInt32(0) != 0xFAB11BAF)
                    throw new InvalidDataException("Invalid IL2CPP metadata signature.");
                Version = data.ReadInt32(4);
                if (UsesNativeTables)
                {
                    typeWidth = ReadLegacyHeader(stream.Length);
                    var legacyImages = sections[(int)Section.Images];
                    images = new (string, int, int, int)[legacyImages.Count];
                    ReadImages(legacyImages);
                    return;
                }

                ReadHeader(stream.Length);
                typeWidth = Width(Types.Count);
                methodWidth = Width(Methods.Count);
                Methods.RequireStride(FixedMethodBytes + typeWidth + Width(sections[(int)Section.Parameters].Count) +
                    Width(sections[(int)Section.GenericContainers].Count));
                if (Types.Count == 0 || Types.Stride < 8 || Types.Size % Types.Count != 0)
                    throw new InvalidDataException("Invalid IL2CPP type definition table.");
                var table = sections[(int)Section.Images];
                table.RequireStride(FixedImageBytes + 3 * typeWidth + 2 * methodWidth);
                images = new (string, int, int, int)[table.Count];
                ReadImages(table);
            }
            catch
            {
                data.Dispose();
                throw;
            }
        }

        public void Dispose() => data.Dispose();

        private void ReadHeader(long length)
        {
            if (length < HeaderSize || data.ReadInt32(8) != HeaderSize)
                throw new InvalidDataException("Invalid IL2CPP metadata header size.");

            long previousEnd = HeaderSize;
            for (int i = 0; i < sections.Length; i++)
            {
                int header = 8 + i * SectionSize;
                int start = data.ReadInt32(header);
                int size = data.ReadInt32(header + 4);
                int count = data.ReadInt32(header + 8);
                if (start < 0 || size < 0 || count < 0 || start > length - size ||
                    (size > 0 && start < previousEnd))
                    throw new InvalidDataException($"Invalid IL2CPP metadata section {i}.");
                sections[i] = new Table(start, size, count);
                if (size > 0)
                    previousEnd = (long)start + size;
            }
        }

        private void ReadImages(Table table)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            int previousStart = 0;
            for (int i = 0; i < images.Length; i++)
            {
                long row = table.Row(i);
                string name = Name(row);
                int firstType = ReadIndex(row + 8, typeWidth);
                int typeCount = data.ReadInt32(row + 8 + typeWidth);
                int firstMethod = UsesNativeTables ? FirstMethod(firstType) :
                    ReadIndex(row + table.Stride - methodWidth, methodWidth);
                if (!names.Add(name) || firstType < 0 || typeCount < 0 || firstType > Types.Count - typeCount ||
                    firstMethod < previousStart || firstMethod > Methods.Count)
                    throw new InvalidDataException($"Invalid IL2CPP metadata image {name}.");
                images[i] = (name, firstType, typeCount, firstMethod);
                previousStart = firstMethod;
            }
        }

        public int FindDefinition(MethodDefinition strippedMethod)
        {
            int slot = Version == 27 ? LinkedSlot(strippedMethod) : ManagedMethodResolver.MethodSlot(strippedMethod);
            string module = strippedMethod.Module.Name;
            for (int i = 0; i < images.Length; i++)
            {
                var image = images[i];
                if (image.name != module)
                    continue;

                int end = i + 1 < images.Length ? images[i + 1].firstMethod : Methods.Count;
                if (slot >= end - image.firstMethod)
                    throw new InvalidDataException($"Method slot {slot} is outside metadata image {module}.");

                int definition = image.firstMethod + slot;
                if (Version == 27)
                    return definition;
                long method = Methods.Row(definition);
                int owner = ReadIndex(method + 4, typeWidth);
                var type = strippedMethod.DeclaringType;
                int localType = (int)type.MetadataToken.RID - 1;
                long typeRow = Types.Row(owner);
                bool matchesTokens = UsesNativeTables
                    ? data.ReadUInt32(method + Methods.Stride - 12) == strippedMethod.MetadataToken.ToUInt32() &&
                      data.ReadUInt32(typeRow + Types.Stride - 4) == type.MetadataToken.ToUInt32()
                    : owner == image.firstType + localType;
                if (!matchesTokens || localType < 0 || localType >= image.typeCount ||
                    owner < image.firstType || owner >= image.firstType + image.typeCount ||
                    Name(method) != strippedMethod.Name || Name(typeRow) != type.Name || Name(typeRow + 4) != type.Namespace)
                    throw new InvalidDataException($"Metadata disagrees with the stripped method {strippedMethod.FullName}.");
                return definition;
            }
            throw new InvalidDataException($"Missing IL2CPP metadata image {module}.");
        }

        public IEnumerable<GenericRegistration> ReadRegistrations(int instanceCount, int pointerCount,
            int invokerCount, CancellationToken cancellation = default)
        {
            cancellation.ThrowIfCancellationRequested();
            if (UsesNativeTables)
                throw new NotSupportedException("This metadata version stores generic registrations in the native library.");
            var types = sections[(int)Section.TypeSpecs];
            var methods = sections[(int)Section.MethodSpecs];
            var both = sections[(int)Section.CombinedSpecs];
            var regular = sections[(int)Section.Registrations];
            var adjusted = sections[(int)Section.RegistrationsWithAdjustor];

            int instanceWidth = Width(instanceCount);
            types.RequireStride(methodWidth + instanceWidth);
            methods.RequireStride(methodWidth + instanceWidth);
            both.RequireStride(methodWidth + 2 * instanceWidth);

            int specCount = checked(types.Count + methods.Count + both.Count);
            int specWidth = Width(specCount);
            int slotWidth = Width(pointerCount);
            int invokerWidth = Width(invokerCount);
            int adjustorWidth = Width(adjusted.Count);
            int entrySize = specWidth + slotWidth + invokerWidth;
            regular.RequireStride(entrySize);
            adjusted.RequireStride(entrySize + adjustorWidth);

            int entryCount = checked(regular.Count + adjusted.Count);
            for (int i = 0; i < entryCount; i++)
            {
                cancellation.ThrowIfCancellationRequested();
                bool hasAdjustor = i >= regular.Count;
                long entry = hasAdjustor ? adjusted.Row(i - regular.Count) : regular.Row(i);
                int spec = RequiredIndex(entry, specWidth, specCount);
                var specification = ReadSpecification(spec, instanceWidth, instanceCount);
                int slot = RequiredIndex(entry + specWidth, slotWidth, pointerCount);
                int invoker = ReadIndex(entry + specWidth + slotWidth, invokerWidth);
                if (invoker < -1 || invoker >= invokerCount)
                    throw new InvalidDataException("Invalid IL2CPP invoker index.");
                int? adjustor = hasAdjustor
                    ? RequiredIndex(entry + entrySize, adjustorWidth, adjusted.Count)
                    : (int?)null;
                yield return new GenericRegistration(specification.definition, spec, slot,
                    specification.typeArguments, specification.methodArguments,
                    invoker == -1 ? (int?)null : invoker, adjustor);
            }
        }

        private (int definition, int? typeArguments, int? methodArguments) ReadSpecification(
            int index, int instanceWidth, int instanceCount)
        {
            var types = sections[(int)Section.TypeSpecs];
            var methods = sections[(int)Section.MethodSpecs];
            var both = sections[(int)Section.CombinedSpecs];
            int Method(long row) => RequiredIndex(row, methodWidth, Methods.Count);
            int Arguments(long row) => RequiredIndex(row + methodWidth, instanceWidth, instanceCount);

            if (index < types.Count)
            {
                long row = types.Row(index);
                return (Method(row), Arguments(row), null);
            }

            index -= types.Count;
            if (index < methods.Count)
            {
                long row = methods.Row(index);
                return (Method(row), null, Arguments(row));
            }

            long combined = both.Row(index - methods.Count);
            return (Method(combined), Arguments(combined),
                RequiredIndex(combined + methodWidth + instanceWidth, instanceWidth, instanceCount));
        }

        private string Name(long row)
        {
            int index = data.ReadInt32(row);
            if (index < 0 || index >= Strings.Size)
                throw new InvalidDataException("Invalid IL2CPP metadata string index.");
            long start = Strings.Start + index;
            int limit = Math.Min(Strings.Size - index, 65536);
            for (int size = 0; size < limit; size++)
            {
                if (data.ReadByte(start + size) != 0)
                    continue;
                var bytes = new byte[size];
                if (size > 0 && data.ReadArray(start, bytes, 0, size) != size)
                    throw new EndOfStreamException();
                return Encoding.UTF8.GetString(bytes);
            }
            throw new InvalidDataException("Unterminated IL2CPP metadata name.");
        }

        private static int Width(int count)
        {
            if (count < 0)
                throw new InvalidDataException("Negative IL2CPP index count.");
            return count <= byte.MaxValue ? 1 : count <= ushort.MaxValue ? 2 : 4;
        }

        private int ReadIndex(long offset, int width)
        {
            if (width == 4)
                return data.ReadInt32(offset);
            int value = width == 1 ? data.ReadByte(offset) : data.ReadUInt16(offset);
            return value == (width == 1 ? byte.MaxValue : ushort.MaxValue) ? -1 : value;
        }

        private int RequiredIndex(long offset, int width, int count)
        {
            int value = ReadIndex(offset, width);
            if (value < 0 || value >= count)
                throw new InvalidDataException("IL2CPP metadata index outside its table.");
            return value;
        }

        private readonly struct Table
        {
            public readonly long Start;
            public readonly int Size;
            public readonly int Count;
            public int Stride => Count == 0 ? 0 : Size / Count;

            public Table(int start, int size, int count)
            {
                Start = start;
                Size = size;
                Count = count;
            }

            public long Row(int index)
            {
                if (index < 0 || index >= Count || Size % Count != 0 || Stride == 0)
                    throw new InvalidDataException("Invalid IL2CPP metadata row.");
                return Start + (long)index * Stride;
            }

            public void RequireStride(int size)
            {
                if (Size != (long)Count * size)
                    throw new InvalidDataException("IL2CPP metadata row size disagrees with the build.");
            }
        }
    }
}
