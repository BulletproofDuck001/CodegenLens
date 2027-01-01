using System;
using System.IO;
using NUnit.Framework;
using UnityEngine.TestTools;

namespace CodegenLens.Editor.Tests
{
    public sealed class AndroidArm64TargetTests
    {
        [Test]
        public void InlineResultsKeepTheDisplayedStandaloneAndEachCaller()
        {
            var cpp = new SourceMethod("test.cpp", 1, "run();", "run");
            var displayed = new NativeCopy(cpp, false, null);
            displayed.Add(0x100, 0x120);
            var duplicate = new NativeCopy(cpp, false, null);
            duplicate.Add(0x100, 0x120);
            var first = new NativeCopy(cpp, true, null);
            first.Add(0x80, 0x84);
            first.Add(0x90, 0x94);
            var second = new NativeCopy(cpp, true, null);
            second.Add(0x200, 0x208);

            var combined = NativeMethodReader.Combine(new[] { displayed }, new[] { duplicate, second, first });

            Assert.That(combined, Is.EqualTo(new[] { displayed, first, second }));
            Assert.That(first.Ranges.Count, Is.EqualTo(2));
        }

        [Test]
        public void DwarfCanRefineTheStandaloneRange()
        {
            var cpp = new SourceMethod("test.cpp", 1, "run();", "run");
            var symbol = new NativeCopy(cpp, false, null);
            symbol.Add(0x100, 0x120);
            var split = new NativeCopy(cpp, false, null);
            split.Add(0x100, 0x108);
            split.Add(0x110, 0x120);

            var combined = NativeMethodReader.Combine(new[] { symbol }, new[] { split });

            Assert.That(combined, Is.EqualTo(new[] { split }));
        }

        [Test]
        public void SymbolAndInlineLocationsCanExistIndependently()
        {
            var cpp = new SourceMethod("test.cpp", 1, "run();", "run");
            var standalone = new NativeCopy(cpp, false, null);
            standalone.Add(0x100, 0x120);
            var inline = new NativeCopy(cpp, true, null);
            inline.Add(0x80, 0x88);
            var none = Array.Empty<NativeCopy>();

            Assert.That(NativeMethodReader.Combine(none, new[] { inline }), Is.EqualTo(new[] { inline }));
            Assert.That(NativeMethodReader.Combine(new[] { standalone }, none), Is.EqualTo(new[] { standalone }));
            Assert.That(NativeMethodReader.Combine(new[] { standalone }, new[] { inline }),
                Is.EqualTo(new[] { standalone, inline }));
        }

        [Test]
        public void MissingBuildIsReportedWithoutRequiringAndroidBuildSupport()
        {
            var target = CodegenTarget.Android;
            var build = target.LocateBuild(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")));
            var reader = target.CreateNativeReader(build, Array.Empty<SourceMethod>());

            var error = Assert.Throws<FileNotFoundException>(() => reader.Inspect(default));
            Assert.That(error.Message, Does.Contain("libil2cpp.so"));
            LogAssert.NoUnexpectedReceived();
        }
    }
}
