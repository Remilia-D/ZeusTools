using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using ZeusTweaker;

// model-reference NEW-isolated-root report.json expected-candidate-SHA256
// Real hidden MainForm, transferred production file-owner wrapper and real sparse-file transactions.
// Never opens or deploys a game. The process watchdog writes a phase-specific failure report.
internal static class UiFluidityFlowProbe
{
    const BindingFlags Instance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    const BindingFlags Static = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
    static readonly Assembly Product = typeof(ZeusApplicationService).Assembly;
    static readonly Type Runner = Product.GetType("ZeusTweaker.UiOperationRunner", true);
    static readonly List<object> Checks = new List<object>();
    static readonly List<object> Measurements = new List<object>();
    static string candidateHash, reportPath, phase = "setup";
    static long heartbeat;
    static int phaseLimit = 60000, uiThread;
    static TrackedFiles files;
    static int failedExpectations;

    [STAThread] static int Main(string[] args)
    {
        if (args.Length != 4) throw new ArgumentException("model-reference NEW-isolated-root report.json candidate-sha256");
        reportPath = Path.GetFullPath(args[2]);
        Directory.CreateDirectory(Path.GetDirectoryName(reportPath));
        candidateHash = Hash(File.ReadAllBytes(Product.Location));
        Phase("setup", 60000);
        using (var watchdog = new System.Threading.Timer(delegate
        {
            if ((DateTime.UtcNow.Ticks - Interlocked.Read(ref heartbeat)) / TimeSpan.TicksPerMillisecond > phaseLimit)
            {
                try { Report("Phase exceeded " + phaseLimit + "ms: " + phase, true); }
                finally { Environment.Exit(124); }
            }
        }, null, 200, 200))
        {
            string error = null;
            try
            {
                Check(candidateHash == args[3], "actual loaded candidate hash matches declared input");
                if (Directory.Exists(args[1]) || File.Exists(args[1])) throw new IOException("Fresh isolated fixture root required");
                uiThread = Thread.CurrentThread.ManagedThreadId;
                Control.CheckForIllegalCrossThreadCalls = true;
                Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
                Application.ThreadException += delegate(object sender, ThreadExceptionEventArgs failure)
                { try { Report(failure.Exception.ToString(), false); } finally { Environment.Exit(125); } };
                Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
                string first = CreateFixture(args[0], Path.Combine(args[1], "first"));
                Run(first);
                Phase("complete", 10000);
            }
            catch (Exception failure) { error = Unwrap(failure).ToString(); }
            Report(error, false);
            Console.WriteLine(error == null && failedExpectations == 0 ? "PASS " + Checks.Count + " UI fluidity flow checks" : (error ?? (failedExpectations + " behavior expectations failed")));
            return error == null && failedExpectations == 0 ? 0 : 1;
        }
    }


