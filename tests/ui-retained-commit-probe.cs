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
internal static class UiRetainedCommitProbe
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
                string second = CreateFixture(args[0], Path.Combine(args[1], "second"));
                Run(first, second);
                Phase("complete", 10000);
            }
            catch (Exception failure) { error = Unwrap(failure).ToString(); }
            Report(error, false);
            Console.WriteLine(error == null ? "PASS " + Checks.Count + " retained-commit checks" : error);
            return error == null ? 0 : 1;
        }
    }

    static void Run(string root, string secondRoot)
    {
        Phase("initialize-real-main", 60000);
        using (MainFixture context = CreateMain(root))
        {
            Form main = context.Main;
            main.ClientSize = new Size(1250, 900);
            object application = Field(main, "activeApplication");
            object pending = Field(main, "boundPending");
            object operationFiles = Property(application, "OperationFiles");
            Phase("activate-gameplay-and-custom", 60000);
            Control gameplay = Activate(main, "Exe");
            Control custom = Activate(main, "Model");
            object model = Field(custom, "service");
            Check(Object.ReferenceEquals(Property(application, "OperationFiles"), operationFiles), "real pages keep production owner wrapper");
            Check(Object.ReferenceEquals(Field(gameplay, "application"), application), "actual gameplay page uses the current application service");

            // Use real custom controls and a writable unit cell, not a synthetic page/state object.
            custom.Dock = DockStyle.None; custom.Size = new Size(1000, 650);
            Call(custom, "FocusFeature", "custom:ALL FIGURES");
            LayoutTree(custom);
            var search = (TextBox)Field(custom, "search");
            search.Text = "Speed"; Call(custom, "ApplyPendingSearch", null, EventArgs.Empty);
            var grid = (DataGridView)Field(custom, "fields");
            IntPtr handle = grid.Handle;
            DataGridViewCell cell = grid.Rows.Cast<DataGridViewRow>().Where(row => row.Visible)
                .SelectMany(row => row.Cells.Cast<DataGridViewCell>())
                .First(item => item.Tag != null && !item.ReadOnly && Targets(item).Any(c => c.IsValueAllowed(c.BaselineValue + 1) && c.IsValueAllowed(c.BaselineValue + 2)));
            ModelValidationCapability capability = Targets(cell).First(c => c.IsValueAllowed(c.BaselineValue + 1) && c.IsValueAllowed(c.BaselineValue + 2));
            grid.CurrentCell = cell; grid.ClearSelection(); cell.Selected = true;
            cell.OwningColumn.Width = Math.Max(cell.OwningColumn.MinimumWidth, 149);
            LayoutTree(custom); Application.DoEvents();
            string modelView = ModelView(custom);
            string modelPath = Path.Combine(root, capability.ModelRelativePath);
            string modelBefore = Hash(File.ReadAllBytes(modelPath));
            string exeBefore = Hash(File.ReadAllBytes(Path.Combine(root, "Zeus.exe")));
            object initialRows = Field(custom, "currentSnapshots");
            ((ModelEditBatchService)model).SetValue(capability.Id, capability.BaselineValue + 1);
            Check((bool)Property(pending, "HasChanges"), "actual custom service stages shared pending Model change");
            Phase("execute-real-model-transaction", 60000);
            Measure(main, "model-commit-and-retained-refresh", delegate { Call(main, "ExecutePendingChanges"); });
            Check(Hash(File.ReadAllBytes(modelPath)) != modelBefore && Hash(File.ReadAllBytes(Path.Combine(root, "Zeus.exe"))) == exeBefore,
                "Model commit changes real sparse Model bytes and preserves EXE");
            AssertRetained(main, application, pending, operationFiles, gameplay, custom, model, "Model commit");
            Check(!(bool)Property(pending, "HasChanges"), "successful Model commit clears all drafts");
            Check(((TabControl)Field(main, "mainPages")).SelectedTab.Name == "ModelPage" && ModelView(custom) == modelView,
                "Model page selection, search, matrix selection, column widths and scroll survive actual commit");
            object publishedRows = Field(custom, "currentSnapshots");
            var observed = (ModelBatchValueSnapshot)((IDictionary)publishedRows)[capability.Id];
            Check(!Object.ReferenceEquals(initialRows, publishedRows) && observed.CurrentValue == capability.BaselineValue + 1 && !observed.ProposedValue.HasValue,
                "retained custom page publishes fresh committed values instead of old observation");
            Check(!(bool)Field(main, "targetReadRequired") && !(bool)Field(custom, "rowsRefreshFailed"), "successful post-commit reading clears freshness gates");

            Phase("select-retained-gameplay", 60000);
            Check(Object.ReferenceEquals(Activate(main, "Exe"), gameplay), "switching to the already cached gameplay page keeps the same control");
            // Exercise a real expansion state without introducing a search that hides the target.
            var rows = (IDictionary)Field(gameplay, "rows");
            object expandable = rows.Values.Cast<object>().First(row => ((IList)Field(row, "ChildRows")).Count > 0);
            var expand = (Button)Field(expandable, "Expand"); Click(expand);
            string gameplayView = GameplayView(gameplay);
            object oldGameplaySnapshot = Field(gameplay, "snapshot");
            StageExe(pending, "sanctuary-count", true);
            Check((bool)Property(pending, "HasChanges"), "actual gameplay intent stages shared pending EXE change");
            Phase("execute-real-executable-transaction", 60000);
            Measure(main, "exe-commit-and-retained-refresh", delegate { Call(main, "ExecutePendingChanges"); });
            string appliedExe = Hash(File.ReadAllBytes(Path.Combine(root, "Zeus.exe")));
            Check(appliedExe != exeBefore, "EXE commit changes actual sparse canonical EXE");
            AssertRetained(main, application, pending, operationFiles, gameplay, custom, model, "EXE commit");
            Check(!(bool)Property(pending, "HasChanges") && ((TabControl)Field(main, "mainPages")).SelectedTab.Name == "ExePage", "EXE commit clears drafts and retains selected page");
            Check(GameplayView(gameplay) == gameplayView, "gameplay filter, expansion and scroll state survive actual commit");
            Check(!Object.ReferenceEquals(oldGameplaySnapshot, Field(gameplay, "snapshot")), "retained gameplay page receives a fresh actual snapshot");
            Check((bool)Field(rows["sanctuary-count"], "ActualEnabled") && Overview(main).Any(item => item.StableKey == "sanctuary-count" && item.IsEnabled),
                "current page and full overview both show the committed EXE feature");
            Check(((GameVersionIdentity)Field(main, "currentVersionIdentity")).Sha256.Equals(appliedExe, StringComparison.OrdinalIgnoreCase), "fresh identity matches the bytes actually committed");

            Phase("failed-postcommit-read", 30000);
            int writes = files.Writes; files.FailExeRead = true;
            Measure(main, "postcommit-read-failure", delegate { Call(main, "RefreshAfterSuccessfulCommit", "Probe: previous commit completed"); });
            Check(files.InjectedReadFailures > 0, "failed-read case reaches real production-owned EXE read");
            AssertReadBlocked(main, "read failure");
            StageExe(pending, "sanctuary-count", false);
            Check((bool)Property(pending, "HasChanges") && !((Button)Field(main, "executeChanges")).Enabled,
                "new target cannot re-enable Execute while the actual state is unconfirmed");
            Call(main, "ExecutePendingChanges"); PumpSettled(main);
            Check(files.Writes == writes && Hash(File.ReadAllBytes(Path.Combine(root, "Zeus.exe"))) == appliedExe,
                "calling Execute directly after failed read writes no target or transaction file");
            files.FailExeRead = false; Call(pending, "DiscardAll");
            Phase("recover-confirmed-read", 60000);
            Measure(main, "valid-retry-after-read-failure", delegate { Call(main, "RefreshAfterSuccessfulCommit", "Probe: retry read only"); });
            Check(!(bool)Field(main, "targetReadRequired") && Field(main, "currentVersionIdentity") != null &&
                Overview(main).Any(item => item.StableKey == "sanctuary-count" && item.IsEnabled),
                "valid read retry publishes current overview and releases freshness gate");
            Check(Hash(File.ReadAllBytes(Path.Combine(root, "Zeus.exe"))) == appliedExe && files.Writes == writes,
                "retry only reads the already committed output");

            Phase("browse-during-postcommit-and-filter-read", 60000);
            Check(Object.ReferenceEquals(Activate(main, "Model"), custom), "concurrent browse case starts on the retained custom page");
            var disabledFilter = (CheckBox)Field(main, "disabledOnlyFilter");
            disabledFilter.Checked = true; PumpSettled(main);
            Check((bool)Field(main, "filterStatesObserved"), "disabled-only filter has confirmed initial observations");
            object beforeConcurrentGameplay = Field(gameplay, "snapshot");
            int blockedReads = files.BlockedReads;
            files.HoldNextExecutableRead();
            try
            {
                Measure(main, "postcommit-read-browse-and-filter-chain", delegate
                {
                    Call(main, "RefreshAfterSuccessfulCommit", "Probe: committed files, concurrent cached-page browse");
                    PumpUntil(() => files.ReadBlocked.WaitOne(0), 10000);
                    Check((bool)Runner.GetMethod("IsReadOnlyBusy", Static).Invoke(null, new object[] { main }), "controlled read barrier holds a real read-only operation");
                    ((TabControl)Field(main, "mainPages")).SelectedTab = (TabPage)Find(main, "ExePage");
                    // Hidden windows suppress SelectedIndexChanged's activation; call
                    // that exact continuation explicitly, with the real runner busy.
                    Call(main, "RefreshSelectedPage");
                    Check((string)Field(main, "browseAfterCheck") == "Exe", "cached-page browse queues refresh while the first read is held");
                    files.ResumeBlockedRead();
                });
            }
            finally { files.ResumeBlockedRead(); }
            Check(files.BlockedReads == blockedReads + 1 && disabledFilter.Checked && (bool)Field(main, "filterStatesObserved"),
                "post-commit observation refresh completes the follow-on disabled-only filter read");
            Check(Field(main, "browseAfterCheck") == null && !(bool)Field(main, "browseRefreshQueued") &&
                ((TabControl)Field(main, "mainPages")).SelectedTab.Name == "ExePage" &&
                !Object.ReferenceEquals(beforeConcurrentGameplay, Field(gameplay, "snapshot")),
                "filter read does not swallow the queued selected-page refresh or keep its old snapshot");
            AssertRetained(main, application, pending, operationFiles, gameplay, custom, model, "concurrent browse/filter chain");
            Check(files.Writes == writes && Hash(File.ReadAllBytes(Path.Combine(root, "Zeus.exe"))) == appliedExe,
                "concurrent post-commit and filter reads do not write target files");
            disabledFilter.Checked = false; PumpSettled(main);

            Phase("ordinary-page-read-failure-with-draft", 30000);
            StageExe(pending, "sanctuary-count", false);
            string savedTargets = new JavaScriptSerializer().Serialize(Property(pending, "ExecutableTargets"));
            string savedBinding = (string)Field(main, "lastModelBindingKey");
            int failuresBefore = files.InjectedReadFailures;
            files.FailExeRead = true;
            Measure(main, "ordinary-page-read-failure-with-draft", delegate { Call(main, "BeginCheckedPageActivation", "Exe"); });
            Check(files.InjectedReadFailures > failuresBefore, "ordinary page activation reaches the injected production-owned read failure");
            AssertReadBlocked(main, "ordinary page read failure");
            Check((bool)Property(pending, "HasChanges") && new JavaScriptSerializer().Serialize(Property(pending, "ExecutableTargets")) == savedTargets,
                "ordinary page read failure preserves the exact pending EXE targets");
            Check((string)Field(main, "lastModelBindingKey") == savedBinding, "page read failure retains the previous service binding evidence");
            Call(main, "ExecutePendingChanges"); PumpSettled(main);
            Check(files.Writes == writes && Hash(File.ReadAllBytes(Path.Combine(root, "Zeus.exe"))) == appliedExe,
                "direct Execute after ordinary page failure cannot consume the preserved draft or write files");
            files.FailExeRead = false; Call(pending, "DiscardAll");
            Phase("recover-after-page-read-failure", 60000);
            Measure(main, "valid-retry-after-page-read-failure", delegate { Call(main, "RefreshAfterSuccessfulCommit", "Probe: retry after page read failure"); });
            Check(!(bool)Field(main, "targetReadRequired") && Field(main, "currentVersionIdentity") != null,
                "complete retry after page read failure restores a confirmed target");

            Phase("unknown-executable-identity", 30000);
            byte[] valid = File.ReadAllBytes(Path.Combine(root, "Zeus.exe"));
            byte[] unknown = (byte[])valid.Clone(); unknown[0] ^= 1;
            File.WriteAllBytes(Path.Combine(root, "Zeus.exe"), unknown);
            string unknownHash = Hash(unknown);
            Measure(main, "unknown-identity-refresh", delegate { Call(main, "RefreshAfterSuccessfulCommit", "Probe: external identity change"); });
            AssertReadBlocked(main, "unknown EXE identity");
            Check(Hash(File.ReadAllBytes(Path.Combine(root, "Zeus.exe"))) == unknownHash && files.Writes == writes,
                "unknown external bytes remain untouched by refresh");
            Call(main, "ExecutePendingChanges"); PumpSettled(main);
            Check(Hash(File.ReadAllBytes(Path.Combine(root, "Zeus.exe"))) == unknownHash && files.Writes == writes,
                "unknown identity cannot execute a stale target");
            File.WriteAllBytes(Path.Combine(root, "Zeus.exe"), valid);

            // Directory replacement uses the real binding seam; this is not a same-version refresh.
            Phase("directory-rebinding", 30000);
            ((TextBox)Field(main, "targetPath")).Text = secondRoot;
            object replacement = Call(main, "GetCurrentApplication");
            Check(!Object.ReferenceEquals(application, replacement) &&
                ((ZeusApplicationService)replacement).TargetDirectory == Path.GetFullPath(secondRoot), "different target directory creates a new application binding");
            Check(((IDictionary)Field(main, "pageContents")).Count == 0 && gameplay.IsDisposed && custom.IsDisposed,
                "directory replacement leaves no old cached pages or live prior page controls");
            Check(!Object.ReferenceEquals(pending, Field(main, "boundPending")) && !(bool)Property(Field(main, "boundPending"), "HasChanges"),
                "new directory receives its own empty pending session");
            Check(!main.Visible, "actual MainForm remains hidden throughout the probe");
        }
    }

    static void AssertRetained(Form main, object application, object pending, object operationFiles,
        Control gameplay, Control custom, object model, string operation)
    {
        var pages = (IDictionary)Field(main, "pageContents");
        Check(Object.ReferenceEquals(application, Field(main, "activeApplication")) && Object.ReferenceEquals(pending, Field(main, "boundPending")) &&
            Object.ReferenceEquals(operationFiles, Property(application, "OperationFiles")), operation + " retains application, pending session and file owner");
        Check(Object.ReferenceEquals(pages["Exe"], gameplay) && Object.ReferenceEquals(pages["Model"], custom) && !gameplay.IsDisposed && !custom.IsDisposed &&
            Object.ReferenceEquals(Field(custom, "service"), model), operation + " retains both actual cached pages and bound Model service");
    }
    static void AssertReadBlocked(Form main, string label)
    {
        object identity = Field(main, "currentVersionIdentity");
        Check(identity == null || ((GameVersionIdentity)identity).Family == GameVersionFamily.Unknown, label + " does not retain a confirmed old identity");
        Check((bool)Field(main, "targetReadRequired") && !(bool)Field(main, "modelPageAvailable") && !(bool)Field(main, "exePageAvailable") &&
            !((Button)Field(main, "executeChanges")).Enabled, label + " blocks editing availability and Execute");
        Check(!Overview(main).Any() && Find((Control)Field(main, "overviewStatus"), "OverviewStatusPlaceholder") != null,
            label + " removes stale enabled overview statuses");
    }
    static IEnumerable<PlayerFeatureStatus> Overview(Form main)
    { return ((IEnumerable)Field(Field(main, "overviewStatus"), "statuses")).Cast<PlayerFeatureStatus>(); }
    static IEnumerable<ModelValidationCapability> Targets(DataGridViewCell cell)
    { return ((IEnumerable)Field(cell.Tag, "TargetCapabilities")).Cast<ModelValidationCapability>(); }
    static string ModelView(Control custom)
    {
        object view = Call(custom, "CaptureViewState"), matrix = Field(view, "Matrix");
        var keys = new Dictionary<string, object>();
        foreach (string name in new[] { "Mode", "Difficulty", "File", "Purpose", "Section", "Query", "MatrixKey" }) keys[name] = Field(view, name);
        foreach (string name in new[] { "Current", "FirstRow", "HorizontalOffset" }) keys[name] = Field(matrix, name);
        keys["Widths"] = ((IDictionary)Field(matrix, "Widths")).Keys.Cast<object>().OrderBy(k => k.ToString())
            .Select(k => k + ":" + ((IDictionary)Field(matrix, "Widths"))[k]).ToArray();
        keys["Selected"] = ((IEnumerable)Field(matrix, "Selected")).Cast<string>().OrderBy(s => s).ToArray();
        return new JavaScriptSerializer().Serialize(keys);
    }
    static string GameplayView(Control gameplay)
    {
        object view = Call(gameplay, "CaptureViewState");
        return new JavaScriptSerializer().Serialize(new { query = Field(view, "Query"), pending = Field(view, "PendingOnly"), disabled = Field(view, "DisabledOnly"),
            expanded = ((string[])Field(view, "Expanded")).OrderBy(s => s).ToArray(), collapsed = ((string[])Field(view, "CollapsedMatches")).OrderBy(s => s).ToArray(), scroll = Field(view, "ScrollPosition") });
    }
    static void StageExe(object pending, string id, bool enabled)
    {
        Type presentation = Product.GetType("ZeusTweaker.ExecutableFeatureUiPresentation", true);
        object definition = presentation.GetMethod("Find", Static).Invoke(null, new object[] { id });
        object intent = presentation.GetMethod("BuildIntent", Static).Invoke(null, new object[] { definition, enabled, null });
        Call(pending, "StageExecutable", intent);
    }
    static Control Activate(Form main, string id)
    {
        ((TabControl)Field(main, "mainPages")).SelectedTab = (TabPage)Find(main, id + "Page");
        Call(main, "BeginCheckedPageActivation", id); PumpSettled(main);
        Control page = (Control)((IDictionary)Field(main, "pageContents"))[id];
        if (page == null) throw new InvalidOperationException("Page activation failed: " + id + " / " + ((Control)Field(main, "interactionStatus")).Text);
        return page;
    }
    static void Measure(Form main, string name, Action action)
    {
        int reads = files.Reads, uiReads = files.UiReads, writes = files.Writes;
        var pages = (IDictionary)Field(main, "pageContents");
        Control custom = pages["Model"] as Control;
        DataGridView grid = custom == null ? null : (DataGridView)Field(custom, "fields");
        object observationsBefore = custom == null ? null : Field(custom, "currentSnapshots");
        DataGridViewRow[] rowsBefore = grid == null ? new DataGridViewRow[0] : grid.Rows.Cast<DataGridViewRow>().ToArray();
        using (var controls = new ControlLifetime(main))
        {
            var watch = Stopwatch.StartNew(); action(); PumpOperationIdle(main);
            double operationMilliseconds = watch.Elapsed.TotalMilliseconds;
            PumpSettled(main); watch.Stop();
            DataGridViewRow[] rowsAfter = grid == null || grid.IsDisposed ? new DataGridViewRow[0] : grid.Rows.Cast<DataGridViewRow>().ToArray();
            object observationsAfter = custom == null || custom.IsDisposed ? null : Field(custom, "currentSnapshots");
            Measurements.Add(new { name = name, operation_idle_ms = operationMilliseconds,
                including_deferred_ui_settle_ms = watch.Elapsed.TotalMilliseconds, settle_window_ms = 200,
                reads = files.Reads - reads, ui_reads = files.UiReads - uiReads, writes = files.Writes - writes,
                controls_before = controls.InitialCount, new_control_objects_attached = controls.AddedCount,
                controls_disposed = controls.DisposedCount, controls_after = CountControls(main),
                model_grid_rows_before = rowsBefore.Length, model_grid_rows_after = rowsAfter.Length,
                model_grid_rows_retained = rowsBefore.Count(before => rowsAfter.Any(after => Object.ReferenceEquals(before, after))),
                model_snapshot_dictionary_before = ObjectId(observationsBefore), model_snapshot_dictionary_after = ObjectId(observationsAfter),
                model_snapshot_dictionary_retained = Object.ReferenceEquals(observationsBefore, observationsAfter) });
        }
        Check(files.UiReads == uiReads, name + " performs file reads off the UI thread");
    }
    // Count newly attached control objects, not native handles or repaint events.
    // Detached/re-attached controls are counted once; unchanged pages are separately
    // asserted by object reference. DataGridViewRow lifetimes are reported above.
    sealed class ControlLifetime : IDisposable
    {
        readonly HashSet<Control> observed = new HashSet<Control>();
        internal readonly int InitialCount;
        internal int AddedCount, DisposedCount;
        internal ControlLifetime(Control root) { Attach(root, false); InitialCount = observed.Count; }
        void Attach(Control control, bool added)
        {
            if (!observed.Add(control)) return;
            if (added) AddedCount++;
            control.ControlAdded += Added; control.Disposed += Disposed;
            foreach (Control child in control.Controls) Attach(child, added);
        }
        void Added(object sender, ControlEventArgs args) { Attach(args.Control, true); }
        void Disposed(object sender, EventArgs args) { DisposedCount++; }
        public void Dispose()
        {
            foreach (Control control in observed)
            { control.ControlAdded -= Added; control.Disposed -= Disposed; }
        }
    }
    static int CountControls(Control control)
    { return control.IsDisposed ? 0 : 1 + control.Controls.Cast<Control>().Sum(child => CountControls(child)); }
    static int? ObjectId(object value) { return value == null ? (int?)null : RuntimeHelpers.GetHashCode(value); }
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
        internal int Reads, UiReads, Writes, InjectedReadFailures, BlockedReads;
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
        { Write(path); Boundary(staged); return inner.ReplaceContentsIfUnchanged(path, fingerprint, staged, recovery); }
    }
    static void Phase(string name, int limit)
    {
        phase = name; phaseLimit = limit; Interlocked.Exchange(ref heartbeat, DateTime.UtcNow.Ticks);
        File.AppendAllText(reportPath + ".progress.log", DateTime.UtcNow.ToString("o") + " " + name + Environment.NewLine, new UTF8Encoding(false));
    }
    static void Report(string error, bool timeout)
    {
        File.WriteAllText(reportPath, new JavaScriptSerializer { MaxJsonLength = Int32.MaxValue }.Serialize(new {
            role = "ui-retained-commit", passed = error == null, candidate_sha256 = candidateHash, checks_count = Checks.Count, checks = Checks,
            measurements = Measurements, phase = phase, timeout = timeout, error = error,
            file_operations = files == null ? null : new { reads = files.Reads, ui_reads = files.UiReads, writes = files.Writes, injected_read_failures = files.InjectedReadFailures, controlled_blocked_reads = files.BlockedReads },
            scope = "Real hidden MainForm and production transferred file owner; real Model and EXE transactions inside new hash-bound sparse fixtures only. Same-binding page/view retention, fresh overview/current-page observations, read/identity failure gates and directory rebinding. No game deployment, game launch or visible desktop acceptance." }), new UTF8Encoding(false));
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
    static void Check(bool value, string name) { Checks.Add(new { name = name, passed = value }); if (!value) throw new InvalidDataException(name); }
    static Exception Unwrap(Exception error) { while (error is TargetInvocationException && error.InnerException != null) error = error.InnerException; return error; }
    static string Hash(byte[] bytes) { using (var sha = SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant(); }
}
