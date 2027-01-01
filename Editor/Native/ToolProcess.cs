using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;

namespace CodegenLens.Editor
{
    internal static class ToolProcess
    {
        private static readonly object LaunchLock = new object();

        public static IEnumerable<string> Run(string executable, CancellationToken cancellation, params string[] arguments)
        {
            cancellation.ThrowIfCancellationRequested();
            string tool = Path.GetFileName(executable);
            using var process = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = executable,
                    Arguments = string.Join(" ", arguments.Select(arg => "\"" + arg.Replace("\"", "\\\"") + "\"")),
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                }
            };
            lock (LaunchLock)
            {
                cancellation.ThrowIfCancellationRequested();
                process.Start();
            }

            var error = process.StandardError.ReadToEndAsync();
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
            timeout.CancelAfter(TimeSpan.FromMinutes(1));
            using var registration = timeout.Token.Register(Stop);
            try
            {
                string line;
                while ((line = process.StandardOutput.ReadLine()) != null)
                {
                    cancellation.ThrowIfCancellationRequested();
                    yield return line;
                }
                process.WaitForExit();
                cancellation.ThrowIfCancellationRequested();
                if (timeout.IsCancellationRequested)
                    throw new TimeoutException($"{tool} timed out.");
                if (process.ExitCode != 0)
                    throw new InvalidDataException($"{tool} failed. {error.GetAwaiter().GetResult().Trim()}");
            }
            finally
            {
                Stop();
            }

            void Stop()
            {
                try { if (!process.HasExited) process.Kill(); }
                catch (InvalidOperationException) { }
                catch (Win32Exception) { }
            }
        }
    }
}
