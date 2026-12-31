using System;
using System.Threading;
using System.Threading.Tasks;

namespace CodegenExplorer.Editor
{
    internal sealed class EditorLookup
    {
        private readonly Action repaint;
        private CancellationTokenSource pending;
        public bool IsRunning => pending != null;

        public EditorLookup(Action repaint)
        {
            this.repaint = repaint;
        }

        public void Cancel()
        {
            pending?.Cancel();
            pending = null;
        }

        public async void Run<T>(Func<CancellationToken, T> read, Action<T> loaded, Action<string> failed)
        {
            Cancel();
            using var request = new CancellationTokenSource();
            pending = request;
            try
            {
                var result = await Task.Run(() => read(request.Token), request.Token);
                if (request.IsCancellationRequested)
                    return;

                pending = null;
                loaded(result);
            }
            catch (Exception error)
            {
                if (!request.IsCancellationRequested)
                    failed(error.GetBaseException().Message);
            }
            finally
            {
                if (pending == request)
                    pending = null;
                if (!request.IsCancellationRequested)
                    repaint();
            }
        }
    }
}
