using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using ZeusTweaker;

// csc /r:actual-candidate.dll /r:System.Core.dll /r:System.Windows.Forms.dll
// /r:System.Drawing.dll /r:System.Web.Extensions.dll ux-interaction-probe.cs
// argv: fixed-model-reference new-run-root report.json expected-candidate-sha256
internal static class UxInteractionProbe
{
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    private static readonly List<object> checks = new List<object>();
    private static Assembly product;
    private static Type runner;
    private static int uiThread, failed;
    private static string candidateHash;

    [STAThread]
    private static int Main(string[] args)
    {
        string error = null;
        try
        {
            if (args.Length != 4) throw new ArgumentException("model-reference new-run-root report.json expected-candidate-sha256");
            uiThread = Thread.CurrentThread.ManagedThreadId;
            Control.CheckForIllegalCrossThreadCalls = true;
            product = typeof(ZeusApplicationService).Assembly;
            runner = product.GetType("ZeusTweaker.UiOperationRunner", true);
            candidateHash = Hash(File.ReadAllBytes(product.Location));
            Require(candidateHash == args[3], "actual candidate SHA matches requested input");
            if (Directory.Exists(args[1])) throw new IOException("Probe fixture directory must be new");
            Directory.CreateDirectory(args[1]);
            string ordinary = CreateFixture(args[0], Path.Combine(args[1], "runner"));
            VerifyRunner(ordinary);
            string restoring = CreateFixture(args[0], Path.Combine(args[1], "reset"));
            VerifyManagedReset(restoring);
        }
        catch (Exception failure)
        {
            error = Unwrap(failure).ToString();
            if (failed == 0) { failed++; checks.Add(new { name = "probe completion", passed = false, detail = error }); }
        }
        if (args.Length == 4)
            File.WriteAllText(args[2], new JavaScriptSerializer().Serialize(new
            {
                passed = failed == 0, role = "ux-interaction", candidate_sha256 = candidateHash,
                checks_count = checks.Count, failed = failed, checks = checks, error = error,
                scope = "Hidden MainForm with transferred real file ownership; read-only browsing, cooperative and late cancellation, write/close exclusion, fresh managed-reset rejection; no visible UI/game"
            }), new UTF8Encoding(false));
        Console.WriteLine((failed == 0 ? "PASS" : "FAIL") + " UX interaction: " + checks.Count + " checks");
        if (error != null) Console.Error.WriteLine(error);
        return failed == 0 ? 0 : 1;
    }

    private static string CreateFixture(string source, string root)
    {
        Directory.CreateDirectory(root);
        object[] rows = (object[])new JavaScriptSerializer().DeserializeObject(File.ReadAllText(Path.Combine(source, "source-manifest.json")));
        foreach (Dictionary<string, object> row in rows)
        {
            string relative = (string)row["path"];
            if (!relative.StartsWith("Model/", StringComparison.Ordinal) || relative.Contains("..")) throw new InvalidDataException("Unexpected fixture path");
            byte[] bytes = File.ReadAllBytes(Path.Combine(source, relative));
            Require(bytes.Length == Convert.ToInt32(row["bytes"]) && Hash(bytes) == (string)row["sha256"], "fixed Model input: " + relative);
            string target = Path.Combine(root, relative); Directory.CreateDirectory(Path.GetDirectoryName(target)); File.WriteAllBytes(target, bytes);
        }
        File.WriteAllBytes(Path.Combine(root, "Zeus.exe"), UnifiedPayload.Shared.ReadCanonical(UnifiedPayload.Shared.GetCanonical(false, null, false)));
        File.WriteAllBytes(Path.Combine(root, ".zeus-tools.transaction.lock"), new byte[0]);
        return root;
    }

    private sealed class MainFixture : IDisposable
    {
        internal Form Main;
        internal ZeusApplicationService Application;
        internal IModelFileOperations Owned;
        internal TrackedFiles Files;
        internal string Root;
        public void Dispose() { Files.Release.Set(); Main.Dispose(); }
    }

