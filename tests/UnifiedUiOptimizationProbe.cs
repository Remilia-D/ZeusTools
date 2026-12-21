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
// /r:System.Drawing.dll /r:System.Web.Extensions.dll UnifiedUiOptimizationProbe.cs
// argv: fixed-model-reference new-run-root report.json expected-candidate-sha256
internal static class UnifiedUiOptimizationProbe
{
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    private static readonly List<object> checks = new List<object>();
    private static Assembly product;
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
            product = typeof(ZeusApplicationService).Assembly;
            candidateHash = Hash(File.ReadAllBytes(product.Location));
            Require(candidateHash == args[3], "actual compiled candidate identity");
            if (Directory.Exists(args[1])) throw new IOException("Run path must be new");
            Directory.CreateDirectory(args[1]);
            string target = CreateFixture(args[0], Path.Combine(args[1], "target"));
            VerifyBackgroundAndBinding(target);
            VerifyCoordinator();
            string editing = CreateFixture(args[0], Path.Combine(args[1], "editing"));
            VerifySearchAndEditing(editing);
        }
        catch (Exception failure)
        {
            error = Unwrap(failure).ToString();
            if (failed == 0) { failed++; checks.Add(new { name = "probe completion", passed = false, detail = error }); }
        }
        if (args.Length == 4)
            File.WriteAllText(args[2], new JavaScriptSerializer().Serialize(new
            {
                passed = failed == 0, role = "ui-optimization", candidate_sha256 = candidateHash,
                checks_count = checks.Count, failed = failed, checks = checks, error = error,
                scope = "Hidden controls; worker identity/Model checks, one-use owner handoff, stale generation rejection, UI debounce and T221 editing; no visible UI/game"
            }), new UTF8Encoding(false));
        Console.WriteLine((failed == 0 ? "PASS" : "FAIL") + " UI optimization: " + checks.Count + " checks");
        if (error != null) Console.Error.WriteLine(error);
        return failed == 0 ? 0 : 1;
    }

    private static string CreateFixture(string source, string root)
    {
        Directory.CreateDirectory(root);
        byte[] manifest = File.ReadAllBytes(Path.Combine(source, "source-manifest.json"));
        object[] rows = (object[])new JavaScriptSerializer().DeserializeObject(Encoding.UTF8.GetString(manifest));
        foreach (Dictionary<string, object> row in rows)
        {
            string relative = (string)row["path"];
            if (!relative.StartsWith("Model/", StringComparison.Ordinal) || relative.Contains("..")) throw new InvalidDataException("Unexpected fixture path");
            byte[] raw = File.ReadAllBytes(Path.Combine(source, relative));
            Require(raw.Length == Convert.ToInt32(row["bytes"]) && Hash(raw) == (string)row["sha256"], "fixed Model input: " + relative);
            string output = Path.Combine(root, relative); Directory.CreateDirectory(Path.GetDirectoryName(output)); File.WriteAllBytes(output, raw);
        }
        File.WriteAllBytes(Path.Combine(root, "Zeus.exe"), UnifiedPayload.Shared.ReadCanonical(UnifiedPayload.Shared.GetCanonical(false, null, false)));
        return root;
    }

    private static void VerifyBackgroundAndBinding(string root)
    {
        var tracked = new TrackedFiles();
        PreparedTargetInitialization prepared = null;
        Exception failure = null;
        bool ticket = false;
        var worker = new Thread(delegate()
        {
            try
            {
                var prepare = typeof(TargetInitializationInspection).GetMethods(BindingFlags.Static | BindingFlags.NonPublic)
                    .Single(m => m.Name == "Prepare" && m.GetParameters().Length == 5);
                prepared = (PreparedTargetInitialization)prepare.Invoke(null, new object[] { root, false, false, tracked, new NoGame() });
                ticket = (bool)Call(prepared, "PrepareTransferToThread", uiThread);
            }
            catch (Exception e) { failure = e; }
        });
        worker.Start(); PumpUntil(() => !worker.IsAlive);
        if (failure != null) throw failure;
        Require(ticket && prepared != null, "preparation and full observed-byte recheck finish on worker");
        int readsBeforeClaim = tracked.Reads;
        Require(prepared.TryTransferToCurrentThread(), "UI claims a prepared owner ticket");
        Require(tracked.Reads == readsBeforeClaim && tracked.UiReads == 0, "owner claim performs no UI file reads");
        Require(!prepared.TryTransferToCurrentThread(), "owner ticket can be claimed only once");

        var main = (Form)Activator.CreateInstance(product.GetType("ZeusTweaker.MainForm", true), new object[] { null });
        try
        {
            Call(main, "DisplayTarget", prepared.Inspection);
            Set(main, "activeApplication", prepared.Application);
            Set(main, "currentVersionIdentity", prepared.Identity);
            Set(main, "lastModelBindingKey", typeof(ZeusApplicationService).GetMethod("ModelBindingKey", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, new object[] { prepared.Identity }));
            Call(main, "ApplyInspectionStatus", prepared);
            tracked.Reset();
            Call(main, "RefreshEditorAvailability"); PumpBusy(main);
            Require(tracked.Reads > 0 && tracked.UiReads == 0, "overview identity Model and EXE reads run off the UI thread");
            var tabs = (TabControl)Find(main, "MainPages"); tabs.SelectedTab = (TabPage)Find(main, "ExePage");
            tracked.Reset(); Call(main, "BeginCheckedPageActivation", "Exe"); PumpBusy(main);
            var pages = (IDictionary)Field(main, "pageContents");
            Require(pages.Contains("Exe") && tracked.Reads > 0 && tracked.UiReads == 0, "first EXE page identity and inspection are prepared in background");
            var executablePage = (Control)pages["Exe"];
            byte[] knownExecutable = File.ReadAllBytes(Path.Combine(root, "Zeus.exe"));
            byte[] unknownExecutable = (byte[])knownExecutable.Clone(); unknownExecutable[0] ^= 1;
            File.WriteAllBytes(Path.Combine(root, "Zeus.exe"), unknownExecutable);
            tabs.SelectedTab = (TabPage)Find(main, "ProfilesPage");
            tracked.Reset(); Call(main, "BeginCheckedPageActivation", "Profiles"); PumpBusy(main);
            Require(((GameVersionIdentity)Field(main, "currentVersionIdentity")).Family == GameVersionFamily.Unknown && executablePage.IsDisposed,
                "unknown identity invalidates cached pages and records observed binding");
            File.WriteAllBytes(Path.Combine(root, "Zeus.exe"), knownExecutable);
            Call(main, "RefreshEditorAvailability"); PumpBusy(main);
            Require(((GameVersionIdentity)Field(main, "currentVersionIdentity")).Family == GameVersionFamily.EngGog,
                "known identity after unknown is freshly rebound");
            tabs.SelectedTab = (TabPage)Find(main, "ExePage");
            Call(main, "BeginCheckedPageActivation", "Exe"); PumpBusy(main);
            Require(pages.Contains("Exe") && !Object.ReferenceEquals(pages["Exe"], executablePage), "returning to known never reuses detached old service page");
            executablePage = (Control)pages["Exe"];
            ModelCapabilityCatalog catalog = prepared.Application.LoadModelCapabilities();
            ModelEditBatchService model = prepared.Application.CreateModelBatchEditor(catalog, prepared.Application.LoadModelFieldSchema());
            ModelValidationCapability capability = catalog.Capabilities.First(c => c.IsValueAllowed(c.BaselineValue + 1));
            model.SetValue(capability.Id, capability.BaselineValue + 1);
            tabs.SelectedTab = (TabPage)Find(main, "OverviewPage");
            tracked.Reset(); Call(main, "RefreshEditorAvailability"); PumpBusy(main);
            Require(tracked.UiReads == 0 && model.ReadCurrent().Any(v => v.CapabilityId == capability.Id && v.ProposedValue.HasValue), "background overview preserves shared Model draft");

            object oldIdentity = Field(main, "currentVersionIdentity");
            byte[] original = File.ReadAllBytes(Path.Combine(root, "Zeus.exe"));
            byte[] chinese = (byte[])product.GetType("ZeusTweaker.UnifiedExecutableCore", true).GetMethod("Render").Invoke(null,
                new object[] { original, new UnifiedTargetState { Chinese = true } });
            File.WriteAllBytes(Path.Combine(root, "Zeus.exe"), chinese);
            tracked.Reset(); tracked.BlockNext();
            Call(main, "RefreshEditorAvailability");
            PumpUntil(() => tracked.Entered.WaitOne(0));
            Set(main, "targetGeneration", (long)Field(main, "targetGeneration") + 1L);
            tracked.Release.Set(); PumpBusy(main);
            Require(Object.ReferenceEquals(oldIdentity, Field(main, "currentVersionIdentity")), "stale target generation cannot publish checked identity");
            tracked.Reset(); Call(main, "RefreshEditorAvailability"); PumpBusy(main);
            Require(((GameVersionIdentity)Field(main, "currentVersionIdentity")).Family == GameVersionFamily.ChineseCompact && executablePage.IsDisposed,
                "fresh version change invalidates old bound page");
            Require(!(bool)model.GetType().GetProperty("HasUnappliedDrafts", Private).GetValue(model, null), "incompatible identity discards old shared draft");
            Require(!main.Visible && tracked.Writes == 0, "background probe shows no window and product writes no fixture");
        }
        finally { tracked.Release.Set(); main.Dispose(); }
    }

    private static void VerifyCoordinator()
    {
        var workers = new Queue<Action>(); var posted = new Queue<Action>(); var delivered = new List<string>();
        var ctor = typeof(TargetInitializationCoordinator).GetConstructors(BindingFlags.Instance | BindingFlags.NonPublic).Single();
        using (var coordinator = (TargetInitializationCoordinator)ctor.Invoke(new object[]
        {
            (Action<Action>)(a => posted.Enqueue(a)), (Func<string, PreparedTargetInitialization>)(s => null),
            (Action<string, PreparedTargetInitialization, Exception>)((s, p, e) => delivered.Add(s)), (Action<Action>)(a => workers.Enqueue(a))
        }))
        {
            coordinator.Request("A"); coordinator.Request("B"); coordinator.Request("C");
            workers.Dequeue()(); workers.Dequeue()(); posted.Dequeue()();
            Require(delivered.SequenceEqual(new[] { "C" }), "rapid initialization requests publish only latest target");
            coordinator.Request("D"); workers.Dequeue()(); coordinator.Cancel(); posted.Dequeue()();
            Require(delivered.Count == 1, "cancel invalidates an already posted initialization result");
        }
    }

    private static void VerifySearchAndEditing(string root)
    {
        var files = new TrackedFiles(); var app = new ZeusApplicationService(root, files, new NoGame());
        var catalog = app.LoadModelCapabilities(); var schema = app.LoadModelFieldSchema();
        var service = app.CreateModelBatchEditor(catalog, schema);
        var type = product.GetType("ZeusTweaker.ModelBatchEditorForm", true);
        var form = (Form)Activator.CreateInstance(type, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null,
            new object[] { service, app.CreateModelInventory(catalog, schema), 1, app.CreateModelQuickToggleService(catalog, schema), app.LoadModelDisplayCatalog(), schema }, null);
        var timer = (System.Windows.Forms.Timer)Field(form, "searchTimer");
        try
        {
            var search = (TextBox)Find(form, "AdvancedSearch"); var grid = (DataGridView)Field(form, "fields");
            IntPtr handle = form.Handle; handle = grid.Handle;
            int count = (int)Field(form, "searchFilterApplications");
            search.Text = "a"; search.Text = "ab"; search.Text = "no-match-final-query";
            Require((int)Field(form, "searchFilterApplications") == count && timer.Interval == 150, "typing is coalesced instead of filtering synchronously");
            PumpFor(250);
            Require((int)Field(form, "searchFilterApplications") == count + 1 && (int)Field(form, "searchFilterThread") == uiThread,
                "rapid search input produces one UI-thread filter");
            Require(grid.Rows.Cast<DataGridViewRow>().All(r => !r.Visible), "search uses latest query");
            search.Text = String.Empty; PumpFor(220);
            DataGridViewCell cell = grid.Rows.Cast<DataGridViewRow>().SelectMany(r => r.Cells.Cast<DataGridViewCell>()).First(c => !c.ReadOnly && Integer(c.Value));
            DataGridViewRow row = cell.OwningRow;
            grid.CurrentCell = cell; Require(grid.BeginEdit(true), "T221 writable cell begins real edit");
            Control editor = grid.EditingControl; count = (int)Field(form, "searchFilterApplications");
            search.Text = "pending-query-during-edit"; PumpFor(220);
            Require(grid.IsCurrentCellInEditMode && Object.ReferenceEquals(editor, grid.EditingControl) && (int)Field(form, "searchFilterApplications") == count,
                "pending search neither ends edit nor replaces editing control");
            ((TextBox)editor).Text = "invalid"; grid.NotifyCurrentCellDirty(true);
            Require(!(bool)Call(form, "TryEndGridEdit"), "invalid current edit remains rejected");
            grid.CancelEdit(); search.Text = String.Empty; PumpFor(220);
            grid.CurrentCell = cell; Require(grid.BeginEdit(true), "cancel retains original editable cell");
            var caps = ((IEnumerable)Field(cell.Tag, "TargetCapabilities")).Cast<ModelValidationCapability>().ToArray();
            int current = Int32.Parse(Convert.ToString(cell.Value));
            int next = new[] { current + 1, 1, 100, 0 }.First(v => v != current && caps.All(c => c.IsValueAllowed(v)));
            ((TextBox)grid.EditingControl).Text = next.ToString(); grid.NotifyCurrentCellDirty(true);
            search.Text = "filter-after-commit";
            Require(grid.EndEdit() && grid.Rows.Contains(row), "T221 EndEdit updates existing row in place");
            PumpFor(220);
            Require(grid.Rows.Contains(row) && service.ReadCurrent().Where(v => caps.Any(c => c.Id == v.CapabilityId)).All(v => v.ProposedValue == next),
                "deferred filter preserves row objects and committed shared draft");
            search.Text = "latest-scenario-query";
            count = (int)Field(form, "searchFilterApplications");
            var difficulty = (ComboBox)Field(form, "difficultySelector");
            difficulty.SelectedIndex = difficulty.SelectedIndex == 0 ? 1 : 0;
            Require((int)Field(form, "searchFilterApplications") == count + 1 && !timer.Enabled, "scenario change immediately uses latest query and cancels stale timer");
            count = (int)Field(form, "searchFilterApplications"); PumpFor(220);
            Require((int)Field(form, "searchFilterApplications") == count, "old query does not run after scenario change");
            search.Text = "dispose-pending"; Require(timer.Enabled, "pending debounce exists before dispose");
            form.Dispose(); PumpFor(220);
            Require(!(bool)Field(form, "searchPending") && !timer.Enabled, "dispose cancels pending search and stops timer");
            Require(files.Writes == 0 && !form.Visible, "editing probe remains hidden and only creates in-memory drafts");
        }
        finally { form.Dispose(); }
    }

    private sealed class NoGame : IGameProcessInspector { public bool IsRunning(string path) { return false; } }
    private sealed class TrackedFiles : IModelFileOperations
    {
        private readonly object sync = new object(); private bool block;
        internal int Reads, UiReads, Writes;
        internal readonly ManualResetEvent Entered = new ManualResetEvent(false), Release = new ManualResetEvent(true);
        internal void Reset() { lock (sync) { Reads = UiReads = 0; } }
        internal void BlockNext() { lock (sync) { block = true; Entered.Reset(); Release.Reset(); } }
        public bool FileExists(string path) { return File.Exists(path); }
        public byte[] ReadAllBytes(string path)
        {
            bool wait; lock (sync) { Reads++; if (Thread.CurrentThread.ManagedThreadId == uiThread) UiReads++; wait = block; block = false; }
            if (wait) { Entered.Set(); if (!Release.WaitOne(15000)) throw new TimeoutException("blocked test read timed out"); }
            return File.ReadAllBytes(path);
        }
        private void Deny() { Writes++; throw new InvalidOperationException("Read-only probe"); }
        public void WriteAllBytes(string p, byte[] b) { Deny(); } public void WriteAllText(string p, string s) { Deny(); }
        public void CreateDirectory(string p) { Deny(); } public void DeleteFile(string p) { Deny(); }
        public bool ReplaceContentsIfUnchanged(string p, string s, string t, byte[] b) { Deny(); return false; }
    }
    private static object Field(object o, string n) { return o.GetType().GetField(n, Private).GetValue(o); }
    private static void Set(object o, string n, object v) { o.GetType().GetField(n, Private).SetValue(o, v); }
    private static object Call(object o, string n, params object[] args) { return o.GetType().GetMethod(n, Private).Invoke(o, args); }
    private static Control Find(Control root, string n) { if (root.Name == n) return root; foreach (Control child in root.Controls) { var r = Find(child, n); if (r != null) return r; } return null; }
    private static void PumpBusy(Form form) { var m = product.GetType("ZeusTweaker.UiOperationRunner").GetMethod("IsBusy", BindingFlags.Static | BindingFlags.NonPublic); PumpUntil(() => !(bool)m.Invoke(null, new object[] { form })); }
    private static void PumpUntil(Func<bool> ready) { var sw = Stopwatch.StartNew(); while (!ready()) { Application.DoEvents(); Thread.Sleep(5); if (sw.Elapsed.TotalSeconds > 90) throw new TimeoutException("probe timed out"); } Application.DoEvents(); }
    private static void PumpFor(int ms) { var sw = Stopwatch.StartNew(); while (sw.ElapsedMilliseconds < ms) { Application.DoEvents(); Thread.Sleep(5); } }
    private static bool Integer(object value) { int n; return Int32.TryParse(Convert.ToString(value), out n); }
    private static Exception Unwrap(Exception error) { while (error is TargetInvocationException && error.InnerException != null) error = error.InnerException; return error; }
    private static void Require(bool ok, string n) { checks.Add(new { name = n, passed = ok }); if (!ok) { failed++; throw new InvalidDataException(n); } }
    private static string Hash(byte[] bytes) { using (var h = SHA256.Create()) return BitConverter.ToString(h.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant(); }
}
