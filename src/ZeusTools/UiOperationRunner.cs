using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Windows.Forms;

namespace ZeusTweaker
{
    internal interface IUiOperationHost
    {
        IModelFileOperations OperationFiles { get; }
    }

    internal interface IUiReadOnlyOperationView
    {
        void SetReadOnlyOperation(bool active);
    }

    internal interface IUiContinuousOperationView
    {
        // The view remains frozen across a completion callback that starts another operation.
        void SetOperationState(bool active, bool readOnly);
    }

    internal interface IUiPageRefresh
    {
        // Capture controls on the UI thread; read on the exclusive worker; publish on UI.
        Func<Action> PreparePageRefresh();
    }

    internal interface IUiOperationObserver
    {
        void OperationFinished();
    }

    // One operation owns the window's mutable services until its UI completion.
    // Transactions are never aborted; a user close waits for completion.
    internal sealed class UiOperationRunner
    {
        private static readonly ConditionalWeakTable<Form, UiOperationRunner> Runners =
            new ConditionalWeakTable<Form, UiOperationRunner>();
        private readonly Form window;
        private readonly Control dispatcher;
        private bool busy;
        private bool closeRequested;
        private volatile bool disposed;
        private int generation;
        private Action<string> reportStatus;
        private bool readOnly;
        private bool presentationHeld, presentationWaitCursor;
        private volatile bool cancellationRequested;

        private UiOperationRunner(Form window)
        {
            this.window = window;
            // A private marshaling handle survives Form handle recreation and does not
            // dispose the thread-wide WinForms synchronization context.
            dispatcher = new Control();
            IntPtr dispatchHandle = dispatcher.Handle;
            window.FormClosing += delegate(object sender, FormClosingEventArgs e)
            {
                if (!busy) return;
                e.Cancel = true;
                closeRequested = true;
                if (readOnly) cancellationRequested = true;
                if (reportStatus != null) reportStatus("正在完成当前操作，完成后自动关闭。");
            };
            window.Disposed += delegate { disposed = true; generation++; dispatcher.Dispose(); };
        }

        private static Form Window(Control owner)
        {
            Control root = owner;
            while (root.Parent != null) root = root.Parent;
            Form result = root as Form;
            if (result == null) throw new InvalidOperationException("后台操作必须绑定窗口。");
            return result;
        }

        internal static bool IsBusy(Control owner)
        {
            UiOperationRunner runner;
            return Runners.TryGetValue(Window(owner), out runner) && runner.busy;
        }

        internal static bool Run<T>(Control owner, string message, Action<string> status,
            Func<T> work, Action<T, Exception> completed)
        {
            if (owner.IsDisposed || owner.Disposing) return false;
            Form window = Window(owner);
            if (window.InvokeRequired) throw new InvalidOperationException("后台操作必须从界面线程发起。");
            UiOperationRunner runner = Runners.GetValue(window, key => new UiOperationRunner(key));
            return runner.Start(owner, message, status, work, completed, false);
        }

        internal static bool IsReadOnlyBusy(Control owner)
        {
            UiOperationRunner runner;
            return Runners.TryGetValue(Window(owner), out runner) && runner.busy && runner.readOnly;
        }

        internal static bool CancelReadOnly(Control owner)
        {
            UiOperationRunner runner;
            if (!Runners.TryGetValue(Window(owner), out runner) || !runner.busy || !runner.readOnly) return false;
            runner.cancellationRequested = true;
            if (runner.reportStatus != null) runner.reportStatus("正在取消检查，等待当前读取结束；未写入游戏文件。");
            return true;
        }

        internal static bool RunReadOnly<T>(Control owner, string message, Action<string> status,
            Func<T> work, Action<T, Exception> completed)
        {
            if (owner.IsDisposed || owner.Disposing) return false;
            Form window = Window(owner);
            if (window.InvokeRequired) throw new InvalidOperationException("后台操作必须从界面线程发起。");
            return Runners.GetValue(window, key => new UiOperationRunner(key))
                .Start(owner, message, status, work, completed, true);
        }

