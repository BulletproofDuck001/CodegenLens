using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using UnityEditor;

namespace CodegenLens.Editor
{
#if UNITY_6000_7_OR_NEWER
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
#endif
    internal sealed class CSharpMethodReader : SourceMethodReader
    {
        public CSharpMethodReader(SourceFile source) : base(source) { }

        private static readonly Lazy<(object defaults, MethodInfo parse)> Roslyn = new Lazy<(object, MethodInfo)>(() =>
        {
            var directory = FindRoslynDirectory(EditorApplication.applicationContentsPath);
            LoadRoslynAssembly(Path.Combine(directory, "Microsoft.CodeAnalysis.dll"));
            var assembly = LoadRoslynAssembly(Path.Combine(directory, "Microsoft.CodeAnalysis.CSharp.dll"));
            var options = assembly.GetType("Microsoft.CodeAnalysis.CSharp.CSharpParseOptions", true);
            var factory = assembly.GetType("Microsoft.CodeAnalysis.CSharp.SyntaxFactory", true);
            var defaults = options.GetProperty("Default")?.GetValue(null);
            var parse = factory.GetMethod("ParseCompilationUnit", new[] { typeof(string), typeof(int), options });
            if (defaults == null || parse == null)
                throw new NotSupportedException($"Incompatible C# parser in {assembly.FullName}.");
            return (defaults, parse);
        });

        internal static string FindRoslynDirectory(string editorContents)
        {
            var mono = Path.Combine(editorContents, "MonoBleedingEdge/lib/mono");
            foreach (string folder in new[] { "4.5", "msbuild/Current/bin/Roslyn", "msbuild/15.0/bin/Roslyn" })
            {
                string directory = Path.Combine(mono, folder);
                string core = Path.Combine(directory, "Microsoft.CodeAnalysis.dll");
                string csharp = Path.Combine(directory, "Microsoft.CodeAnalysis.CSharp.dll");
                if (File.Exists(core) && File.Exists(csharp) &&
                    AssemblyName.GetAssemblyName(core).Version == AssemblyName.GetAssemblyName(csharp).Version)
                    return directory;
            }
            throw new FileNotFoundException($"Cannot find a matching pair of Roslyn C# libraries under {mono}. Check the Unity Editor installation.");
        }

        private static Assembly LoadRoslynAssembly(string path)
        {
#if UNITY_6000_5_OR_NEWER
            return UnityEngine.Assemblies.CurrentAssemblies.LoadFromPath(path);
#else
            return Assembly.LoadFrom(path);
#endif
        }

        protected override SourceMethod[] ReadMethods(CancellationToken cancellation)
        {
            string text = File.ReadAllText(Source.PhysicalPath);
            var parser = Roslyn.Value;
            dynamic defaults = parser.defaults;
            object options = defaults.WithPreprocessorSymbols(Source.Defines);
            dynamic root = parser.parse.Invoke(null, new[] { text, 0, options });

            var methods = new List<SourceMethod>();
            var statements = new Dictionary<int, (int first, int last)>();
            var nodes = root.DescendantNodes();
            foreach (object node in nodes)
            {
                cancellation.ThrowIfCancellationRequested();
                string kind = node.GetType().Name;
                var (name, identifier) = MethodNames(node, kind);
                RecordStatement(node, kind, name != null, statements);
                if (name == null)
                    continue;

                dynamic method = node;
                var parameters = new List<string>();
                bool accessor = IsAccessor(kind);
                if (!accessor)
                    foreach (dynamic parameter in method.ParameterList.Parameters)
                        parameters.Add($"{parameter.Modifiers} {parameter.Type}".Trim());

                string owner = ContainingType(method.Parent);
                string signature = accessor ? owner + name : $"{owner}{name}({string.Join(", ", parameters)})";
                signature = string.Join(" ", signature.Split((char[])null, StringSplitOptions.RemoveEmptyEntries));
                var position = method.GetLocation().GetLineSpan().StartLinePosition;
                int line = position.Line;
                int column = position.Character;
                int start = method.SpanStart;
                int end = method.Span.End;

                if (string.IsNullOrWhiteSpace(text.Substring(start - column, column)))
                    start -= column;

                int firstColumn = start == method.SpanStart ? column + 1 : 1;
                methods.Add(new SourceMethod(signature, line + 1, text.Substring(start, end - start), identifier,
                    firstColumn, statements: statements));
            }

            return methods.OrderBy(method => method.Label, StringComparer.OrdinalIgnoreCase).ToArray();
        }

