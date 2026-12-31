using System;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading;
using UnityEditor;

namespace CodegenExplorer.Editor
{
    internal static class SourceMappingSettings
    {
        public const string Argument = "--file-generation-option=EmitSourceMapping";

        private static readonly Regex Token = new Regex(@"(?:[^\s""]|""(?:[^""\\]|\\.)*"")+");

        public static bool Enabled
        {
            get => FindArgument(PlayerSettings.GetAdditionalIl2CppArgs()) != null;
            set
            {
                string args = PlayerSettings.GetAdditionalIl2CppArgs();
                var match = FindArgument(args);
                if (value == (match != null))
                    return;

                if (value)
                {
                    PlayerSettings.SetAdditionalIl2CppArgs(args.Length == 0 ? Argument : args + " " + Argument);
                    return;
                }

                while (match != null)
                {
                    int start = match.Index;
                    int end = start + match.Length;
                    if (start > 0 && char.IsWhiteSpace(args[start - 1]))
                        start--;
                    else if (end < args.Length && char.IsWhiteSpace(args[end]))
                        end++;
                    args = args.Remove(start, end - start);
                    match = FindArgument(args);
                }
                PlayerSettings.SetAdditionalIl2CppArgs(args);
            }
        }

        public static bool BuiltWithoutMapping(BuildLayout build, CancellationToken cancellation)
        {
            if (!File.Exists(Path.Combine(build.Cpp, "Il2CppCodeRegistration.cpp")) ||
                !Directory.Exists(build.Stripped) ||
                File.Exists(Path.Combine(build.Cpp, "Symbols", "LineNumberMappings.json")))
                return false;

            try
            {
                string legacy = Path.Combine(build.Cpp, "..", "il2cpp_settings.json");
                if (File.Exists(legacy))
                {
                    string settings = File.ReadAllText(legacy);
                    return settings.Contains("\"Arguments\"") && settings.Contains("--convert-to-cpp") &&
                        !settings.Contains("EmitSourceMapping");
                }

                string bee = Path.Combine(build.Root, "Library", "Bee");
                bool found = false;
                foreach (string graph in Directory.EnumerateFiles(bee, "Player*.dag.json"))
                {
                    foreach (string line in File.ReadLines(graph))
                    {
                        cancellation.ThrowIfCancellationRequested();
                        if (!line.Contains("\"Action\"") ||
                            (!line.Contains("--convert-to-cpp") && !line.Contains(".rsp")))
                            continue;

                        string command = line.Replace("\\\"", "\"").Replace("\\\\", "/");
                        if (!command.Contains("--convert-to-cpp"))
                        {
                            var response = Regex.Match(command, @"/il2cpp(?:\.exe)?""?\s+@""?Library/Bee/artifacts/rsp/(\d+\.rsp)\b");
                            if (!response.Success)
                                continue;
                            command = File.ReadAllText(Path.Combine(bee, "artifacts", "rsp", response.Groups[1].Value));
                        }
                        if (!ConvertsTo(command, build))
                            continue;

                        if (command.Contains("EmitSourceMapping"))
                            return false;
                        found = true;
                    }
                }
                return found;
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
            {
                return false;
            }
        }

        private static bool ConvertsTo(string command, BuildLayout build)
        {
            const string output = "--generatedcppdir=";
            if (!command.Contains("--convert-to-cpp") || !command.Contains(output))
                return false;

            int start = command.IndexOf(output, StringComparison.Ordinal) + output.Length;
            string directory = Token.Match(command, start).Value.Replace("\"", "").Replace('\\', '/').TrimEnd('/');
            if (!Path.IsPathRooted(directory))
                directory = Path.Combine(build.Root, directory);
            var comparison = Path.DirectorySeparatorChar == '\\' ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            return directory.Replace('\\', '/').Equals(build.Cpp.Replace('\\', '/'), comparison);
        }

        private static Match FindArgument(string args)
        {
            foreach (Match token in Token.Matches(args))
                if (token.Value.Replace("\"", "") == Argument)
                    return token;
            return null;
        }
    }
}
