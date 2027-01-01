using System.Collections.Generic;

namespace CodegenLens.Editor
{
    internal interface IRegistrationImage
    {
        (ulong address, ulong size) DataSymbolInfo(string name);
        long FileOffset(ulong address, long size, bool requireCode = false);
        int ReadInt32(ulong address);
        ulong ReadPointer(ulong address);
        string ReadString(ulong address);
        void ValidateFunction(ulong address);
        IEnumerable<(ulong address, ulong size, string name)> Functions(ISet<ulong> addresses);
    }

    internal static class RegistrationImageExtensions
    {
        public static ulong DataSymbol(this IRegistrationImage image, string name, ulong? expectedSize = null)
        {
            var symbol = image.DataSymbolInfo(name);
            if (expectedSize.HasValue && symbol.size != expectedSize.Value)
                throw new System.NotSupportedException($"Unsupported IL2CPP layout for {name} ({symbol.size} bytes).");
            return symbol.address;
        }
    }
}