    private static MainFixture CreateMain(string root)
    {
        var tracked = new TrackedFiles();
        PreparedTargetInitialization prepared = null;
        Exception failure = null;
        bool ticket = false;
        Thread worker = new Thread(delegate()
        {
            try
            {
                MethodInfo method = typeof(TargetInitializationInspection).GetMethods(BindingFlags.Static | BindingFlags.NonPublic)
                    .Single(m => m.Name == "Prepare" && m.GetParameters().Length == 5);
                prepared = (PreparedTargetInitialization)method.Invoke(null, new object[] { root, false, false, tracked, new NoGame() });
                ticket = (bool)Call(prepared, "PrepareTransferToThread", uiThread);
            }
            catch (Exception error) { failure = error; }
        });
        worker.Start(); PumpUntil(() => !worker.IsAlive);
        if (failure != null) throw failure;
        Require(ticket && prepared != null && prepared.TryTransferToCurrentThread(), "real initialized file service transfers from worker to UI");
        var main = (Form)Activator.CreateInstance(product.GetType("ZeusTweaker.MainForm", true), new object[] { null });
        IntPtr handle = main.Handle;
        Call(main, "DisplayTarget", prepared.Inspection);
        Set(main, "activeApplication", prepared.Application);
        Set(main, "currentVersionIdentity", prepared.Identity);
        Set(main, "lastModelBindingKey", typeof(ZeusApplicationService).GetMethod("ModelBindingKey", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, new object[] { prepared.Identity }));
        Call(main, "ApplyInspectionStatus", prepared);
        var owned = (IModelFileOperations)typeof(ZeusApplicationService).GetProperty("OperationFiles", Private).GetValue(prepared.Application, null);
        Require(owned.GetType().Name == "TargetInitializationFileOperations" && !main.Visible, "hidden MainForm uses transferred production owner wrapper");
        return new MainFixture { Main = main, Application = prepared.Application, Owned = owned, Files = tracked, Root = root };
    }

