using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using NUnit.Framework;

namespace CodegenLens.Editor.Tests
{
    public sealed class ElfImageTests : ElfImageFixture
    {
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
            Assert.That(image.Functions(new HashSet<ulong> { target + 4 }), Is.Empty);
            var matches = image.Functions(new HashSet<ulong> { target }).ToArray();
            Assert.That(matches.Select(m => m.name), Is.EqualTo(new[] { "run", "alias" }));
            Assert.That(matches.All(m => m.address == target), Is.True);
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
    }
}
