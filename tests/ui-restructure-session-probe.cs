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
// Reuses the sparse fixture and production ownership-transfer path from ux-interaction-probe.
internal static class UiRestructureSessionProbe
{
    private const BindingFlags Members = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private const BindingFlags Statics = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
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
            if (args.Length != 4) throw new ArgumentException("model-reference new-run-root report.json candidate-sha256");
            uiThread = Thread.CurrentThread.ManagedThreadId;
            Control.CheckForIllegalCrossThreadCalls = true;
            product = typeof(ZeusApplicationService).Assembly;
            runner = product.GetType("ZeusTweaker.UiOperationRunner", true);
            candidateHash = Hash(File.ReadAllBytes(product.Location));
            Require(candidateHash == args[3], "actual candidate SHA matches requested input");
            if (Directory.Exists(args[1])) throw new IOException("Probe fixture directory must be new");
            CreateFixture(args[0], args[1]);
            Run(args[1]);
        }
        catch (Exception failure)
        {
            error = Unwrap(failure).ToString();
            if (failed == 0) { failed++; checks.Add(new { name = "probe completion", passed = false }); }
        }
        if (args.Length == 4) File.WriteAllText(args[2], new JavaScriptSerializer().Serialize(new
        {
            role = "ui-restructure-session", passed = failed == 0, candidate_sha256 = candidateHash,
            checks_count = checks.Count, failed = failed, checks = checks, error = error,
            scope = "Hidden MainForm with real transferred file ownership: pending binding, background check and invalidation, cached-page draft retention, read-only navigation/filter freezing and failed-check retention; no confirmation dialog, visible UI, game or applied writes"
        }), new UTF8Encoding(false));
        Console.WriteLine((failed == 0 ? "PASS" : "FAIL") + " session restructure: " + checks.Count + " checks");
        if (error != null) Console.Error.WriteLine(error);
        return failed == 0 ? 0 : 1;
    }

    private static void CreateFixture(string source, string root)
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
    }

    private sealed class MainFixture : IDisposable
    {
        internal Form Main;
        internal ZeusApplicationService Application;
        internal IModelFileOperations Owned;
        internal TrackedFiles Files;
        public void Dispose()
        {
            Files.Release.Set();
            PumpBusy(Main);
            Main.Dispose();
            Files.Entered.Dispose(); Files.Release.Dispose();
        }
    }

    private static MainFixture CreateMain(string root)
    {
        var tracked = new TrackedFiles();
        PreparedTargetInitialization prepared = null;
        Exception failure = null;
        bool ticket = false;
        var worker = new Thread(delegate()
        {
            try
            {
                MethodInfo prepare = typeof(TargetInitializationInspection).GetMethods(Statics)
                    .Single(method => method.Name == "Prepare" && method.GetParameters().Length == 5);
                prepared = (PreparedTargetInitialization)prepare.Invoke(null, new object[] { root, false, false, tracked, new NoGame() });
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
        return new MainFixture { Main = main, Application = prepared.Application, Owned = owned, Files = tracked };
    }

    private static void Run(string root)
    {
        string originalHash = DirectoryHash(root);
        using (MainFixture context = CreateMain(root))
        {
            Form main = context.Main;
            TrackedFiles files = context.Files;
            object pending = Property(context.Application, "PendingChanges");
            TabControl tabs = (TabControl)Find(main, "MainPages");
            IDictionary pages = (IDictionary)Field(main, "pageContents");
            // A hidden form deliberately does not auto-activate in SelectedIndexChanged.
            // Enter the same checked activation used by the visible navigation handler.
            WarmPage(main, tabs, "Exe");
            WarmPage(main, tabs, "Model");
            Require(pages.Contains("Exe") && pages.Contains("Model") && pages.Contains("Profiles"),
                "gameplay, custom and embedded profile pages are cached through real preparation");
            Control gameplay = (Control)pages["Exe"];
            Control custom = (Control)pages["Model"];
            IDictionary rows = (IDictionary)Field(gameplay, "rows");
            Button pause = (Button)Field(rows["load-pause-after-load"], "Enable");
            Button fire = (Button)Field(rows["model:single:building-fire-off"], "Enable");
            Button check = (Button)Find(main, "CheckAllChanges");
            Button execute = (Button)Find(main, "ExecuteAllChanges");
            TextBox search = (TextBox)Find(main, "GlobalFeatureSearch");
            CheckBox onlyPending = (CheckBox)Find(main, "OnlyPending");
            CheckBox onlyEnabled = (CheckBox)Find(main, "OnlyEnabled");
            Require(check != null && execute != null && search != null && onlyPending != null && onlyEnabled != null,
                "shared review controls and global filters are connected");

            files.Reset();
            Click(pause);
            Require((bool)Property(pending, "HasChanges") && check.Enabled && !execute.Enabled && Field(main, "checkedPlan") == null,
                "staging enables review and keeps execute disabled until checked");
            Require(files.Reads == 0 && files.Writes == 0 && files.UiExists == 0, "staging performs zero file facade I/O");
            Call(main, "BeginCheckPendingChanges", false); PumpBusy(main);
            object firstPlan = Field(main, "checkedPlan");
            Require(firstPlan != null && (bool)Property(firstPlan, "CanApply") && execute.Enabled,
                "background common check publishes an executable plan without a dialog");
            Require(files.Reads > 0 && files.UiReads == 0 && files.UiExists == 0 && files.Writes == 0,
                "common check reads only on worker and writes nothing");

            files.Reset();
            Click(fire);
            long revision = (long)Property(pending, "Revision");
            Require(revision != (long)Property(firstPlan, "Revision") && Field(main, "checkedPlan") == null && !execute.Enabled,
                "a later feature stage immediately invalidates the earlier common plan");
            object model = Field(custom, "service");
            string draft = DraftIdentity(model);
            Require(((IDictionary<string, int>)Property(model, "DraftValues")).Count > 0,
                "Model preset and EXE target coexist in the shared pending session");
            foreach (string page in new[] { "Exe", "Overview", "Model" }) Call(main, "NavigateToPage", page, 1);
            Require(Object.ReferenceEquals(pages["Exe"], gameplay) && Object.ReferenceEquals(pages["Model"], custom) &&
                DraftIdentity(model) == draft && (long)Property(pending, "Revision") == revision,
                "cached page navigation preserves shared draft values and page instances");
            Require(files.Reads == 0 && files.UiExists == 0 && files.Writes == 0,
                "cached hidden navigation and new stage perform zero file facade I/O");

            files.BlockNext();
            Call(main, "BeginCheckPendingChanges", false);
            PumpUntil(() => files.Entered.WaitOne(0));
            Require(BoolRunner("IsReadOnlyBusy", main) && !check.Enabled && !execute.Enabled,
                "common check owns the read-only operation and freezes common mutations");
            Require(!search.Enabled && !onlyPending.Enabled && !onlyEnabled.Enabled &&
                !((System.Windows.Forms.Timer)Field(main, "searchTimer")).Enabled,
                "global search, filters and pending search timer are frozen during worker ownership");
            int reads = files.Reads;
            foreach (string page in new[] { "Overview", "Exe", "Model" })
            {
                Call(main, "NavigateToPage", page, 1);
                Require(Object.ReferenceEquals(tabs.SelectedTab, Find(main, page + "Page")),
                    "cached navigation remains reachable during common read-only check: " + page);
            }
            Require(files.Reads == reads && files.UiReads == 0 && files.UiExists == 0 && files.Writes == 0 &&
                DraftIdentity(model) == draft && (long)Property(pending, "Revision") == revision,
                "read-only cached browsing never touches worker-owned files or alters drafts");
            files.Release.Set(); PumpBusy(main);
            Require(execute.Enabled && search.Enabled && onlyPending.Enabled && onlyEnabled.Enabled &&
                DraftIdentity(model) == draft, "successful check restores filters and retains staged Model values");

            files.Reset(); files.FailNextRead();
            Call(main, "BeginCheckPendingChanges", false); PumpBusy(main);
            object rejected = Field(main, "checkedPlan");
            Require((rejected == null || !(bool)Property(rejected, "CanApply")) && !execute.Enabled && check.Enabled &&
                (bool)Property(pending, "HasChanges") && DraftIdentity(model) == draft &&
                (long)Property(pending, "Revision") == revision,
                "failed recheck rejects submission while retaining all pending values for retry");
            Require(files.UiReads == 0 && files.UiExists == 0 && files.Writes == 0 &&
                DirectoryHash(root) == originalHash && !main.Visible,
                "entire session probe keeps target bytes unchanged and MainForm hidden");
        }
    }

    private static void WarmPage(Form main, TabControl tabs, string id)
    {
        tabs.SelectedTab = (TabPage)Find(main, id + "Page");
        Call(main, "BeginCheckedPageActivation", id); PumpBusy(main);
    }

    private sealed class NoGame : IGameProcessInspector { public bool IsRunning(string path) { return false; } }
    private sealed class TrackedFiles : IModelFileOperations
    {
        private readonly object sync = new object();
        private readonly PhysicalModelFileOperations physical = new PhysicalModelFileOperations();
        private bool block, fail;
        internal int Reads, UiReads, UiExists, Writes;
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
    private static string DirectoryHash(string root)
    {
        string[] rows = Directory.GetFiles(root, "*", SearchOption.AllDirectories).OrderBy(path => path, StringComparer.Ordinal)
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
