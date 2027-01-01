using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using Mono.Cecil;

namespace CodegenLens.Editor
{
    internal interface IBinaryMethodResolver
    {
        SourceMethod[] Resolve(Il2CppMethodReader reader, MethodDefinition method, CancellationToken cancellation);
    }

    internal sealed class Il2CppMethodReader : SourceMethodReader
    {
        private const string InlineSuffix = "_inline";
        private const string IndexPrefix = "// Method Definition Index: ";

        private readonly Lazy<BuildLayout> layout;
        private readonly CodegenTarget target;
        public BuildLayout Build => layout.Value;
        private readonly SourceMethod sourceMethod;
        private readonly Dictionary<string, int> overloads = new Dictionary<string, int>();
        public int ParameterCount { get; private set; }
        internal int? LinkedSlot { get; private set; }
        public IBinaryMethodResolver Resolver { get; }
        public string LookupInfo { get; private set; }

        internal void RecordOverload(string symbol, int parameters) => overloads[BaseSymbol(symbol)] = parameters;

        public int? OverloadParameterCount(string symbol)
        {
            if (symbol == null)
                return null;
            return overloads.TryGetValue(BaseSymbol(symbol), out int count) ? count : (int?)null;
        }

        public Il2CppMethodReader(SourceFile source, string project, SourceMethod sourceMethod, CodegenTarget target = null) : base(source)
        {
            this.target = target ?? CodegenTarget.Current;
            layout = new Lazy<BuildLayout>(() => this.target.LocateBuild(project));
            this.sourceMethod = sourceMethod;
            Resolver = this.target.CreateMethodResolver();
        }

        public static bool IsInline(string symbol) => symbol.EndsWith(InlineSuffix, StringComparison.Ordinal);

        private static string BaseSymbol(string symbol) =>
            IsInline(symbol) ? symbol.Substring(0, symbol.Length - InlineSuffix.Length) : symbol;

        public static string InlineSymbol(string symbol) => BaseSymbol(symbol) + InlineSuffix;

        public static IEnumerable<string> NativeSymbols(SourceMethod[] bodies, bool includeInline)
        {
            var names = bodies.Select(body => body.Identifier);
            if (includeInline)
                names = names.Concat(bodies.Select(body => InlineSymbol(body.Identifier)));
            return names.Distinct();
        }

        public static SourceMethod[] RelatedBodies(SourceMethod[] bodies, SourceMethod selected)
        {
            string symbol = BaseSymbol(selected.Identifier);
            string inline = symbol + InlineSuffix;
            return bodies.Where(body => body.Identifier == symbol || body.Identifier == inline).ToArray();
        }

        internal SourceMethod ReadInlineBody(string unit, string symbol, CancellationToken cancellation)
        {
            if (string.IsNullOrEmpty(unit) || !unit.EndsWith(".cpp", StringComparison.Ordinal) ||
                unit != Path.GetFileName(unit) || !IsInline(symbol))
                return null;
            string file = Path.Combine(Build.Cpp, unit);
            if (!File.Exists(file))
                return null;
            return FindBodies(new[] { file }, new HashSet<string> { symbol },
                BaseSymbol(symbol), cancellation).FirstOrDefault();
        }

