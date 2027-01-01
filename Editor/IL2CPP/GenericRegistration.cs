namespace CodegenLens.Editor
{
    internal readonly struct GenericRegistration
    {
        public readonly int Definition;
        public readonly int Slot;

        public GenericRegistration(int definition, int slot)
        {
            Definition = definition;
            Slot = slot;
        }
    }
}
