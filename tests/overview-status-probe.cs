using System;
using System.Collections;
using System.Collections.Generic;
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

// args: fixed-model-reference NEW-fixture-root report.json expected-candidate-sha256
// Only sparse fixtures, observed state mapping, hidden controls and memory drawing.
internal static class OverviewStatusProbe
{
    private const BindingFlags Members = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private const BindingFlags Statics = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
    private static readonly Assembly Product = typeof(ZeusApplicationService).Assembly;
    private static readonly List<object> Checks = new List<object>();
    private static readonly List<object> Observations = new List<object>();
    private static int uiThread;
    private static string candidate;
    [STAThread] private static int Main(string[] args)
    {
        Exception failure = null;
        try
        {
            if (args.Length != 4 || Directory.Exists(args[1])) throw new ArgumentException("model-reference NEW-root report.json expected-sha256");
            candidate = Hash(File.ReadAllBytes(Product.Location)); Check(candidate == args[3], "candidate identity matches fixed run input");
            uiThread = Thread.CurrentThread.ManagedThreadId; Control.CheckForIllegalCrossThreadCalls = true;
            Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
            CreateFixture(args[0], args[1]); Run(args[1]);
        }
        catch (Exception ex) { failure = Unwrap(ex); }
        if (args.Length == 4) File.WriteAllText(args[2], new JavaScriptSerializer().Serialize(new
        { passed = failure == null, candidate_sha256 = candidate, checks_count = Checks.Count, checks = Checks,
          observations = Observations, error = failure == null ? null : failure.ToString(),
          scope = "One fixed sparse Model/canonical EXE fixture; pure applied-state mapping and hidden compact grid; no Apply, visible UI or game acceptance" }), new UTF8Encoding(false));
        Console.WriteLine(failure == null ? "PASS overview status " + Checks.Count : failure.ToString());
        return failure == null ? 0 : 1;
    }

    private static void CreateFixture(string source, string root)
    {
        Directory.CreateDirectory(root);
        var rows = (object[])new JavaScriptSerializer().DeserializeObject(File.ReadAllText(Path.Combine(source, "source-manifest.json")));
        foreach (Dictionary<string, object> row in rows)
        {
            string relative = (string)row["path"];
            if (!relative.StartsWith("Model/", StringComparison.Ordinal) || relative.Contains("..")) throw new InvalidDataException(relative);
            byte[] bytes = File.ReadAllBytes(Path.Combine(source, relative));
            if (Hash(bytes) != (string)row["sha256"] || bytes.Length != Convert.ToInt32(row["bytes"])) throw new InvalidDataException("fixture hash");
            string path = Path.Combine(root, relative); Directory.CreateDirectory(Path.GetDirectoryName(path)); File.WriteAllBytes(path, bytes);
        }
        Check(rows.Length > 0, "real sparse numeric inputs match their source manifest");
        File.WriteAllBytes(Path.Combine(root, "Zeus.exe"), UnifiedPayload.Shared.ReadCanonical(UnifiedPayload.Shared.GetCanonical(false, null, false)));
    }

