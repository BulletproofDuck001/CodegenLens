using System;
using System.Collections.Generic;
using System.Threading;
using Mono.Cecil;

namespace CodegenLens.Editor
{
    internal sealed class GenericMethodResolver
    {
        private const int MetadataRegistrationSize = 112;
        private const int GenericInstanceCountOffset = 16;

        private readonly Il2CppMetadata metadata;
        private readonly Il2CppPointerTable methods;
        private readonly int instanceCount;
        private readonly int invokerCount;

        public GenericMethodResolver(IRegistrationImage image, Il2CppMetadata metadata)
        {
            this.metadata = metadata;
            var code = new Il2CppCodeRegistration(image);
            methods = code.GenericMethods;
            invokerCount = code.InvokerCount;

            ulong registration = image.DataSymbol("g_MetadataRegistration", MetadataRegistrationSize);
            image.FileOffset(registration, MetadataRegistrationSize);
            instanceCount = image.ReadInt32(registration + GenericInstanceCountOffset);
        }

        public IEnumerable<(GenericRegistration registration, ulong? address)> Resolve(
            MethodDefinition strippedMethod, CancellationToken cancellation = default)
        {
            cancellation.ThrowIfCancellationRequested();
            if (!strippedMethod.HasGenericParameters && !strippedMethod.DeclaringType.HasGenericParameters)
                throw new ArgumentException("Expected a generic method or a member of a generic type.", nameof(strippedMethod));

            int definition = metadata.FindDefinition(strippedMethod);
            foreach (var entry in metadata.ReadRegistrations(instanceCount, methods.Count, invokerCount, cancellation))
            {
                if (entry.Definition == definition)
                    yield return (entry, methods.ReadFunction(entry.Slot));
            }
        }
    }
}
