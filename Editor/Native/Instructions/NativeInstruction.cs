using System;
using System.Collections.Generic;

namespace CodegenLens.Editor
{
    internal abstract class NativeInstruction
    {
        public readonly string Op;
        public readonly string[] Args;
        public string Summary { get; protected set; }
        public string Detail { get; protected set; }
        public string Inputs { get; protected set; }
        public string Output { get; protected set; }
        public string Format { get; protected set; }
        public bool Transfer { get; protected set; }
        public bool Supported { get; protected set; }
        public string Target { get; protected set; }

        protected string A => Arg(0);
        protected string B => Arg(1);
        protected string C => Arg(2);
        protected string D => Arg(3);
        protected string Arg(int i) => i < Args.Length ? Args[i] : "";
        protected string Tail(int i) => i >= Args.Length ? "" : string.Join(", ", Args, i, Args.Length - i);

        protected string Condition { get; set; }
        public abstract bool ReadsFlags { get; }
        public abstract int Destinations { get; }

        protected NativeInstruction(string op, string[] args)
        {
            Op = op;
            Args = args;
            Summary = "Unrecognized instruction";
            Detail = "No explanation is available for this form of " + Op + ".";
            Format = Inputs = Output = "";
        }

        protected bool Explain(string summary, string detail, string inputs, string output, string format = "")
        {
            Summary = summary;
            Detail = detail;
            Inputs = inputs;
            Output = output;
            Format = format;
            return true;
        }

        protected static string[] Split(string text)
        {
            if (text.Length == 0)
                return Array.Empty<string>();

            var parts = new List<string>(4);
            int start = 0, depth = 0;
            for (int i = 0; i <= text.Length; i++)
            {
                if (i == text.Length || (depth == 0 && text[i] == ','))
                {
                    var part = text.Substring(start, i - start).Trim();
                    if (part.Length == 0 || depth != 0)
                        return Array.Empty<string>();
                    parts.Add(part);
                    start = i + 1;
                }
                else if (text[i] == '[' || text[i] == '{')
                    depth++;
                else if (text[i] == ']' || text[i] == '}')
                    depth--;
            }
            return parts.ToArray();
        }
    }
}