        protected override SourceMethod[] ReadMethods(CancellationToken cancellation)
        {
            string missing = Build.MissingOutputMessage(target.Label);
            if (missing != null)
                throw new InvalidDataException(missing);

            string assembly = Source.AssemblyName;
            var dll = assembly + ".dll";
            var stripped = Path.Combine(Build.Stripped, dll);
            var player = Build.Player == null ? stripped : Path.Combine(Build.Player, dll);
            string missingFile = new[] { player, stripped }.FirstOrDefault(path => !File.Exists(path));
            if (missingFile != null)
                throw new InvalidDataException($"No IL2CPP output for {assembly} in the {target.Label} build. " +
                    $"Check that the player includes this assembly and rebuild.\n\nMissing file\n{missingFile}");
            string pdb = Path.ChangeExtension(player, ".pdb");
            if (!File.Exists(pdb))
                throw new InvalidDataException($"Player debug symbols are missing for {assembly}. Rebuild the {target.Label} player.\n\nMissing file\n{pdb}");

            cancellation.ThrowIfCancellationRequested();
            using var playerModule = ModuleDefinition.ReadModule(player, new ReaderParameters { ReadSymbols = true });
            var playerMethod = ManagedMethodResolver.FindPlayerMethod(playerModule, Source, sourceMethod,
                Build.Root, target.Label, cancellation);
            ParameterCount = (playerMethod.DebugInformation.StateMachineKickOffMethod ?? playerMethod).Parameters.Count;
            overloads.Clear();

            using var strippedModule = player == stripped ? null : ModuleDefinition.ReadModule(stripped);
            var strippedMethod = ManagedMethodResolver.FindStrippedMethod(playerMethod, strippedModule ?? playerModule);

            LinkedSlot = null;
            if (Build.RequiresLinkedSlot)
            {
                if (!File.Exists(Build.Metadata))
                    throw new InvalidDataException("Unity 2020.3 needs global-metadata.dat to identify the linked method slot. Rebuild this player.");
                using var metadata = new Il2CppMetadata(Build.Metadata);
                LinkedSlot = metadata.LinkedSlot(strippedMethod);
            }

            LookupInfo = null;
            if (Resolver != null)
            {
                try
                {
                    var resolved = Resolver.Resolve(this, strippedMethod, cancellation);
                    if (resolved.Length > 0)
                    {
                        LookupInfo = "Method found through native IL2CPP registration.";
                        return resolved;
                    }
                    LookupInfo = "No generated body matched the registered native functions.";
                }
                catch (Exception error) when (error is IOException || error is InvalidDataException ||
                    error is UnauthorizedAccessException || error is NotSupportedException)
                {
                    cancellation.ThrowIfCancellationRequested();
                    LookupInfo = error.Message;
                }
                overloads.Clear();
            }

            cancellation.ThrowIfCancellationRequested();
            return ReadGeneratedTables(strippedMethod, cancellation);
        }

        private SourceMethod[] ReadGeneratedTables(MethodDefinition strippedMethod, CancellationToken cancellation)
        {
            string cpp = Build.Cpp;
            string assembly = Source.AssemblyName;
            var table = Path.Combine(cpp, assembly + "_CodeGen.c");
            if (!File.Exists(table))
                throw new InvalidDataException((LookupInfo == null ? "" : LookupInfo + "\n\n") +
                    $"Missing IL2CPP method table for {assembly}. Rebuild the {target.Label} player.\n\nMissing file\n{table}");

            LookupInfo = "Method found through the generated C++ tables." +
                (LookupInfo == null ? "" : "\n" + LookupInfo);
            var files = Directory.EnumerateFiles(cpp, assembly + "*.cpp")
                .Where(path => Path.GetFileName(path) == assembly + ".cpp" ||
                    Path.GetFileName(path).StartsWith(assembly + "__", StringComparison.Ordinal)).ToArray();
            if (strippedMethod.HasGenericParameters)
                return ReadGenericMethods(cpp, files, table, strippedMethod, cancellation);

            string symbol = ReadPointer(table, strippedMethod);
            var targets = new HashSet<string> { symbol };
            if (strippedMethod.IsGetter || strippedMethod.IsSetter ||
                (strippedMethod.ImplAttributes & MethodImplAttributes.AggressiveInlining) != 0)
                targets.Add(InlineSymbol(symbol));
            var bodies = FindBodies(files, targets, symbol, cancellation)
                .OrderBy(body => body.Identifier != symbol).ToArray();
            if (bodies.Length == 0)
                throw new InvalidDataException("The generated function body was not found in this build.");
            return bodies;
        }