    private static void VerifyRunner(string root)
    {
        using (MainFixture context = CreateMain(root))
        {
            Form main = context.Main;
            TrackedFiles files = context.Files;
            string executable = Path.Combine(root, "Zeus.exe");
            TabControl tabs = (TabControl)Find(main, "MainPages");
            TabPage profilesTab = (TabPage)Find(main, "ProfilesPage");
            TabPage overviewTab = (TabPage)Find(main, "OverviewPage");
            TabPage uncachedExe = (TabPage)Find(main, "ExePage");
            tabs.SelectedTab = profilesTab;
            Call(main, "BeginCheckedPageActivation", "Profiles"); PumpBusy(main);
            IDictionary pages = (IDictionary)Field(main, "pageContents");
            Require(pages.Contains("Profiles") && !pages.Contains("Exe"), "real profile page is cached while EXE page stays unprepared");
            Control profile = (Control)pages["Profiles"];
            TextBox summary = (TextBox)Find(profile, "ProfileSummary");
            summary.Text = String.Join(Environment.NewLine, Enumerable.Range(0, 50).Select(i => "已有只读摘要 " + i).ToArray());
            IntPtr summaryHandle = summary.Handle;
            string originalHash = DirectoryHash(root);
            int callbackThread = 0, completionReads = 0, successValues = 0;
            Exception completionError = null;
            files.Reset(); files.BlockNext();
            Require(Start(main, true, delegate
            {
                context.Owned.ReadAllBytes(executable);
                context.Owned.ReadAllBytes(executable);
                return 101;
            }, delegate(int value, Exception error)
            {
                callbackThread = Thread.CurrentThread.ManagedThreadId; completionReads = files.Reads;
                completionError = error; if (error == null) successValues++;
            }), "first read-only operation is accepted");
            PumpUntil(() => files.Entered.WaitOne(0));
            Require(BoolRunner("IsReadOnlyBusy", main) && BoolRunner("IsBusy", main), "runner exposes read-only busy state");
            Require(!Find(main, "BrowseGameDirectory").Enabled && !Find(main, "ClearTarget").Enabled && !Find(main, "RestoreOriginal").Enabled &&
                !Find(profile, "saveProfile").Enabled && !Find(profile, "importProfile").Enabled && !Find(profile, "ProfileName").Enabled,
                "target selection and game/profile write actions are disabled during read-only work");
            Require(summary.Enabled && tabs.Enabled, "read-only snapshot and tab browsing remain enabled");
            summary.Select(0, 8); summary.ScrollToCaret();
            Require(summary.SelectionLength == 8 && summary.SelectedText.Length == 8, "existing summary supports UI selection and scroll without service reads");
            int stoppedReads = files.Reads;
            tabs.SelectedTab = overviewTab;
            Require(tabs.SelectedTab == overviewTab, "cached overview can be browsed while worker owns file service");
            tabs.SelectedTab = profilesTab;
            Require(tabs.SelectedTab == profilesTab, "cached profile snapshot can be browsed while worker owns file service");
            tabs.SelectedTab = uncachedExe;
            Require(tabs.SelectedTab == profilesTab && files.Reads == stoppedReads && files.UiReads == 0,
                "uncached page is blocked and cached browsing never touches worker-owned files");
            Require(OwnerRejected(context), "UI file access is rejected during background ownership");
            int rejectedWork = 0;
            Require(!Start(main, true, () => { rejectedWork++; return 0; }, (v, e) => { }) && rejectedWork == 0,
                "second read-only operation cannot overlap current service lease");
            Require(!Start(main, false, () => { rejectedWork++; return 0; }, (v, e) => { }) && rejectedWork == 0,
                "write operation cannot start while read-only lease is active");
            Require(BoolRunner("CancelReadOnly", main), "read-only operation accepts cooperative cancellation");
            files.Release.Set(); PumpBusy(main);
            Require(completionError is OperationCanceledException && completionReads == 1 && successValues == 0 && callbackThread == uiThread,
                "cancellation stops before the next file read and publishes only a UI cancellation result");
            Require(DirectoryHash(root) == originalHash && files.Writes == 0 && context.Owned.FileExists(executable),
                "cancellation changes no target and returns file lease to UI");

            completionError = null; successValues = 0; files.Reset();
            Require(Start(main, true, () => context.Owned.ReadAllBytes(executable).Length,
                (value, error) => { completionError = error; if (error == null && value > 0) successValues++; }), "read-only retry is accepted after cancellation");
            PumpBusy(main);
            Require(completionError == null && successValues == 1 && files.UiReads == 0, "read-only retry succeeds and retains background reads");

            Exception deniedWrite = null;
            string prohibited = Path.Combine(root, "prohibited.bin");
            Require(Start(main, true, () => { context.Owned.WriteAllBytes(prohibited, new byte[] { 9 }); return 0; },
                (value, error) => deniedWrite = error), "read-only write guard probe starts");
            PumpBusy(main);
            Require(deniedWrite is InvalidOperationException && !File.Exists(prohibited) && files.Writes == 0,
                "read-only scope denies file writes before entering physical operations");

            // Do not pump UI until the worker returns its lease and queues completion.
            // This covers cancel after the last read/checkpoint, before UI publication.
            var returned = new ManualResetEvent(false);
            completionError = null; successValues = 0;
            Require(Start(main, true, () => { int length = context.Owned.ReadAllBytes(executable).Length; returned.Set(); return length; },
                (value, error) => { completionError = error; if (error == null) successValues++; }), "late cancellation probe starts");
            WaitWithoutUi(() => returned.WaitOne(0) && Field(context.Owned, "backgroundLease") == null);
            Thread.Sleep(25);
            Require(successValues == 0 && BoolRunner("IsBusy", main), "completed worker result waits for UI publication");
            Require(BoolRunner("CancelReadOnly", main), "cancel is accepted while completed read awaits UI publication");
            PumpBusy(main);
            Require(completionError is OperationCanceledException && successValues == 0,
                "late cancelled result is not published as success after lease return");
            returned.Dispose();

            tabs.SelectedTab = overviewTab;
            Set(main, "returnPageAfterInspection", "Profiles");
            Call(main, "RestorePageAfterInspection"); PumpBusy(main);
            Require(tabs.SelectedTab == profilesTab && Field(main, "returnPageAfterInspection") == null && pages.Contains("Profiles"),
                "post-inspection page restoration preserves the requested cached page");
            Require(DirectoryHash(root) == originalHash && !main.Visible, "read-only and page-restoration checks leave fixed target unchanged and hidden");

            VerifyWriteClose(context);
        }
    }

