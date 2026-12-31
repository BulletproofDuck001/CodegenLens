using NUnit.Framework;

namespace CodegenLens.Editor.Tests
{
    public sealed class DisplayPathsTests
    {
        private readonly DisplayPaths paths = new DisplayPaths(@"D:\Work Space\Demo");

        [TestCase(@"d:\work space\demo\Assets\Weapons\Gun.cs", "Assets/Weapons/Gun.cs")]
        [TestCase("D:/Work Space/Demo/Packages/com.test/Assets/Gun.cs", "Packages/com.test/Assets/Gun.cs")]
        [TestCase("/old/Packages/Build/Assets/Weapons/Gun.cs", "Assets/Weapons/Gun.cs")]
        [TestCase(@"\\server\share\Demo\Packages\com.test\Gun.cs", "Packages/com.test/Gun.cs")]
        [TestCase("/old/Library/PackageCache/com.test@1/Assets/Gun.cs", "Library/PackageCache/com.test@1/Assets/Gun.cs")]
        [TestCase("./Library/PackageCache/com.test@1/Gun.cs", "Library/PackageCache/com.test@1/Gun.cs")]
        [TestCase("Assets/Gun.cs", "Assets/Gun.cs")]
        [TestCase("D:/Work Space/DemoOther/Private/Gun.cs", "Gun.cs")]
        [TestCase("../../Private/Gun.cs", "Gun.cs")]
        [TestCase("/private/build/Runtime/Gun.cs", "Gun.cs")]
        public void ShowsProjectPathsOrExternalFileNames(string input, string expected)
        {
            Assert.That(paths.Relative(input), Is.EqualTo(expected));
        }

        [Test]
        public void KeepsMarkerIndentationAndLineNumberWithoutChangingTheSource()
        {
            const string marker = "\t  //<source_info:D:/Work Space/Demo/Assets/Weapon.cs:8>  ";
            var body = new SourceMethod("Body.cpp", 43, marker + "\nreturn;");
            Assert.That(paths.SourceMarker(body.Lines[0]), Is.EqualTo("\t  //<source_info:Assets/Weapon.cs:8>  "));
            Assert.That(body.Lines[0], Is.EqualTo(marker));
            Assert.That(body.LineLabel(1), Is.EqualTo("44"));
        }

        [TestCase("//<source_info:<no-source>:1>")]
        [TestCase("auto text = \"//<source_info:D:/Work Space/Demo/Assets/Gun.cs:8>\";")]
        [TestCase("// Ordinary comment mentioning D:/Work Space/Demo/Assets/Gun.cs")]
        public void LeavesOtherTextIntact(string line)
        {
            Assert.That(paths.SourceMarker(line), Is.EqualTo(line));
        }

        [Test]
        public void SourceErrorsHideExternalPackageAndEditorInstallFolders()
        {
            var display = new DisplayPaths("/work/Demo", "/tools/Unity/Editor/Data");
            string file = "/external/Local Package/Runtime/Gun.cs";
            Assert.That(display.InMessage($"Could not read '{file}'", file), Is.EqualTo("Could not read 'Gun.cs'"));
            Assert.That(display.InMessage("Missing /tools/Unity/Editor/Data/Mono/lib"),
                Is.EqualTo("Missing <Unity>/Mono/lib"));
        }

        [Test]
        public void ShortensAllProjectPathsInDiagnosticsAndTooltips()
        {
            string message = "Missing file\nd:\\work space\\demo\\Library\\Bee\\Game.dll\nSymbols: D:/Work Space/Demo/Library/Game.pdb";
            Assert.That(paths.InMessage(message), Is.EqualTo("Missing file\nLibrary/Bee/Game.dll\nSymbols: Library/Game.pdb"));
            var unix = new DisplayPaths("/home/test/Demo/");
            Assert.That(unix.InMessage("Expected folder\n/home/test/Demo/Library/Bee"), Is.EqualTo("Expected folder\nLibrary/Bee"));
        }
    }
}