        private static IEnumerable<(int slot, string pointer)> MethodPointers(string path, bool generic = false,
            ISet<int> requested = null, CancellationToken cancellation = default)
        {
            int slot = 0;
            bool inTable = false;
            foreach (string line in File.ReadLines(path))
            {
                cancellation.ThrowIfCancellationRequested();
                if (!inTable)
                {
                    inTable = generic
                        ? line.Contains("g_Il2CppGenericMethodPointers[") && line.Contains("=")
                        : line.Contains("Il2CppMethodPointer s_methodPointers[");
                    continue;
                }

                int start = 0;
                while (start < line.Length && char.IsWhiteSpace(line[start]))
                    start++;
                if (start == line.Length || line[start] == '{')
                    continue;
                if (line[start] == '}')
                    break;

                int index = slot++;
                if (requested != null && !requested.Contains(index))
                    continue;
                string entry = line.Trim();
                if (generic)
                {
                    int comment = entry.IndexOf("/*", StringComparison.Ordinal);
                    if (comment >= 0)
                        entry = entry.Substring(0, comment);
                    entry = entry.Substring(entry.LastIndexOf('&') + 1).Trim();
                }
                yield return (index, entry.TrimEnd(','));
            }
        }

        internal Dictionary<int, string> ReadPointerNames(RegisteredMethods methods, CancellationToken cancellation)
        {
            bool generic = methods.Definition.HasValue;
            string table = Path.Combine(Build.Cpp, generic ? "Il2CppGenericMethodPointerTable.c" :
                Source.AssemblyName + "_CodeGen.c");
            if (generic && !File.Exists(table))
                table = Path.ChangeExtension(table, ".cpp");

            var requested = new HashSet<int>(methods.Slots.Select(s => s.slot));
            requested.UnionWith(methods.Overloads.Select(o => o.slot));
            var names = new Dictionary<int, string>();
            foreach (var (slot, name) in MethodPointers(table, generic, requested, cancellation))
            {
                if (name == "" || name == "NULL" || name == "0" || name == "nullptr")
                    throw new InvalidDataException("Missing function name in the generated pointer table.");
                names.Add(slot, name);
                if (names.Count == requested.Count)
                    return names;
            }
            throw new InvalidDataException("Missing registered slots in the generated pointer table.");
        }

        private string ReadPointer(string path, MethodDefinition method)
        {
            var siblings = method.DeclaringType.Methods;
            int firstSlot = LinkedSlot ?? ManagedMethodResolver.MethodSlot(siblings[0]);
            int selectedSlot = LinkedSlot ?? ManagedMethodResolver.MethodSlot(method);
            string symbol = null;
            foreach (var (slot, pointer) in MethodPointers(path).Skip(firstSlot).Take(LinkedSlot.HasValue ? 1 : siblings.Count))
            {
                var sibling = siblings[slot - firstSlot];
                if (slot == selectedSlot)
                    symbol = pointer;
                else if (sibling.Name == method.Name && pointer != "NULL" && pointer != "0")
                    RecordOverload(pointer, sibling.Parameters.Count);
            }
            if (symbol == null)
                throw new InvalidDataException("The IL2CPP method table does not match the stripped assembly.");
            if (symbol == "NULL" || symbol == "0")
                throw new InvalidDataException("IL2CPP did not emit a standalone function for this method.");
            return symbol;
        }

