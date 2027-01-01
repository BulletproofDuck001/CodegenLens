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
                int? invoker = Optional(row + 8, invokerCount);
                int? adjustor = Optional(row + 12, pointerCount);
                ulong entry = specs.start + (ulong)spec * SpecificationSize;
                int definition = Index(entry, definitionCount);
                yield return new GenericRegistration(definition, spec, slot,
                    Optional(entry + 4, instanceCount), Optional(entry + 8, instanceCount), invoker, adjustor);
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

            int Index(ulong field, int count) => Optional(field, count) ??
                throw new InvalidDataException("Missing native IL2CPP generic index.");

            int? Optional(ulong field, int count)
            {
                int index = image.ReadInt32(field);
                if (index < -1 || index >= count)
                    throw new InvalidDataException("Native IL2CPP generic index outside its table.");
                return index < 0 ? (int?)null : index;
            }
        }
    }
}
