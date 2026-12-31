using System;
using System.IO;
using NUnit.Framework;
using UnityEngine.TestTools;

namespace CodegenLens.Editor.Tests
{
    public sealed class AndroidArm64TargetTests
    {
        [Test]
        public void MissingBuildIsReportedWithoutRequiringAndroidBuildSupport()
        {
            var target = CodegenTarget.Android;
            var build = target.LocateBuild(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")));
            var reader = target.CreateNativeReader(build, Array.Empty<SourceMethod>());

            var error = Assert.Throws<FileNotFoundException>(() => reader.Discover());
            Assert.That(error.Message, Does.Contain("libil2cpp.so"));
            LogAssert.NoUnexpectedReceived();
        }
    }
}