        private SourceMethod[] ReadGenericMethods(string cpp, string[] files, string table, MethodDefinition method,
            CancellationToken cancellation)
        {
            string prefix = method.DeclaringType.Name + "_" + method.Name + "_Tis";
            var declaration = new Regex(@"\b" + Regex.Escape(prefix) + @"\w+_m[A-F0-9]{40}(?:_[gf]shared)?(?=\s*\()");
            var symbols = new HashSet<string>();
            int? definitionIndex = null;
            foreach (var file in files)
            {
                cancellation.ThrowIfCancellationRequested();
                string text = File.ReadAllText(file);
                if (!definitionIndex.HasValue && text.Contains(IndexPrefix))
                    definitionIndex = DefinitionIndex(text, table, method);
                foreach (Match match in declaration.Matches(text))
                    symbols.Add(match.Value);
            }
            bool ambiguous = method.Module.GetTypes().Where(t => t.Name == method.DeclaringType.Name)
                .SelectMany(t => t.Methods).Any(m => m != method && m.HasGenericParameters && m.Name == method.Name);
            string owner = $"// {method.ReturnType.FullName} {method.DeclaringType.FullName}::{method.Name}<";
            string parameters = ">(" + string.Join(",", method.Parameters.Select(p => p.ParameterType.FullName)) + ")";

            bool MatchesDefinition(string comment, SourceMethod body)
            {
                if (definitionIndex.HasValue && comment.StartsWith(IndexPrefix, StringComparison.Ordinal))
                    return comment == IndexPrefix + definitionIndex;
                if (body.Code.Contains("//<source_info:"))
                    return body.LineMap != null;
                if (comment.StartsWith("// ", StringComparison.Ordinal) && comment.Contains("::"))
                    return comment.StartsWith(owner, StringComparison.Ordinal) &&
                        comment.EndsWith(parameters, StringComparison.Ordinal);
                return !ambiguous && !comment.StartsWith(IndexPrefix, StringComparison.Ordinal);
            }
            var bodies = FindBodies(Directory.EnumerateFiles(cpp, "GenericMethods*.cpp"), symbols, prefix,
                cancellation, MatchesDefinition).ToArray();
            if (bodies.Length == 0)
                throw new InvalidDataException(ambiguous
                    ? "Cannot distinguish these generic definitions in this build. Try a build with EmitSourceMapping."
                    : "No generated specialization was found for this generic method.");
            return bodies;
        }

        private static int? DefinitionIndex(string text, string table, MethodDefinition method)
        {
            var slots = new Dictionary<string, int>();
            foreach (var (pointerSlot, pointer) in MethodPointers(table))
            {
                if (pointer != "NULL" && pointer != "0")
                    slots[pointer] = pointerSlot;
            }
            using var lines = new StringReader(text);
            string line;
            int? index = null;
            while ((line = lines.ReadLine()) != null)
            {
                if (index.HasValue && line.StartsWith("IL2CPP_", StringComparison.Ordinal) &&
                    slots.TryGetValue(FunctionName(line), out int slot))
                {
                    int offset = ManagedMethodResolver.MethodSlot(method);
                    return index.Value + (offset - slot);
                }
                index = line.StartsWith(IndexPrefix, StringComparison.Ordinal) &&
                    int.TryParse(line.Substring(IndexPrefix.Length), out int value) ? value : (int?)null;
            }
            return null;
        }

        internal SourceMethod[] ReadBySymbols(string[] symbols, ISet<string> units, int? definition,
            CancellationToken cancellation, int? sharedSlots = null)
        {
            cancellation.ThrowIfCancellationRequested();
            var remaining = new HashSet<string>(symbols, StringComparer.Ordinal);
            int wanted = sharedSlots ?? remaining.Count;
            int found = 0;
            var targets = new HashSet<string>(remaining, StringComparer.Ordinal);
            targets.UnionWith(symbols.Select(InlineSymbol));
            var bodies = new List<SourceMethod>();

            bool MatchesDefinition(string comment, SourceMethod _) =>
                !definition.HasValue || comment == IndexPrefix + definition.Value ||
                (!sharedSlots.HasValue && !comment.StartsWith(IndexPrefix, StringComparison.Ordinal));

            int Priority(string path)
            {
                string name = Path.GetFileName(path);
                if (units.Contains(name))
                    return 0;
                if (name == Source.AssemblyName + ".cpp" ||
                    name.StartsWith(Source.AssemblyName + "__", StringComparison.Ordinal))
                    return 1;
                return name.StartsWith("Generic", StringComparison.Ordinal) ? 2 : 3;
            }

            foreach (string path in Directory.EnumerateFiles(Build.Cpp, "*.cpp").OrderBy(Priority))
            {
                cancellation.ThrowIfCancellationRequested();
                if (found >= wanted && !units.Contains(Path.GetFileName(path)))
                    break;
                foreach (var body in FindBodies(new[] { path }, targets, null, cancellation, MatchesDefinition))
                {
                    if (remaining.Remove(body.Identifier))
                        found++;
                    bodies.Add(body);
                }
            }

            if (sharedSlots.HasValue && found != wanted)
                throw new InvalidDataException("Shared native addresses could not be matched to all registered C++ bodies.");

            var byName = bodies.ToLookup(body => body.Identifier);
            return symbols.SelectMany(symbol => byName[symbol].Concat(byName[InlineSymbol(symbol)]))
                .Distinct().ToArray();
        }