    private static void Run(string root)
    {
        var files = new TrackedFiles(); var app = new ZeusApplicationService(root, files, new NoGame());
        GameVersionIdentity identity = null; ModelCapabilityCatalog catalog = null;
        ModelEditBatchService model = null; ModelQuickToggleService quick = null;
        IList<ModelBatchValueSnapshot> values = null; IList<ModelQuickToggleState> states = null;
        ExecutablePatchInspection executable = null; UnifiedInstallInspection installation = null;
        byte[] observedExecutable = null;
        int installerReads = 0, installerUiReads = 0;
        FieldInfo observer = typeof(UnifiedInstallerService).GetField("ObserveForTesting", Statics);
        observer.SetValue(null, (Action<string, string>)delegate(string operation, string path)
        { if (operation == "read") { installerReads++; if (Thread.CurrentThread.ManagedThreadId == uiThread) installerUiReads++; } });
        try
        {
            Worker(delegate
            {
                identity = app.InspectVersionIdentity(); catalog = app.LoadModelCapabilities();
                var schema = app.LoadModelFieldSchema(); model = app.CreateModelBatchEditor(catalog, schema);
                quick = app.CreateModelQuickToggleService(catalog, schema); values = model.ReadCurrent();
                states = (IList<ModelQuickToggleState>)Call(quick, "ReadCachedStates", false);
                ExecutablePatchService editor = app.CreateExecutableEditor(app.LoadExecutablePatchCatalog());
                object snapshot = Call(editor, "ReadSnapshot");
                executable = (ExecutablePatchInspection)Property(snapshot, "Inspection");
                observedExecutable = (byte[])Call(snapshot, "CopyBytes", editor);
                installation = ReadInstallation(app, observedExecutable);
            });
            Check(files.Reads > 0 && installerReads == 0 && files.UiReads == 0 && installerUiReads == 0 && files.Writes == 0,
                "actual states use worker snapshot and file facade without full installer resource scan or writes");
            files.Reset(); installerReads = installerUiReads = 0;
            IList<PlayerFeatureStatus> baseline = Describe(identity, installation, states, values, catalog, executable);
            object[] registry = ((IEnumerable)Product.GetType("ZeusTweaker.FeatureNavigationCatalog").GetProperty("Entries", Statics).GetValue(null, null)).Cast<object>().ToArray();
            string[] expectedKeys = registry.Select(item => (string)Property(item, "StableKey")).OrderBy(key => key).ToArray();
            Check(baseline.Select(item => item.StableKey).OrderBy(key => key).SequenceEqual(expectedKeys) && baseline.Select(item => item.StableKey).Distinct().Count() == baseline.Count,
                "every public registry feature and child has exactly one status");
            Check(baseline.Count == 142 && baseline.Count(item => item.ParentKey.Length > 0) == 83,
                "coverage includes 8 installation fields 16 presets 114 executable entries and 4 numeric groups");
            Check(Find(baseline, "Chinese").State == PlayerFeatureState.Disabled && Find(baseline, "Resolution").State == PlayerFeatureState.Value &&
                Find(baseline, "DDraw").State == PlayerFeatureState.Disabled && Find(baseline, "EntityCapacity").State == PlayerFeatureState.Disabled &&
                Find(baseline, "CustomAdventure").State == PlayerFeatureState.Disabled,
                "complete observed snapshot retains closed features for consumers");
            Check(!Find(baseline, "Resolution").IsEnabled && !Find(baseline, "Chinese").IsEnabled,
                "original resolution and closed localization do not count as active features");
            Check(baseline.All(item => item.Group == (item.StableKey.StartsWith("custom:") ? "自定义编辑" :
                registry.Any(entry => (string)Property(entry, "StableKey") == item.StableKey && (string)Property(entry, "Kind") == "Localization")
                    ? "汉化与修复" : "修改与扩展")), "all status metadata uses primary-menu groups");
            Check(baseline.All(item => !item.DisplayName.StartsWith("Model") && !item.DisplayName.StartsWith("EXE") &&
                !item.StateText.Contains("待执行") && !item.StateText.Contains("Zeus.exe")), "player status contains no technical prefixes file diagnostics or pending goals");

            var unknown = Describe(GameVersionIdentity.CreateUnknown("fixture", 0), null, null, null, null, null);
            Check(unknown.Count == baseline.Count && unknown.All(item => item.State == PlayerFeatureState.Unknown && !item.IsEnabled), "unobserved unknown-version fields never become closed");
            var unread = Describe(identity, null, null, null, null, null);
            Check(unread.Count == baseline.Count && unread.Where(item => item.StableKey.StartsWith("model:") || item.StableKey.StartsWith("custom:") ||
                registry.Any(entry => (string)Property(entry, "StableKey") == item.StableKey && (string)Property(entry, "Kind") == "Executable"))
                .All(item => item.State == PlayerFeatureState.Unknown), "failed observation preserves complete unknown gameplay and numeric feature coverage");
            var official = new GameVersionIdentity("fixture", 1, GameVersionFamily.OfficialChinese, "official", "Chinese", "original", false,
                false, false, "", "", "", "", "", "");
            var unsupported = Describe(official, null, null, null, null, null);
            Check(Find(unsupported, "Chinese").State == PlayerFeatureState.Enabled && Find(unsupported, "Resolution").State == PlayerFeatureState.Value &&
                Find(unsupported, "DDraw").State == PlayerFeatureState.Unknown && Find(unsupported, "sanctuary-count").State == PlayerFeatureState.Unsupported &&
                Find(unsupported, "model:building-cost").State == PlayerFeatureState.Unsupported,
                "unsupported edition retains recognized state and separates unsupported from unknown");
            typeof(UnifiedInstallInspection).GetProperty("DDrawKnown").SetValue(installation, false, null);
            Check(Find(Describe(identity, installation, states, values, catalog, executable), "DDraw").State == PlayerFeatureState.Unknown,
                "unknown component identity is not displayed as off");
            typeof(UnifiedInstallInspection).GetProperty("DDrawKnown").SetValue(installation, true, null);
            UnifiedInstallInspection failedComponent = null;
            files.FailComponent = true; Worker(delegate { failedComponent = ReadInstallation(app, observedExecutable); }); files.FailComponent = false;
            IList<PlayerFeatureStatus> failedStatus = Describe(identity, failedComponent, states, values, catalog, executable);
            Check(Find(failedStatus, "DDraw").State == PlayerFeatureState.Unknown && Find(failedStatus, "Chinese").State == PlayerFeatureState.Disabled,
                "component read failure keeps that state unknown without losing recognized executable state");

            var patchStates = new Dictionary<string, ExecutablePatchState>(executable.PatchStates);
            var variants = new Dictionary<string, string>(executable.CurrentVariantIds);
            patchStates["walker-speed-unit-37"] = ExecutablePatchState.Applied; variants["walker-speed-unit-37"] = "enabled";
            patchStates["storage-storehouse-capacity"] = ExecutablePatchState.Applied; variants["storage-storehouse-capacity"] = "128";
            var changed = (ExecutablePatchInspection)Activator.CreateInstance(typeof(ExecutablePatchInspection), Members, null,
                new object[] { "", "fixture", true, "", patchStates, variants, null, null, null }, null);
            IList<PlayerFeatureStatus> mixed = Describe(identity, installation, states, values, catalog, changed);
            Check(Find(mixed, "walker-speed-maximum").State == PlayerFeatureState.Partial && Find(mixed, "walker-speed-unit-37").State == PlayerFeatureState.Enabled &&
                Find(mixed, "walker-speed-unit-38").State == PlayerFeatureState.Disabled, "partially enabled aggregate retains each child applied state");
            Check(Find(mixed, "storage-storehouse-capacity").State == PlayerFeatureState.Value && Find(mixed, "storage-storehouse-capacity").StateText.Contains("128"),
                "executable tier uses player-facing registered option");
            patchStates["sanctuary-count"] = ExecutablePatchState.Conflict;
            Check(Find(Describe(identity, installation, states, values, catalog, changed), "sanctuary-count").State == PlayerFeatureState.Unknown,
                "unrecognized or conflicting patch bytes never become off");

            ModelQuickToggleDefinition definition = quick.Definitions.First(item => item.PresetId.StartsWith("building-cost-", StringComparison.Ordinal));
            var targets = (IDictionary<string, int>)Call(quick, "GetPendingTargets", definition.Id, true);
            model.SetValues(targets);
            var appliedOnly = (IList<ModelQuickToggleState>)Call(quick, "ReadCachedStates", false);
            var withDraft = (IList<ModelQuickToggleState>)Call(quick, "ReadCachedStates", true);
            Check(withDraft.Any(item => item.Definition.Id == definition.Id && item.Enabled) && !appliedOnly.Any(item => item.Definition.Id == definition.Id && item.Enabled),
                "real preset draft is distinct from the observed numeric cache");
            Check(Find(Describe(identity, installation, appliedOnly, values, catalog, executable), "model:building-cost").State == PlayerFeatureState.Disabled &&
                Find(Describe(identity, installation, appliedOnly, values, catalog, executable), "custom:BUILDINGS").State == PlayerFeatureState.Disabled,
                "pending preset and custom targets cannot leak into overview current state");
            Check(Find(Describe(identity, installation, withDraft, values, catalog, executable), "model:building-cost").State == PlayerFeatureState.Value,
                "pure preset state mapping preserves an enabled tier label");
            model.DiscardDraft();
            Check(files.Reads == 0 && files.Writes == 0 && installerReads == 0, "state mapping and cached preset classification add zero file IO");
            string originalResolution = installation.State.Resolution;
            installation.State.Resolution = "1920x1080";
            var customResolution = Describe(identity, installation, states, values, catalog, executable);
            Check(Find(customResolution, "Resolution").IsEnabled && Find(customResolution, "Resolution").StateText == "1920 × 1080",
                "non-original resolution retains its active tier");
            FilterCases(baseline, mixed, unknown, unsupported, customResolution);
            installation.State.Resolution = originalResolution;
            Grid(EnabledLayoutFixture(registry));
            Check(files.Reads == 0 && files.Writes == 0 && installerReads == 0, "binding resizing and drawing the overview grid perform zero service IO");
        }
        finally { observer.SetValue(null, null); }
    }

