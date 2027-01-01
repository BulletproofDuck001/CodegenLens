using System.Collections.Generic;
using System.IO;
using System.Threading;

namespace CodegenLens.Editor
{
    internal static class NativeGenericTable
    {
        private const int FunctionOffset = 32;
        private const int SpecificationOffset = 64;
        private const int FunctionSize = 16;
        private const int SpecificationSize = 12;

        public static IEnumerable<GenericRegistration> Read(IRegistrationImage image, ulong registration,
            int definitionCount, int instanceCount, int pointerCount, int invokerCount, CancellationToken cancellation)
        {
            cancellation.ThrowIfCancellationRequested();
            var functions = ReadTable(registration + FunctionOffset, FunctionSize);
            var specs = ReadTable(registration + SpecificationOffset, SpecificationSize);
            if (instanceCount < 0 || invokerCount < 0)
                throw new InvalidDataException("Invalid IL2CPP generic table counts.");

            for (int i = 0; i < functions.count; i++)
            {
                cancellation.ThrowIfCancellationRequested();
                ulong row = functions.start + (ulong)i * FunctionSize;
                int spec = Index(row, specs.count);
                int slot = Index(row + 4, pointerCount);
                Index(row + 8, invokerCount, optional: true);
                Index(row + 12, pointerCount, optional: true);
                ulong entry = specs.start + (ulong)spec * SpecificationSize;
                int definition = Index(entry, definitionCount);
                Index(entry + 4, instanceCount, optional: true);
                Index(entry + 8, instanceCount, optional: true);
                yield return new GenericRegistration(definition, slot);
            }

            (int count, ulong start) ReadTable(ulong field, int stride)
            {
                int count = image.ReadInt32(field);
                ulong start = image.ReadPointer(field + 8);
                if (count < 0 || (count != 0 && start == 0))
                    throw new InvalidDataException("Invalid native IL2CPP generic table.");
                if (count != 0)
                    image.FileOffset(start, (long)stride * count);
                return (count, start);
            }

            int Index(ulong field, int count, bool optional = false)
            {
                int index = image.ReadInt32(field);
                if (index < (optional ? -1 : 0) || index >= count)
                    throw new InvalidDataException("Native IL2CPP generic index outside its table.");
                return index;
            }
        }
    }
}