        private bool Start<T>(Control owner, string message, Action<string> status,
            Func<T> work, Action<T, Exception> completed, bool isReadOnly)
        {
            if (busy || disposed || window.IsDisposed) return false;
            if (window.InvokeRequired) throw new InvalidOperationException("后台操作必须从界面线程发起。");
            if (!CommitPendingEdits(window))
            {
                status("当前单元格输入无效；请修正后重试，输入已保留。");
                return false;
            }
            // Create the dispatch handle on the UI thread, including hidden offline probes.
            IntPtr handle = window.Handle;
            busy = true;
            readOnly = isReadOnly;
            cancellationRequested = false;
            int request = ++generation;
            reportStatus = status;
            status(message);
            var enabled = new Dictionary<Control, bool>();
            IUiContinuousOperationView continuous = window as IUiContinuousOperationView;
            IUiReadOnlyOperationView view = continuous == null && isReadOnly ? window as IUiReadOnlyOperationView : null;
            bool waitCursor = window.UseWaitCursor;
            if (continuous != null && !presentationHeld)
            { presentationHeld = true; presentationWaitCursor = waitCursor; }
            Action<T, Exception> finish = delegate(T result, Exception error)
            {
                if (disposed || request != generation) return;
                if (isReadOnly && cancellationRequested)
                {
                    result = default(T);
                    error = new OperationCanceledException("检查已取消；未写入游戏文件，可重新检查。");
                }
                busy = false;
                reportStatus = null;
                // Standalone legacy windows keep their existing completion order.
                // Only the unified host participates in continuous presentation.
                if (continuous == null)
                {
                    if (view != null) view.SetReadOnlyOperation(false);
                    foreach (KeyValuePair<Control, bool> item in enabled)
                        if (!item.Key.IsDisposed) item.Key.Enabled = item.Value;
                    window.UseWaitCursor = waitCursor;
                }
                // Publish the new observation before releasing interaction. A callback
                // can hand off directly to a follow-on read without a grey/enable cycle.
                try
                {
                    if (closeRequested) { window.Close(); return; }
                    if (!owner.IsDisposed && !owner.Disposing) completed(result, error);
                }
                finally
                {
                    if (!busy && !window.IsDisposed)
                    {
                        try
                        {
                            IUiOperationObserver observer = window as IUiOperationObserver;
                            if (observer != null) observer.OperationFinished();
                        }
                        finally
                        {
                            if (!busy && !window.IsDisposed && continuous != null)
                            {
                                continuous.SetOperationState(false, isReadOnly);
                                presentationHeld = false;
                                window.UseWaitCursor = presentationWaitCursor;
                            }
                        }
                    }
                }
            };
            TargetInitializationFileOperations.BackgroundLease lease = null;
            try
            {
                if (continuous != null) continuous.SetOperationState(true, isReadOnly);
                else if (view != null) view.SetReadOnlyOperation(true);
                else foreach (Control child in window.Controls)
                {
                    enabled.Add(child, child.Enabled);
                    child.Enabled = false;
                }
                window.UseWaitCursor = !isReadOnly;
                IUiOperationHost host = owner as IUiOperationHost ?? window as IUiOperationHost;
                var ownedFiles = host == null ? null : host.OperationFiles as TargetInitializationFileOperations;
                if (ownedFiles != null) lease = ownedFiles.ReserveBackgroundUse();
                if (!ThreadPool.QueueUserWorkItem(delegate
                {
                    T result = default(T);
                    Exception error = null;
                    int lastStageTick = Environment.TickCount - 100;
                    try
                    {
                        using (lease)
                        using (BackgroundOperationScope.Enter(isReadOnly,
                            () => cancellationRequested,
                            delegate(string stage)
                            {
                                if (disposed) return;
                                int now = Environment.TickCount;
                                if (unchecked(now - lastStageTick) < 100) return;
                                lastStageTick = now;
                                try { dispatcher.BeginInvoke((Action)delegate
                                {
                                    if (!disposed && busy && request == generation && !cancellationRequested && !closeRequested)
                                        status(stage);
                                }); }
                                catch (ObjectDisposedException) { }
                                catch (InvalidOperationException) { }
                            }))
                        {
                            if (lease != null) lease.Enter();
                            BackgroundOperationScope.Checkpoint();
                            result = work();
                            BackgroundOperationScope.Checkpoint();
                        }
                    }
                    catch (Exception failure) { error = failure; }
                    if (disposed) return;
                    try { dispatcher.BeginInvoke((Action)(() => finish(result, error))); }
                    catch (ObjectDisposedException) { }
                    catch (InvalidOperationException) { }
                })) throw new InvalidOperationException("无法安排后台操作。");
            }
            catch (Exception error)
            {
                if (lease != null) lease.Dispose();
                finish(default(T), error);
            }
            return true;
        }

        private static bool CommitPendingEdits(Control root)
        {
            DataGridView grid = root as DataGridView;
            if (grid != null && grid.IsCurrentCellInEditMode && !grid.EndEdit()) return false;
            foreach (Control child in root.Controls)
                if (!CommitPendingEdits(child)) return false;
            return true;
        }
    }
}