    // Full enabled list is a layout stress fixture, not evidence of game-file changes.
    private static IList<PlayerFeatureStatus> EnabledLayoutFixture(object[] registry)
    {
        return registry.Select(entry => (PlayerFeatureStatus)Activator.CreateInstance(typeof(PlayerFeatureStatus), Members, null,
            new object[] { entry, PlayerFeatureState.Enabled, "启用", (bool?)true }, null)).ToList();
    }

    private static void FilterCases(IList<PlayerFeatureStatus> baseline, IList<PlayerFeatureStatus> mixed,
        IList<PlayerFeatureStatus> unknown, IList<PlayerFeatureStatus> unsupported, IList<PlayerFeatureStatus> customResolution)
    {
        using (var font = new Font("Microsoft YaHei UI", 9.5F))
        using (var source = new TextBox())
        using (var view = (Control)Activator.CreateInstance(Product.GetType("ZeusTweaker.OverviewStatusView", true), Members, null, new object[] { source, font }, null))
        {
            view.Size = new Size(740, 340);
            foreach (var values in new[] { baseline, mixed, unknown, unsupported, customResolution })
            {
                Call(view, "Bind", values, "隐藏版本介绍"); Layout(view);
                var expected = values.Where(item => item.IsEnabled && String.IsNullOrEmpty(item.ParentKey) && !item.StableKey.StartsWith("custom:")).ToArray();
                var cells = Descendants(view).Where(item => item.Name.StartsWith("StatusFeature:")).ToArray();
                var copied = (IList<PlayerFeatureStatus>)view.GetType().GetField("statuses", Members).GetValue(view);
                Check(cells.Select(item => item.Name).OrderBy(x => x).SequenceEqual(expected.Select(item => "StatusFeature:" + item.StableKey).OrderBy(x => x)) &&
                    copied.Select(item => item.StableKey).SequenceEqual(expected.Select(item => item.StableKey)),
                    "visible and copyable states contain only observed active main features case " + Array.IndexOf(new[] { baseline, mixed, unknown, unsupported, customResolution }, values));
                var headings = Descendants(view).OfType<Label>().Where(item => item.Name.StartsWith("StatusGroup")).Select(item => item.Text).ToArray();
                Check(headings.SequenceEqual(new[] { "汉化与修复", "修改与扩展" }.Where(group => expected.Any(item => item.Group == group))),
                    "only nonempty primary-menu headings appear");
                if (expected.Length == 0)
                    Check(Descendants(view).Single(item => item.Name == "OverviewStatusPlaceholder").Text == "当前没有已确认开启的主功能。",
                        "empty or unknown observed state uses accurate empty text without closed rows");
            }
            Check(Find(mixed, "walker-speed-maximum").IsEnabled && Find(mixed, "storage-storehouse-capacity").IsEnabled &&
                !Find(mixed, "walker-speed-unit-38").IsEnabled, "partially enabled aggregate and active tier stay visible without closed children");
            Call(view, "Bind", null, "正在读取游戏状态…"); Layout(view);
            Check(Descendants(view).Single(item => item.Name == "OverviewStatusPlaceholder").Text == "正在读取游戏状态…",
                "unread state keeps its loading hint distinct from an observed empty result");
        }
    }

