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

// Compile against actual ZeusTools.Dev.dll + System.Core, Drawing, Windows.Forms, Web.Extensions.
// argv: fixed-model-reference new-run-root report.json expected-candidate-sha256
// Real sparse fixtures and the production ownership-transfer path; never show a window or run a game.
internal static class DirectFlowProbe
{
    private const BindingFlags Members = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private const BindingFlags Statics = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
    private static readonly List<object> checks = new List<object>();
    private static Assembly product;
    private static Type runner;
    private static int uiThread, failed;
    private static string candidateHash;
    private static FieldInfo fault;

    [STAThread]
    private static int Main(string[] args)
    {
        string error = null;
        try
        {
            if (args.Length != 4) throw new ArgumentException("model-reference new-run-root report.json candidate-sha256");
            uiThread = Thread.CurrentThread.ManagedThreadId;
            Control.CheckForIllegalCrossThreadCalls = true;
            product = typeof(ZeusApplicationService).Assembly;
            runner = product.GetType("ZeusTweaker.UiOperationRunner", true);
            fault = typeof(UnifiedInstallationTransaction).GetField("FaultForTesting", Statics);
            candidateHash = Hash(File.ReadAllBytes(product.Location));
            Require(candidateHash == args[3], "actual candidate SHA matches requested input");
            if (Directory.Exists(args[1])) throw new IOException("Probe fixture directory must be new");
            Directory.CreateDirectory(args[1]);
            Run(CreateFixture(args[0], Path.Combine(args[1], "direct")));
            ExternalChange(CreateFixture(args[0], Path.Combine(args[1], "external")));
            Conflicts(CreateFixture(args[0], Path.Combine(args[1], "conflicts")));
            CloseDuringExecution(CreateFixture(args[0], Path.Combine(args[1], "close")));
        }
        catch (Exception failure)
        {
            error = Unwrap(failure).ToString();
            if (failed == 0) { failed++; checks.Add(new { name = "probe completion", passed = false }); }
        }
        finally { if (fault != null) fault.SetValue(null, null); }
        if (args.Length == 4) File.WriteAllText(args[2], new JavaScriptSerializer().Serialize(new
        {
            role = "direct-execution", passed = failed == 0, candidate_sha256 = candidateHash,
            checks_count = checks.Count, failed = failed, checks = checks, error = error,
            scope = "Hidden MainForm single-click preview/apply on sparse isolated canonical EXE and hash-bound Model inputs; no independent check or confirmation, busy/close guards, failure retention and rollback, stale input rejection, explicit resource-conflict approvals; no visible UI or game"
        }), new UTF8Encoding(false));
        Console.WriteLine((failed == 0 ? "PASS" : "FAIL") + " direct execution: " + checks.Count + " checks");
        if (error != null) Console.Error.WriteLine(error);
        return failed == 0 ? 0 : 1;
    }

    private static string CreateFixture(string source, string root)
    {
        Directory.CreateDirectory(root);
        var rows = (object[])new JavaScriptSerializer().DeserializeObject(File.ReadAllText(Path.Combine(source, "source-manifest.json")));
        foreach (Dictionary<string, object> row in rows)
        {
            string relative = (string)row["path"];
            if (!relative.StartsWith("Model/", StringComparison.Ordinal) || relative.Contains("..")) throw new InvalidDataException("Unexpected fixture path");
            byte[] bytes = File.ReadAllBytes(Path.Combine(source, relative));
            if (bytes.Length != Convert.ToInt32(row["bytes"]) || Hash(bytes) != (string)row["sha256"])
                throw new InvalidDataException("Fixed fixture mismatch: " + relative);
            string target = Path.Combine(root, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(target)); File.WriteAllBytes(target, bytes);
        }
        Require(rows.Length > 0, "fixed sparse Model inputs match manifest lengths and SHA");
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
        internal NoGame Processes;
        public void Dispose()
        {
            Files.Release.Set();
            PumpBusy(Main);
            if (!Main.IsDisposed) Main.Dispose();
            Files.Entered.Dispose(); Files.Release.Dispose();
        }
    }

