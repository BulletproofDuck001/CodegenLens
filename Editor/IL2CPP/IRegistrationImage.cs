using System.Collections.Generic;

namespace CodegenLens.Editor
{
    internal interface IRegistrationImage
    {
        ulong DataSymbol(string name, ulong? expectedSize = null);
        long FileOffset(ulong address, long size, bool requireCode = false);
        int ReadInt32(ulong address);
        ulong ReadPointer(ulong address);
        string ReadString(ulong address);
        void ValidateFunction(ulong address);
        IEnumerable<(ulong address, ulong size, string name)> Functions(ISet<ulong> addresses);
    }
}
