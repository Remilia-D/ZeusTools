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

// Compile against actual ZeusTools.Dev.dll + System.Core, Drawing, Windows.Forms, Web.Extensions.
// Four arguments: fixed-model-reference new-run-root report.json actual-candidate-sha256.
internal static class GameplayRestructureProbe
{
    private const BindingFlags Members = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private const BindingFlags Statics = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
    private static readonly List<object> checks = new List<object>();
    private static Assembly product;
    private static int failed, uiThread;
    private static string candidate;

    [STAThread]
    private static int Main(string[] args)
    {
        string error = null;
        try
        {
            if (args.Length != 4) throw new ArgumentException("model-reference new-run-root report.json candidate-sha256");
            product = typeof(ZeusApplicationService).Assembly;
            candidate = Hash(File.ReadAllBytes(product.Location));
            uiThread = Thread.CurrentThread.ManagedThreadId;
            Control.CheckForIllegalCrossThreadCalls = true;
            Require(candidate == args[3], "actual candidate identity");
            if (Directory.Exists(args[1])) throw new IOException("Use a fresh isolated root");
            CreateFixture(args[0], args[1]);
            Run(args[1]);
        }
        catch (Exception ex)
        {
            error = Unwrap(ex).ToString();
            if (failed == 0) { failed++; checks.Add(new { name = "probe completion", passed = false }); }
        }
        if (args.Length == 4) File.WriteAllText(args[2], new JavaScriptSerializer().Serialize(new
        {
            role = "ui-restructure-gameplay", passed = failed == 0, candidate_sha256 = candidate,
            checks_count = checks.Count, failed = failed, checks = checks, error = error,
            scope = "Real fixed sparse Model and canonical EXE; hidden feature clicks, shared custom targets, filter/navigation/layout, export request routing; no visible UI/game or applied writes"
        }), new UTF8Encoding(false));
        Console.WriteLine((failed == 0 ? "PASS" : "FAIL") + " gameplay restructure: " + checks.Count + " checks");
        if (error != null) Console.Error.WriteLine(error);
        return failed == 0 ? 0 : 1;
    }

    private static void CreateFixture(string source, string root)
    {
        Directory.CreateDirectory(root);
        var records = (object[])new JavaScriptSerializer().DeserializeObject(File.ReadAllText(Path.Combine(source, "source-manifest.json")));
        foreach (Dictionary<string, object> record in records)
        {
            string path = (string)record["path"];
            if (!path.StartsWith("Model/", StringComparison.Ordinal) || path.Contains("..")) throw new InvalidDataException(path);
            byte[] bytes = File.ReadAllBytes(Path.Combine(source, path));
            if (Hash(bytes) != (string)record["sha256"] || bytes.Length != Convert.ToInt32(record["bytes"])) throw new InvalidDataException("Fixture hash: " + path);
            string output = Path.Combine(root, path); Directory.CreateDirectory(Path.GetDirectoryName(output)); File.WriteAllBytes(output, bytes);
        }
        Require(records.Length > 0, "fixed real Model inputs match source manifest");
        File.WriteAllBytes(Path.Combine(root, "Zeus.exe"), UnifiedPayload.Shared.ReadCanonical(UnifiedPayload.Shared.GetCanonical(false, null, false)));
    }

