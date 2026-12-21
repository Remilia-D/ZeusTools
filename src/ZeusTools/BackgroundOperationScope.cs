using System;

namespace ZeusTweaker
{
    // Cooperative read boundaries only. A write operation never gets a cancelable scope.
    internal sealed class BackgroundOperationScope : IDisposable
    {
        [ThreadStatic] private static BackgroundOperationScope current;
        private readonly BackgroundOperationScope previous;
        private readonly bool readOnly;
        private readonly Func<bool> cancelled;
        private readonly Action<string> report;

        private BackgroundOperationScope(bool readOnly, Func<bool> cancelled, Action<string> report)
        {
            previous = current;
            this.readOnly = readOnly; this.cancelled = cancelled; this.report = report;
            current = this;
        }

        internal static IDisposable Enter(bool readOnly, Func<bool> cancelled, Action<string> report)
        { return new BackgroundOperationScope(readOnly, cancelled, report); }

        internal static void Checkpoint()
        {
            if (current != null && current.readOnly && current.cancelled != null && current.cancelled())
                throw new OperationCanceledException("检查已取消；未写入游戏文件，可重新检查。");
        }

        internal static void DemandWrite()
        {
            if (current != null && current.readOnly)
                throw new InvalidOperationException("只读检查不能写入文件。");
        }

        internal static void Stage(string message)
        {
            Checkpoint();
            if (current != null && current.report != null) current.report(message);
        }

        public void Dispose() { current = previous; }
    }
}