        private static void RecordStatement(object node, string kind, bool declaration,
            Dictionary<int, (int first, int last)> ranges)
        {
            dynamic syntax = node;
            if (declaration && !IsProperty(kind))
            {
                var end = syntax.Body == null ? syntax.GetLastToken() :
                    syntax.Body.OpenBraceToken.GetPreviousToken();
                Add(AfterAttributes(syntax), end);
            }
            else if (declaration || kind == "AttributeListSyntax" || Syntax.SwitchLabel.IsInstanceOfType(node))
                Add(syntax.GetFirstToken(), syntax.GetLastToken());
            else if (kind == "CatchClauseSyntax")
                Add(syntax.CatchKeyword, syntax.Block.OpenBraceToken.GetPreviousToken());
            else if (kind == "DoStatementSyntax")
                Add(syntax.WhileKeyword, syntax.SemicolonToken);
            else if (Syntax.Statement.IsInstanceOfType(node))
            {
                dynamic end = null;
                foreach (dynamic token in syntax.ChildTokens())
                    if (token.Text == ")" || token.Text == ";")
                        end = token;
                if (end != null)
                    Add(syntax.GetFirstToken(), end);
            }

            void Add(dynamic firstToken, dynamic lastToken)
            {
                int first = firstToken.GetLocation().GetLineSpan().StartLinePosition.Line + 1;
                int last = lastToken.GetLocation().GetLineSpan().EndLinePosition.Line + 1;
                if (first == last)
                {
                    if (ranges.TryGetValue(first, out var outer) && first > outer.first && first < outer.last)
                        ranges.Remove(first);
                    return;
                }
                for (int line = first; line <= last; line++)
                    ranges[line] = (first, last);
            }
        }

        private static class Syntax
        {
            public static readonly Type Statement = Find("StatementSyntax");
            public static readonly Type SwitchLabel = Find("SwitchLabelSyntax");
            public static readonly Type TypeDeclaration = Find("TypeDeclarationSyntax");

            private static Type Find(string name) =>
                Roslyn.Value.parse.Module.Assembly.GetType("Microsoft.CodeAnalysis.CSharp.Syntax." + name, true);
        }

        private static dynamic AfterAttributes(dynamic node)
        {
            int count = node.AttributeLists.Count;
            return count == 0 ? node.GetFirstToken() :
                node.AttributeLists[count - 1].CloseBracketToken.GetNextToken();
        }

        private static bool IsProperty(string kind) =>
            kind == "PropertyDeclarationSyntax" || kind == "IndexerDeclarationSyntax";

        private static bool IsAccessor(string kind) =>
            IsProperty(kind) || kind == "AccessorDeclarationSyntax";

        private static (string displayName, string identifier) MethodNames(object node, string kind)
        {
            dynamic method = node;
            if (IsAccessor(kind))
            {
                bool explicitAccessor = kind == "AccessorDeclarationSyntax";
                dynamic property = explicitAccessor ? method.Parent.Parent : method;
                if (!explicitAccessor && property.ExpressionBody == null)
                    return default;
                string keyword = explicitAccessor ? method.Keyword.ValueText : "get";
                if (keyword != "get" && keyword != "set" && keyword != "init")
                    return default;
                bool indexer = property.GetType().Name == "IndexerDeclarationSyntax";
                string name = indexer ? "Item" : property.Identifier.ValueText;
                string label = indexer ? $"this{property.ParameterList}" : name;
                return ($"{property.ExplicitInterfaceSpecifier}{label}.{keyword}",
                    (keyword == "get" ? "get_" : "set_") + name);
            }
            switch (kind)
            {
                case "MethodDeclarationSyntax":
                    return ($"{method.ExplicitInterfaceSpecifier}{method.Identifier}{method.TypeParameterList}",
                        method.Identifier.ValueText);
                case "LocalFunctionStatementSyntax":
                    return ($"{method.Identifier}{method.TypeParameterList}", $"g__{method.Identifier.ValueText}|");
                case "ConstructorDeclarationSyntax":
                    return (method.Identifier.Text, method.Modifiers.ToString().Contains("static") ? ".cctor" : ".ctor");
                case "DestructorDeclarationSyntax":
                    return ($"~{method.Identifier}", "Finalize");
                case "OperatorDeclarationSyntax":
                    return ($"operator {method.OperatorToken}", "op_");
                case "ConversionOperatorDeclarationSyntax":
                    return ($"{method.ImplicitOrExplicitKeyword} operator {method.Type}", "op_");
                default:
                    return default;
            }
        }

        private static bool IsOwner(object node)
        {
            string kind = node.GetType().Name;
            return kind == "MethodDeclarationSyntax" || kind == "LocalFunctionStatementSyntax" ||
                   Syntax.TypeDeclaration.IsInstanceOfType(node);
        }

        private static string ContainingType(dynamic node)
        {
            var owners = new Stack<string>();
            for (dynamic parent = node; parent != null; parent = parent.Parent)
                if (IsOwner(parent))
                    owners.Push($"{parent.Identifier}{parent.TypeParameterList}.");
            return string.Concat(owners);
        }
    }
}