    private static void Run(string root)
    {
        var files = new TrackedFiles();
        var app = new ZeusApplicationService(root, files, new NoGame());
        Type pageType = product.GetType("ZeusTweaker.GameplayAdjustmentPage", true);
        Func<Control> create = null;
        Worker(delegate { create = (Func<Control>)pageType.GetMethod("Prepare", Statics).Invoke(null, new object[] { app }); });
        Require(files.Reads > 0 && files.UiReads == 0 && files.Writes == 0, "page preparation reads real inputs only on worker");
        files.Reset();
        var gameplay = create();
        var host = new Form { Visible = false, Size = new Size(1024, 700) };
        host.Controls.Add(gameplay);
        IntPtr handle = host.Handle; handle = gameplay.Handle;
        var pending = Property(app, "PendingChanges");
        var catalog = app.LoadModelCapabilities(); var schema = app.LoadModelFieldSchema();
        var model = app.CreateModelBatchEditor(catalog, schema);
        object initialRows = null;
        Type modelType = product.GetType("ZeusTweaker.ModelBatchEditorForm", true);
        Worker(delegate { initialRows = modelType.GetMethod("ReadInitialRows", Statics).Invoke(null,
            new object[] { model, app.CreateModelInventory(catalog, schema) }); });
        var custom = (Form)Activator.CreateInstance(modelType, Members, null, new object[]
        { model, app.CreateModelInventory(catalog, schema), 1, app.CreateModelQuickToggleService(catalog, schema), app.LoadModelDisplayCatalog(), schema, null, initialRows }, null);
        try
        {
            Call(custom, "ConfigureCustomOnly", pending);
            handle = custom.Handle;
            IDictionary rows = (IDictionary)Field(gameplay, "rows");
            IEnumerable entries = (IEnumerable)product.GetType("ZeusTweaker.FeatureNavigationCatalog").GetProperty("Entries", Statics).GetValue(null, null);
            object[] registry = entries.Cast<object>().ToArray();
            Require(rows.Count == 130 && registry.Length == 142, "all 114 EXE definitions and 16 preset rows have page mapping plus eight fixes and four custom groups");
            Require(registry.Select(x => (string)Property(x, "StableKey")).Distinct().Count() == 142 &&
                !registry.Any(x => ((string)Property(x, "StableKey")).Contains("housing-disease-off")), "stable keys unique and historical hidden preset remains hidden");
            Require(rows.Keys.Cast<string>().Count(k => ((string)Property(Field(rows[k], "Entry"), "ParentKey")).Length > 0) == 83, "all aggregate child rows preserved");
            Require(!((Control)Field(custom, "modes")).Visible && Object.ReferenceEquals(((Control)Field(custom, "advancedContent")).Parent, Field(custom, "root")), "custom page presents only numeric editor");
            Require(!Find(custom, "CreateModelPreview").Visible && !Find(custom, "ApplyModelDraft").Visible && Find(custom, "ExportModelDraft") != null, "custom independent apply hidden and export retained");

            files.Reset();
            Click((Button)Field(rows["load-pause-after-load"], "Enable"));
            Require((bool)Property(pending, "HasChanges") && (bool)Field(rows["load-pause-after-load"], "Pending"), "enable button creates shared pending target");
            Require(!(bool)Field(rows["load-pause-after-load"], "ActualEnabled"), "unapplied enable is not counted as actually enabled");
            Call(gameplay, "ApplyFeatureFilter", String.Empty, true, false);
            Require((bool)Call(gameplay, "Matches", rows["load-pause-after-load"]), "pending-only uses current shared target");
            Call(gameplay, "ApplyFeatureFilter", String.Empty, false, true);
            Require(!(bool)Call(gameplay, "Matches", rows["load-pause-after-load"]), "enabled-only excludes pending enable");
            Call(gameplay, "ApplyFeatureFilter", String.Empty, false, false);
            Click((Button)Field(rows["load-pause-after-load"], "Disable"));
            Require(!(bool)Property(pending, "HasChanges"), "selecting actual off value removes pending setting");

            Call(gameplay, "SelectGroup", "生产与贸易");
            ComboBox tier = (ComboBox)Field(rows["storage-storehouse-capacity"], "Choice");
            tier.SelectedIndex = 1;
            Require((string)Call(pending, "GetExecutableTarget", "storage-storehouse-capacity") == "128", "tier selection directly stages chosen target");
            Click((Button)Field(rows["storage-storehouse-capacity"], "Disable"));
            Click((Button)Field(rows["production-ordinary-all"], "Enable"));
            Require(((IDictionary)Property(pending, "ExecutableTargets")).Count == 15, "aggregate stages fifteen distinct physical targets");
            Click((Button)Field(rows["production-farm"], "Disable"));
            Require(((Label)Field(rows["production-ordinary-all"], "State")).Text.Contains("混合"), "child override updates aggregate mixed target");
            Click((Button)Field(rows["production-ordinary-all"], "Disable"));
            Require(!(bool)Property(pending, "HasChanges"), "parent off clears same-state child targets without double count");
            Click((Button)Field(rows["housing-supply-food"], "Enable"));
            Require(((IDictionary)Property(pending, "ExecutableTargets")).Count == 8, "single food entry retains eight underlying targets");
            Click((Button)Field(rows["housing-supply-food"], "Disable"));
            Call(gameplay, "ApplyFeatureFilter", "市场摊贩", false, false);
            Call(gameplay, "FocusFeature", "walker-speed-unit-37");
            Require(((IEnumerable)Field(gameplay, "expanded")).Cast<string>().Contains("walker-speed-maximum"), "search navigation expands owning aggregate");
            Require(((Label)Field(rows["walker-speed-maximum"], "Notice")).Text.Contains("195") &&
                ((Label)Field(rows["market-stall-stock"], "Notice")).Text.Contains("保存退出"), "walker cleanup and market save caveats remain always-readable row content");
            Call(gameplay, "ApplyFeatureFilter", String.Empty, false, false);
            Call(gameplay, "SelectGroup", "城市与住宅");

            Click((Button)Field(rows["model:single:building-fire-off"], "Enable"));
            var draft = (IDictionary<string, int>)Property(model, "DraftValues");
            Require(draft.Count > 0 && draft.Values.All(v => v == 0), "Model preset stages shared numeric draft");
            Call(custom, "RefreshSharedOverlay");
            var cached = (Dictionary<string, ModelBatchValueSnapshot>)Field(custom, "currentSnapshots");
            Require(draft.All(pair => cached[pair.Key].ProposedValue == pair.Value), "preset overlay is reflected in existing custom snapshot");
            string changedId = draft.Keys.First();
            ModelValidationCapability capability = catalog.Capabilities.Single(c => c.Id == changedId);
            model.SetValue(changedId, capability.BaselineValue);
            Require(!(bool)Field(rows["model:single:building-fire-off"], "TargetEnabled") &&
                ((Label)Field(rows["model:single:building-fire-off"], "State")).Text.Contains("混合"), "custom field overrides preset and gameplay immediately shows mixed target");
            model.DiscardDraft(); Call(custom, "RefreshSharedOverlay");
            Require(!(bool)Property(pending, "HasChanges"), "discarding Model draft removes corresponding preset intent");
            Require(files.Reads == 0 && files.Writes == 0, "all clicks, tiers, preset/custom edits and searches perform zero file I/O");

            long before = (long)Property(pending, "Revision");
            Call(gameplay, "SetReadOnlyOperation", true);
            Click((Button)Field(rows["load-pause-after-load"], "Enable"));
            Require((long)Property(pending, "Revision") == before && !((Button)Field(rows["load-pause-after-load"], "Enable")).Enabled,
                "read-only check disables mutations and rejects handler reentry");
            Call(gameplay, "SelectGroup", "神祇与庆典");
            Require((string)Field(gameplay, "selectedGroup") == "神祇与庆典", "read-only snapshot group browsing stays available");
            Call(gameplay, "SetReadOnlyOperation", false);
            int exportRequests = 0;
            EventInfo exportEvent = pageType.GetEvent("ExportExecutableRequested", Members);
            exportEvent.GetAddMethod(true).Invoke(gameplay, new object[] { (Action)(() => exportRequests++) });
            Click((Button)Find(gameplay, "ExportGameplayExecutable"));
            Require(exportRequests == 1 && files.Writes == 0, "EXE export delegates to common checked-plan route without applying");
            int reviewRequests = 0;
            EventInfo reviewEvent = modelType.GetEvent("ReviewRequested", Members);
            reviewEvent.GetAddMethod(true).Invoke(custom, new object[] { (EventHandler)((s, e) => reviewRequests++) });
            Call(custom, "ApplyPlan", null, EventArgs.Empty);
            Require(reviewRequests == 1 && files.Writes == 0, "legacy hidden custom apply delegates to common review and cannot submit directly");

            Call(gameplay, "SelectGroup", "生产与贸易");
            foreach (int width in new[] { 420, 760, 1080 })
            {
                ((Control)Field(gameplay, "features")).Size = new Size(width, 500);
                Call(gameplay, "LayoutRows");
                foreach (DictionaryEntry pair in rows)
                {
                    Panel card = (Panel)Field(pair.Value, "Card");
                    foreach (string name in new[] { "Name", "Description", "Notice", "State", "Actions" })
                    {
                        Control child = (Control)Field(pair.Value, name);
                        if (child is Label && String.IsNullOrEmpty(child.Text)) continue;
                        if (child.Width > card.Width || child.Left < 0 || child.Right > card.Width) throw new InvalidDataException("Overflow: " + width + " " + pair.Key + " " + name);
                    }
                }
            }
            Require(true, "single-column content bounds fit representative narrow and wide widths");
            Require(files.Reads == 0 && files.Writes == 0 && !custom.Visible && !host.Visible, "navigation layout and inspection guards stay hidden and write-free");
        }
        finally { custom.Dispose(); host.Dispose(); }
    }

