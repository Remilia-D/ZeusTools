using System;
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
// /r:System.Drawing.dll /r:System.Web.Extensions.dll ux-profile-probe.cs
// argv: fixed-model-reference new-run-root report.json expected-candidate-sha256
internal static class UxProfileProbe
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
            if (args.Length != 4) throw new ArgumentException("model-reference new-run-root report.json candidate-sha256");
            uiThread = Thread.CurrentThread.ManagedThreadId;
            Control.CheckForIllegalCrossThreadCalls = true;
            product = typeof(ZeusApplicationService).Assembly;
            candidateHash = Hash(File.ReadAllBytes(product.Location));
            Require(candidateHash == args[3], "actual compiled candidate SHA matches requested input");
            if (Directory.Exists(args[1])) throw new IOException("Probe fixture root must be new");
            Directory.CreateDirectory(args[1]);
            string root = CreateFixture(args[0], Path.Combine(args[1], "target"));
            RunProfileEvents(root, Path.Combine(args[1], "profiles"));
        }
        catch (Exception failure)
        {
            error = Unwrap(failure).ToString();
            if (failed == 0) { failed++; checks.Add(new { name = "probe completion", passed = false, detail = error }); }
        }
        if (args.Length == 4)
            File.WriteAllText(args[2], new JavaScriptSerializer().Serialize(new
            {
                passed = failed == 0, role = "ux-profile", candidate_sha256 = candidateHash,
                checks_count = checks.Count, failed = failed, checks = checks, error = error,
                scope = "Hidden real Click event handlers; fixed sparse Model/EXE inputs; saved applied state, read-only import, worker lease, fresh apply refusal, write failure, reload warning; no visible UI/game"
            }), new UTF8Encoding(false));
        Console.WriteLine((failed == 0 ? "PASS" : "FAIL") + " profile UX: " + checks.Count + " checks");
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
            byte[] raw = File.ReadAllBytes(Path.Combine(source, relative));
            Require(raw.Length == Convert.ToInt32(row["bytes"]) && Hash(raw) == (string)row["sha256"], "fixed Model input: " + relative);
            string output = Path.Combine(root, relative); Directory.CreateDirectory(Path.GetDirectoryName(output)); File.WriteAllBytes(output, raw);
        }
        File.WriteAllBytes(Path.Combine(root, "Zeus.exe"), UnifiedPayload.Shared.ReadCanonical(UnifiedPayload.Shared.GetCanonical(false, null, false)));
        // The permanent empty lock is setup state, not a game/content mutation.
        File.WriteAllBytes(Path.Combine(root, ".zeus-tools.transaction.lock"), new byte[0]);
        return root;
    }

    private static ZeusApplicationService PrepareOwnedApplication(string root, TrackedFiles files)
    {
        PreparedTargetInitialization prepared = null;
        Exception failure = null;
        bool ticket = false;
        Thread worker = new Thread(delegate()
        {
            try
            {
                MethodInfo method = typeof(TargetInitializationInspection).GetMethods(BindingFlags.Static | BindingFlags.NonPublic)
                    .Single(m => m.Name == "Prepare" && m.GetParameters().Length == 5);
                prepared = (PreparedTargetInitialization)method.Invoke(null, new object[] { root, false, false, files, new NoGame() });
                ticket = (bool)Call(prepared, "PrepareTransferToThread", uiThread);
            }
            catch (Exception error) { failure = error; }
        });
        worker.Start(); PumpUntil(() => !worker.IsAlive);
        if (failure != null) throw failure;
        Require(ticket && prepared != null && prepared.TryTransferToCurrentThread(), "real initialization ownership transfers to hidden UI");
        return prepared.Application;
    }

    private static void RunProfileEvents(string root, string profileDirectory)
    {
        Directory.CreateDirectory(profileDirectory);
        var files = new TrackedFiles();
        ZeusApplicationService app = PrepareOwnedApplication(root, files);
        ModelCapabilityCatalog catalog = app.LoadModelCapabilities();
        ModelEditBatchService model = app.CreateModelBatchEditor(catalog, app.LoadModelFieldSchema());
        ModelValidationCapability capability = catalog.Capabilities.First(c => c.IsValueAllowed(c.BaselineValue + 1) && c.IsValueAllowed(c.BaselineValue + 2));
        model.SetValue(capability.Id, capability.BaselineValue + 2);
        var form = (Form)Activator.CreateInstance(product.GetType("ZeusTweaker.PlayerProfileManagementForm", true), Private | BindingFlags.Public,
            null, new object[] { app, false, false }, null);
        try
        {
            IntPtr handle = form.Handle;
            var name = (TextBox)Find(form, "ProfileName");
            var summary = (TextBox)Find(form, "ProfileSummary");
            Button save = (Button)Find(form, "saveProfile"), import = (Button)Find(form, "importProfile"), apply = (Button)Find(form, "applyProfile");
            int wrongUiUpdates = 0, dialogThreads = 0, dialogCalls = 0;
            summary.TextChanged += delegate { if (Thread.CurrentThread.ManagedThreadId != uiThread) wrongUiUpdates++; };
            string saved = Path.Combine(profileDirectory, "saved.json");
            string nextSave = saved, nextImport = null;
            Set(form, "SelectSavePathForTesting", (Func<string, string>)(n => { dialogCalls++; if (Thread.CurrentThread.ManagedThreadId == uiThread) dialogThreads++; return nextSave; }));
            Set(form, "SelectImportPathForTesting", (Func<string>)(() => { dialogCalls++; if (Thread.CurrentThread.ManagedThreadId == uiThread) dialogThreads++; return nextImport; }));

            string initialGame = GameHash(root);
            name.Text = "固定保存名称";
            files.Reset(); files.BlockNext(); Click(save);
            PumpUntil(() => files.Entered.WaitOne(0));
            Require(IsBusy(form) && !save.Enabled && files.Reads > 0 && files.UiReads == 0, "save Click begins worker capture and keeps write operation exclusive");
            Require(UiOwnerRejected(app), "UI file owner is revoked while save worker owns lease");
            name.Text = "稍后界面名称";
            files.Release.Set(); PumpBusy(form);
            ZeusUserProfile captured = ZeusUserProfileStore.Load(saved, root);
            Require(captured.Name == "固定保存名称" && captured.ModelValues.Count == 0, "save uses immutable name and applied state, excluding pending shared draft");
            Require(files.UiReads == 0 && files.Writes == 0 && GameHash(root) == initialGame && summary.Text.Contains("已保存"), "save finishes on UI without writing game files");
            Require(model.ReadCurrent().Single(v => v.CapabilityId == capability.Id).ProposedValue == capability.BaselineValue + 2, "saving leaves unapplied shared Model draft intact");

            GameVersionIdentity basis = app.LoadVersionIdentityCatalog().Find(ExecutablePatchCatalog.EngGogBaselineSha256);
            string profilePath = Path.Combine(profileDirectory, "intent.json");
            WriteIntent(profilePath, root, basis, capability, capability.BaselineValue + 1);
            nextImport = profilePath;
            files.Reset(); files.BlockNext(); Click(import);
            PumpUntil(() => files.Entered.WaitOne(0));
            Require(IsBusy(form) && !save.Enabled && !import.Enabled && !apply.Enabled && !name.Enabled && summary.Enabled,
                "read-only import disables actions but keeps existing summary selectable");
            Require(UiOwnerRejected(app), "import uses the same exclusive service lease despite browsable summary");
            files.Release.Set(); PumpBusy(form);
            Require(files.Reads > 0 && files.UiReads == 0 && files.Writes == 0 && GameHash(root) == initialGame,
                "import Click prepares real fixed intent entirely in background with zero game writes");
            Require(apply.Enabled && summary.Text.Contains("导入只准备"), "import UI publishes prepared intent and enables apply");
            Require(model.ReadCurrent().Single(v => v.CapabilityId == capability.Id).ProposedValue == capability.BaselineValue + 2,
                "isolated import keeps shared unapplied draft");

            string modelPath = Path.Combine(root, capability.ModelRelativePath);
            byte[] original = File.ReadAllBytes(modelPath);
            byte[] external = (byte[])original.Clone(); external[0] ^= 1;
            File.WriteAllBytes(modelPath, external);
            files.Reset(); Click(apply); PumpBusy(form);
            Require(files.UiReads == 0 && files.Writes == 0 && Hash(File.ReadAllBytes(modelPath)) == Hash(external) && summary.Text.Contains("预览已过期"),
                "apply Click freshly rejects changed input and preserves unknown external bytes");
            Require(!apply.Enabled && Field(form, "prepared") == null, "rejected apply discards stale preparation");
            File.WriteAllBytes(modelPath, original);

            files.Reset(); Click(import); PumpBusy(form);
            Require(apply.Enabled, "reimport creates a fresh applicable plan after outside change");
            files.Reset(); Click(apply); PumpBusy(form);
            Require(files.Reads > 0 && files.UiReads == 0 && files.Writes > 0 && files.UiWrites == 0,
                "apply and editor reconciliation complete through background file ownership");
            Require(model.ReadCurrent().Single(v => v.CapabilityId == capability.Id).CurrentValue == capability.BaselineValue + 1 && !apply.Enabled,
                "actual profile commit changes only its requested Model value and clears apply state");

            WriteIntent(profilePath, root, basis, capability, capability.BaselineValue + 2);
            Click(import); PumpBusy(form);
            string beforeFailure = Hash(File.ReadAllBytes(modelPath));
            files.Reset(); files.FailNextCommit = true; Click(apply); PumpBusy(form);
            Require(files.FailedCommits == 1 && Hash(File.ReadAllBytes(modelPath)) == beforeFailure && !apply.Enabled && summary.Text.Contains("失败"),
                "write failure is reported and retains exact previous Model bytes");
            Require(files.UiReads == 0 && files.UiWrites == 0, "failure and rollback perform no file I/O on UI thread");

            Click(import); PumpBusy(form);
            files.Reset(); files.FailReconcileRead = true; Click(apply); PumpBusy(form);
            Require(files.ReconcileFailures == 1 && summary.Text.Contains("文件已提交，但编辑器状态重载失败"),
                "successful commit with failed editor reload reports both outcomes explicitly");
            Require(model.ReadCurrent().Single(v => v.CapabilityId == capability.Id).CurrentValue == capability.BaselineValue + 2,
                "reload warning does not misreport or undo successful committed bytes");
            Require(files.UiWrites == 0, "post-commit reconciliation failure runs off UI thread");

            nextSave = Path.Combine(profileDirectory, "failed-save.json");
            files.Reset(); files.FailNextRead = true; Click(save); PumpBusy(form);
            Require(!File.Exists(nextSave) && summary.Text.Contains("保存方案失败"), "save read failure creates no partial profile and reports failure");
            nextImport = Path.Combine(profileDirectory, "bad.json"); File.WriteAllText(nextImport, "{not-json");
            string beforeBadImport = GameHash(root);
            files.Reset(); Click(import); PumpBusy(form);
            Require(GameHash(root) == beforeBadImport && Field(form, "prepared") == null && !apply.Enabled && summary.Text.Contains("导入或准备失败"),
                "invalid profile import changes no target and disables stale apply");

            nextImport = profilePath;
            WriteIntent(profilePath, root, basis, capability, capability.BaselineValue + 1);
            Click(import); PumpBusy(form);
            Func<Action> refresh = (Func<Action>)Call(form, "PreparePageRefresh");
            Action publish = null; Exception refreshError = null;
            var refreshWorker = new Thread(delegate() { try { publish = refresh(); } catch (Exception e) { refreshError = e; } });
            refreshWorker.Start(); PumpUntil(() => !refreshWorker.IsAlive);
            if (refreshError != null) throw refreshError;
            Call(form, "DiscardPreparedProfile"); string unchangedSummary = summary.Text;
            publish();
            Require(summary.Text == unchangedSummary && Field(form, "prepared") == null, "combined page refresh ignores completion for replaced preparation");
            Func<Action> noPreparation = (Func<Action>)Call(form, "PreparePageRefresh"); noPreparation()();
            Require(summary.Text == unchangedSummary, "page without imported preparation returns a no-op refresh");
            Require(wrongUiUpdates == 0 && dialogCalls > 0 && dialogThreads == dialogCalls && !form.Visible, "dialog choices and completion UI updates stay on UI thread without visible windows");
        }
        finally { files.Release.Set(); form.Dispose(); }
    }

    private static bool UiOwnerRejected(ZeusApplicationService app)
    {
        try { app.InspectVersionIdentity(); return false; }
        catch (InvalidOperationException) { return true; }
    }

    private static void WriteIntent(string path, string root, GameVersionIdentity basis, ModelValidationCapability capability, int value)
    {
        ZeusUserProfileStore.Save(path, new ZeusUserProfile("真实输入方案", basis.Edition, basis.Sha256,
            new[] { new ProfileModelValueIntent(capability.Id, capability.StableAddress, capability.Difficulty, value) },
            new ProfileExecutableIntent[0], null), root);
    }

    private sealed class NoGame : IGameProcessInspector { public bool IsRunning(string path) { return false; } }
    private sealed class TrackedFiles : IModelFileOperations
    {
        private readonly object sync = new object();
        private readonly PhysicalModelFileOperations physical = new PhysicalModelFileOperations();
        private bool block;
        internal int Reads, UiReads, Writes, UiWrites, FailedCommits, ReconcileFailures;
        internal bool FailNextRead, FailNextCommit, FailReconcileRead;
        internal readonly ManualResetEvent Entered = new ManualResetEvent(false), Release = new ManualResetEvent(true);
        internal void Reset() { lock (sync) { Reads = UiReads = Writes = UiWrites = FailedCommits = ReconcileFailures = 0; } }
        internal void BlockNext() { lock (sync) { block = true; Entered.Reset(); Release.Reset(); } }
        public bool FileExists(string path) { return File.Exists(path); }
        public byte[] ReadAllBytes(string path)
        {
            bool wait, fail;
            lock (sync)
            {
                Reads++; if (Thread.CurrentThread.ManagedThreadId == uiThread) UiReads++;
                wait = block; block = false; fail = FailNextRead; FailNextRead = false;
                if (FailReconcileRead && new StackTrace().GetFrames().Any(f => f.GetMethod().Name == "ReconcileRestoredFiles"))
                { FailReconcileRead = false; ReconcileFailures++; fail = true; }
            }
            if (wait) { Entered.Set(); if (!Release.WaitOne(15000)) throw new TimeoutException("blocked probe read timed out"); }
            if (fail) throw new IOException("fixed probe read failure");
            return File.ReadAllBytes(path);
        }
        private void WriteObserved() { lock (sync) { Writes++; if (Thread.CurrentThread.ManagedThreadId == uiThread) UiWrites++; } }
        public void WriteAllBytes(string p, byte[] b) { WriteObserved(); physical.WriteAllBytes(p, b); }
        public void WriteAllText(string p, string s) { WriteObserved(); physical.WriteAllText(p, s); }
        public void CreateDirectory(string p) { WriteObserved(); physical.CreateDirectory(p); }
        public void DeleteFile(string p) { WriteObserved(); physical.DeleteFile(p); }
        public bool ReplaceContentsIfUnchanged(string p, string h, string t, byte[] b)
        {
            WriteObserved();
            if (FailNextCommit) { FailNextCommit = false; FailedCommits++; throw new IOException("fixed probe commit failure"); }
            return physical.ReplaceContentsIfUnchanged(p, h, t, b);
        }
    }

    private static string GameHash(string root)
    {
        string[] records = Directory.GetFiles(root, "*", SearchOption.AllDirectories).OrderBy(p => p, StringComparer.Ordinal)
            .Select(p => p.Substring(root.Length).Replace('\\', '/') + ":" + Hash(File.ReadAllBytes(p))).ToArray();
        return Hash(Encoding.UTF8.GetBytes(String.Join("\n", records)));
    }
    private static object Field(object o, string n) { return o.GetType().GetField(n, Private).GetValue(o); }
    private static void Set(object o, string n, object v) { o.GetType().GetField(n, Private).SetValue(o, v); }
    private static object Call(object o, string n, params object[] args) { return o.GetType().GetMethod(n, Private).Invoke(o, args); }
    private static Control Find(Control root, string n) { if (root.Name == n) return root; foreach (Control child in root.Controls) { Control result = Find(child, n); if (result != null) return result; } return null; }
    private static void Click(Button button) { typeof(Button).GetMethod("OnClick", Private).Invoke(button, new object[] { EventArgs.Empty }); }
    private static bool IsBusy(Form form) { return (bool)product.GetType("ZeusTweaker.UiOperationRunner").GetMethod("IsBusy", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, new object[] { form }); }
    private static void PumpBusy(Form form) { PumpUntil(() => !IsBusy(form)); }
    private static void PumpUntil(Func<bool> ready) { var watch = Stopwatch.StartNew(); while (!ready()) { Application.DoEvents(); Thread.Sleep(5); if (watch.Elapsed.TotalSeconds > 120) throw new TimeoutException("profile probe timed out"); } Application.DoEvents(); }
    private static Exception Unwrap(Exception error) { while (error is TargetInvocationException && error.InnerException != null) error = error.InnerException; return error; }
    private static void Require(bool ok, string name) { checks.Add(new { name = name, passed = ok }); if (!ok) { failed++; throw new InvalidDataException(name); } }
    private static string Hash(byte[] bytes) { using (var hash = SHA256.Create()) return BitConverter.ToString(hash.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant(); }
}