    static void Run(string root)
    {
        Phase("initialize-real-main", 60000);
        using (MainFixture context = CreateMain(root))
        {
            Form main = context.Main;
            main.ClientSize = new Size(1250, 900);
            object application = Field(main, "activeApplication"), pending = Field(main, "boundPending");
            object owner = Property(application, "OperationFiles");
            int initialUiReads = files.UiReads;
            Control gameplay = Activate(main, "Exe"), custom = Activate(main, "Model");
            object model = Field(custom, "service");
            var tabs = (TabControl)Field(main, "mainPages");
            int writes = files.Writes;
            object oldModelRows = Field(custom, "currentSnapshots");
            Phase("held-read-newest-navigation", 30000);
            files.HoldNextExecutableRead();
            try
            {
                Call(main, "BeginCheckedPageActivation", "Model");
                PumpUntil(() => files.ReadBlocked.WaitOne(0), 10000);
                Check(IsBusy(main) && IsReadOnly(main), "real page reader is held by production owner wrapper");
                Navigate(main, "Overview", true);
                Expect(tabs.SelectedTab.Name == "OverviewPage", "busy read immediately selects Overview");
                Navigate(main, "Localization", true);
                Expect(tabs.SelectedTab.Name == "LocalizationPage", "busy read immediately selects a not-yet-created page");
                Expect(Find(main, "PageLoadingLocalization") != null, "uncached busy destination presents its lightweight loading content");
                Navigate(main, "Exe", true);
                Expect(tabs.SelectedTab.Name == "ExePage", "last rapid read-time navigation is selected synchronously");
                files.ResumeBlockedRead(); PumpSettled(main);
                Expect(tabs.SelectedTab.Name == "ExePage" && Field(main, "browseAfterCheck") == null,
                    "after stale read completes only the final navigation request remains active");
                Expect(Object.ReferenceEquals(oldModelRows, Field(custom, "currentSnapshots")),
                    "obsolete Model read completion cannot publish into the old selected page");
                Check(files.Writes == writes, "read-time navigation writes no game or transaction files");
            }
            finally { files.ResumeBlockedRead(); }

            Phase("stage-real-model-edit", 60000);
            custom = Activate(main, "Model");
            custom.Dock = DockStyle.None; custom.Size = new Size(1000, 650);
            Call(custom, "FocusFeature", "custom:ALL FIGURES");
            LayoutTree(custom);
            var search = (TextBox)Field(custom, "search");
            search.Text = "Speed"; Call(custom, "ApplyPendingSearch", null, EventArgs.Empty);
            var grid = (DataGridView)Field(custom, "fields"); IntPtr gridHandle = grid.Handle;
            DataGridViewCell cell = grid.Rows.Cast<DataGridViewRow>().Where(row => row.Visible)
                .SelectMany(row => row.Cells.Cast<DataGridViewCell>()).First(item => item.Tag != null && !item.ReadOnly &&
                    Targets(item).Any(c => c.IsValueAllowed(c.BaselineValue + 1)));
            ModelValidationCapability capability = Targets(cell).First(c => c.IsValueAllowed(c.BaselineValue + 1));
            string modelPath = Path.Combine(root, capability.ModelRelativePath), exePath = Path.Combine(root, "Zeus.exe");
            string modelBefore = Hash(File.ReadAllBytes(modelPath)), exeBefore = Hash(File.ReadAllBytes(exePath));
            ((ModelEditBatchService)model).SetValue(capability.Id, capability.BaselineValue + 1);
            Check((bool)Property(pending, "HasChanges"), "real custom service stages the shared Model draft");
            var featureSearch = (Control)Field(main, "featureSearch");
            var status = (Control)Field(main, "interactionStatus");
            bool observingFlow = true, postCommitStarted = false;
            int prematureEnables = 0, enabledTransitions = 0;
            EventHandler enableChanged = delegate
            {
                if (!observingFlow) return;
                enabledTransitions++;
                bool busy = IsBusy(main), stale = (bool)Field(main, "targetReadRequired");
                Measurements.Add(new { kind = "interaction-enabled", enabled = featureSearch.Enabled,
                    busy = busy, post_commit_read_started = postCommitStarted, target_unconfirmed = stale });
                if (featureSearch.Enabled && (!postCommitStarted || busy || stale)) prematureEnables++;
            };
            EventHandler statusChanged = delegate
            {
                if (!postCommitStarted && status.Text == "正在后台核验当前目录…")
                {
                    postCommitStarted = true; files.HoldNextExecutableRead();
                    Measurements.Add(new { kind = "post-commit-read-requested", search_enabled = featureSearch.Enabled });
                }
            };
            featureSearch.EnabledChanged += enableChanged; status.TextChanged += statusChanged;
            files.HoldNextTargetReplacement(modelPath);
            try
            {
                Phase("real-write-and-continuous-read-handoff", 60000);
                Call(main, "ExecutePendingChanges");
                PumpUntil(() => files.ReplacementBlocked.WaitOne(0), 15000);
                Check(IsBusy(main) && !IsReadOnly(main), "real Model replacement is held inside the write operation");
                Navigate(main, "Exe", true);
                Expect(tabs.SelectedTab.Name == "ExePage", "busy write immediately selects gameplay");
                Navigate(main, "Overview", true);
                Expect(tabs.SelectedTab.Name == "OverviewPage", "busy write immediately selects Overview");
                Navigate(main, "Model", true);
                Expect(tabs.SelectedTab.Name == "ModelPage", "latest write-time request returns to custom editor immediately");
                Expect(!featureSearch.Enabled, "editing/search stays frozen while the actual transaction owns files");
                files.ResumeBlockedReplacement();
                PumpUntil(() => postCommitStarted && files.ReadBlocked.WaitOne(0), 15000);
                Check(IsBusy(main) && IsReadOnly(main), "successful real transaction directly starts a held post-commit read");
                Check(Hash(File.ReadAllBytes(modelPath)) != modelBefore && Hash(File.ReadAllBytes(exePath)) == exeBefore,
                    "Model target bytes were committed while the actual EXE remains unchanged");
                Expect(!featureSearch.Enabled && prematureEnables == 0, "write-to-read handoff has no enabled=true interaction interval");
                Navigate(main, "Exe", true); Navigate(main, "Overview", true); Navigate(main, "Model", true);
                Expect(tabs.SelectedTab.Name == "ModelPage", "latest navigation also wins during post-commit reading");
                files.ResumeBlockedRead(); PumpSettled(main);
                Expect(prematureEnables == 0 && featureSearch.Enabled,
                    "interaction resumes only after the confirmed observation and final navigation have published");
                Expect(tabs.SelectedTab.Name == "ModelPage" && Field(main, "browseAfterCheck") == null,
                    "post-commit completion cannot replace the final selected page with an older request");
                var snapshots = (IDictionary)Field(custom, "currentSnapshots");
                var observed = (ModelBatchValueSnapshot)snapshots[capability.Id];
                Check(observed.CurrentValue == capability.BaselineValue + 1 && !observed.ProposedValue.HasValue,
                    "current custom page publishes actual committed Model values with no stale draft");
                Check(!(bool)Property(pending, "HasChanges") && !(bool)Field(main, "targetReadRequired"),
                    "successful Model write/read chain clears drafts and freshness gate");
                Check(enabledTransitions > 0, "real EnabledChanged transitions were observed rather than inferred");
            }
            finally
            {
                observingFlow = false;
                featureSearch.EnabledChanged -= enableChanged; status.TextChanged -= statusChanged;
                files.ResumeBlockedReplacement(); files.ResumeBlockedRead();
            }

            Phase("seed-real-nonempty-overview", 60000);
            gameplay = Activate(main, "Exe");
            StageExe(pending, "sanctuary-count", true);
            Call(main, "ExecutePendingChanges"); PumpSettled(main);
            string appliedExe = Hash(File.ReadAllBytes(exePath));
            Check(appliedExe != exeBefore && !(bool)Property(pending, "HasChanges"), "real EXE transaction applies requested feature and clears its draft");
            Navigate(main, "Overview", false);
            Check(Overview(main).Any(item => item.StableKey == "sanctuary-count" && item.IsEnabled),
                "real committed sanctuary feature supplies a nonempty Overview fixture");
            Control retainedOverviewCell = Find((Control)Field(main, "overviewStatus"), "StatusFeature:sanctuary-count");
            Check(retainedOverviewCell != null && !retainedOverviewCell.IsDisposed,
                "nonempty Overview fixture owns a real sanctuary status cell before the next commit");

            Phase("real-second-exe-commit-deferred-overview", 60000);
            gameplay = Activate(main, "Exe");
            object previousOverview = Field(Field(main, "overviewStatus"), "statuses");
            Check(Overview(main).Any(item => item.StableKey == "sanctuary-count" && item.IsEnabled),
                "nonempty Overview remains bound while gameplay is selected");
            string beforeSecondExe = appliedExe;
            StageExe(pending, "trade-port-count", true);
            Call(main, "ExecutePendingChanges"); PumpSettled(main);
            appliedExe = Hash(File.ReadAllBytes(exePath));
            Check(appliedExe != beforeSecondExe && !(bool)Property(pending, "HasChanges"),
                "second real EXE transaction applies trade-port feature and clears its draft");
            var rows = (IDictionary)Field(gameplay, "rows");
            Check((bool)Field(rows["sanctuary-count"], "ActualEnabled") && (bool)Field(rows["trade-port-count"], "ActualEnabled"),
                "current gameplay page reads both actually committed EXE features");
            Expect(OptionalBoolean(main, "overviewNeedsPublish") && Object.ReferenceEquals(previousOverview, Field(Field(main, "overviewStatus"), "statuses")),
                "hidden nonempty Overview keeps its previous observation until it is selected");
            Expect(!retainedOverviewCell.IsDisposed && Object.ReferenceEquals(retainedOverviewCell,
                Find((Control)Field(main, "overviewStatus"), "StatusFeature:sanctuary-count")),
                "post-commit diagnostics cannot clear or rebuild the real hidden sanctuary status cell");
            int readsBeforePresent = files.Reads;
            Navigate(main, "Overview", false);
            Expect(Overview(main).Any(item => item.StableKey == "sanctuary-count" && item.IsEnabled) &&
                Overview(main).Any(item => item.StableKey == "trade-port-count" && item.IsEnabled),
                "switching back publishes both committed features in Overview");
            Expect(!retainedOverviewCell.IsDisposed && Object.ReferenceEquals(retainedOverviewCell,
                Find((Control)Field(main, "overviewStatus"), "StatusFeature:sanctuary-count")) &&
                Find((Control)Field(main, "overviewStatus"), "StatusFeature:trade-port-count") != null,
                "deferred bind reuses the existing status cell and adds only the newly enabled feature");
            Expect(files.Reads == readsBeforePresent, "publishing already observed Overview values performs no additional file reads");
            Check(((GameVersionIdentity)Field(main, "currentVersionIdentity")).Sha256.Equals(appliedExe, StringComparison.OrdinalIgnoreCase),
                "published version identity matches actual committed EXE bytes");
            Check(Object.ReferenceEquals(application, Field(main, "activeApplication")) && Object.ReferenceEquals(pending, Field(main, "boundPending")) &&
                Object.ReferenceEquals(owner, Property(application, "OperationFiles")) && !gameplay.IsDisposed && !custom.IsDisposed,
                "navigation and commits preserve actual service, owner, draft session and existing pages");

            Phase("failed-postcommit-read-preserves-draft", 30000);
            StageExe(pending, "sanctuary-count", false);
            string savedTargets = new JavaScriptSerializer().Serialize(Property(pending, "ExecutableTargets"));
            string savedBinding = (string)Field(main, "lastModelBindingKey");
            writes = files.Writes;
            int failuresBefore = files.InjectedReadFailures;
            files.FailExeRead = true;
            try
            {
                Call(main, "RefreshAfterSuccessfulCommit", "Probe: existing committed output, failed reread"); PumpSettled(main);
                Check(files.InjectedReadFailures > failuresBefore, "failed reread reaches actual production-owned EXE read");
                object failedIdentity = Field(main, "currentVersionIdentity");
                Check((bool)Field(main, "targetReadRequired") &&
                    (failedIdentity == null || ((GameVersionIdentity)failedIdentity).Family == GameVersionFamily.Unknown) &&
                    !((Button)Field(main, "executeChanges")).Enabled,
                    "failed reread invalidates confirmed identity and keeps Execute disabled");
                Check(!Overview(main).Any() && Find((Control)Field(main, "overviewStatus"), "OverviewStatusPlaceholder") != null,
                    "failed reread removes previously enabled Overview statuses instead of retaining a false confirmation");
                Check((bool)Property(pending, "HasChanges") &&
                    new JavaScriptSerializer().Serialize(Property(pending, "ExecutableTargets")) == savedTargets &&
                    (string)Field(main, "lastModelBindingKey") == savedBinding,
                    "failed reread preserves exact existing draft targets and service binding evidence");
                Call(main, "ExecutePendingChanges"); PumpSettled(main);
                Check(files.Writes == writes && Hash(File.ReadAllBytes(exePath)) == appliedExe,
                    "direct Execute after failed reread cannot apply the retained draft or touch committed bytes");
            }
            finally { files.FailExeRead = false; }

            Phase("successful-reread-after-failure", 60000);
            Call(main, "RefreshAfterSuccessfulCommit", "Probe: retry reread without rewriting files"); PumpSettled(main);
            Check(!(bool)Field(main, "targetReadRequired") && Field(main, "currentVersionIdentity") != null &&
                Overview(main).Any(item => item.StableKey == "sanctuary-count" && item.IsEnabled) &&
                Overview(main).Any(item => item.StableKey == "trade-port-count" && item.IsEnabled),
                "successful reread restores actual applied observations and releases the freshness gate");
            Check((bool)Property(pending, "HasChanges") &&
                new JavaScriptSerializer().Serialize(Property(pending, "ExecutableTargets")) == savedTargets &&
                Object.ReferenceEquals(pending, Field(main, "boundPending")),
                "successful retry retains the same draft session and exact unexecuted targets");
            Check(files.Writes == writes && Hash(File.ReadAllBytes(exePath)) == appliedExe,
                "retry only reads committed files and does not execute retained targets");
            Call(pending, "DiscardAll");

            Phase("external-unknown-byte-rejection", 30000);
            writes = files.Writes;
            byte[] valid = File.ReadAllBytes(exePath), unknown = (byte[])valid.Clone(); unknown[0] ^= 1;
            File.WriteAllBytes(exePath, unknown); string unknownHash = Hash(unknown);
            Call(main, "RefreshAfterSuccessfulCommit", "Probe: external unknown bytes"); PumpSettled(main);
            object identity = Field(main, "currentVersionIdentity");
            Check((bool)Field(main, "targetReadRequired") && (identity == null || ((GameVersionIdentity)identity).Family == GameVersionFamily.Unknown),
                "external unknown identity invalidates the cached confirmed state");
            StageExe(pending, "sanctuary-count", false); Call(main, "ExecutePendingChanges"); PumpSettled(main);
            Check(files.Writes == writes && Hash(File.ReadAllBytes(exePath)) == unknownHash,
                "direct Execute after unknown external bytes cannot consume cached observations or write target files");
            Check(files.UiReads == initialUiReads, "all observed file reads after initial owner transfer stay off the UI thread");
            Check(!main.Visible, "actual MainForm remains hidden; no visible desktop or game acceptance claimed");
        }
    }

