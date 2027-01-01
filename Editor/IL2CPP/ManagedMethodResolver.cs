using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using Mono.Cecil;
using Mono.Cecil.Cil;

namespace CodegenLens.Editor
{
    internal static class ManagedMethodResolver
    {
        public static MethodDefinition FindPlayerMethod(ModuleDefinition module, SourceFile source,
            SourceMethod selection, string projectRoot, string targetLabel, CancellationToken cancellation)
        {
            string identifier = selection.Identifier;
            MethodDefinition match = null;
            Document document = null;
            foreach (var type in module.GetTypes())
            {
                cancellation.ThrowIfCancellationRequested();
                foreach (var method in type.Methods)
                {
                    var kickoff = method.Name == "MoveNext" ? method.DebugInformation.StateMachineKickOffMethod : null;
                    string name = kickoff?.Name ?? method.Name;
                    if (name != identifier && !name.EndsWith("." + identifier, StringComparison.Ordinal) &&
                        !(identifier.StartsWith("g__", StringComparison.Ordinal) && name.Contains(identifier)) &&
                        !(identifier == "op_" && name.StartsWith("op_", StringComparison.Ordinal)))
                        continue;

                    foreach (var point in method.DebugInformation.SequencePoints)
                    {
                        if (point.IsHidden || !selection.Contains(point.StartLine, point.StartColumn))
                            continue;
                        if (!source.Matches(point.Document.Url))
                            continue;
                        if (match != null && match != method)
                            throw new InvalidDataException("More than one player method matches this source range.");
                        match = method;
                        document = point.Document;
                        break;
                    }
                }
            }

            if (match == null)
                throw new InvalidDataException("The player debug symbols don't match a method at this source location.");

            if (!MatchesDocument(document, source.PhysicalPath))
            {
                string original = Path.Combine(projectRoot, source.RelativePath);
                if (!MatchesDocument(document, original) ||
                    !File.ReadLines(original).Skip(selection.FirstLine - 1)
                        .Take(selection.Lines.Count).SequenceEqual(selection.Lines))
                    throw new InvalidDataException($"This source differs from the {targetLabel} build. Rebuild this project and reselect the method.");
            }
            return match;
        }

        public static MethodDefinition FindStrippedMethod(MethodDefinition playerMethod, ModuleDefinition stripped)
        {
            if (playerMethod.Module == stripped)
                return playerMethod;

            var type = stripped.GetType(playerMethod.DeclaringType.FullName);
            var match = type?.Methods.SingleOrDefault(method =>
                method.FullName == playerMethod.FullName &&
                method.GenericParameters.Count == playerMethod.GenericParameters.Count);
            return match ?? throw new InvalidDataException("This method was stripped from the player.");
        }

        public static int MethodSlot(MethodDefinition strippedMethod)
        {
            uint row = strippedMethod.MetadataToken.RID;
            if (row == 0)
                throw new InvalidDataException("The method has no row in the stripped assembly.");
            return (int)row - 1;
        }

        private static bool MatchesDocument(Document document, string file)
        {
            if (!File.Exists(file) || document.Hash == null || document.Hash.Length == 0)
                return false;
            var algorithm = document.HashAlgorithm;
            if (algorithm == DocumentHashAlgorithm.None)
            {
                if (document.Hash.Length == 32) algorithm = DocumentHashAlgorithm.SHA256;
                if (document.Hash.Length == 20) algorithm = DocumentHashAlgorithm.SHA1;
            }
            if (algorithm != DocumentHashAlgorithm.SHA256 && algorithm != DocumentHashAlgorithm.SHA1)
                return false;
            using var hash = algorithm == DocumentHashAlgorithm.SHA256 ? (HashAlgorithm)SHA256.Create() : SHA1.Create();
            using var stream = File.OpenRead(file);
            return hash.ComputeHash(stream).SequenceEqual(document.Hash);
        }
    }
}
