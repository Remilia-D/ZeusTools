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

// Hidden Windows probe. Compile against actual ZeusTools.Dev.dll plus System.Core,
// Drawing, Windows.Forms and Web.Extensions. Args: model-reference fresh-root report candidate-sha.
internal static class DirectEditorProbe
{
    private const BindingFlags Members = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private const BindingFlags Statics = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
    private static readonly List<object> checks = new List<object>();
    private static readonly List<object> layout = new List<object>();
    private static Assembly product;
    private static int failed;
    private static string candidate;
    [STAThread]
    private static int Main(string[] args)
    {
        string error = null;
        try
        {
            if (args.Length != 4) throw new ArgumentException("model-reference fresh-root report candidate-sha");
            product = typeof(ZeusApplicationService).Assembly;
            candidate = Hash(File.ReadAllBytes(product.Location));
            Control.CheckForIllegalCrossThreadCalls = true;
            Require(candidate == args[3], "actual candidate identity");
            if (Directory.Exists(args[1])) throw new IOException("Fresh fixture root required");
            CreateFixture(args[0], args[1]);
            Verify(args[1]);
        }
        catch (Exception ex)
        {
            error = Unwrap(ex).ToString();
            if (failed == 0) { failed++; checks.Add(new { name = "probe completion", passed = false }); }
        }
        if (args.Length == 4) File.WriteAllText(args[2], new JavaScriptSerializer().Serialize(new
        {
            role = "direct-editor", passed = failed == 0, candidate_sha256 = candidate,
            checks_count = checks.Count, failed = failed, checks = checks, layout = layout, error = error,
            scope = "Hash-bound real sparse Model inputs; hidden responsive custom editor controls, draft and current feedback, debounce, atomic bulk rejection, five-difficulty edits/mixed values, readonly browsing and zero product writes. No visible UI/game or Apply."
        }), new UTF8Encoding(false));
        Console.WriteLine((failed == 0 ? "PASS" : "FAIL") + " custom editor: " + checks.Count + " checks");
        if (error != null) Console.Error.WriteLine(error);
        return failed == 0 ? 0 : 1;
    }
    private static void CreateFixture(string source, string root)
    {
        Directory.CreateDirectory(root);
        var entries = (object[])new JavaScriptSerializer().DeserializeObject(File.ReadAllText(Path.Combine(source, "source-manifest.json")));
        foreach (Dictionary<string, object> entry in entries)
        {
            string relative = (string)entry["path"];
            if (!relative.StartsWith("Model/", StringComparison.Ordinal) || relative.Contains("..")) throw new InvalidDataException(relative);
            byte[] raw = File.ReadAllBytes(Path.Combine(source, relative));
            if (raw.Length != Convert.ToInt32(entry["bytes"]) || Hash(raw) != (string)entry["sha256"]) throw new InvalidDataException(relative);
            string path = Path.Combine(root, relative); Directory.CreateDirectory(Path.GetDirectoryName(path)); File.WriteAllBytes(path, raw);
        }
        Require(entries.Length > 0, "real sparse Model baseline hashes");
        File.WriteAllBytes(Path.Combine(root, "Zeus.exe"), UnifiedPayload.Shared.ReadCanonical(UnifiedPayload.Shared.GetCanonical(false, null, false)));
    }
    private static void Verify(string root)
    {
        var files = new TrackedFiles(); var app = new ZeusApplicationService(root, files, new NoGame());
        var catalog = app.LoadModelCapabilities(); var schema = app.LoadModelFieldSchema();
        var service = app.CreateModelBatchEditor(catalog, schema);
        var inventory = app.CreateModelInventory(catalog, schema);
        Type type = product.GetType("ZeusTweaker.ModelBatchEditorForm", true);
        object initial = null;
        Worker(delegate { initial = type.GetMethod("ReadInitialRows", Statics).Invoke(null, new object[] { service, inventory }); });
        var form = (Form)Activator.CreateInstance(type, Members, null, new object[]
        { service, inventory, 1, app.CreateModelQuickToggleService(catalog, schema), app.LoadModelDisplayCatalog(), schema, null, initial }, null);
        try
        {
            Call(form, "ConfigureCustomOnly", Property(app, "PendingChanges"));
            IntPtr handle = form.Handle;
            var grid = (DataGridView)Field(form, "fields");
            var search = (TextBox)Field(form, "search");
            var timer = (System.Windows.Forms.Timer)Field(form, "searchTimer");
            var details = (TextBox)Field(form, "selectedDetails");
            var advanced = (TableLayoutPanel)Field(form, "advancedContent");
            var filters = (FlowLayoutPanel)Field(form, "filters");
            var bulk = (FlowLayoutPanel)Field(form, "bulkActionsControl");
            var actions = (FlowLayoutPanel)Field(form, "customActions");
            var entries = grid.Rows.Cast<DataGridViewRow>().SelectMany(row => row.Cells.Cast<DataGridViewCell>()).Where(c => c.Tag != null).ToArray();
            Require(entries.Length > 0 && entries.Any(c => !c.ReadOnly) && entries.Any(c => c.ReadOnly), "actual schema supplies writable and read-only fields");
            Require(Object.ReferenceEquals(actions.Parent, bulk) && !filters.AutoScroll && !bulk.AutoScroll && !actions.AutoScroll,
                "short filter and action areas wrap naturally without nested scrollbars");
            Require(new[] { "CreateModelPreview", "ApplyModelDraft", "RestoreModelPreview" }.All(name => !OwnVisible(actions.Controls[name])),
                "custom page has no preview apply or restore-execution button");
            Require(grid.Columns[0].Frozen && grid.Columns[0].HeaderText == "对象" && grid.Columns[0].Width <= 190 && grid.RowTemplate.Height <= 32,
                "compact object column frozen with concise Chinese heading and row height");
            Require(grid.Columns.Cast<DataGridViewColumn>().Skip(1).All(c => !c.HeaderText.Contains(" / ") && c.MinimumWidth >= 70 && !String.IsNullOrWhiteSpace(c.ToolTipText)),
                "short field headers retain original labels and explanations in tooltip");
            foreach (int width in new[] { 1200, 800, 560 })
            {
                form.ClientSize = new Size(width, 650); LayoutTree(form); Call(form, "ResizeAdvancedFilterArea", form, EventArgs.Empty); LayoutTree(form);
                layout.Add(new { width = width, advanced = advanced.Size.ToString(), filters = filters.Bounds.ToString(), bulk = bulk.Bounds.ToString(), grid = grid.Bounds.ToString(), details = details.Parent.Bounds.ToString() });
                Require(grid.Height >= 250 && filters.Bottom <= bulk.Top && bulk.Bottom <= grid.Top && grid.Bottom <= details.Parent.Top,
                    "filters actions table and help are ordered with useful grid space at " + width);
                Require(filters.Controls.Cast<Control>().All(c => c.Right <= filters.ClientSize.Width + 1) && bulk.Controls.Cast<Control>().Where(OwnVisible).All(c => c.Right <= bulk.ClientSize.Width + 1),
                    "toolbar groups stay inside viewport at " + width);
                foreach (ComboBox combo in new[] { (ComboBox)Field(form, "difficultySelector"), (ComboBox)Field(form, "fileSelector"), (ComboBox)Field(form, "sectionSelector") })
                    Require(combo.FlatStyle == FlatStyle.Standard && TextRenderer.MeasureText(combo.Text, combo.Font).Width + SystemInformation.VerticalScrollBarWidth + 14 <= combo.Width,
                        "native bordered selector displays full chosen text " + combo.Name + " at " + width);
            }
            form.ClientSize = new Size(1100, 720); LayoutTree(form);
            DataGridViewCell cell = entries.First(c => !c.ReadOnly && Caps(c).Length == 5 && Next(c).HasValue);
            var caps = Caps(cell); int next = Next(cell).Value;
            var rows = grid.Rows.Cast<DataGridViewRow>().ToArray();
            grid.CurrentCell = cell; grid.ClearSelection(); cell.Selected = true;
            Call(form, "UpdateSelectedFieldDetails", form, EventArgs.Empty);
            Require(details.Text.Contains("原版：") && details.Text.Contains("当前：") && details.Text.Contains("待执行：") && !details.Text.Contains("稳定地址"),
                "compact help distinguishes original current and pending without raw addresses");
            Require(details.AccessibleDescription.Contains(caps[0].StableAddress) && cell.ToolTipText.Contains(caps[0].StableAddress), "raw identities remain accessible without filling normal help");
            int collapsed = details.Parent.Height;
            Click((Button)Field(form, "difficultyDetailsButton")); LayoutTree(form);
            Require(details.Text.Contains("极易") && details.Text.Contains("极难") && details.Text.Contains("执行变更") && details.Parent.Height >= collapsed,
                "optional difficulty details preserve all five values and direct execution instruction");
            Click((Button)Field(form, "difficultyDetailsButton")); LayoutTree(form);
            Require(!details.Text.Contains("各难度的基准值") && details.Parent.Height <= 160, "collapsed field help remains compact");
            int notifications = 0;
            EventHandler handler = delegate { notifications++; };
            type.GetEvent("EditStateChanged", Members).GetAddMethod(true).Invoke(form, new object[] { handler });
            files.Reset();
            Require(grid.BeginEdit(true), "real editable aggregate cell starts editor");
            ((TextBox)grid.EditingControl).Text = next.ToString(); grid.NotifyCurrentCellDirty(true);
            Require((bool)Property(form, "HasActiveEdit") && notifications > 0 && !(Draft(service).Count > 0),
                "active uncommitted input enables shared execution without per-keystroke staging");
            Require((bool)Call(form, "TryEndGridEdit"), "shared execution can finish final typed input");
            Require(!(bool)Property(form, "HasActiveEdit") && caps.All(c => Draft(service).ContainsKey(c.Id) && Draft(service)[c.Id] == next),
                "ending editor stages the final input to all five difficulties");
            Require(files.Reads == 0 && files.Writes == 0 && rows.SequenceEqual(grid.Rows.Cast<DataGridViewRow>()), "editing updates cached rows with zero file IO");
            Require(cell.Style.BackColor != Color.Empty && details.Text.Contains("当前：") && details.Text.Contains("待执行：" + next),
                "pending value highlighted while actual current remains separately shown");
            Call(form, "UndoDraft", null, EventArgs.Empty);
            Require(!(Draft(service).Count > 0) && cell.Style.BackColor == Color.Empty, "undo removes pending decoration and retains actual values");
            grid.CurrentCell = cell; grid.ClearSelection(); cell.Selected = true;
            grid.Rows[cell.RowIndex].Cells[0].Selected = true;
            ((TextBox)Field(form, "selectedValue")).Text = next.ToString();
            Call(form, "SetSelectedValues", null, EventArgs.Empty);
            Require(!(Draft(service).Count > 0) && ((Label)Field(form, "status")).Text.Contains("没有修改"), "mixed writable-readonly selection refuses entire bulk edit");
            grid.ClearSelection(); cell.Selected = true;
            Call(form, "SetSelectedValues", null, EventArgs.Empty);
            Require(caps.All(c => Draft(service)[c.Id] == next), "bulk setting synchronizes all five members");
            Call(form, "RestoreSelectedValues", null, EventArgs.Empty);
            var cached = ((IDictionary)Field(form, "currentSnapshots")).Values.Cast<ModelBatchValueSnapshot>().ToArray();
            Require(Draft(service).Count == 0 && caps.All(c => cached.Any(value => value.CapabilityId == c.Id &&
                (value.ProposedValue ?? value.CurrentValue) == c.BaselineValue)),
                "selected restoration returns all five effective targets to own baseline and removes redundant clean targets");
            Call(form, "UndoDraft", null, EventArgs.Empty);
            service.SetValue(caps[0].Id, next); Call(form, "RefreshDraftCells", new object[] { new[] { caps[0].Id } });
            Require(Convert.ToString(cell.Value).Contains("各难度不同"), "partial difficulty draft is represented as mixed rather than one arbitrary value");
            grid.CurrentCell = cell; Require(grid.BeginEdit(true), "untouched mixed aggregate opens editor");
            Require(grid.EndEdit() && Draft(service).Count == 1, "leaving untouched mixed aggregate does not synchronize other difficulties");
            Call(form, "UndoDraft", null, EventArgs.Empty);
            object[] physicalMembers = ((IEnumerable)Field(cell.Tag, "Members")).Cast<object>().ToArray();
            var list = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(cell.Tag.GetType()));
            foreach (object member in physicalMembers.Take(4)) list.Add(member);
            object incomplete = Activator.CreateInstance(cell.Tag.GetType(), Members, null, new object[] { list, false, "缺少极难；不可编辑。", Field(cell.Tag, "RelativePath") }, null);
            Require(!(bool)Property(incomplete, "IsWritable"), "incomplete real-member aggregate remains read-only");
            files.Reset(); int count = (int)Field(form, "searchFilterApplications");
            search.Text = "不存在甲"; search.Text = "不存在乙"; search.Text = "不存在丙";
            Require((int)Field(form, "searchFilterApplications") == count && timer.Interval == 150, "rapid typing coalesces instead of synchronously filtering three times");
            Pump(230);
            Require((int)Field(form, "searchFilterApplications") == count + 1 && grid.Rows.Cast<DataGridViewRow>().All(r => !r.Visible), "one delayed pass uses latest query");
            search.Text = String.Empty; Call(form, "ApplyPendingSearch", null, EventArgs.Empty);
            search.Text = caps[0].StableAddress; Call(form, "ApplyPendingSearch", null, EventArgs.Empty);
            Require(grid.Rows.Cast<DataGridViewRow>().Count(r => r.Visible) >= 1, "original stable field address remains searchable after compact labels");
            Click(Find(form, "ClearFieldSearch") as Button); Call(form, "ApplyPendingSearch", null, EventArgs.Empty);
            Require(search.Text == String.Empty && grid.Rows.Cast<DataGridViewRow>().All(r => r.Visible), "adjacent clear search restores complete matrix");
            Call(form, "ApplyFeatureFilter", String.Empty, false, true); Call(form, "ApplyPendingSearch", null, EventArgs.Empty);
            Require(grid.Rows.Cast<DataGridViewRow>().Any(r => r.Visible), "only inactive numeric filter keeps actual baseline fields");
            Call(form, "ApplyFeatureFilter", String.Empty, true, false); Call(form, "ApplyPendingSearch", null, EventArgs.Empty);
            Require(grid.Rows.Cast<DataGridViewRow>().All(r => !r.Visible), "pending-only filter excludes clean matrix");
            Call(form, "ApplyFeatureFilter", String.Empty, false, false); Call(form, "ApplyPendingSearch", null, EventArgs.Empty);
            Call(form, "SetReadOnlyOperation", true);
            Require(grid.ReadOnly && search.Enabled && !bulk.Enabled && !actions.Enabled, "read-only operation permits searching while all nested mutations are locked");
            search.Text = "readonly-unmatched"; Call(form, "ApplyPendingSearch", null, EventArgs.Empty);
            Require(grid.Rows.Cast<DataGridViewRow>().All(r => !r.Visible) && files.Reads == 0 && files.Writes == 0, "read-only search stays on cached snapshot with zero IO");
            search.Text = String.Empty; Call(form, "ApplyPendingSearch", null, EventArgs.Empty);
            Call(form, "SetReadOnlyOperation", false);
            Require(!grid.ReadOnly && bulk.Enabled && actions.Enabled && Find(form, "UndoModelDraft").Enabled,
                "read-only completion restores both toolbar and nested action buttons");
            VerifyMainFormBridge(app, form, service, grid, cell, next, files);
            Require(!form.Visible && files.Writes == 0, "probe never shows UI and never writes through product service");
        }
        finally { form.Dispose(); }
    }
    private static void VerifyMainFormBridge(ZeusApplicationService app, Form custom, ModelEditBatchService service,
        DataGridView grid, DataGridViewCell cell, int next, TrackedFiles files)
    {
        var main = (Form)Activator.CreateInstance(product.GetType("ZeusTweaker.MainForm", true), new object[] { null });
        try
        {
            IntPtr handle = main.Handle;
            main.GetType().GetField("activeApplication", Members).SetValue(main, app);
            Call(main, "BindPendingChanges");
            ((IDictionary)Field(main, "pageContents")).Add("Model", custom);
            ((TabControl)Field(main, "mainPages")).SelectedTab = (TabPage)Field(main, "modelTab");
            Call(main, "AttachPageContent", "Model", custom);
            LayoutTree(main);
            // Hidden tabs need explicit dimensions; no window is shown to exercise this bridge.
            custom.Dock = DockStyle.None;
            custom.Size = new Size(1000, 600); LayoutTree(custom);
            var execute = (Button)Find(main, "ExecuteAllChanges");
            Call(main, "UpdatePendingControls");
            Require(!execute.Enabled && Draft(service).Count == 0, "shared execute starts disabled with no input or targets");
            grid.CurrentCell = cell; grid.ClearSelection(); cell.Selected = true;
            Require(grid.BeginEdit(true), "embedded custom cell starts real final-input edit");
            var editor = (TextBox)grid.EditingControl;
            editor.Text = "invalid"; grid.NotifyCurrentCellDirty(true);
            Require(execute.Enabled && (bool)Property(custom, "HasActiveEdit") && Draft(service).Count == 0,
                "actual page event enables MainForm execute for uncommitted input alone");
            files.Reset(); Call(main, "ExecutePendingChanges");
            Require(files.Reads == 0 && files.Writes == 0 && grid.IsCurrentCellInEditMode &&
                Object.ReferenceEquals(editor, grid.EditingControl) && editor.Text == "invalid" && Draft(service).Count == 0,
                "single execute with invalid final input retains editor and never starts file work");
            grid.CancelEdit();
            Require(!execute.Enabled && !(bool)Property(custom, "HasActiveEdit"), "cancel final input immediately disables empty execute button");
            Require(grid.BeginEdit(true), "valid final input begins after cancel");
            ((TextBox)grid.EditingControl).Text = next.ToString(); grid.NotifyCurrentCellDirty(true);
            Require(execute.Enabled && (bool)Call(custom, "TryDeactivatePage") && (bool)Property(Property(app, "PendingChanges"), "HasChanges") &&
                files.Reads == 0 && files.Writes == 0, "valid final input commits once to shared targets before execution without IO");
            Call(custom, "UndoDraft", null, EventArgs.Empty);
            Require(!main.Visible && !custom.Visible && !execute.Enabled, "hidden MainForm bridge finishes with no targets and no visible UI");
        }
        finally
        {
            custom.Hide();
            if (custom.Parent != null) custom.Parent.Controls.Remove(custom);
            ((IDictionary)Field(main, "pageContents")).Clear();
            main.Dispose();
        }
    }
    private sealed class NoGame : IGameProcessInspector { public bool IsRunning(string path) { return false; } }
    private sealed class TrackedFiles : IModelFileOperations
    {
        private readonly PhysicalModelFileOperations inner = new PhysicalModelFileOperations();
        internal int Reads, Writes;
        internal void Reset() { Reads = Writes = 0; }
        public bool FileExists(string p) { return inner.FileExists(p); }
        public byte[] ReadAllBytes(string p) { Reads++; return inner.ReadAllBytes(p); }
        private void Fail() { Writes++; throw new InvalidOperationException("Unexpected product write in UI-only probe"); }
        public void WriteAllBytes(string p, byte[] b) { Fail(); }
        public void WriteAllText(string p, string s) { Fail(); }
        public void CreateDirectory(string p) { Fail(); }
        public void DeleteFile(string p) { Fail(); }
        public bool ReplaceContentsIfUnchanged(string p, string s, string t, byte[] b) { Fail(); return false; }
    }
    private static void Worker(Action action) { Exception error = null; Thread t = new Thread(delegate() { try { action(); } catch (Exception ex) { error = ex; } }); t.Start(); if (!t.Join(60000)) throw new TimeoutException(); if (error != null) throw error; }
    private static ModelValidationCapability[] Caps(DataGridViewCell cell) { return cell.Tag == null ? new ModelValidationCapability[0] : ((IEnumerable)Field(cell.Tag, "TargetCapabilities")).Cast<ModelValidationCapability>().ToArray(); }
    private static int? Next(DataGridViewCell cell) { int current; if (!Int32.TryParse(Convert.ToString(cell.Value), out current)) return null; return new[] { current + 1, current - 1, 1, 10, 100, 0 }.Where(n => n != current && Caps(cell).All(c => c.IsValueAllowed(n))).Select(n => (int?)n).FirstOrDefault(); }
    private static void LayoutTree(Control root) { root.PerformLayout(); foreach (Control child in root.Controls) LayoutTree(child); root.PerformLayout(); }
    private static Control Find(Control root, string name) { if (root.Name == name) return root; foreach (Control child in root.Controls) { Control result = Find(child, name); if (result != null) return result; } return null; }
    private static bool OwnVisible(Control control) { return control != null && (bool)typeof(Control).GetMethod("GetState", Members).Invoke(control, new object[] { 2 }); }
    private static void Click(Button button) { typeof(Button).GetMethod("OnClick", Members).Invoke(button, new object[] { EventArgs.Empty }); }
    private static void Pump(int ms) { var watch = Stopwatch.StartNew(); while (watch.ElapsedMilliseconds < ms) { Application.DoEvents(); Thread.Sleep(5); } }
    private static IDictionary<string, int> Draft(object service) { return (IDictionary<string, int>)Property(service, "DraftValues"); }
    private static object Field(object instance, string name) { return instance.GetType().GetField(name, Members).GetValue(instance); }
    private static object Property(object instance, string name) { return instance.GetType().GetProperty(name, Members).GetValue(instance, null); }
    private static object Call(object instance, string name, params object[] args) { return instance.GetType().GetMethod(name, Members).Invoke(instance, args); }
    private static Exception Unwrap(Exception ex) { while (ex is TargetInvocationException && ex.InnerException != null) ex = ex.InnerException; return ex; }
    private static string Hash(byte[] bytes) { using (var sha = SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant(); }
    private static void Require(bool passed, string name) { checks.Add(new { name = name, passed = passed }); if (!passed) { failed++; throw new InvalidDataException(name); } }
}
