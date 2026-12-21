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

// Compile against the actual development assembly, plus System.Core, Drawing,
// Windows.Forms and Web.Extensions. Run hidden: model-reference new-root report expected-sha.
internal static class UxModelProbe
{
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    private static readonly List<object> checks = new List<object>();
    private static Assembly product;
    private static int failed;
    private static string candidateHash;
    private static readonly List<object> diagnostics = new List<object>();

    [STAThread]
    private static int Main(string[] args)
    {
        string error = null;
        try
        {
            if (args.Length != 4) throw new ArgumentException("model-reference new-root report expected-candidate-sha");
            product = typeof(ZeusApplicationService).Assembly;
            candidateHash = Hash(File.ReadAllBytes(product.Location));
            Require(candidateHash == args[3], "actual candidate identity");
            if (Directory.Exists(args[1])) throw new IOException("Fixture root must be new");
            string target = CreateFixture(args[0], args[1]);
            VerifyModel(target);
        }
        catch (Exception failure)
        {
            error = Unwrap(failure).ToString();
            if (failed == 0) { failed++; checks.Add(new { name = "probe completion", passed = false, detail = error }); }
        }
        if (args.Length == 4)
            File.WriteAllText(args[2], new JavaScriptSerializer().Serialize(new
            {
                passed = failed == 0, role = "ux-model", candidate_sha256 = candidateHash,
                checks_count = checks.Count, failed = failed, checks = checks, diagnostics = diagnostics, error = error,
                scope = "Hidden controls and isolated actual Model inputs; draft I/O, aggregates, selection, T221 edit, stale-input refusal, real commit/reload failure and restore. No visible UI or game."
            }), new UTF8Encoding(false));
        Console.WriteLine((failed == 0 ? "PASS" : "FAIL") + " UX Model: " + checks.Count + " checks");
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
            if (raw.Length != Convert.ToInt32(row["bytes"]) || Hash(raw) != (string)row["sha256"]) throw new InvalidDataException("Model baseline mismatch: " + relative);
            string output = Path.Combine(root, relative); Directory.CreateDirectory(Path.GetDirectoryName(output)); File.WriteAllBytes(output, raw);
        }
        File.WriteAllBytes(Path.Combine(root, "Zeus.exe"), UnifiedPayload.Shared.ReadCanonical(UnifiedPayload.Shared.GetCanonical(false, null, false)));
        Require(rows.Length > 0, "hash-bound real Model fixture");
        return root;
    }

    private static void VerifyModel(string root)
    {
        var files = new TrackedFiles(); var app = new ZeusApplicationService(root, files, new NoGame());
        var catalog = app.LoadModelCapabilities(); var schema = app.LoadModelFieldSchema();
        var service = app.CreateModelBatchEditor(catalog, schema);
        var form = (Form)Activator.CreateInstance(product.GetType("ZeusTweaker.ModelBatchEditorForm", true),
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null,
            new object[] { service, app.CreateModelInventory(catalog, schema), 1,
                app.CreateModelQuickToggleService(catalog, schema), app.LoadModelDisplayCatalog(), schema }, null);
        var viewport = new Panel { Visible = false, Size = new System.Drawing.Size(1000, 500) };
        try
        {
            var grid = (DataGridView)Field(form, "fields");
            var search = (TextBox)Field(form, "search");
            IntPtr handle = form.Handle;
            form.PerformLayout();
            // A hidden TabPage keeps a 200x100 layout and its table collapses the
            // grid to one pixel on later EndEdit/layout. Use an independent hidden
            // parent so the real grid can exercise scrolling without Show().
            grid.Parent.Controls.Remove(grid);
            viewport.Controls.Add(grid);
            grid.Dock = DockStyle.Fill;
            handle = viewport.Handle; viewport.PerformLayout();
            handle = grid.Handle; grid.PerformLayout();
            DataGridViewCell cell = grid.Rows.Cast<DataGridViewRow>().SelectMany(r => r.Cells.Cast<DataGridViewCell>())
                .First(c => !c.ReadOnly && Integer(c.Value) && Capabilities(c).Length == 5 && AllowedNext(c).HasValue);
            var caps = Capabilities(cell); int next = AllowedNext(cell).Value;
            DataGridViewRow[] rows = grid.Rows.Cast<DataGridViewRow>().ToArray();
            DataGridViewCell untouched = rows.SelectMany(r => r.Cells.Cast<DataGridViewCell>()).First(c => c.Tag != null && c != cell);
            object untouchedTag = untouched.Tag;
            grid.CurrentCell = cell; grid.ClearSelection(); cell.Selected = true;
            int columnIndex = cell.ColumnIndex;
            int width = grid.Columns[columnIndex].Width + 31; grid.Columns[columnIndex].Width = width;
            Require(grid.BeginEdit(true), "T221 begins actual cell edit");
            Control editor = grid.EditingControl;
            ((TextBox)editor).Text = "invalid"; grid.NotifyCurrentCellDirty(true);
            Require(!(bool)Call(form, "TryEndGridEdit") && Object.ReferenceEquals(editor, grid.EditingControl), "invalid input keeps editing control and text");
            ((TextBox)editor).Text = next.ToString(); grid.NotifyCurrentCellDirty(true);
            files.Reset();
            Require(grid.EndEdit(), "valid aggregate edit commits to draft");
            Require(files.Reads == 0 && files.Writes == 0, "single-cell draft performs zero file reads and writes");
            Require(SameRows(grid, rows) && Object.ReferenceEquals(grid.CurrentCell, cell) && Object.ReferenceEquals(untouched.Tag, untouchedTag),
                "single edit retains rows current cell and unrelated cell context");
            Require(Cached(form).Where(v => caps.Any(c => c.Id == v.CapabilityId)).All(v => v.ProposedValue == next), "all five aggregate draft members agree");
            Require(cell.ToolTipText.Contains(next.ToString()) && ((TextBox)Field(form, "selectedDetails")).Text.Contains(next.ToString()), "aggregate tooltip and selected details update");
            int alternate = new[] { next + 1, next - 1, 1, 10, 100 }.First(v => v != next && caps.All(c => c.IsValueAllowed(v)));
            ((TextBox)Field(form, "selectedValue")).Text = alternate.ToString(); files.Reset();
            Call(form, "SetSelectedValues", null, EventArgs.Empty);
            Require(files.Reads == 0 && files.Writes == 0 && SameRows(grid, rows) && Object.ReferenceEquals(grid.CurrentCell, cell), "bulk draft update has zero I/O and preserves selection objects");
            Require(Cached(form).Where(v => caps.Any(c => c.Id == v.CapabilityId)).All(v => v.ProposedValue == alternate), "bulk edit updates same shared draft");
            files.Reset(); Call(form, "RestoreSelectedValues", null, EventArgs.Empty);
            Require(files.Reads == 0 && files.Writes == 0 && SameRows(grid, rows) && Cached(form).Where(v => caps.Any(c => c.Id == v.CapabilityId)).All(v => v.ProposedValue == v.BaselineValue),
                "selected baseline restoration only changes draft in place");
            files.Reset(); Call(form, "UndoDraft", null, EventArgs.Empty);
            Require(files.Reads == 0 && files.Writes == 0 && SameRows(grid, rows) && Cached(form).All(v => !v.ProposedValue.HasValue), "undo draft is in-memory and retains grid objects");

            grid.CurrentCell = cell; grid.ClearSelection(); cell.Selected = true;
            diagnostics.Add(Viewport(grid));
            if (grid.Rows.Count > 12) grid.FirstDisplayedScrollingRowIndex = 10;
            int first = grid.FirstDisplayedScrollingRowIndex;
            string currentKey = CellKey(cell); string[] selected = SelectedKeys(grid);
            files.Reset(); Call(form, "RebuildMatrix");
            Require(files.Reads == 0 && grid.Columns[columnIndex].Width == width && CellKey(grid.CurrentCell) == currentKey && SelectedKeys(grid).SequenceEqual(selected),
                "necessary rebuild preserves column width current field and selection without rereading files");
            Require(grid.FirstDisplayedScrollingRowIndex == first, "necessary rebuild preserves scroll anchor");
            object view = Call(form, "CaptureViewState");
            search.Text = "unmatched-query"; Call(form, "ApplyPendingSearch", null, EventArgs.Empty);
            Call(form, "RestoreViewState", view);
            Require(search.Text == String.Empty && CellKey(grid.CurrentCell) == currentKey, "view-only capture restore preserves query and location");
            Require(Cached(form).All(v => !v.ProposedValue.HasValue), "view-state restoration does not restore old drafts");

            Call(form, "SetReadOnlyOperation", true);
            Require(grid.Enabled && grid.ReadOnly && search.Enabled && !((Control)Field(form, "customActions")).Enabled, "read-only operation keeps snapshot browsing available and mutations disabled");
            Require((bool)Call(form, "TryDeactivatePage"), "read-only snapshot can be left without touching mutable service");
            files.Reset(); search.Text = "no-match-while-reading"; Call(form, "ApplyPendingSearch", null, EventArgs.Empty);
            Require(files.Reads == 0 && grid.Rows.Cast<DataGridViewRow>().All(r => !r.Visible), "read-only snapshot filtering never touches file service");
            search.Text = String.Empty; Call(form, "ApplyPendingSearch", null, EventArgs.Empty); Call(form, "SetReadOnlyOperation", false);
            Require(!grid.ReadOnly && ((Control)Field(form, "customActions")).Enabled, "read-only completion restores editing availability");

            service.SetValue(caps[0].Id, next); ModelEditBatchPlan plan = service.CreatePlan();
            string path = plan.FileChanges[0].FilePath; byte[] original = File.ReadAllBytes(path);
            byte[] altered = (byte[])original.Clone(); altered[altered.Length - 1] ^= 1; File.WriteAllBytes(path, altered);
            files.Reset(); ModelBatchOperationResult refused = service.ApplyPendingPlan();
            Require(!refused.Succeeded && files.Writes == 0 && Hash(File.ReadAllBytes(path)) == Hash(altered), "preview-to-apply external change is refused without writes");
            File.WriteAllBytes(path, original); service.DiscardDraft();

            service.SetValue(caps[0].Id, next);
            Call(form, "BeginModelPreview", false); PumpBusy(form);
            plan = (ModelEditBatchPlan)Field(form, "plan");
            Require(plan != null && plan.FileChanges.Count == 1, "actual UI preview prepares one changed Model file");
            files.AllowWrites = true; files.FailRows = true;
            Call(form, "ApplyPlan", null, EventArgs.Empty); PumpBusy(form);
            string message = ((Label)Field(form, "status")).Text;
            Require(plan.FileChanges.All(c => Hash(File.ReadAllBytes(c.FilePath)) == c.OutputFingerprint), "real transaction committed expected bytes before injected reload failure");
            Require(message.Contains("状态重读失败") && message.Contains("injected rows reload"), "post-commit reload error remains visible alongside transaction result");
            Require(grid.ReadOnly && (bool)Field(form, "rowsRefreshFailed") && !((Button)Field(form, "apply")).Enabled, "failed reload leaves old matrix read-only and invalidates old plan");
            files.FailRows = false; Call(form, "BeginRefreshRows"); PumpBusy(form);
            Require(!(bool)Field(form, "rowsRefreshFailed") && !grid.ReadOnly && Cached(form).Single(v => v.CapabilityId == caps[0].Id).CurrentValue == next,
                "retry publishes current bytes and re-enables editing");
            ModelBatchOperationResult restored = service.RestoreOriginal();
            Require(restored.Succeeded && Hash(File.ReadAllBytes(path)) == Hash(original), "original-value restoration still returns changed Model file byte-exactly");
            Require(!form.Visible, "all controls remained hidden");
        }
        finally { form.Dispose(); viewport.Dispose(); }
    }

    private sealed class NoGame : IGameProcessInspector { public bool IsRunning(string path) { return false; } }
    private static object Viewport(DataGridView grid)
    {
        var parents = new List<object>();
        for (Control parent = grid; parent != null; parent = parent.Parent)
            parents.Add(new { type = parent.GetType().Name, name = parent.Name, size = parent.Size.ToString(),
                client_size = parent.ClientSize.ToString(), bounds = parent.Bounds.ToString(),
                visible = parent.Visible, handle = parent.IsHandleCreated, dock = parent.Dock.ToString() });
        return new { phase = "before scroll anchor", grid_size = grid.Size.ToString(),
            client_size = grid.ClientSize.ToString(), display_rectangle = grid.DisplayRectangle.ToString(),
            displayed_row_count = grid.DisplayedRowCount(false), column_headers_height = grid.ColumnHeadersHeight,
            row_count = grid.RowCount, column_count = grid.ColumnCount,
            first_displayed_row = grid.FirstDisplayedScrollingRowIndex, parents = parents };
    }
    private sealed class TrackedFiles : IModelFileOperations
    {
        private readonly PhysicalModelFileOperations inner = new PhysicalModelFileOperations();
        internal int Reads, Writes;
        internal bool AllowWrites, FailRows;
        internal void Reset() { Reads = Writes = 0; }
        public bool FileExists(string path) { return inner.FileExists(path); }
        public byte[] ReadAllBytes(string path)
        {
            Reads++;
            if (FailRows && new StackTrace().GetFrames().Any(f => f.GetMethod().Name == "ReadInitialRows"))
                throw new IOException("injected rows reload");
            return inner.ReadAllBytes(path);
        }
        private void Write() { Writes++; if (!AllowWrites) throw new InvalidOperationException("Unexpected write during draft-only checks"); }
        public void WriteAllBytes(string p, byte[] b) { Write(); inner.WriteAllBytes(p, b); }
        public void WriteAllText(string p, string s) { Write(); inner.WriteAllText(p, s); }
        public void CreateDirectory(string p) { Write(); inner.CreateDirectory(p); }
        public void DeleteFile(string p) { Write(); inner.DeleteFile(p); }
        public bool ReplaceContentsIfUnchanged(string p, string s, string t, byte[] b) { Write(); return inner.ReplaceContentsIfUnchanged(p, s, t, b); }
    }
    private static ModelValidationCapability[] Capabilities(DataGridViewCell c) { return c.Tag == null ? new ModelValidationCapability[0] : ((IEnumerable)Field(c.Tag, "TargetCapabilities")).Cast<ModelValidationCapability>().ToArray(); }
    private static int? AllowedNext(DataGridViewCell c) { int current; if (!Int32.TryParse(Convert.ToString(c.Value), out current)) return null; return new[] { current + 1, 1, 10, 100, 0 }.Where(v => v != current && Capabilities(c).All(x => x.IsValueAllowed(v))).Select(v => (int?)v).FirstOrDefault(); }
    private static IEnumerable<ModelBatchValueSnapshot> Cached(object form) { return ((IDictionary)Field(form, "currentSnapshots")).Values.Cast<ModelBatchValueSnapshot>(); }
    private static bool SameRows(DataGridView grid, DataGridViewRow[] rows) { return grid.Rows.Cast<DataGridViewRow>().SequenceEqual(rows); }
    private static string CellKey(DataGridViewCell c) { return c == null ? null : Convert.ToString(Field(c.OwningRow.Tag, "RelativePath")) + "|" + Field(c.OwningRow.Tag, "Section") + "|" + Field(c.OwningRow.Tag, "ObjectName") + "|" + c.OwningColumn.Name; }
    private static string[] SelectedKeys(DataGridView grid) { return grid.SelectedCells.Cast<DataGridViewCell>().Select(CellKey).OrderBy(s => s, StringComparer.Ordinal).ToArray(); }
    private static object Field(object o, string n) { return o.GetType().GetField(n, Private).GetValue(o); }
    private static object Call(object o, string n, params object[] args) { return o.GetType().GetMethod(n, Private | BindingFlags.Public).Invoke(o, args); }
    private static bool Integer(object value) { int n; return Int32.TryParse(Convert.ToString(value), out n); }
    private static void PumpBusy(Form form) { var m = product.GetType("ZeusTweaker.UiOperationRunner").GetMethod("IsBusy", BindingFlags.Static | BindingFlags.NonPublic); var sw = Stopwatch.StartNew(); while ((bool)m.Invoke(null, new object[] { form })) { Application.DoEvents(); Thread.Sleep(5); if (sw.Elapsed.TotalSeconds > 90) throw new TimeoutException("probe timed out"); } Application.DoEvents(); }
    private static Exception Unwrap(Exception error) { while (error is TargetInvocationException && error.InnerException != null) error = error.InnerException; return error; }
    private static void Require(bool ok, string name) { checks.Add(new { name = name, passed = ok }); if (!ok) { failed++; throw new InvalidDataException(name); } }
    private static string Hash(byte[] bytes) { using (var h = SHA256.Create()) return BitConverter.ToString(h.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant(); }
}
