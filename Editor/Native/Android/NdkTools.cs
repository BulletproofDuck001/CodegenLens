using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;

namespace CodegenLens.Editor
{
    internal interface ILlvmTools
    {
        IEnumerable<string> Run(string tool, CancellationToken cancellation, params string[] arguments);
    }

    internal sealed class NdkTools : ILlvmTools
    {
        private readonly Lazy<string> bin;
        private readonly string extension;

        public NdkTools(string androidPlayer)
        {
            extension = RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? ".exe" : "";
            bin = new Lazy<string>(() => LocateTools(androidPlayer));
        }

        private string LocateTools(string androidPlayer)
        {
            string host = RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? "windows-x86_64" :
                RuntimeInformation.IsOSPlatform(OSPlatform.OSX) ? "darwin-x86_64" : "linux-x86_64";
            var roots = new[]
            {
                string.IsNullOrEmpty(androidPlayer) ? null : Path.Combine(androidPlayer, "NDK"),
                Environment.GetEnvironmentVariable("ANDROID_NDK_ROOT"),
                Environment.GetEnvironmentVariable("ANDROID_NDK_HOME")
            };
            var required = new[] { "llvm-readelf", "llvm-dwarfdump", "llvm-nm", "llvm-objdump", "llvm-addr2line" };
            string path = roots.Where(root => !string.IsNullOrEmpty(root) && Path.IsPathRooted(root))
                .Select(root => Path.Combine(root, "toolchains/llvm/prebuilt", host, "bin"))
                .FirstOrDefault(folder => required.All(tool => File.Exists(Path.Combine(folder, tool + extension))));
            if (path == null)
                throw new InvalidOperationException("ARM64 disassembly needs the Android NDK's LLVM tools. " +
                    "Set ANDROID_NDK_ROOT or ANDROID_NDK_HOME to the NDK folder (r23b or newer) and restart Unity.");
            return path;
        }

        public IEnumerable<string> Run(string tool, CancellationToken cancellation, params string[] arguments)
        {
            cancellation.ThrowIfCancellationRequested();
            string executable = Path.Combine(bin.Value, tool + extension);
            if (!File.Exists(executable))
                throw new FileNotFoundException($"The Android NDK is missing {tool}.");

            return ToolProcess.Run(executable, cancellation, arguments);
        }
    }
}