    private static void Grid(IList<PlayerFeatureStatus> statuses)
    {
        using (var font = new Font("Microsoft YaHei UI", 9.5F))
        using (var source = new TextBox { Text = "Model：内部诊断\r\nEXE：不应常显" })
        using (var view = (Control)Activator.CreateInstance(Product.GetType("ZeusTweaker.OverviewStatusView", true), Members, null, new object[] { source, font }, null))
        {
            view.Dock = DockStyle.None; view.Height = 340;
            int events = 0; EventHandler heightChanged = delegate { events++; };
            view.GetType().GetEvent("PreferredOverviewHeightChanged", Members).GetAddMethod(true).Invoke(view, new object[] { heightChanged });
            Call(view, "Bind", statuses, "隐藏版本介绍");
            foreach (int width in new[] { 390, 740, 1160 })
            {
                view.Width = width; Layout(view);
                Control grid = view.Controls.Find("OverviewFeatureStatusGrid", true).Single();
                Control[] cells = grid.Controls.Cast<Control>().Where(item => item.Name.StartsWith("StatusFeature:", StringComparison.Ordinal)).ToArray();
                int columns = cells.Select(item => item.Left).Distinct().Count();
                Observations.Add(new { width = width, columns = columns, grid_height = grid.Height, preferred_height = Property(view, "PreferredOverviewHeight") });
                string[] expected = statuses.Where(item => item.IsEnabled && String.IsNullOrEmpty(item.ParentKey) && !item.StableKey.StartsWith("custom:", StringComparison.Ordinal))
                    .Select(item => "StatusFeature:" + item.StableKey).OrderBy(name => name).ToArray();
                Check(cells.Length == 55 && cells.Select(cell => cell.Name).OrderBy(name => name).SequenceEqual(expected) &&
                    columns == (width == 390 ? 1 : width == 740 ? 2 : 3) &&
                    cells.All(cell => cell.Left >= 0 && cell.Right <= grid.Width && cell.Controls.Cast<Control>().All(label => cell.ClientRectangle.Contains(label.Bounds))),
                    "control-only enabled fixture shows 55 main features with fitting cells at width " + width);
                using (var bitmap = new Bitmap(view.Width, view.Height)) view.DrawToBitmap(bitmap, new Rectangle(Point.Empty, bitmap.Size));
            }
            Check(((ScrollableControl)view).AutoScrollMinSize.Height > view.Height && !source.Visible &&
                !Descendants(view).OfType<Label>().Any(label => label.Text.Contains("内部诊断") || label.Text.Contains("隐藏版本介绍")),
                "long main-feature list scrolls vertically while children numeric counts diagnostics and version prose stay hidden");
            using (var enlarged = new Font(font.FontFamily, 14.25F))
            {
                view.Font = enlarged; Layout(view);
                Check(Descendants(view).OfType<Label>().Where(label => label.Name == "FeatureName" || label.Name == "FeatureState")
                    .All(label => label.Font.Size == enlarged.Size && label.Height >= TextRenderer.MeasureText(label.Text, label.Font,
                        new Size(Math.Max(1, label.Width), Int32.MaxValue), TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl | TextFormatFlags.NoPrefix).Height),
                    "font changes remeasure every name and state with actual inherited label font");
                view.Font = font; Layout(view);
            }
            int full = (int)Property(view, "PreferredOverviewHeight");
            Call(view, "Bind", new List<PlayerFeatureStatus> { statuses[0] }, ""); Layout(view);
            int sparse = (int)Property(view, "PreferredOverviewHeight");
            Check(events > 0 && full <= Math.Ceiling(340 * font.Height / 19.0) && sparse < full,
                "preferred height follows sparse content and caps the full list with change notification");
        }
    }