    private static void VerifyWriteClose(MainFixture context)
    {
        Form main = context.Main;
        var entered = new ManualResetEvent(false);
        var release = new ManualResetEvent(false);
        var finished = new ManualResetEvent(false);
        string output = Path.Combine(context.Root, "probe-write-completed.bin");
        int callbackCount = 0;
        try
        {
            Require(Start(main, false, delegate
            {
                entered.Set(); if (!release.WaitOne(15000)) throw new TimeoutException("write-close probe timeout");
                context.Owned.WriteAllBytes(output, new byte[] { 1, 3, 5, 7 });
                finished.Set(); return 7;
            }, (value, error) => callbackCount++), "write operation starts through the exclusive runner");
            PumpUntil(() => entered.WaitOne(0));
            Require(!BoolRunner("IsReadOnlyBusy", main) && !BoolRunner("CancelReadOnly", main), "write operation refuses read-only cancellation");
            main.Close();
            Require(!main.IsDisposed && BoolRunner("IsBusy", main) && !finished.WaitOne(0), "close waits for active write instead of disposing its owner");
            release.Set(); PumpUntil(() => main.IsDisposed);
            Require(finished.WaitOne(0) && File.ReadAllBytes(output).SequenceEqual(new byte[] { 1, 3, 5, 7 }) && callbackCount == 0,
                "write completes before deferred close and no stale UI callback is published");
        }
        finally { release.Set(); entered.Dispose(); release.Dispose(); finished.Dispose(); }
    }

    private static void VerifyManagedReset(string root)
    {
        // Produce one actual supported changed Model value in the isolated fixture.
        var setup = new ZeusApplicationService(root, new PhysicalModelFileOperations(), new NoGame());
        var catalog = setup.LoadModelCapabilities();
        var capability = catalog.Capabilities.First(c => c.IsValueAllowed(c.BaselineValue + 1));
        var model = setup.CreateModelBatchEditor(catalog, setup.LoadModelFieldSchema());
        model.SetValue(capability.Id, capability.BaselineValue + 1); model.CreatePlan();
        Require(model.ApplyPendingPlan().Succeeded, "real sparse reset fixture has a supported applied Model change");
        using (MainFixture context = CreateMain(root))
        {
            ManagedOriginalResetPreparation preparation = null;
            int callbackThread = 0;
            context.Files.Reset();
            Call(context.Main, "BeginPrepareOriginalReset", (Action<ManagedOriginalResetPreparation>)(value =>
            {
                preparation = value; callbackThread = Thread.CurrentThread.ManagedThreadId;
            }));
            PumpBusy(context.Main);
            Require(preparation != null && preparation.CanApply && preparation.HasChanges && callbackThread == uiThread,
                "MainForm reset preparation publishes a real applicable plan on UI thread");
            Require(context.Files.Reads > 0 && context.Files.UiReads == 0 && context.Files.Writes == 0,
                "reset state capture, preparation and comparisons read only on worker");

            string path = Path.Combine(root, capability.ModelRelativePath);
            byte[] external = File.ReadAllBytes(path); external[0] ^= 1; File.WriteAllBytes(path, external);
            string externalHash = Hash(external);
            context.Files.Reset();
            Call(context.Main, "BeginApplyOriginalReset", preparation);
            PumpBusy(context.Main);
            PumpUntil(() => !(bool)Field(context.Main, "initializationPending") && !BoolRunner("IsBusy", context.Main));
            string notice = Convert.ToString(Field(context.Main, "originalResetNotice"));
            string status = Find(context.Main, "InteractionStatus").Text;
            Require(Hash(File.ReadAllBytes(path)) == externalHash && context.Files.Writes == 0,
                "MainForm reset apply freshly rejects outside changes without overwriting them");
            Require((notice + status).Contains("恢复预览已过期") && context.Files.UiReads == 0,
                "stale reset failure is explicit and its commit checks run in background");
            Require(!context.Main.Visible, "managed reset probe never shows window or confirmation dialog");
        }
    }

    private static bool Start(Form owner, bool readOnly, Func<int> work, Action<int, Exception> completed)
    {
        MethodInfo method = runner.GetMethod(readOnly ? "RunReadOnly" : "Run", BindingFlags.Static | BindingFlags.NonPublic).MakeGenericMethod(typeof(int));
        return (bool)method.Invoke(null, new object[] { owner, "独立后台交互核验…", (Action<string>)(text => { }), work, completed });
    }
    private static bool BoolRunner(string name, Control owner)
    { return (bool)runner.GetMethod(name, BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, new object[] { owner }); }
    private static bool OwnerRejected(MainFixture context)
    {
        try { context.Owned.ReadAllBytes(Path.Combine(context.Root, "Zeus.exe")); return false; }
        catch (InvalidOperationException) { return true; }
    }

