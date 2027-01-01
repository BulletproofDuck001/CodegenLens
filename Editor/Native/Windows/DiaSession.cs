#if UNITY_EDITOR_WIN
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;

namespace CodegenLens.Editor
{
    internal sealed class DiaSession : IDisposable
    {
        private static readonly Guid DiaSource = new Guid("E6756135-1E65-4D17-8576-610761398C3C");
        private static readonly Guid ClassFactory = new Guid("00000001-0000-0000-C000-000000000046");
        private static readonly Guid DataSource = new Guid("79F1BB5F-B66E-48E5-B6A9-1545C323CA3D");

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr LoadLibraryExW(string path, IntPtr file, uint flags);
        [DllImport("kernel32.dll", ExactSpelling = true)]
        private static extern IntPtr GetProcAddress(IntPtr module, string name);
        [DllImport("kernel32.dll")]
        private static extern bool FreeLibrary(IntPtr module);

        private delegate int GetFactory(in Guid clsid, in Guid iid, out IntPtr factory);
        private delegate int CreateInstance(IntPtr factory, IntPtr outer, in Guid iid, out IntPtr instance);
        private delegate int LoadPdb(IntPtr source, [MarshalAs(UnmanagedType.LPWStr)] string path, in Guid guid, uint signature, uint age);
        private delegate int FindChildren(IntPtr session, IntPtr parent, int tag, [MarshalAs(UnmanagedType.LPWStr)] string name, uint flags, out IntPtr results);
        private delegate int FindInlinees(IntPtr session, [MarshalAs(UnmanagedType.LPWStr)] string name, uint flags, out IntPtr results);
        private delegate int FindLines(IntPtr session, uint rva, uint length, out IntPtr results);
        private delegate int FindInlineLines(IntPtr session, IntPtr parent, out IntPtr results);
        private delegate int Next(IntPtr items, uint count, out IntPtr item, out uint fetched);
        private delegate int ReadPointer(IntPtr item, out IntPtr value);
        private delegate int ReadUInt(IntPtr item, out uint value);
        private delegate int ReadLength(IntPtr item, out ulong value);
        private delegate uint Release(IntPtr item);

        private IntPtr module;
        private Handle session;
        private Handle global;

        public DiaSession(string dll, string pdb, Guid guid, uint age)
        {
            module = LoadLibraryExW(dll, IntPtr.Zero, 0x1100);
            if (module == IntPtr.Zero)
                throw new InvalidOperationException($"Cannot load the x64 Visual Studio DIA runtime from {dll}.");
            try
            {
                var entry = GetProcAddress(module, "DllGetClassObject");
                if (entry == IntPtr.Zero)
                    throw new InvalidDataException("Invalid DIA runtime.");
                Check(Marshal.GetDelegateForFunctionPointer<GetFactory>(entry)(DiaSource, ClassFactory, out var f));
                using var factory = new Handle(f);
                Check(factory.Call<CreateInstance>(3)(f, IntPtr.Zero, DataSource, out var data));
                using var source = new Handle(data);
                if (source.Call<LoadPdb>(5)(data, pdb, guid, 0, age) != 0)
                    throw new InvalidDataException("The native PDB is unreadable or does not match the DLL's GUID and age.");
                session = source.Child(8);
                global = session.Child(5);
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        public void Dispose()
        {
            global?.Dispose();
            session?.Dispose();
            if (module != IntPtr.Zero)
                FreeLibrary(module);
            module = IntPtr.Zero;
        }

        public IEnumerable<Handle> Functions(string name) => Symbols(name, 5);

        public IEnumerable<Handle> Symbols(string name, int tag)
        {
            if (string.IsNullOrEmpty(name))
                throw new ArgumentException("A PDB symbol name is required.", nameof(name));
            Check(session.Call<FindChildren>(8)(session.Pointer, global.Pointer, tag, name, 1, out var items));
            return Enumerate(items);
        }

        public IEnumerable<Handle> Inlinees(string name)
        {
            Check(session.Call<FindInlinees>(38)(session.Pointer, name, 1, out var items));
            return Enumerate(items);
        }

        public IEnumerable<uint> StaticData(Handle function)
        {
            const int symTagData = 7;
            const int locIsStatic = 1;
            Check(session.Call<FindChildren>(8)(session.Pointer, function.Pointer, symTagData, null, 0, out var items));
            foreach (var item in Enumerate(items))
                if (item.LocationType == locIsStatic && item.SymbolRva != 0)
                    yield return item.SymbolRva;
        }

        public IEnumerable<Handle> Lines(uint start, uint length)
        {
            Check(session.Call<FindLines>(25)(session.Pointer, start, length, out var items));
            return Enumerate(items);
        }

        public IEnumerable<Handle> InlineLines(Handle site)
        {
            Check(session.Call<FindInlineLines>(33)(session.Pointer, site.Pointer, out var items));
            return Enumerate(items);
        }

        private static IEnumerable<Handle> Enumerate(IntPtr pointer)
        {
            if (pointer == IntPtr.Zero)
                yield break;
            using var items = new Handle(pointer);
            var next = items.Call<Next>(6);
            while (true)
            {
                Check(next(pointer, 1, out var item, out var count));
                if (count == 0)
                    yield break;
                using var current = new Handle(item);
                yield return current;
            }
        }

        private static void Check(int result)
        {
            if (result < 0)
                throw new InvalidDataException($"DIA could not read native debug information (0x{result:x8}).");
        }

        internal sealed class Handle : IDisposable
        {
            public IntPtr Pointer { get; private set; }

            public Handle(IntPtr pointer)
            {
                if (pointer == IntPtr.Zero)
                    throw new InvalidDataException("Missing PDB data.");
                Pointer = pointer;
            }

            public T Call<T>(int slot) where T : Delegate =>
                Marshal.GetDelegateForFunctionPointer<T>(Marshal.ReadIntPtr(Marshal.ReadIntPtr(Pointer), slot * IntPtr.Size));

            public string SymbolName => Text(5);
            public uint LocationType => Number(10);
            public uint SymbolRva => Number(13);
            public uint SymbolTag => Number(4);
            public Handle LexicalParent => Child(6);
            public uint LineNumber => Number(5);
            public uint LineRva => Number(11);
            public uint LineLength => Number(13);
            public string SourceFile
            {
                get
                {
                    using var source = Child(4);
                    return Path.GetFileName(source.Text(4));
                }
            }

            public Handle Child(int slot)
            {
                Check(Call<ReadPointer>(slot)(Pointer, out var value));
                return new Handle(value);
            }

            private uint Number(int slot)
            {
                Check(Call<ReadUInt>(slot)(Pointer, out var value));
                return value;
            }

            private string Text(int slot)
            {
                Check(Call<ReadPointer>(slot)(Pointer, out var value));
                if (value == IntPtr.Zero)
                    return "";
                try { return Marshal.PtrToStringBSTR(value); }
                finally { Marshal.FreeBSTR(value); }
            }

            public ulong Length
            {
                get
                {
                    Check(Call<ReadLength>(17)(Pointer, out var value));
                    return value;
                }
            }

            public void Dispose()
            {
                if (Pointer != IntPtr.Zero)
                    Call<Release>(2)(Pointer);
                Pointer = IntPtr.Zero;
            }
        }
    }
}
#endif
