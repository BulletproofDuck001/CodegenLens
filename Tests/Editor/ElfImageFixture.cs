using System;
using System.IO;
using System.Text;
using NUnit.Framework;

namespace CodegenLens.Editor.Tests
{
    public abstract class ElfImageFixture
    {
        protected const int Sections = 0x100;
        protected const int Note = 0x380;
        protected const int Symbols = 0x400;
        protected const int Relocations = 0x4c0;
        protected const int Data = 0x600;
        protected const int Code = 0x700;
        protected const int Registration = 0x800;

        protected string library;
        protected string debug;

        [SetUp]
        public void CreateFiles()
        {
            library = Path.GetTempFileName();
            debug = Path.GetTempFileName();
            File.WriteAllBytes(library, MakeElf(false));
            File.WriteAllBytes(debug, MakeElf(true));
        }

        [TearDown]
        public void DeleteFiles()
        {
            File.Delete(library);
            File.Delete(debug);
        }

        protected static void WriteInt(string path, int offset, int value)
        {
            using var writer = new BinaryWriter(File.OpenWrite(path));
            writer.BaseStream.Position = offset;
            writer.Write(value);
        }

        private static byte[] MakeElf(bool debug)
        {
            var bytes = new byte[Registration + 0x300];
            void Int(int offset, int value) => BitConverter.GetBytes(value).CopyTo(bytes, offset);
            void Text(int offset, string value) => Encoding.ASCII.GetBytes(value).CopyTo(bytes, offset);

            Int(0, 0x464c457f);
            bytes[4] = 2;
            bytes[5] = 1;
            bytes[6] = 1;
            bytes[16] = 3;
            bytes[18] = 183;
            bytes[20] = 1;
            Int(32, 64);
            Int(40, Sections);
            bytes[52] = 64;
            bytes[54] = 56;
            bytes[56] = 3;
            bytes[58] = 64;
            bytes[60] = 9;
            bytes[62] = 1;

            void Segment(int header, int flags, int offset, int address, int size)
            {
                Int(header, 1);
                Int(header + 4, flags);
                Int(header + 8, offset);
                Int(header + 16, address);
                Int(header + 32, size);
                Int(header + 40, size + 16);
            }
            Segment(64, 6, Data, 0x4000, 64);
            Segment(120, 5, Code, 0x8000, 16);
            Segment(176, 6, Registration, 0x9000, 0x300);

            const string names = "\0.shstrtab\0.note.gnu.build-id\0.names\0.symtab\0.rela.dyn\0.data\0.text\0.registration\0";
            void Section(int index, string name, int type, int start, int size, int link = 0, int entrySize = 0)
            {
                int header = Sections + 64 * index;
                Int(header, names.IndexOf(name, StringComparison.Ordinal));
                Int(header + 4, type);
                Int(header + 24, start);
                Int(header + 32, size);
                Int(header + 40, link);
                Int(header + 56, entrySize);
            }
            Section(1, ".shstrtab", 3, 0x300, names.Length);
            Section(2, ".note.gnu.build-id", 7, Note, 20);
            Section(3, ".names", 3, 0x3a0, 96);
            Section(4, ".symtab", 2, Symbols, 7 * 24, 3, 24);
            Section(5, ".rela.dyn", 4, Relocations, 13 * 24, 4, 24);
            Section(6, ".data", 1, Data, 64);
            Section(7, ".text", 1, Code, 16);
            Section(8, ".registration", 1, Registration, 0x300);
            Text(0x300, names);
            Int(Note, 4);
            Int(Note + 4, 4);
            Int(Note + 8, 3);
            Text(Note + 12, "GNU");
            Int(Note + 16, 0x78563412);

            if (debug)
            {
                Text(0x3a0, "\0table\0run\0alias\0undefined\0g_CodeRegistration\0g_MetadataRegistration\0");
                void Symbol(int index, int name, byte type, byte section, int address, int size = 8)
                {
                    int row = Symbols + 24 * index;
                    Int(row, name);
                    bytes[row + 4] = type;
                    bytes[row + 6] = section;
                    Int(row + 8, address);
                    Int(row + 16, size);
                }
                Symbol(1, 1, 1, 6, 0x4000);
                Symbol(2, 7, 2, 7, 0x8000);
                Symbol(3, 11, 2, 7, 0x8000);
                Symbol(4, 17, 2, 0, 0x8000);
                Symbol(5, 27, 1, 8, 0x9000, 136);
                Symbol(6, 46, 1, 8, 0x9200, 112);
            }
            else
            {
                void Relocate(int index, int address, int target, int type = 1027)
                {
                    int row = Relocations + index * 24;
                    Int(row, address);
                    Int(row + 8, type);
                    Int(row + 16, target);
                }

                Relocate(0, 0x4000, 0x4020);
                Relocate(1, 0x4008, 0x8000);
                Int(Registration + 16, 3);
                Relocate(2, 0x9018, 0x9198);
                Int(Registration + 40, 4);
                Int(Registration + 120, 2);
                Relocate(3, 0x9080, 0x9090);
                Relocate(4, 0x9090, 0x90a0);
                Relocate(5, 0x9098, 0x9100);
                Relocate(6, 0x90a0, 0x91c0);
                Relocate(7, 0x9100, 0x91d0);
                Int(Registration + 0x108, 3);
                Relocate(8, 0x9110, 0x9180);
                Relocate(9, 0x9180, 0x8000);
                Relocate(10, 0x9190, 0x8008);
                Relocate(11, 0x91a8, 0x8000);
                Int(Registration + 0x210, 3);
                Relocate(12, 0x4018, 0, 1025);
                Text(Registration + 0x1c0, "Other.dll");
                Text(Registration + 0x1d0, "Example.dll");
                Text(Data + 32, "example");
                bytes[Data + 63] = 1;
            }
            return bytes;
        }
    }
}