    private static IList<PlayerFeatureStatus> Describe(GameVersionIdentity identity, UnifiedInstallInspection installation,
        IList<ModelQuickToggleState> states, IList<ModelBatchValueSnapshot> values, ModelCapabilityCatalog catalog, ExecutablePatchInspection executable)
    { return (IList<PlayerFeatureStatus>)Product.GetType("ZeusTweaker.PlayerVersionStatusPresentation").GetMethod("DescribeFeatures", Statics)
        .Invoke(null, new object[] { identity, installation, states, values, catalog, executable }); }
    private static UnifiedInstallInspection ReadInstallation(ZeusApplicationService app, byte[] bytes)
    { return (UnifiedInstallInspection)typeof(TargetInitializationInspection).GetMethod("ReadInstallationStatus", Statics).Invoke(null, new object[] { app, bytes }); }
    private static PlayerFeatureStatus Find(IList<PlayerFeatureStatus> states, string key) { return states.Single(item => item.StableKey == key); }
    private static object Property(object value, string name) { return value.GetType().GetProperty(name, Members).GetValue(value, null); }
    private static object Call(object value, string name, params object[] args) { return value.GetType().GetMethod(name, Members).Invoke(value, args); }
    private static IEnumerable<Control> Descendants(Control parent) { foreach (Control child in parent.Controls) { yield return child; foreach (Control nested in Descendants(child)) yield return nested; } }
    private static void Layout(Control control) { control.CreateControl(); control.PerformLayout(); foreach (Control child in control.Controls) Layout(child); }
    private static void Worker(Action action) { Exception error = null; var thread = new Thread(delegate() { try { action(); } catch (Exception ex) { error = ex; } }); thread.Start(); thread.Join(); if (error != null) throw error; }
    private static void Check(bool value, string name) { Checks.Add(new { name = name, passed = value }); if (!value) throw new InvalidDataException(name); }
    private static Exception Unwrap(Exception error) { while (error is TargetInvocationException && error.InnerException != null) error = error.InnerException; return error; }
    private static string Hash(byte[] value) { using (var sha = SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(value)).Replace("-", "").ToLowerInvariant(); }
    private sealed class NoGame : IGameProcessInspector { public bool IsRunning(string path) { return false; } }
    private sealed class TrackedFiles : IModelFileOperations
    {
        private readonly PhysicalModelFileOperations physical = new PhysicalModelFileOperations();
        internal int Reads, UiReads, Writes;
        internal bool FailComponent;
        internal void Reset() { Reads = UiReads = Writes = 0; }
        public bool FileExists(string path)
        { if (FailComponent && !path.EndsWith("Zeus.exe", StringComparison.OrdinalIgnoreCase)) throw new IOException("injected component read failure"); return physical.FileExists(path); }
        public byte[] ReadAllBytes(string path) { Reads++; if (Thread.CurrentThread.ManagedThreadId == uiThread) UiReads++; return physical.ReadAllBytes(path); }
        public void WriteAllBytes(string path, byte[] value) { Writes++; physical.WriteAllBytes(path, value); }
        public void WriteAllText(string path, string value) { Writes++; physical.WriteAllText(path, value); }
        public void CreateDirectory(string path) { Writes++; physical.CreateDirectory(path); }
        public void DeleteFile(string path) { Writes++; physical.DeleteFile(path); }
        public bool ReplaceContentsIfUnchanged(string path, string hash, string temporary, byte[] value) { Writes++; return physical.ReplaceContentsIfUnchanged(path, hash, temporary, value); }
    }
}
