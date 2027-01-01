#if UNITY_EDITOR_WIN
using System;
using System.IO;
using System.Text;
using NUnit.Framework;

namespace CodegenLens.Editor.Tests
{
    public sealed class PeFileTests
    {
        private const ulong ImageBase = 0x180000000;
        private const int Optional = 0x98;
        private const int SectionTable = Optional + 0xf0;
        private readonly Guid guid = Guid.NewGuid();
        private string path;
        private byte[] bytes;

        [SetUp]
        public void CreateImage()
        {
            path = Path.GetTempFileName();
            bytes = new byte[0x600];
            Put(0, 0x5a4d);
            Put(0x3c, 0x80);
            Put(0x80, 0x4550);
            Put(0x84, 0x00028664);
            Put(0x94, 0xf0);
            Put(Optional, 0x20b);
            BitConverter.GetBytes(ImageBase).CopyTo(bytes, Optional + 24);
            Put(Optional + 56, 0x3000);
            Put(Optional + 108, 16);
            Put(Optional + 160, 0x1000);
            Put(Optional + 164, 28);
            Section(SectionTable, 0x1000, 0x200);
            Section(SectionTable + 40, 0x2000, 0x400);
            Put(SectionTable + 40 + 36, 0x20000000);

            Put(0x200 + 12, 2);
            Put(0x200 + 16, 24);
            Put(0x200 + 24, 0x240);
            Put(0x240, 0x53445352);
            guid.ToByteArray().CopyTo(bytes, 0x244);
            Put(0x254, 3);
        }

        private void Section(int header, int rva, int position)
        {
            Put(header + 12, rva);
            Put(header + 16, 0x200);
            Put(header + 20, position);
        }

        private void Put(int offset, int value) => BitConverter.GetBytes(value).CopyTo(bytes, offset);

        private PeFile Open()
        {
            File.WriteAllBytes(path, bytes);
            return new PeFile(path);
        }

        [TearDown]
        public void DeleteImage() => File.Delete(path);

        [Test]
        public void ReadsCodeViewIdentityAndAbsolutePointersAcrossSections()
        {
            Put(0x280, 2);
            BitConverter.GetBytes(ImageBase + 0x1090).CopyTo(bytes, 0x288);
            BitConverter.GetBytes(ImageBase + 0x2003).CopyTo(bytes, 0x290);
            Encoding.UTF8.GetBytes("Example.dll\0").CopyTo(bytes, 0x2a0);
            using var file = Open();
            Assert.That(file.PdbGuid, Is.EqualTo(guid));
            Assert.That(file.PdbAge, Is.EqualTo(3));
            Assert.That(file.ImageBase, Is.EqualTo(ImageBase));
            Assert.That(file.ReadString(file.Address(0x10a0)), Is.EqualTo("Example.dll"));

            var image = new PeImage(file, null, default);
            var table = new Il2CppPointerTable(image, file.Address(0x1080));
            Assert.That(table.ReadFunction(0), Is.EqualTo(ImageBase + 0x2003));
            Assert.That(file.FileOffset(ImageBase + 0x2003, 5, true), Is.EqualTo(0x403));
            Assert.That(table.ReadFunction(1), Is.Null);
        }

        [Test]
        public void RejectsNonCodeCrossSectionReadsAndOutOfImagePointers()
        {
            BitConverter.GetBytes(ImageBase + 0x3000).CopyTo(bytes, 0x290);
            bytes[0x3ff] = 1;
            using var file = Open();
            Assert.Throws<InvalidDataException>(() => file.FileOffset(ImageBase + 0x1000, 1, true));
            Assert.Throws<InvalidDataException>(() => file.ReadPointer(ImageBase + 0x11fc));
            Assert.Throws<InvalidDataException>(() => file.ReadPointer(ImageBase + 0x1090));
            Assert.Throws<InvalidDataException>(() => file.ReadString(ImageBase + 0x11ff));
            Assert.Throws<InvalidDataException>(() => file.Address(0x3000));
        }

        [TestCase(0x84, 0x0002aa64)]
        [TestCase(0x94, 32)]
        [TestCase(0x98, 0x10b)]
        [TestCase(0x218, 0x5ff)]
        [TestCase(0x240, 0)]
        [TestCase(SectionTable + 20, 0x500)]
        public void RejectsInvalidHeadersAndTruncatedRecords(int offset, int value)
        {
            Put(offset, value);
            Assert.Throws<InvalidDataException>(() => Open().Dispose());
        }
    }
}
#endif
