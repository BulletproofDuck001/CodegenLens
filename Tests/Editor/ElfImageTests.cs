using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using NUnit.Framework;

namespace CodegenLens.Editor.Tests
{
    public sealed class ElfImageTests
    {
        private const int Sections = 0x100;
        private const int Note = 0x380;
        private const int Symbols = 0x400;
        private const int Relocations = 0x500;
        private const int Data = 0x600;
        private const int Code = 0x700;

        private string library;
        private string debug;

        [SetUp]
        public void SetUp()
        {
            library = Path.GetTempFileName();
            debug = Path.GetTempFileName();
            File.WriteAllBytes(library, MakeElf(false));
            File.WriteAllBytes(debug, MakeElf(true));
        }

        [TearDown]
        public void TearDown()
        {
            File.Delete(library);
            File.Delete(debug);
        }

        [Test]
        public void ResolvesPointersFromRelocationsAndNamesFromTheDebugFile()
        {
            using var image = new ElfImage(library, debug);
            Assert.That(image.BuildId, Is.EqualTo("12345678"));
            ulong table = image.DataSymbol("table");
            Assert.That(image.ReadString(image.ReadPointer(table)), Is.EqualTo("example"));
            Assert.That(image.ReadInt32(table + 8), Is.Zero);
            ulong target = image.ReadPointer(table + 8);
            Assert.That(target, Is.EqualTo(0x8000));
            Assert.That(image.FileOffset(target, 8, true), Is.EqualTo(Code));
            Assert.That(image.Functions("run").Single().address, Is.EqualTo(target));
            Assert.That(image.Functions("ru"), Is.Empty);
            var matches = image.Functions(new HashSet<ulong> { target }).ToArray();
            Assert.That(matches.Select(m => m.name), Is.EqualTo(new[] { "run", "alias" }));
            Assert.That(matches[0].size, Is.EqualTo(8));
        }

        [Test]
        public void DistinguishesNullFromUnsupportedAndMissingRelocations()
        {
            using var image = new ElfImage(library, debug);
            Assert.That(image.ReadPointer(0x4010), Is.Zero);
            Assert.Throws<NotSupportedException>(() => image.ReadPointer(0x4018));
            Assert.Throws<InvalidDataException>(() => image.ReadPointer(0x4020));
        }

        [Test]
        public void ChecksExecutableAndFileBackedRanges()
        {
            using var image = new ElfImage(library, debug);
            Assert.That(image.FileOffset(0x4008, 8), Is.EqualTo(Data + 8));
            Assert.Throws<InvalidDataException>(() => image.FileOffset(0x4008, 8, true));
            Assert.Throws<InvalidDataException>(() => image.ReadPointer(0x403c));
            Assert.Throws<InvalidDataException>(() => image.ReadInt32(0x4040));
            Assert.Throws<InvalidDataException>(() => image.FileOffset(ulong.MaxValue, 8));
            Assert.Throws<InvalidDataException>(() => image.ReadString(0x403f));
        }

        [Test]
        public void RejectsDifferentBuildIds()
        {
            WriteInt(debug, Note + 16, 1);
            Assert.Throws<InvalidDataException>(() => new ElfImage(library, debug));
        }

        [TestCase(4, 1)]
        [TestCase(18, 62)]
        [TestCase(40, int.MaxValue)]
        [TestCase(Note + 4, 99)]
        [TestCase(Sections + 4 * 64 + 56, 8)]
        public void RejectsInvalidHeaderOrTable(int offset, int value)
        {
            WriteInt(debug, offset, value);
            Assert.Throws<InvalidDataException>(() => new ElfImage(library, debug));
        }

        [Test]
        public void RejectsTruncatedLibrary()
        {
            File.WriteAllBytes(library, new byte[32]);
            Assert.Throws<InvalidDataException>(() => new ElfImage(library, debug));
        }

        [Test]
        public void RejectsPackedAndUnsortedRelocations()
        {
            WriteInt(library, Sections + 5 * 64 + 4, 19);
            Assert.Throws<NotSupportedException>(() => new ElfImage(library, debug));
            WriteInt(library, Sections + 5 * 64 + 4, 4);
            WriteInt(library, Relocations + 24, 0x3ff8);
            Assert.Throws<NotSupportedException>(() => new ElfImage(library, debug));
        }

        [Test]
        public void RejectsInvalidSymbolNameAndAmbiguousData()
        {
            WriteInt(debug, Symbols + 24, 5000);
            using (var image = new ElfImage(library, debug))
                Assert.Throws<InvalidDataException>(() => image.DataSymbol("table"));

            WriteInt(debug, Symbols + 24, 1);
            WriteInt(debug, Symbols + 48, 1);
            WriteInt(debug, Symbols + 48 + 4, 0x60001);
            using var ambiguous = new ElfImage(library, debug);
            Assert.Throws<InvalidDataException>(() => ambiguous.DataSymbol("table"));
        }

        [Test]
        public void CancelsSymbolSearch()
        {
            using var cancellation = new CancellationTokenSource();
            using var image = new ElfImage(library, debug, cancellation.Token);
            cancellation.Cancel();
            Assert.Throws<OperationCanceledException>(() => image.DataSymbol("table"));
        }

        private static void WriteInt(string path, int offset, int value)
        {
            using var writer = new BinaryWriter(File.OpenWrite(path));
            writer.BaseStream.Position = offset;
            writer.Write(value);
        }

        private static byte[] MakeElf(bool debug)
        {
            var bytes = new byte[Code + 16];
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
            bytes[56] = 2;
            bytes[58] = 64;
            bytes[60] = 8;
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

            const string names = "\0.shstrtab\0.note.gnu.build-id\0.names\0.symtab\0.rela.dyn\0.data\0.text\0";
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
            Section(3, ".names", 3, 0x3a0, 32);
            Section(4, ".symtab", 2, Symbols, 5 * 24, 3, 24);
            Section(5, ".rela.dyn", 4, Relocations, 3 * 24, 4, 24);
            Section(6, ".data", 1, Data, 64);
            Section(7, ".text", 1, Code, 16);
            Text(0x300, names);
            Int(Note, 4);
            Int(Note + 4, 4);
            Int(Note + 8, 3);
            Text(Note + 12, "GNU");
            Int(Note + 16, 0x78563412);

            if (debug)
            {
                Text(0x3a0, "\0table\0run\0alias\0undefined\0");
                void Symbol(int index, int name, byte type, byte section, int address)
                {
                    int row = Symbols + 24 * index;
                    Int(row, name);
                    bytes[row + 4] = type;
                    bytes[row + 6] = section;
                    Int(row + 8, address);
                    Int(row + 16, 8);
                }
                Symbol(1, 1, 1, 6, 0x4000);
                Symbol(2, 7, 2, 7, 0x8000);
                Symbol(3, 11, 2, 7, 0x8000);
                Symbol(4, 17, 2, 0, 0x8000);
            }
            else
            {
                Int(Relocations, 0x4000);
                Int(Relocations + 8, 1027);
                Int(Relocations + 16, 0x4020);
                Int(Relocations + 24, 0x4008);
                Int(Relocations + 32, 1027);
                Int(Relocations + 40, 0x8000);
                Int(Relocations + 48, 0x4018);
                Int(Relocations + 56, 1025);
                Text(Data + 32, "example");
                bytes[Data + 63] = 1;
            }
            return bytes;
        }
    }
}
