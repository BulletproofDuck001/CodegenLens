using System;
using System.Text.RegularExpressions;
using UnityEditor;

namespace CodegenLens.Editor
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

        private static Match FindArgument(string args)
        {
            foreach (Match token in Token.Matches(args))
                if (token.Value.Replace("\"", "") == Argument)
                    return token;
            return null;
        }
    }
}