    static bool IsBusy(Form main) { return (bool)Runner.GetMethod("IsBusy", Static).Invoke(null, new object[] { main }); }
    static bool IsReadOnly(Form main) { return (bool)Runner.GetMethod("IsReadOnlyBusy", Static).Invoke(null, new object[] { main }); }
    static bool OptionalBoolean(object value, string name)
    { FieldInfo field = value.GetType().GetField(name, Instance); return field != null && (bool)field.GetValue(value); }
    static bool TryCall(object value, string name)
    {
        MethodInfo method = value.GetType().GetMethods(Instance | BindingFlags.DeclaredOnly).SingleOrDefault(item => item.Name == name && item.GetParameters().Length == 0);
        if (method == null) return false; method.Invoke(value, new object[0]); return true;
    }
    static void Navigate(Form main, string page, bool queueRefresh)
    {
        var watch = Stopwatch.StartNew();
        Call(main, "NavigateToPage", page, page == "Model" ? 1 : 0);
        // Hidden SelectedIndexChanged skips this exact production continuation.
        // Baseline lacks PresentSelectedPage; exercise its old refresh continuation
        // so RED is an observable behavior difference rather than a missing method.
        bool present = TryCall(main, "PresentSelectedPage");
        if (queueRefresh)
        {
            if (IsBusy(main) || !TryCall(main, "QueueNavigationRefresh")) Call(main, "RefreshSelectedPage");
        }
        Measurements.Add(new { kind = "synchronous-navigation", requested = page,
            selected = ((TabControl)Field(main, "mainPages")).SelectedTab.Name,
            present_continuation_available = present, elapsed_ms = watch.Elapsed.TotalMilliseconds });
    }
    static Control Activate(Form main, string id)
    {
        ((TabControl)Field(main, "mainPages")).SelectedTab = (TabPage)Find(main, id + "Page");
        TryCall(main, "PresentSelectedPage"); Call(main, "BeginCheckedPageActivation", id); PumpSettled(main);
        Control page = (Control)((IDictionary)Field(main, "pageContents"))[id];
        if (page == null) throw new InvalidOperationException("Page activation failed: " + id + " / " + ((Control)Field(main, "interactionStatus")).Text);
        return page;
    }
    static IEnumerable<PlayerFeatureStatus> Overview(Form main)
    { return ((IEnumerable)Field(Field(main, "overviewStatus"), "statuses")).Cast<PlayerFeatureStatus>(); }
    static IEnumerable<ModelValidationCapability> Targets(DataGridViewCell cell)
    { return ((IEnumerable)Field(cell.Tag, "TargetCapabilities")).Cast<ModelValidationCapability>(); }
    static void StageExe(object pending, string id, bool enabled)
    {
        Type presentation = Product.GetType("ZeusTweaker.ExecutableFeatureUiPresentation", true);
        object definition = presentation.GetMethod("Find", Static).Invoke(null, new object[] { id });
        object intent = presentation.GetMethod("BuildIntent", Static).Invoke(null, new object[] { definition, enabled, null });
        Call(pending, "StageExecutable", intent);
    }
    static string CreateFixture(string source, string root)
    {
        Directory.CreateDirectory(root);
        var manifest = (object[])new JavaScriptSerializer().DeserializeObject(File.ReadAllText(Path.Combine(source, "source-manifest.json")));
        foreach (Dictionary<string, object> row in manifest)
        {
            string relative = (string)row["path"];
            if (!relative.StartsWith("Model/", StringComparison.Ordinal) || relative.Contains("..")) throw new InvalidDataException("Unsafe sparse fixture path");
            byte[] bytes = File.ReadAllBytes(Path.Combine(source, relative));
            if (bytes.Length != Convert.ToInt32(row["bytes"]) || Hash(bytes) != (string)row["sha256"]) throw new InvalidDataException("Sparse input differs: " + relative);
            string target = Path.Combine(root, relative); Directory.CreateDirectory(Path.GetDirectoryName(target)); File.WriteAllBytes(target, bytes);
        }
        Check(manifest.Length > 0, "sparse Model fixture verifies manifest lengths and SHA: " + Path.GetFileName(root));
        File.WriteAllBytes(Path.Combine(root, "Zeus.exe"), UnifiedPayload.Shared.ReadCanonical(UnifiedPayload.Shared.GetCanonical(false, null, false)));
        File.WriteAllBytes(Path.Combine(root, ".zeus-tools.transaction.lock"), new byte[0]);
        return Path.GetFullPath(root);
    }
    sealed class MainFixture : IDisposable
    {
        internal Form Main;
        public void Dispose() { if (!Main.IsDisposed) { PumpSettled(Main); Main.Dispose(); } }
    }
    static MainFixture CreateMain(string root)
    {
        files = new TrackedFiles(root);
        PreparedTargetInitialization prepared = null; Exception error = null; bool ticket = false;
        var worker = new Thread(delegate()
        {
            try
            {
                MethodInfo prepare = typeof(TargetInitializationInspection).GetMethods(Static).Single(m => m.Name == "Prepare" && m.GetParameters().Length == 5);
                prepared = (PreparedTargetInitialization)prepare.Invoke(null, new object[] { root, false, false, files, new NoGame() });
                ticket = (bool)Call(prepared, "PrepareTransferToThread", uiThread);
            }
            catch (Exception failure) { error = failure; }
        });
        worker.Start(); PumpUntil(() => !worker.IsAlive, 60000);
        if (error != null) throw error;
        Check(ticket && prepared != null && prepared.TryTransferToCurrentThread(), "real preparation transfers the production file owner from worker to UI");
        var main = (Form)Activator.CreateInstance(Product.GetType("ZeusTweaker.MainForm", true), new object[] { null });
        IntPtr handle = main.Handle;
        Call(main, "DisplayTarget", prepared.Inspection); Set(main, "activeApplication", prepared.Application); Set(main, "currentVersionIdentity", prepared.Identity);
        Set(main, "lastModelBindingKey", typeof(ZeusApplicationService).GetMethod("ModelBindingKey", Static).Invoke(null, new object[] { prepared.Identity }));
        Call(main, "BindPendingChanges"); Call(main, "ApplyInspectionStatus", prepared);
        Check(Property(prepared.Application, "OperationFiles").GetType().Name == "TargetInitializationFileOperations" && !main.Visible,
            "hidden actual MainForm uses production ownership wrapper");
        return new MainFixture { Main = main };
    }
    sealed class NoGame : IGameProcessInspector { public bool IsRunning(string path) { return false; } }
    sealed class TrackedFiles : IModelFileOperations
    {
        readonly string root; readonly PhysicalModelFileOperations inner = new PhysicalModelFileOperations();
        internal int Reads, UiReads, Writes, InjectedReadFailures, BlockedReads, BlockedReplacements;
        string heldReplacementPath;
        int holdNextReplacement;
        internal readonly ManualResetEvent ReplacementBlocked = new ManualResetEvent(false);
        readonly ManualResetEvent replacementReleased = new ManualResetEvent(false);
        internal void HoldNextTargetReplacement(string path)
        { heldReplacementPath = Path.GetFullPath(path); ReplacementBlocked.Reset(); replacementReleased.Reset(); Interlocked.Exchange(ref holdNextReplacement, 1); }
        internal void ResumeBlockedReplacement() { replacementReleased.Set(); }
        internal volatile bool FailExeRead;
        int holdNextExecutableRead;
        internal readonly ManualResetEvent ReadBlocked = new ManualResetEvent(false);
        readonly ManualResetEvent readReleased = new ManualResetEvent(false);
        internal void HoldNextExecutableRead()
        { ReadBlocked.Reset(); readReleased.Reset(); Interlocked.Exchange(ref holdNextExecutableRead, 1); }
        internal void ResumeBlockedRead() { readReleased.Set(); }
        internal TrackedFiles(string path) { root = Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar; }
        void Boundary(string path)
        {
            string full = Path.GetFullPath(path);
            if (!full.StartsWith(root, StringComparison.OrdinalIgnoreCase) && full != root.TrimEnd(Path.DirectorySeparatorChar))
                throw new InvalidOperationException("Probe file operation escaped its sparse fixture: " + full);
        }
        void Write(string path) { Boundary(path); Interlocked.Increment(ref Writes); }
        public bool FileExists(string path) { Boundary(path); return inner.FileExists(path); }
        public byte[] ReadAllBytes(string path)
        {
            Boundary(path); Interlocked.Increment(ref Reads); if (Thread.CurrentThread.ManagedThreadId == uiThread) Interlocked.Increment(ref UiReads);
            if (Path.GetFileName(path).Equals("Zeus.exe", StringComparison.OrdinalIgnoreCase) &&
                Interlocked.CompareExchange(ref holdNextExecutableRead, 0, 1) == 1)
            {
                Interlocked.Increment(ref BlockedReads); ReadBlocked.Set();
                if (!readReleased.WaitOne(10000)) throw new TimeoutException("Probe controlled read barrier was not released");
            }
            if (FailExeRead && Path.GetFileName(path).Equals("Zeus.exe", StringComparison.OrdinalIgnoreCase))
            { Interlocked.Increment(ref InjectedReadFailures); throw new IOException("Injected post-commit EXE read failure"); }
            return inner.ReadAllBytes(path);
        }
        public void WriteAllBytes(string path, byte[] bytes) { Write(path); inner.WriteAllBytes(path, bytes); }
        public void WriteAllText(string path, string text) { Write(path); inner.WriteAllText(path, text); }
        public void CreateDirectory(string path) { Write(path); inner.CreateDirectory(path); }
        public void DeleteFile(string path) { Write(path); inner.DeleteFile(path); }
        public bool ReplaceContentsIfUnchanged(string path, string fingerprint, string staged, byte[] recovery)
        {
            Write(path); Boundary(staged);
            if (String.Equals(Path.GetFullPath(path), heldReplacementPath, StringComparison.OrdinalIgnoreCase) &&
                Interlocked.CompareExchange(ref holdNextReplacement, 0, 1) == 1)
            {
                Interlocked.Increment(ref BlockedReplacements); ReplacementBlocked.Set();
                if (!replacementReleased.WaitOne(10000)) throw new TimeoutException("Probe controlled target replacement barrier was not released");
            }
            return inner.ReplaceContentsIfUnchanged(path, fingerprint, staged, recovery);
        }
    }
    static void Phase(string name, int limit)
    {
        phase = name; phaseLimit = limit; Interlocked.Exchange(ref heartbeat, DateTime.UtcNow.Ticks);
        File.AppendAllText(reportPath + ".progress.log", DateTime.UtcNow.ToString("o") + " " + name + Environment.NewLine, new UTF8Encoding(false));
    }
    static void Report(string error, bool timeout)
    {
        File.WriteAllText(reportPath, new JavaScriptSerializer { MaxJsonLength = Int32.MaxValue }.Serialize(new {
            role = "ui-fluidity-flow", passed = error == null && failedExpectations == 0, failed_expectations = failedExpectations, candidate_sha256 = candidateHash, checks_count = Checks.Count, checks = Checks,
            measurements = Measurements, phase = phase, timeout = timeout, error = error,
            file_operations = files == null ? null : new { reads = files.Reads, ui_reads = files.UiReads, writes = files.Writes, injected_read_failures = files.InjectedReadFailures, controlled_blocked_reads = files.BlockedReads, controlled_blocked_replacements = files.BlockedReplacements },
            scope = "Real hidden MainForm and production transferred file owner; real Model and EXE transactions inside new hash-bound sparse fixtures only. Immediate navigation during real read/write barriers, newest selected-page publication, continuous write-to-read freeze, deferred overview agreement and unknown-byte rejection. No game deployment, game launch or visible desktop acceptance." }), new UTF8Encoding(false));
    }
    static bool OperationIdle(Form main)
    { return main.IsDisposed || (!(bool)Runner.GetMethod("IsBusy", Static).Invoke(null, new object[] { main }) && !(bool)Field(main, "initializationPending")); }
    static void PumpOperationIdle(Form main)
    {
        var watch = Stopwatch.StartNew();
        while (true)
        {
            Application.DoEvents();
            if (OperationIdle(main)) { Application.DoEvents(); if (OperationIdle(main)) return; }
            if (watch.ElapsedMilliseconds > 60000) throw new TimeoutException("UI operation timeout: " + phase);
            Thread.Sleep(5);
        }
    }
    static void PumpSettled(Form main)
    {
        PumpOperationIdle(main);
        var quiet = Stopwatch.StartNew();
        while (quiet.ElapsedMilliseconds < 200) { Application.DoEvents(); Thread.Sleep(5); }
        PumpOperationIdle(main);
    }
    static void PumpUntil(Func<bool> ready, int timeout)
    {
        var watch = Stopwatch.StartNew();
        while (!ready()) { Application.DoEvents(); Thread.Sleep(5); if (watch.ElapsedMilliseconds > timeout) throw new TimeoutException("UI phase timeout: " + phase); }
        Application.DoEvents();
    }
    static void LayoutTree(Control c) { c.PerformLayout(); foreach (Control child in c.Controls) LayoutTree(child); }
    static object Field(object value, string name) { return value.GetType().GetField(name, Instance).GetValue(value); }
    static object Property(object value, string name) { return value.GetType().GetProperty(name, Instance).GetValue(value, null); }
    static void Set(object value, string name, object target) { value.GetType().GetField(name, Instance).SetValue(value, target); }
    static object Call(object value, string name, params object[] args)
    { return value.GetType().GetMethods(Instance | BindingFlags.DeclaredOnly).Single(method => method.Name == name && method.GetParameters().Length == args.Length).Invoke(value, args); }
    static void Click(Button button) { typeof(Button).GetMethod("OnClick", Instance).Invoke(button, new object[] { EventArgs.Empty }); }
    static Control Find(Control root, string name)
    { if (root.Name == name) return root; foreach (Control child in root.Controls) { Control found = Find(child, name); if (found != null) return found; } return null; }
    static void Expect(bool value, string name) { Checks.Add(new { name = name, passed = value }); if (!value) failedExpectations++; }
    static void Check(bool value, string name) { Checks.Add(new { name = name, passed = value }); if (!value) throw new InvalidDataException(name); }
    static Exception Unwrap(Exception error) { while (error is TargetInvocationException && error.InnerException != null) error = error.InnerException; return error; }
    static string Hash(byte[] bytes) { using (var sha = SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant(); }
}
