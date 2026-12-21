using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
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
internal static class ResponsiveFlowProbe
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
            DraftOperations(CreateFixture(args[0], Path.Combine(args[1], "draft")));
            SwitchTarget(CreateFixture(args[0], Path.Combine(args[1], "switch-old")), CreateFixture(args[0], Path.Combine(args[1], "switch-new")));
            CloseIdle(CreateFixture(args[0], Path.Combine(args[1], "idle-close")));
            CloseDuringExecution(CreateFixture(args[0], Path.Combine(args[1], "executing-close")));
        }
        catch (Exception failure)
        {
            error = Unwrap(failure).ToString();
            if (failed == 0) { failed++; checks.Add(new { name = "probe completion", passed = false }); }
        }
        finally { if (fault != null) fault.SetValue(null, null); }
        if (args.Length == 4) File.WriteAllText(args[2], new JavaScriptSerializer().Serialize(new
        {
            role = "responsive-flow", passed = failed == 0, candidate_sha256 = candidateHash,
            checks_count = checks.Count, failed = failed, checks = checks, error = error,
            scope = "Hidden MainForm with real sparse canonical EXE/hash-bound Model inputs: no draft-confirmation dialog, invalid-cell discard and close, recovery inline gate, refresh draft retention, target replacement clearing, busy-close transaction completion; no visible UI or game"
        }), new UTF8Encoding(false));
        Console.WriteLine((failed == 0 ? "PASS" : "FAIL") + " responsive flow: " + checks.Count + " checks");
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

    private static void DraftOperations(string root)
    {
        using (MainFixture context = CreateMain(root))
        {
            Form main = context.Main; WarmEditors(main);
            object pending = Property(context.Application, "PendingChanges");
            var custom = (Control)((IDictionary)Field(main, "pageContents"))["Model"];
            var model = (ModelEditBatchService)Field(custom, "service");
            var capability = model.Capabilities.First(item => item.IsValueAllowed(item.BaselineValue + 1));
            var discard = (Button)Find(main, "DiscardAllChanges");
            var approvals = (HashSet<string>)Field(main, "approvedPendingPaths");
            Require(product.GetType("ZeusTweaker.PendingChangesDialog", true).GetMethod("ConfirmDiscard", Statics) == null &&
                main.GetType().GetMethod("ConfirmDiscardEditorState", Members) == null,
                "obsolete draft-processing dialog entry and confirmation helper are removed");
            Require(discard != null && !discard.CausesValidation && !Find(main, "BrowseGameDirectory").CausesValidation && !Find(main, "RefreshTarget").CausesValidation,
                "discard directory selection and refresh buttons do not validate the active editor before dispatch");
            Require((bool)Call(main, "EnsurePendingResolvedForRecovery"), "empty session allows restoration to continue");
            string original = ContentHash(root); context.Files.Reset();
            model.SetValue(capability.Id, capability.BaselineValue + 1); StageExe(pending, "load-pause-after-load", true);
            approvals.Add("ddraw.dll"); string draft = DraftIdentity(model); long revision = (long)Property(pending, "Revision");
            DataGridView grid = BeginInvalidEdit(custom);
            Require(discard.Enabled && !(bool)Call(main, "EnsurePendingResolvedForRecovery") &&
                DraftIdentity(model) == draft && (long)Property(pending, "Revision") == revision && grid.IsCurrentCellInEditMode &&
                ((TextBox)grid.EditingControl).Text == "invalid" && approvals.Contains("ddraw.dll"),
                "recovery with staged targets and invalid active input shows inline advice without changing either or authorizations");
            Require(((Label)Field(main, "interactionStatus")).Text.Contains("恢复前请先执行或放弃") && context.Files.Reads == 0 && context.Files.Writes == 0,
                "blocked recovery reports a clear inline action and performs no file IO");
            Click(discard); Application.DoEvents();
            string discardState = " [editing=" + grid.IsCurrentCellInEditMode +
                ", dirty=" + grid.IsCurrentCellDirty +
                ", pending=" + Property(pending, "HasChanges") +
                ", modelTargets=" + ((IDictionary<string, int>)Property(model, "DraftValues")).Count +
                ", approvals=" + approvals.Count + ", enabled=" + discard.Enabled + "]";
            Require(InvalidInputDiscarded(custom, grid), "discard cancels the active invalid cell input" + discardState);
            Require(!(bool)Property(pending, "HasChanges"), "discard clears all mixed pending targets" + discardState);
            Require(((IDictionary<string, int>)Property(model, "DraftValues")).Count == 0, "discard clears model target values" + discardState);
            Require(approvals.Count == 0, "discard clears all resource authorizations" + discardState);
            Require(!discard.Enabled && context.Files.Reads == 0 && context.Files.Writes == 0 && ContentHash(root) == original,
                "discard has no dialog or file changes and resets empty-session controls");
            grid = BeginInvalidEdit(custom); approvals.Add("ddraw.ini");
            Require(discard.Enabled && !(bool)Property(pending, "HasChanges") && !(bool)Call(main, "EnsurePendingResolvedForRecovery"),
                "uncommitted invalid input alone enables discard and blocks restoration without silently committing it");
            Click(discard); Application.DoEvents();
            Require(InvalidInputDiscarded(custom, grid) && !(bool)Property(pending, "HasChanges") && approvals.Count == 0 && !discard.Enabled &&
                (bool)Call(main, "EnsurePendingResolvedForRecovery"),
                "discarding input-only state also clears authorizations and reopens the restoration gate");

            model.SetValue(capability.Id, capability.BaselineValue + 1); StageExe(pending, "load-pause-after-load", true);
            draft = DraftIdentity(model); revision = (long)Property(pending, "Revision");
            Call(main, "RefreshTarget", null, EventArgs.Empty); PumpSettled(main);
            Require(Object.ReferenceEquals(Field(main, "boundPending"), pending) && DraftIdentity(model) == draft &&
                (long)Property(pending, "Revision") == revision && context.Files.Writes == 0 && ContentHash(root) == original,
                "normal read refresh keeps the existing mixed draft without a confirmation or implicit discard");
            Require(context.Files.Reads > 0 && context.Files.UiReads == 0 && context.Files.UiExists == 0,
                "normal refresh remains a background read with no UI-thread file facade reads");

            BeginInvalidEdit(custom); approvals.Add("ddraw.dll");
            try { Call(main, "ReinspectTarget"); PumpSettled(main); }
            catch (Exception error) { Require(false, "target-state replacement completed without error: " + Unwrap(error)); }
            Require(!(bool)Property(pending, "HasChanges") && custom.IsDisposed && approvals.Count == 0 &&
                !(bool)Property(Field(main, "boundPending"), "HasChanges") && ContentHash(root) == original,
                "explicit target-state replacement clears obsolete drafts and invalid input without validating or writing them");
            Require(!main.Visible, "draft flow remains fully hidden");
        }
    }

    private static void SwitchTarget(string originalRoot, string nextRoot)
    {
        string oldHash = ContentHash(originalRoot), nextHash = ContentHash(nextRoot);
        using (MainFixture context = CreateMain(originalRoot))
        {
            Form main = context.Main; WarmEditors(main);
            object pending = Property(context.Application, "PendingChanges");
            Control custom = (Control)((IDictionary)Field(main, "pageContents"))["Model"];
            StageExe(pending, "load-pause-after-load", true); BeginInvalidEdit(custom);
            ((HashSet<string>)Field(main, "approvedPendingPaths")).Add("ddraw.dll"); context.Files.Reset();
            Call(main, "DisplayTarget", GameDirectoryService.Inspect(nextRoot));
            Require(!(bool)Property(pending, "HasChanges") && custom.IsDisposed && Field(main, "boundPending") == null &&
                String.Equals(Path.GetFullPath(((TextBox)Find(main, "TargetPath")).Text), Path.GetFullPath(nextRoot), StringComparison.OrdinalIgnoreCase) &&
                ((HashSet<string>)Field(main, "approvedPendingPaths")).Count == 0,
                "selected different directory drops old pending session and invalid editor without confirmation");
            Require(context.Files.Writes == 0 && ContentHash(originalRoot) == oldHash && ContentHash(nextRoot) == nextHash,
                "directory replacement never applies old draft to either target");
            Call(main, "ClearTarget", null, EventArgs.Empty);
            Require(((TextBox)Find(main, "TargetPath")).Text == String.Empty && !main.Visible,
                "clear-target path remains nonmodal and clears only in-memory target state");
        }
    }

    private static void CloseIdle(string root)
    {
        string original = ContentHash(root);
        using (MainFixture context = CreateMain(root))
        {
            Form main = context.Main; WarmEditors(main);
            object pending = Property(context.Application, "PendingChanges");
            Control custom = (Control)((IDictionary)Field(main, "pageContents"))["Model"];
            StageExe(pending, "load-pause-after-load", true); BeginInvalidEdit(custom);
            context.Files.Reset();
            main.Close(); Application.DoEvents();
            Require(main.IsDisposed && custom.IsDisposed && !(bool)Property(pending, "HasChanges"),
                "idle close with staged targets and invalid uncommitted input exits directly without confirmation");
            Require(context.Files.Reads == 0 && context.Files.Writes == 0 && ContentHash(root) == original,
                "idle close discards memory only and never commits or inspects game files");
        }
    }

    private static void WarmEditors(Form main)
    {
        var tabs = (TabControl)Find(main, "MainPages"); WarmPage(main, tabs, "Exe"); WarmPage(main, tabs, "Model");
        var custom = (Control)((IDictionary)Field(main, "pageContents"))["Model"];
        main.ClientSize = new Size(1250, 900); custom.Dock = DockStyle.None; custom.Size = new Size(1000, 650);
        LayoutTree(custom);
    }

    private static DataGridView BeginInvalidEdit(Control custom)
    {
        var grid = (DataGridView)Field(custom, "fields");
        DataGridViewCell cell = grid.Rows.Cast<DataGridViewRow>().Where(row => row.Visible)
            .SelectMany(row => row.Cells.Cast<DataGridViewCell>()).First(item => item.Tag != null && !item.ReadOnly);
        grid.CurrentCell = cell; grid.ClearSelection(); cell.Selected = true;
        Require(grid.BeginEdit(true), "real hidden custom cell starts an edit");
        ((TextBox)grid.EditingControl).Text = "invalid"; grid.NotifyCurrentCellDirty(true);
        return grid;
    }

    private static void LayoutTree(Control control)
    { control.PerformLayout(); foreach (Control child in control.Controls) LayoutTree(child); }

    private static bool InvalidInputDiscarded(Control custom, DataGridView grid)
    {
        // WinForms may keep the clean editing control after CancelEdit. The
        // operation must discard its proposed text, not require a focus change.
        return !(bool)Property(custom, "HasActiveEdit") && !grid.IsCurrentCellDirty &&
            (grid.EditingControl == null || grid.EditingControl.Text != "invalid");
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
