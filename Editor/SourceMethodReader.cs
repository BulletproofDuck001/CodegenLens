using System.Linq;
using System.Threading;

namespace CodegenExplorer.Editor
{
    internal abstract class SourceMethodReader
    {
        protected readonly SourceFile Source;

        protected SourceMethodReader(SourceFile source)
        {
            Source = source;
        }

        public SourceMethod[] Read(CancellationToken cancellation = default)
        {
            cancellation.ThrowIfCancellationRequested();
            var methods = ReadMethods(cancellation);
            cancellation.ThrowIfCancellationRequested();

            if (methods.Length < 2)
                return methods;

            var byLabel = methods.ToLookup(method => method.Label);
            if (byLabel.Count == methods.Length)
                return methods;

            return methods.Select(method => byLabel[method.Label].Count() > 1
                ? method.WithLocationLabel()
                : method).ToArray();
        }

        protected abstract SourceMethod[] ReadMethods(CancellationToken cancellation);
    }
}
