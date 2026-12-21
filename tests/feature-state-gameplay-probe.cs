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
internal static class FeatureStateGameplayProbe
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
            role = "feature-state-gameplay", passed = failed == 0, candidate_sha256 = candidate,
            checks_count = checks.Count, failed = failed, checks = checks, error = error,
            scope = "Real fixed sparse Model, canonical EXE and in-memory rendered EXE states; representative injected failure snapshots; hidden actual/target feedback and custom numeric separation; no visible UI/game or applied writes"
        }), new UTF8Encoding(false));
        Console.WriteLine((failed == 0 ? "PASS" : "FAIL") + " feature state gameplay: " + checks.Count + " checks");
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
        ExecutablePatchInspection changedExecutable = null;
        Worker(delegate
        {
            create = (Func<Control>)pageType.GetMethod("Prepare", Statics).Invoke(null, new object[] { app });
            var editor = app.CreateExecutableEditor(app.LoadExecutablePatchCatalog());
            var plan = (ExecutablePatchPlan)Call(editor, "CreateUnifiedProfilePlan",
                new Dictionary<string, bool> { { "load-pause-after-load", true } },
                new Dictionary<string, string> { { "storage-storehouse-capacity", "128" }, { "production-farm", "64" } }, false);
            changedExecutable = (ExecutablePatchInspection)Call(editor, "InspectBytes", plan.OutputBytes);
        });
        Require(changedExecutable.SupportedVersion && files.UiReads == 0 && files.Writes == 0,
            "canonical original and representative enabled tier partial bytes inspected on worker without applying");
        var gameplay = create();
        var host = new Form { Visible = false, Size = new Size(1024, 700) };
        host.Controls.Add(gameplay);
        IntPtr handle = host.Handle; handle = gameplay.Handle;
        object pending = Property(app, "PendingChanges");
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
            Call(custom, "ConfigureCustomOnly", pending); handle = custom.Handle;
            IDictionary rows = (IDictionary)Field(gameplay, "rows");
            object snapshot = Field(gameplay, "snapshot");
            var baselineExe = (ExecutablePatchInspection)Field(snapshot, "Executable");
            object paused = rows["load-pause-after-load"];
            object storehouse = rows["storage-storehouse-capacity"];
            object production = rows["production-ordinary-all"];
            object fire = rows["model:single:building-fire-off"];
            files.Reset();
            Require(rows.Values.Cast<object>().All(row => State(row).StartsWith("当前：", StringComparison.Ordinal)),
                "every public executable child and Model preset has an explicit actual state");
            Require(State(paused).Contains("已关闭") && !State(paused).Contains("待执行") && Selected(paused, "Disable") &&
                State(fire) == "当前：关闭" && Selected(fire, "Disable"), "original executable and numeric preset remain visibly off without a draft");
            Click((Button)Field(paused, "Enable"));
            Require(State(paused).Contains("当前：已关闭") && State(paused).Contains("→ 目标：启用") && State(paused).Contains("待执行") &&
                Selected(paused, "Enable") && !Selected(paused, "Disable") && !(bool)Field(paused, "ActualEnabled"),
                "enable target does not replace actual off state and only target button is selected");
            Click((Button)Field(paused, "Disable"));
            Require(!State(paused).Contains("待执行") && State(paused).Contains("已关闭") && !(bool)Property(pending, "HasChanges"),
                "returning to actual state removes pending marker but keeps current feedback");

            SetField(snapshot, "Executable", changedExecutable); Call(pending, "ObserveExecutable", changedExecutable); Call(gameplay, "RenderStates");
            Require(State(paused) == "当前：已开启" && Selected(paused, "Enable") && !State(paused).Contains("待执行"), "actual enabled executable is always stated");
            Require(State(storehouse).Contains("当前：已开启") && State(storehouse).Contains("128") &&
                ((ComboBox)Field(storehouse, "Choice")).Text.Contains("128"), "actual tier text and selected tier agree");
            Require(State(production).Contains("混合") && !Selected(production, "Enable") && !Selected(production, "Disable"),
                "partly enabled aggregate is neither presented as all enabled nor all closed");
            Click((Button)Field(paused, "Disable"));
            Require(State(paused).Contains("当前：已开启 → 目标：关闭") && State(paused).Contains("待执行") && Selected(paused, "Disable"),
                "pending closure keeps actual enabled state visible");
            Call(pending, "DiscardAll");
            string beforeReadOnly = State(storehouse);
            Call(gameplay, "SetReadOnlyOperation", true);
            Require(State(storehouse) == beforeReadOnly && Selected(storehouse, "Enable") && !((Button)Field(storehouse, "Enable")).Enabled,
                "background read gate preserves observed state and selected target while disabling actions");
            Call(gameplay, "SetReadOnlyOperation", false);

            var unknownStates = new Dictionary<string, ExecutablePatchState>(changedExecutable.PatchStates);
            unknownStates["load-pause-after-load"] = ExecutablePatchState.Conflict;
            var unknown = (ExecutablePatchInspection)Activator.CreateInstance(typeof(ExecutablePatchInspection), Members, null,
                new object[] { changedExecutable.ExecutablePath, changedExecutable.Fingerprint, true, "presentation conflict boundary", unknownStates,
                    changedExecutable.CurrentVariantIds, null, null, null }, null);
            SetField(snapshot, "Executable", unknown); Call(gameplay, "RenderStates");
            Require(State(paused).Contains("冲突") && !State(paused).Contains("已关闭") && !Selected(paused, "Enable") &&
                !Selected(paused, "Disable") && !((Button)Field(paused, "Enable")).Enabled, "unknown conflicting state is not mislabeled or highlighted as off");
            SetField(snapshot, "ExecutableError", new IOException("representative read failure")); Call(gameplay, "RenderStates");
            Require(State(paused).StartsWith("当前：不可用") && State(paused).Contains("representative read failure"), "read failure keeps unavailable reason visible");
            SetField(snapshot, "ExecutableError", null); SetField(snapshot, "Executable", baselineExe);
            Call(pending, "ObserveExecutable", baselineExe); Call(gameplay, "RenderStates");

            Click((Button)Field(fire, "Enable"));
            var draft = (IDictionary<string, int>)Property(model, "DraftValues");
            Require(State(fire) == "当前：关闭 → 目标：启用  ·  待执行" && Selected(fire, "Enable"),
                "Model preset shows actual off and pending enabled separately");
            Call(custom, "RefreshSharedOverlay");
            var cached = (Dictionary<string, ModelBatchValueSnapshot>)Field(custom, "currentSnapshots");
            Require(draft.Count > 0 && draft.All(pair => cached[pair.Key].ProposedValue == pair.Value &&
                cached[pair.Key].CurrentValue == catalog.Capabilities.Single(c => c.Id == pair.Key).BaselineValue),
                "custom snapshots keep actual numeric values independent of pending preset values");
            var draftCells = (IDictionary)Field(custom, "draftCellsByCapability");
            string displayedId = draft.Keys.First(id => draftCells.Contains(id));
            var cell = ((IEnumerable)draftCells[displayedId]).Cast<DataGridViewCell>().First();
            var grid = (DataGridView)Field(custom, "fields"); grid.CurrentCell = cell;
            Call(custom, "UpdateSelectedFieldDetails", null, EventArgs.Empty);
            string details = ((Control)Field(custom, "selectedDetails")).Text;
            Require(details.Contains("当前值：" + (string)Field(cell.Tag, "CurrentText")) &&
                details.Contains("草稿值：" + (string)Field(cell.Tag, "DraftText")) &&
                Convert.ToString(cell.Value) == (string)Field(cell.Tag, "ProposedText"),
                "custom numeric details explicitly separate actual and draft while the editable cell shows its target");
            string changedId = draft.Keys.First();
            model.SetValue(changedId, catalog.Capabilities.Single(c => c.Id == changedId).BaselineValue);
            Require(State(fire).Contains("当前：关闭 → 目标：自定义／混合值") && !Selected(fire, "Enable") && !Selected(fire, "Disable"),
                "custom partial preset target remains mixed rather than off");
            model.DiscardDraft(); Call(custom, "RefreshSharedOverlay");
            Require(State(fire) == "当前：关闭" && !(bool)Property(pending, "HasChanges"), "discard keeps visible actual numeric preset state");
            object definition = Field(((IEnumerable)Field(Field(fire, "Model"), "Options")).Cast<object>().First(), "Definition");
            MethodInfo describeModel = pageType.GetMethod("DescribeModelState", Statics);
            string unavailableValue = DescribeModelBoundary(describeModel, fire, definition, false, "不可用：原版值未登记", false);
            string legacyValue = DescribeModelBoundary(describeModel, fire, definition, true, "已开启旧范围；可更新范围", true);
            string mixedValue = DescribeModelBoundary(describeModel, fire, definition, true, "自定义/混合值", false);
            Require(unavailableValue.StartsWith("不可用") && !unavailableValue.StartsWith("关闭") &&
                legacyValue.Contains("旧范围") && mixedValue == "自定义／混合值",
                "numeric unavailable legacy-scope and custom actual values remain distinct from off");
            object tiered = rows.Values.Cast<object>().First(row => Field(row, "Model") != null && Field(row, "Choice") != null && ((Button)Field(row, "Enable")).Enabled);
            var modelTier = (ComboBox)Field(tiered, "Choice"); modelTier.SelectedIndex = Math.Min(1, modelTier.Items.Count - 1);
            if (!(bool)Field(tiered, "Pending")) Click((Button)Field(tiered, "Enable"));
            Require(State(tiered).Contains("当前：关闭 → 目标：启用 · ") && State(tiered).Contains(modelTier.Text),
                "Model tier target is named without changing the actual off state");
            Call(pending, "DiscardAll");
            SetField(snapshot, "ModelError", new IOException("numeric read failure")); Call(gameplay, "RenderStates");
            Require(State(fire).Contains("当前：不可用") && !Selected(fire, "Disable") && !((Button)Field(fire, "Enable")).Enabled,
                "unavailable numeric state is not a closed preset");
            SetField(snapshot, "ModelError", null); Call(gameplay, "RenderStates");
            Click((Button)Field(storehouse, "Enable"));
            Font originalFont = gameplay.Font;
            foreach (var size in new[] { new Size(420, 95), new Size(760, 95), new Size(1080, 145) })
            using (var font = new Font("Microsoft YaHei UI", size.Height / 10F))
            {
                gameplay.Font = font;
                ((Control)Field(gameplay, "features")).Size = new Size(size.Width, 500);
                Call(gameplay, "LayoutRows");
                foreach (object row in rows.Values)
                {
                    var card = (Control)Field(row, "Card");
                    var state = (Label)Field(row, "State"); var actions = (Control)Field(row, "Actions");
                    RequireBounds(card, state); RequireBounds(card, actions);
                    int measured = TextRenderer.MeasureText(state.Text, state.Font, new Size(state.Width, Int32.MaxValue),
                        TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix).Height;
                    if (state.Height < measured || state.Bounds.IntersectsWith(actions.Bounds)) throw new InvalidDataException("State layout " + state.Text);
                    var combo = (ComboBox)Field(row, "Choice");
                    if (combo != null)
                    {
                        int longest = combo.Items.Cast<object>().Max(item => TextRenderer.MeasureText(combo.GetItemText(item), combo.Font,
                            Size.Empty, TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix).Width);
                        if (combo.DropDownWidth < longest + SystemInformation.VerticalScrollBarWidth + 28 || combo.ItemHeight < combo.Font.Height + 10)
                            throw new InvalidDataException("Tier text clipping");
                    }
                }
                Require(true, "actual and pending feedback wraps inside hidden cards at width and font " + size);
                gameplay.Font = originalFont;
            }
            Require(files.Reads == 0 && files.Writes == 0 && !custom.Visible && !host.Visible,
                "rendering staging numeric overlays filters and layout use cached snapshots without target I/O or visible UI");
        }
        finally { custom.Dispose(); host.Dispose(); }
    }
    private static string State(object row) { return ((Label)Field(row, "State")).Text; }
    private static bool Selected(object row, string action) { return (bool)Property(Field(row, action), "Selected"); }
    private static void SetField(object target, string name, object value) { target.GetType().GetField(name, Members).SetValue(target, value); }
    private static void RequireBounds(Control parent, Control child)
    { if (!parent.ClientRectangle.Contains(child.Bounds)) throw new InvalidDataException("Bounds: " + child.Name); }
    private static string DescribeModelBoundary(MethodInfo describe, object row, object definition, bool available, string text, bool legacy)
    {
        var state = (ModelQuickToggleState)Activator.CreateInstance(typeof(ModelQuickToggleState), Members, null,
            new object[] { definition, available, false, text, legacy }, null);
        return (string)describe.Invoke(null, new object[] { row, new List<ModelQuickToggleState> { state } });
    }

    private sealed class NoGame : IGameProcessInspector { public bool IsRunning(string path) { return false; } }
    private sealed class TrackedFiles : IModelFileOperations
    {
        private readonly PhysicalModelFileOperations physical = new PhysicalModelFileOperations();
        internal int Reads, UiReads, Writes;
        internal void Reset() { Reads = UiReads = Writes = 0; }
        public bool FileExists(string p) { Reads++; if (Thread.CurrentThread.ManagedThreadId == uiThread) UiReads++; return File.Exists(p); }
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