    private sealed class NoGame : IGameProcessInspector { public bool IsRunning(string path) { return false; } }
    private sealed class TrackedFiles : IModelFileOperations
    {
        private readonly PhysicalModelFileOperations physical = new PhysicalModelFileOperations();
        internal int Reads, UiReads, Writes;
        internal void Reset() { Reads = UiReads = Writes = 0; }
        public bool FileExists(string p) { return File.Exists(p); }
        public byte[] ReadAllBytes(string p) { Reads++; if (Thread.CurrentThread.ManagedThreadId == uiThread) UiReads++; return File.ReadAllBytes(p); }
        public void WriteAllBytes(string p, byte[] b) { Writes++; physical.WriteAllBytes(p, b); }
        public void WriteAllText(string p, string t) { Writes++; physical.WriteAllText(p, t); }
        public void CreateDirectory(string p) { Writes++; physical.CreateDirectory(p); }
        public void DeleteFile(string p) { Writes++; physical.DeleteFile(p); }
        public bool ReplaceContentsIfUnchanged(string p, string h, string t, byte[] b) { Writes++; return physical.ReplaceContentsIfUnchanged(p, h, t, b); }
    }
    private static void Worker(Action work)
    {
        Exception error = null; var thread = new Thread(delegate() { try { work(); } catch (Exception ex) { error = ex; } });
        thread.Start(); thread.Join(); if (error != null) throw error;
    }
    private static object Property(object o, string n) { return o.GetType().GetProperty(n, Members).GetValue(o, null); }
    private static object Field(object o, string n) { return o.GetType().GetField(n, Members).GetValue(o); }
    private static object Call(object o, string n, params object[] args) { return o.GetType().GetMethod(n, Members).Invoke(o, args); }
    private static Control Find(Control root, string n) { if (root.Name == n) return root; foreach (Control child in root.Controls) { Control found = Find(child, n); if (found != null) return found; } return null; }
    private static void Click(Button button) { typeof(Button).GetMethod("OnClick", Members).Invoke(button, new object[] { EventArgs.Empty }); }
    private static Exception Unwrap(Exception ex) { while (ex is TargetInvocationException && ex.InnerException != null) ex = ex.InnerException; return ex; }
    private static void Require(bool ok, string name) { checks.Add(new { name = name, passed = ok }); if (!ok) { failed++; throw new InvalidDataException(name); } }
    private static string Hash(byte[] bytes) { using (var sha = SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant(); }
}
