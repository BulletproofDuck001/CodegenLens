namespace CodegenLens.Editor
{
    internal readonly struct Il2CppCodeRegistration
    {
        private const int Size = 136;
        private const int GenericMethodsOffset = 16;
        private const int InvokerCountOffset = 40;
        private const int ModulesOffset = 120;

        private readonly IRegistrationImage image;
        private readonly ulong address;

        public Il2CppCodeRegistration(IRegistrationImage image)
        {
            this.image = image;
            address = image.DataSymbol("g_CodeRegistration", Size);
            image.FileOffset(address, Size);
        }

        public Il2CppPointerTable Modules => new Il2CppPointerTable(image, address + ModulesOffset);
        public Il2CppPointerTable GenericMethods => new Il2CppPointerTable(image, address + GenericMethodsOffset);
        public int InvokerCount => image.ReadInt32(address + InvokerCountOffset);
    }
}
