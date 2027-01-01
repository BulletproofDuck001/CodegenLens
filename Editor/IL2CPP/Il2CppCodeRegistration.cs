namespace CodegenLens.Editor
{
    internal readonly struct Il2CppCodeRegistration
    {
        private const int ModuleMethodsOffset = 8;
        private const int GenericMethodsOffset = 16;
        private const int InvokerCountOffset = 40;
        private readonly ulong modules;

        private readonly IRegistrationImage image;
        private readonly ulong address;

        public Il2CppCodeRegistration(IRegistrationImage image)
        {
            this.image = image;
            var symbol = image.DataSymbolInfo("g_CodeRegistration");
            if (symbol.size != 120 && symbol.size != 136)
                throw new System.NotSupportedException($"Unsupported g_CodeRegistration size of {symbol.size} bytes.");
            address = symbol.address;
            image.FileOffset(address, (long)symbol.size);
            modules = address + symbol.size - 16;
        }

        public Il2CppPointerTable Modules => new Il2CppPointerTable(image, modules);
        public Il2CppPointerTable GenericMethods => new Il2CppPointerTable(image, address + GenericMethodsOffset);
        public Il2CppPointerTable ModuleMethods(ulong module) => new Il2CppPointerTable(image, module + ModuleMethodsOffset);
        public int InvokerCount => image.ReadInt32(address + InvokerCountOffset);
    }
}
