using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace Unity2DGems.BinarySave
{
    /// <summary>
    /// Runs binary encoding, SHA-256 hashing and physical disk writes on a background worker thread.
    /// The simulation/main thread only performs a millisecond pure-data snapshot copy.
    /// </summary>
    public sealed class AsyncSaveCoordinator<T> : IDisposable where T : IBinarySaveData
    {
        sealed class WorkerResult
        {
            public BinaryLoadResult<T> Loaded;
            public Exception Error;
            public double WorkerMs;
        }

        readonly SafeBinaryStore<T> _store;
        readonly int _ownerThreadId = Thread.CurrentThread.ManagedThreadId;
        Task<WorkerResult> _task;
        bool _disposed;

        public bool Busy => _task != null;
        public bool IsLoading { get; private set; }
        public bool LastSucceeded { get; private set; }
        public double LastCaptureMs { get; private set; }
        public double LastWorkerMs { get; private set; }
        public string StatusMessage { get; private set; } = string.Empty;

        public AsyncSaveCoordinator(SafeBinaryStore<T> store)
        {
            _store = store ?? throw new ArgumentNullException(nameof(store));
        }

        void EnsureOwnerThread()
        {
            if (_disposed) throw new ObjectDisposedException(nameof(AsyncSaveCoordinator<T>));
            if (Thread.CurrentThread.ManagedThreadId != _ownerThreadId)
                throw new InvalidOperationException("Save/Load requests and Poll commits must run on the main thread.");
        }

        public bool RequestSave(string slot, Func<T> captureDetachedSnapshot)
        {
            EnsureOwnerThread();
            if (Busy || captureDetachedSnapshot == null) return false;

            LastSucceeded = false;
            var sw = Stopwatch.StartNew();
            T snapshot = captureDetachedSnapshot();
            LastCaptureMs = sw.Elapsed.TotalMilliseconds;

            IsLoading = false;
            StatusMessage = "Saving in background...";
            _task = Task.Run(() =>
            {
                var r = new WorkerResult();
                var bg = Stopwatch.StartNew();
                try { _store.Write(slot, snapshot); }
                catch (Exception ex) { r.Error = ex; }
                r.WorkerMs = bg.Elapsed.TotalMilliseconds;
                return r;
            });
            return true;
        }

        public bool RequestLoad(string slot)
        {
            EnsureOwnerThread();
            if (Busy) return false;

            LastSucceeded = false;
            IsLoading = true;
            StatusMessage = "Verifying and decoding save in background...";
            _task = Task.Run(() =>
            {
                var r = new WorkerResult();
                var bg = Stopwatch.StartNew();
                try { r.Loaded = _store.Load(slot, allowBackup: true); }
                catch (Exception ex) { r.Error = ex; }
                r.WorkerMs = bg.Elapsed.TotalMilliseconds;
                return r;
            });
            return true;
        }

        public bool Poll(Action<BinaryLoadResult<T>> onLoaded = null, Action<Exception> onError = null)
        {
            EnsureOwnerThread();
            if (_task == null || !_task.IsCompleted) return false;

            var completed = _task;
            bool wasLoad = IsLoading;
            _task = null;
            IsLoading = false;

            var result = completed.GetAwaiter().GetResult();
            LastWorkerMs = result.WorkerMs;
            if (result.Error != null)
            {
                LastSucceeded = false;
                StatusMessage = (wasLoad ? "Load failed: " : "Save failed: ") + result.Error.Message;
                onError?.Invoke(result.Error);
                return false;
            }

            LastSucceeded = true;
            if (wasLoad)
            {
                StatusMessage = (result.Loaded.UsedBackup ? "Primary damaged, recovered from .bak" : "Loaded")
                                + $" · {result.Loaded.FileBytes} B · {LastWorkerMs:0.0} ms";
                onLoaded?.Invoke(result.Loaded);
            }
            else
            {
                StatusMessage = $"Saved · Capture {LastCaptureMs:0.0} ms / Worker {LastWorkerMs:0.0} ms";
            }
            return true;
        }

        public void Dispose()
        {
            if (_disposed) return;
            EnsureOwnerThread();
            _disposed = true;
            _task = null;
            IsLoading = false;
        }
    }
}