    private static MainFixture CreateMain(string root)
    {
        var tracked = new TrackedFiles();
        var processes = new NoGame();
        PreparedTargetInitialization prepared = null;
        Exception failure = null;
        bool ticket = false;
        var worker = new Thread(delegate()
        {
            try
            {
                MethodInfo prepare = typeof(TargetInitializationInspection).GetMethods(Statics)
                    .Single(method => method.Name == "Prepare" && method.GetParameters().Length == 5);
                prepared = (PreparedTargetInitialization)prepare.Invoke(null, new object[] { root, false, false, tracked, processes });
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
        Set(main, "lastModelBindingKey", typeof(ZeusApplicationService).GetMethod("ModelBindingKey", Statics).Invoke(null, new object[] { prepared.Identity }));
        // Production initialization binds here; direct hidden fixture construction must do so too.
        Call(main, "BindPendingChanges");
        Call(main, "ApplyInspectionStatus", prepared);
        var owned = (IModelFileOperations)Property(prepared.Application, "OperationFiles");
        Require(owned.GetType().Name == "TargetInitializationFileOperations" && !main.Visible,
            "hidden MainForm uses the transferred production owner wrapper");
        Require(Object.ReferenceEquals(Field(main, "boundPending"), Property(prepared.Application, "PendingChanges")),
            "MainForm binds exactly the current target pending session");
        return new MainFixture { Main = main, Application = prepared.Application, Owned = owned, Files = tracked, Processes = processes };
    }

    private static void Run(string root)
    {
        using (MainFixture context = CreateMain(root))
        {
            Form main = context.Main;
            TrackedFiles files = context.Files;
            object pending = Property(context.Application, "PendingChanges");
            TabControl tabs = (TabControl)Find(main, "MainPages");
            WarmPage(main, tabs, "Exe"); WarmPage(main, tabs, "Model");
            IDictionary pages = (IDictionary)Field(main, "pageContents");
            var model = (ModelEditBatchService)Field(pages["Model"], "service");
            var capability = model.Capabilities.First(item => item.IsValueAllowed(item.BaselineValue + 1));
            Button execute = (Button)Find(main, "ExecuteAllChanges");
            Require(Find(main, "CheckAllChanges") == null && execute != null,
                "independent check button removed and direct execution remains reachable");
            Require(main.GetType().GetField("checkedPlan", Members) == null,
                "MainForm no longer caches a separately approved checked plan");

            string original = ContentHash(root);
            files.Reset(); Call(main, "ExecutePendingChanges"); PumpBusy(main);
            Require(files.Reads == 0 && files.Writes == 0 && ContentHash(root) == original,
                "execute with no staged targets performs no preview, transaction or file changes");
            model.SetValue(capability.Id, capability.BaselineValue + 1);
            StageExe(pending, "load-pause-after-load", true);
            Require((bool)Property(pending, "HasChanges") && execute.Enabled,
                "mixed Model and EXE targets enable execution immediately without a prior check");
            Require(files.Reads == 0 && files.Writes == 0,
                "staging mixed targets is memory-only");
            string draft = DraftIdentity(model);
            long revision = (long)Property(pending, "Revision");
            Set(main, "initializationPending", true);
            Call(main, "ExecutePendingChanges");
            Set(main, "initializationPending", false);
            Set(main, "unifiedRecoveryRequired", true);
            Call(main, "ExecutePendingChanges");
            Set(main, "unifiedRecoveryRequired", false);
            Call(main, "UpdatePendingControls");
            Require(files.Reads == 0 && files.Writes == 0 && DraftIdentity(model) == draft,
                "initialization and recovery gates retain pending targets and block execution");

            files.FailNextRead();
            Call(main, "ExecutePendingChanges"); PumpBusy(main);
            Require((bool)Property(pending, "HasChanges") && (long)Property(pending, "Revision") == revision &&
                DraftIdentity(model) == draft && execute.Enabled && ContentHash(root) == original && files.Writes == 0,
                "preview read failure rejects writes and preserves all targets for retry");
            Require(((Label)Field(main, "interactionStatus")).Text.Contains("Injected read failure"),
                "preview failure is reported without a confirmation dialog");

            files.Reset(); context.Processes.Running = true;
            Call(main, "ExecutePendingChanges"); PumpBusy(main);
            context.Processes.Running = false;
            Require(ContentHash(root) == original && files.Writes == 0 && (bool)Property(pending, "HasChanges"),
                "process safety preflight still rejects a running game without writing");

            int journals = 0, writes = 0;
            fault.SetValue(null, new Action<string, string>((name, path) =>
            {
                if (name == "journal_prepared") journals++;
                if (name == "after_write" && writes++ == 0) throw new IOException("Injected direct transaction failure");
            }));
            Call(main, "ExecutePendingChanges"); PumpBusy(main); fault.SetValue(null, null);
            Require(journals == 1 && ContentHash(root) == original && !UnifiedInstallationTransaction.NeedsRecovery(root) &&
                (bool)Property(pending, "HasChanges") && DraftIdentity(model) == draft,
                "single-click transaction failure rolls back all affected bytes and retains targets");
            Require(!main.Visible && files.UiReads == 0 && files.UiExists == 0,
                "preview and transactional file facade calls stay off the UI thread");

            files.Reset(); files.BlockNext(); journals = writes = 0;
            fault.SetValue(null, new Action<string, string>((name, path) =>
            { if (name == "journal_prepared") journals++; if (name == "after_write") writes++; }));
            Call(main, "ExecutePendingChanges"); PumpUntil(() => files.Entered.WaitOne(0));
            Require(BoolRunner("IsBusy", main) && !BoolRunner("IsReadOnlyBusy", main) && !execute.Enabled,
                "one exclusive write operation owns preview and apply and disables repeat execution");
            int reads = files.Reads;
            Call(main, "ExecutePendingChanges"); Call(main, "ExecutePendingChanges");
            Require(files.Reads == reads && files.Writes == 0 && ContentHash(root) == original && journals == 0,
                "repeat clicks while preview is blocked neither queue a second operation nor write");
            files.Release.Set(); PumpSettled(main); fault.SetValue(null, null);
            Require(journals == 1 && writes == 2 && ContentHash(root) != original,
                "one click submits mixed Model and EXE through exactly one transaction and two affected files");
            Require(!(bool)Property(pending, "HasChanges") && !execute.Enabled && !main.Visible,
                "successful commit clears targets and performs only hidden state refresh");
            var current = ExecutablePatchService.InspectBytes(File.ReadAllBytes(Path.Combine(root, "Zeus.exe")), ExecutablePatchCatalog.ForEngGog());
            Require(current.PatchStates["load-pause-after-load"] == ExecutablePatchState.Applied,
                "resulting canonical EXE contains the requested enabled feature");
            var reread = new ZeusApplicationService(root);
            var rereadModel = reread.CreateModelBatchEditor(reread.LoadModelCapabilities(), reread.LoadModelFieldSchema());
            Require(rereadModel.ReadCurrent().Single(item => item.CapabilityId == capability.Id).CurrentValue == capability.BaselineValue + 1,
                "resulting Model contains the requested custom value");
            Require(!File.Exists(Path.Combine(root, ".zeus-mod-installer/initial-backup.json")) &&
                !File.Exists(Path.Combine(root, ".zeus-mod-installer/state.json")),
                "gameplay-only direct execution retains no installer history or initial snapshot");
            string applied = ContentHash(root);
            Call(main, "ExecutePendingChanges"); PumpSettled(main);
            Require(ContentHash(root) == applied, "repeat execution after success is a no-op");
        }
    }

    private static void ExternalChange(string root)
    {
        using (MainFixture context = CreateMain(root))
        {
            Form main = context.Main;
            WarmPage(main, (TabControl)Find(main, "MainPages"), "Exe");
            object pending = Property(context.Application, "PendingChanges");
            StageExe(pending, "load-pause-after-load", true);
            byte[] external = File.ReadAllBytes(Path.Combine(root, "Zeus.exe")); external[0] ^= 1;
            context.Files.MutateOnApply = delegate { File.WriteAllBytes(Path.Combine(root, "Zeus.exe"), external); };
            context.Files.Reset();
            Call(main, "ExecutePendingChanges"); PumpBusy(main);
            Require(context.Files.Mutated && context.Files.Writes == 0 && Hash(File.ReadAllBytes(Path.Combine(root, "Zeus.exe"))) == Hash(external),
                "external EXE change between preview and Apply is detected and never overwritten");
            Require((bool)Property(pending, "HasChanges") && ((Label)Field(main, "interactionStatus")).Text.Contains("EXE 已变化"),
                "stale-input failure retains the intended target and reports a fresh-read requirement");
        }
    }

    private static void Conflicts(string root)
    {
        File.WriteAllBytes(Path.Combine(root, "ddraw.dll"), new byte[] { 12, 34, 56 });
        File.WriteAllBytes(Path.Combine(root, "ddraw.ini"), Encoding.UTF8.GetBytes("external-user-setting=1"));
        var app = new ZeusApplicationService(root);
        object pending = Property(app, "PendingChanges"); Call(pending, "RefreshObservedState");
        Call(pending, "StageInstallationField", "DDraw", true);
        string before = ContentHash(root);
        object plan = Call(pending, "Preview", (object)null);
        string[] conflicts = ((IEnumerable)Property(plan, "Conflicts")).Cast<string>().ToArray();
        Require(conflicts.Length >= 2 && conflicts.Contains("ddraw.dll") && conflicts.Contains("ddraw.ini") && !(bool)Property(plan, "CanApply"),
            "real unknown DDraw binary and configuration require explicit resource choices");
        var rejected = (UnifiedOperationResult)Call(pending, "Apply", plan);
        Require(!rejected.Succeeded && ContentHash(root) == before && (bool)Property(pending, "HasChanges"),
            "missing conflict approval cannot write or discard staged targets");
        object partial = Call(pending, "Preview", (object)new[] { "ddraw.dll" });
        Require(!(bool)Property(partial, "CanApply") && ((IEnumerable)Property(partial, "Conflicts")).Cast<string>().Contains("ddraw.ini") && ContentHash(root) == before,
            "partial explicit approval rechecks and still blocks while any resource remains unapproved");
        object approved = Call(pending, "Preview", (object)conflicts);
        Require((bool)Property(approved, "CanApply") && ContentHash(root) == before,
            "all explicit resource choices produce a new valid plan without writing during preview");
        byte[] changed = new byte[] { 98, 76, 54 };
        File.WriteAllBytes(Path.Combine(root, "ddraw.dll"), changed);
        var stale = (UnifiedOperationResult)Call(pending, "Apply", approved);
        Require(!stale.Succeeded && Hash(File.ReadAllBytes(Path.Combine(root, "ddraw.dll"))) == Hash(changed) && (bool)Property(pending, "HasChanges"),
            "resource identity changed after explicit approval still fails captured-input verification");
    }

    private static void CloseDuringExecution(string root)
    {
        using (MainFixture context = CreateMain(root))
        {
            Form main = context.Main;
            WarmPage(main, (TabControl)Find(main, "MainPages"), "Exe");
            object pending = Property(context.Application, "PendingChanges");
            StageExe(pending, "load-pause-after-load", true);
            int journals = 0;
            fault.SetValue(null, new Action<string, string>((name, path) => { if (name == "journal_prepared") journals++; }));
            context.Files.BlockNext();
            Call(main, "ExecutePendingChanges"); PumpUntil(() => context.Files.Entered.WaitOne(0));
            var closing = new FormClosingEventArgs(CloseReason.UserClosing, false);
            typeof(Form).GetMethod("OnFormClosing", Members).Invoke(main, new object[] { closing });
            Require(closing.Cancel && BoolRunner("IsBusy", main) && !BoolRunner("IsReadOnlyBusy", main),
                "close during direct preview waits for the write operation instead of cancelling it as read-only");
            context.Files.Release.Set(); PumpUntil(() => main.IsDisposed); fault.SetValue(null, null);
            var actual = ExecutablePatchService.InspectBytes(File.ReadAllBytes(Path.Combine(root, "Zeus.exe")), ExecutablePatchCatalog.ForEngGog());
            Require(journals == 1 && actual.PatchStates["load-pause-after-load"] == ExecutablePatchState.Applied && !(bool)Property(pending, "HasChanges"),
                "deferred close finishes one commit and clears targets before closing");
        }
    }

    private static void StageExe(object pending, string id, bool enabled)
    {
        Type presentation = product.GetType("ZeusTweaker.ExecutableFeatureUiPresentation", true);
        object definition = presentation.GetMethod("Find", Statics).Invoke(null, new object[] { id });
        object intent = presentation.GetMethod("BuildIntent", Statics).Invoke(null, new object[] { definition, enabled, null });
        Call(pending, "StageExecutable", intent);
    }

    private static void WarmPage(Form main, TabControl tabs, string id)
    {
        tabs.SelectedTab = (TabPage)Find(main, id + "Page");
        Call(main, "BeginCheckedPageActivation", id); PumpBusy(main);
    }

    private sealed class NoGame : IGameProcessInspector { internal bool Running; public bool IsRunning(string path) { return Running; } }
    private sealed class TrackedFiles : IModelFileOperations
    {
        private readonly object sync = new object();
        private readonly PhysicalModelFileOperations physical = new PhysicalModelFileOperations();
        private bool block, fail;
        internal int Reads, UiReads, UiExists, Writes;
        internal Action MutateOnApply;
        internal bool Mutated;
        internal readonly ManualResetEvent Entered = new ManualResetEvent(false), Release = new ManualResetEvent(true);
        internal void Reset() { lock (sync) { Reads = UiReads = UiExists = Writes = 0; } }
        internal void BlockNext() { lock (sync) { block = true; Entered.Reset(); Release.Reset(); } }
        internal void FailNextRead() { lock (sync) fail = true; }
        public bool FileExists(string path)
        { lock (sync) { if (Thread.CurrentThread.ManagedThreadId == uiThread) UiExists++; } return File.Exists(path); }
        public byte[] ReadAllBytes(string path)
        {
            bool wait, reject;
            lock (sync)
            {
                Reads++; if (Thread.CurrentThread.ManagedThreadId == uiThread) UiReads++;
                wait = block; block = false; reject = fail; fail = false;
            }
            if (wait) { Entered.Set(); if (!Release.WaitOne(15000)) throw new TimeoutException("blocked file probe timed out"); }
            if (reject) throw new IOException("Injected read failure for pending-session retention");
            if (MutateOnApply != null && Path.GetFileName(path).Equals("Zeus.exe", StringComparison.OrdinalIgnoreCase) &&
                new StackTrace().GetFrames().Any(frame => frame.GetMethod().Name == "Apply" && frame.GetMethod().DeclaringType.Name == "UnifiedPendingChanges"))
            {
                Action mutation = MutateOnApply; MutateOnApply = null; mutation(); Mutated = true;
            }
            return File.ReadAllBytes(path);
        }
        private void WriteObserved() { lock (sync) Writes++; }
        public void WriteAllBytes(string path, byte[] bytes) { WriteObserved(); physical.WriteAllBytes(path, bytes); }
        public void WriteAllText(string path, string value) { WriteObserved(); physical.WriteAllText(path, value); }
        public void CreateDirectory(string path) { WriteObserved(); physical.CreateDirectory(path); }
        public void DeleteFile(string path) { WriteObserved(); physical.DeleteFile(path); }
        public bool ReplaceContentsIfUnchanged(string path, string hash, string staged, byte[] recovery)
        { WriteObserved(); return physical.ReplaceContentsIfUnchanged(path, hash, staged, recovery); }
    }

    private static string DraftIdentity(object model)
    {
        var values = (IDictionary<string, int>)Property(model, "DraftValues");
        return String.Join("\n", values.OrderBy(pair => pair.Key, StringComparer.Ordinal).Select(pair => pair.Key + "=" + pair.Value).ToArray());
    }
    private static string ContentHash(string root)
    {
        string[] rows = Directory.GetFiles(root, "*", SearchOption.AllDirectories)
            .Where(path => !path.Contains(".zeus-mod-installer") && !path.EndsWith(".zeus-tools.transaction.lock", StringComparison.Ordinal)).OrderBy(path => path, StringComparer.Ordinal)
            .Select(path => path.Substring(root.Length).Replace('\\', '/') + ":" + Hash(File.ReadAllBytes(path))).ToArray();
        return Hash(Encoding.UTF8.GetBytes(String.Join("\n", rows)));
    }
    private static object Property(object value, string name) { return value.GetType().GetProperty(name, Members).GetValue(value, null); }
    private static object Field(object value, string name) { return value.GetType().GetField(name, Members).GetValue(value); }
    private static void Set(object value, string name, object target) { value.GetType().GetField(name, Members).SetValue(value, target); }
    private static object Call(object value, string name, params object[] args)
    { return value.GetType().GetMethods(Members | BindingFlags.DeclaredOnly).Single(method => method.Name == name && method.GetParameters().Length == args.Length).Invoke(value, args); }
    private static void Click(Button button)
    { typeof(Button).GetMethod("OnClick", BindingFlags.Instance | BindingFlags.NonPublic, null, new[] { typeof(EventArgs) }, null).Invoke(button, new object[] { EventArgs.Empty }); }
    private static Control Find(Control root, string name)
    { if (root.Name == name) return root; foreach (Control child in root.Controls) { Control result = Find(child, name); if (result != null) return result; } return null; }
    private static bool BoolRunner(string name, Control owner)
    { return (bool)runner.GetMethod(name, Statics).Invoke(null, new object[] { owner }); }
    private static void PumpBusy(Form form) { PumpUntil(() => form.IsDisposed || !BoolRunner("IsBusy", form)); }
    private static void PumpSettled(Form form)
    { PumpUntil(() => form.IsDisposed || (!BoolRunner("IsBusy", form) && !(bool)Field(form, "initializationPending"))); }
    private static void PumpUntil(Func<bool> ready)
    {
        var watch = Stopwatch.StartNew();
        while (!ready()) { Application.DoEvents(); Thread.Sleep(5); if (watch.Elapsed.TotalSeconds > 120) throw new TimeoutException("session probe timeout"); }
        Application.DoEvents();
    }
    private static Exception Unwrap(Exception error)
    { while (error is TargetInvocationException && error.InnerException != null) error = error.InnerException; return error; }
    private static void Require(bool ok, string name)
    { checks.Add(new { name = name, passed = ok }); if (!ok) { failed++; throw new InvalidDataException(name); } }
    private static string Hash(byte[] bytes)
    { using (var hash = SHA256.Create()) return BitConverter.ToString(hash.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant(); }
}
