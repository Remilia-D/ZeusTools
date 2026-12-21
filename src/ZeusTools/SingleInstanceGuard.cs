using System;
using System.Threading;

namespace ZeusTweaker
{
    /// <summary>One application instance per Windows session, independent of path or version.</summary>
    internal sealed class SingleInstanceGuard : IDisposable
    {
        internal const string MutexName = "Local\\ZeusTools.SingleInstance";
        private Mutex mutex;
        private readonly int ownerThreadId;

        private SingleInstanceGuard(Mutex mutex)
        {
            this.mutex = mutex;
            ownerThreadId = Thread.CurrentThread.ManagedThreadId;
        }

        internal static bool TryAcquire(out SingleInstanceGuard guard)
        {
            guard = null;
            Mutex candidate = new Mutex(false, MutexName);
            try
            {
                bool acquired;
                try { acquired = candidate.WaitOne(0); }
                catch (AbandonedMutexException) { acquired = true; }
                if (!acquired) return false;
                guard = new SingleInstanceGuard(candidate);
                candidate = null;
                return true;
            }
            finally
            {
                if (candidate != null) candidate.Dispose();
            }
        }

        public void Dispose()
        {
            if (mutex == null) return;
            if (Thread.CurrentThread.ManagedThreadId != ownerThreadId)
                throw new InvalidOperationException("单实例锁必须由启动线程释放。");
            try { mutex.ReleaseMutex(); }
            finally
            {
                mutex.Dispose();
                mutex = null;
            }
        }
    }
}
