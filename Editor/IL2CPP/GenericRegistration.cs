namespace CodegenLens.Editor
{
    internal readonly struct GenericRegistration
    {
        public readonly int Definition;
        public readonly int Specification;
        public readonly int Slot;
        public readonly int? TypeArguments;
        public readonly int? MethodArguments;
        public readonly int? Invoker;
        public readonly int? AdjustorThunk;

        public GenericRegistration(int definition, int specification, int slot, int? typeArguments,
            int? methodArguments, int? invoker, int? adjustorThunk)
        {
            Definition = definition;
            Specification = specification;
            Slot = slot;
            TypeArguments = typeArguments;
            MethodArguments = methodArguments;
            Invoker = invoker;
            AdjustorThunk = adjustorThunk;
        }
    }
}