    private sealed class NoGame : IGameProcessInspector { public bool IsRunning(string path) { return false; } }
    private sealed class TrackedFiles : IModelFileOperations
    {
        private readonly object sync = new object();
        private readonly PhysicalModelFileOperations physical = new PhysicalModelFileOperations();
        private bool block;
        internal int Reads, UiReads, Writes, UiWrites;
        internal readonly ManualResetEvent Entered = new ManualResetEvent(false), Release = new ManualResetEvent(true);
        internal void Reset() { lock (sync) { Reads = UiReads = Writes = UiWrites = 0; } }
        internal void BlockNext() { lock (sync) { block = true; Entered.Reset(); Release.Reset(); } }
        public bool FileExists(string path) { return File.Exists(path); }
        public byte[] ReadAllBytes(string path)
        {
            bool wait;
            lock (sync) { Reads++; if (Thread.CurrentThread.ManagedThreadId == uiThread) UiReads++; wait = block; block = false; }
            if (wait) { Entered.Set(); if (!Release.WaitOne(15000)) throw new TimeoutException("blocked file probe timed out"); }
            return File.ReadAllBytes(path);
        }
        private void WriteObserved() { lock (sync) { Writes++; if (Thread.CurrentThread.ManagedThreadId == uiThread) UiWrites++; } }
        public void WriteAllBytes(string path, byte[] bytes) { WriteObserved(); physical.WriteAllBytes(path, bytes); }
        public void WriteAllText(string path, string value) { WriteObserved(); physical.WriteAllText(path, value); }
        public void CreateDirectory(string path) { WriteObserved(); physical.CreateDirectory(path); }
        public void DeleteFile(string path) { WriteObserved(); physical.DeleteFile(path); }
        public bool ReplaceContentsIfUnchanged(string path, string hash, string staged, byte[] recovery)
        { WriteObserved(); return physical.ReplaceContentsIfUnchanged(path, hash, staged, recovery); }
    }

    private static string DirectoryHash(string root)
    {
        string[] records = Directory.GetFiles(root, "*", SearchOption.AllDirectories).OrderBy(p => p, StringComparer.Ordinal)
            .Select(p => p.Substring(root.Length).Replace('\\', '/') + ":" + Hash(File.ReadAllBytes(p))).ToArray();
        return Hash(Encoding.UTF8.GetBytes(String.Join("\n", records)));
    }
    private static object Field(object o, string name) { return o.GetType().GetField(name, Private).GetValue(o); }
    private static void Set(object o, string name, object value) { o.GetType().GetField(name, Private).SetValue(o, value); }
    private static object Call(object o, string name, params object[] args) { return o.GetType().GetMethod(name, Private).Invoke(o, args); }
    private static Control Find(Control root, string name) { if (root.Name == name) return root; foreach (Control child in root.Controls) { Control result = Find(child, name); if (result != null) return result; } return null; }
    private static void PumpBusy(Form form) { PumpUntil(() => form.IsDisposed || !BoolRunner("IsBusy", form)); }
    private static void PumpUntil(Func<bool> ready) { var watch = Stopwatch.StartNew(); while (!ready()) { Application.DoEvents(); Thread.Sleep(5); if (watch.Elapsed.TotalSeconds > 120) throw new TimeoutException("interaction probe timeout"); } Application.DoEvents(); }
    private static void WaitWithoutUi(Func<bool> ready) { var watch = Stopwatch.StartNew(); while (!ready()) { Thread.Sleep(2); if (watch.Elapsed.TotalSeconds > 30) throw new TimeoutException("worker completion timeout"); } }
    private static Exception Unwrap(Exception error) { while (error is TargetInvocationException && error.InnerException != null) error = error.InnerException; return error; }
    private static void Require(bool ok, string name) { checks.Add(new { name = name, passed = ok }); if (!ok) { failed++; throw new InvalidDataException(name); } }
    private static string Hash(byte[] bytes) { using (var hash = SHA256.Create()) return BitConverter.ToString(hash.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant(); }
}