        private string RegisteredLabel(string symbol)
        {
            string name = Regex.Replace(BaseSymbol(symbol), @"_[tm][A-F0-9]{40}", "");
            string inline = IsInline(symbol) ? "   (inline)" : "";
            string marker = "_" + sourceMethod.Identifier + "_Tis";
            int start = name.IndexOf(marker, StringComparison.Ordinal);
            if (start < 0)
                return name + inline;

            string arguments = name.Substring(start + marker.Length);
            if (arguments.EndsWith("_fshared", StringComparison.Ordinal))
                return sourceMethod.Identifier + "   (fully shared)" + inline;
            return sourceMethod.Identifier + "<" + arguments.Replace("_Tis", ", ") + ">" + inline;
        }

        private static string DefinitionComment(string[] lines, int header)
        {
            for (int i = header - 1; i >= 0; i--)
            {
                string line = lines[i].Trim();
                if (line.Length == 0 || line.StartsWith("#", StringComparison.Ordinal) ||
                    line == "IL2CPP_DISABLE_OPTIMIZATIONS")
                    continue;
                return line;
            }
            return "";
        }

        private static string FunctionName(string line)
        {
            int paren = line.IndexOf('(');
            if (paren < 0) return "";
            string header = line.Substring(0, paren).TrimEnd();
            return header.Substring(header.LastIndexOf(' ') + 1);
        }

        private IEnumerable<SourceMethod> FindBodies(IEnumerable<string> files, HashSet<string> symbols,
            string prefix, CancellationToken cancellation, Func<string, SourceMethod, bool> accept = null)
        {
            foreach (string file in files)
            {
                if (symbols.Count == 0) yield break;
                cancellation.ThrowIfCancellationRequested();
                string text = File.ReadAllText(file);
                if (prefix != null && !text.Contains(prefix))
                    continue;
                if (prefix == null && symbols.Count <= 2 && !symbols.Any(text.Contains))
                    continue;
                var lines = text.Split('\n');
                for (int i = 0; i + 1 < lines.Length; i++)
                {
                    if ((i & 1023) == 0)
                        cancellation.ThrowIfCancellationRequested();
                    if (!lines[i].StartsWith("IL2CPP_", StringComparison.Ordinal) ||
                        lines[i + 1].TrimEnd() != "{")
                        continue;
                    string symbol = FunctionName(lines[i]);
                    if (!symbols.Contains(symbol))
                        continue;
                    int end = Array.FindIndex(lines, i + 2, line => line.TrimEnd() == "}");
                    if (end < 0)
                        throw new InvalidDataException("The generated C++ function is incomplete.");
                    string fileName = Path.GetFileName(file);
                    string label = fileName;
                    if (prefix == null)
                        label += "   " + RegisteredLabel(symbol);
                    else if (symbol == prefix + InlineSuffix)
                        label += "   (inline)";
                    else if (symbol != prefix)
                        label += "   " + Regex.Replace(symbol.Substring(prefix.Length), @"_[tm][A-F0-9]{40}(?:_[gf]shared)?", "");
                    var body = new SourceMethod(label, i + 1, string.Join("\n", lines, i, end - i + 1), symbol,
                        cppFileName: fileName);
                    UnitySourceMap.Apply(Source, sourceMethod, body);
                    if (accept == null || accept(DefinitionComment(lines, i), body))
                    {
                        symbols.Remove(symbol);
                        yield return body;
                    }
                    i = end;
                }
            }
        }
    }
}
