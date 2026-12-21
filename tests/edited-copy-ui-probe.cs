using System;
using System.Collections;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using ZeusTweaker;

// Actual candidate, latest exported Page rows; no target files, visible window or game launch.
internal static class EditedCopyUiProbe
{
    private const BindingFlags Members = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private const BindingFlags Statics = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
    private static readonly Assembly Product = typeof(ZeusApplicationService).Assembly;
    private static readonly List<object> Checks = new List<object>();
    private static readonly List<object> Observations = new List<object>();
    private static Dictionary<string, object>[] expected;
    private static Dictionary<string, object> entries;
    private const string BackupDetail = "首次备份时间：2026-10-21 10:20:30；已保存当时已有的修改。";
    private const string MissingReason = "缺少完整的首次备份：Model\\Zeus_Model_Normal.txt；无法证明使用前状态。";

    [STAThread] private static int Main(string[] args)
    {
        Exception error = null; string candidate = null, expectedHash = null;
        try
        {
            if (args.Length != 4) throw new ArgumentException("candidate report candidate-sha256 expected-copy-json");
            candidate = Hash(File.ReadAllBytes(Product.Location));
            Check(candidate == args[2] && Hash(File.ReadAllBytes(args[0])) == candidate, "actual loaded candidate identity");
            byte[] bytes = File.ReadAllBytes(args[3]); expectedHash = Hash(bytes);
            var data = (Dictionary<string, object>)new JavaScriptSerializer().DeserializeObject(Encoding.UTF8.GetString(bytes));
            Check((string)data["page_id"] == "page_1012e48a5ca48191808a28d3abf99138" && Convert.ToInt32(data["sequence"]) == 360,
                "expected copy comes from edited Page sequence 360");
            expected = ((object[])data["rows"]).Cast<Dictionary<string, object>>().ToArray();
            Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
            Control.CheckForIllegalCrossThreadCalls = true;
            Run();
        }
        catch (Exception e) { while (e is TargetInvocationException && e.InnerException != null) e = e.InnerException; error = e; }
        if (args.Length == 4) File.WriteAllText(args[1], new JavaScriptSerializer().Serialize(new {
            passed = error == null, candidate_sha256 = candidate, expected_copy_sha256 = expectedHash,
            checks_count = Checks.Count, checks = Checks, observations = Observations,
            error = error == null ? null : error.ToString(),
            scope = "141 stable Page rows against actual candidate catalog and hidden UI; child copy remains name-only; two renames, QOL retention, recovery dynamic details and representative layout. No target IO or visible/game acceptance."
        }), new UTF8Encoding(false));
        Console.WriteLine(error == null ? "PASS edited copy UI " + Checks.Count : error.ToString());
        return error == null ? 0 : 1;
    }

    private static void Run()
    {
        Check(expected.Length == 141 && expected.Select(r => Text(r, "reference")).Distinct().Count() == 141 &&
            expected.Select(r => Text(r, "key")).Distinct().Count() == 141, "141 unique stable references and keys");
        entries = ((IEnumerable)Type("FeatureNavigationCatalog").GetProperty("Entries", Statics).GetValue(null, null))
            .Cast<object>().ToDictionary(e => (string)Property(e, "StableKey"), StringComparer.Ordinal);
        Check(entries.Count == 140, "138 prior navigation items plus two QOL items");
        foreach (var row in expected)
        {
            string key = Text(row, "key"), reference = Text(row, "reference");
            if (Text(row, "kind") == "Recovery")
            {
                object action = RecoveryAction(key);
                Check((string)Static("RecoveryMaintenanceCatalog", "Name", action) == Text(row, "name") &&
                    (string)Static("RecoveryMaintenanceCatalog", "Description", action) == Text(row, "description") &&
                    (string)Static("RecoveryMaintenanceCatalog", "Notice", action) == Text(row, "notice"), reference + " recovery three-column copy");
                continue;
            }
            object entry; Check(entries.TryGetValue(key, out entry) && (string)Property(entry, "DisplayName") == Text(row, "name") &&
                (string)Property(entry, "PageId") == Text(row, "page") && (string)Property(entry, "Group") == Text(row, "group") &&
                (string)Property(entry, "Kind") == Text(row, "kind") && (string)Property(entry, "ParentKey") == Text(row, "parent") &&
                (Text(row, "parent").Length > 0 || (string)Property(entry, "Description") == Text(row, "description") &&
                    (string)Property(entry, "ImportantNotice") == Text(row, "notice")), reference + " mapped visible copy and unchanged placement");
        }
        foreach (string key in new[] { "KeyboardRemapping", "CityExport" })
        {
            string name = key == "KeyboardRemapping" ? "自定义键位绑定" : "城市全景图导出";
            object entry = entries[key];
            Check((string)Property(entry, "DisplayName") == name && (string)Property(entry, "PageId") == "Localization" &&
                (string)Property(entry, "Group") == "便捷功能" && !String.IsNullOrWhiteSpace((string)Property(entry, "Description")) &&
                !String.IsNullOrWhiteSpace((string)Property(entry, "ImportantNotice")), "later QOL feature retained " + key);
        }
        var statuses = ((IEnumerable)Static("PlayerVersionStatusPresentation", "DescribeFeatures", new object[] { null, null, null, null, null, null }))
            .Cast<PlayerFeatureStatus>().ToDictionary(s => s.StableKey);
        foreach (string key in new[] { "panhellenic-competition", "model:single:housing-crime-off" })
        {
            string name = Text(expected.Single(r => Text(r, "key") == key), "name");
            Check(statuses[key].DisplayName == name && ((IEnumerable)Static("FeatureNavigationCatalog", "Search", name)).Cast<object>()
                .Any(e => (string)Property(e, "StableKey") == key), "rename propagates to overview and global search " + key);
        }
        Check((string)Property(Static("ExecutableFeatureUiPresentation", "Find", "panhellenic-competition"), "DisplayName") == "泛希腊竞赛修改",
            "EXE legacy presentation uses edited competition name");
        var definitions = (IEnumerable)Static("ModelQuickToggleService", "CreateDefinitions");
        var modelGroups = ((IEnumerable)Static("ModelEditorUiCatalog", "BuildQuickToggleGroups", definitions)).Cast<object>();
        Check((string)Field(modelGroups.Single(g => (string)Field(g, "Id") == "single:housing-crime-off"), "Name") == "不会发生动乱",
            "Model legacy presentation uses edited unrest name");
        var files = new RejectFiles();
        var app = new ZeusApplicationService(Path.Combine(Path.GetTempPath(), "zeus-edited-copy-unused"), files, new NoGame());
        CheckGameplay(app);
        CheckLocalization(app);
        CheckRecovery();
        Check(files.Calls == 0, "copy and hidden layout never access target files");
    }

    private static void CheckGameplay(ZeusApplicationService app)
    {
        // Empty observation only affects state badges; every row is built by the real candidate registry.
        Type snapshotType = Type("GameplayAdjustmentPage").GetNestedType("Snapshot", BindingFlags.NonPublic);
        object snapshot = Activator.CreateInstance(snapshotType, true);
        using (var host = new Form())
        using (var page = (Control)New("GameplayAdjustmentPage", app, snapshot))
        {
            host.Controls.Add(page); host.ClientSize = new Size(1440, 800); Pump(host);
            IDictionary rows = (IDictionary)Field(page, "rows");
            Check(rows.Count == 127, "all 127 gameplay parent and child rows preserved");
            foreach (var expectedRow in expected.Where(r => Text(r, "page") == "Exe"))
            {
                string key = Text(expectedRow, "key"); object row = rows[key]; bool child = Text(expectedRow, "parent").Length > 0;
                Check(((Label)Field(row, "Name")).Text == Text(expectedRow, "name") &&
                    ((Label)Field(row, "Description")).Text == (child ? String.Empty : Text(expectedRow, "description")) &&
                    ((Label)Field(row, "Notice")).Text == (child ? String.Empty : Text(expectedRow, "notice")),
                    Text(expectedRow, "reference") + " actual gameplay row copy");
            }
            Call(page, "FocusFeature", "production-fast-gardener"); Pump(host);
            Check(OwnVisible((Control)Field(rows["production-fast-gardener"], "Card")) &&
                !OwnVisible((Control)Field(rows["production-fast-gardener"], "Description")) &&
                !OwnVisible((Control)Field(rows["production-fast-gardener"], "Notice")), "expanded child remains name-only");
            Call(page, "ApplyFeatureFilter", "不会发生动乱", false, false); Pump(host);
            Check((bool)Field(rows["model:single:housing-crime-off"], "Visible") &&
                rows.Values.Cast<object>().Count(r => (bool)Field(r, "Visible")) == 1, "gameplay search locates renamed unrest");
            Call(page, "ApplyFeatureFilter", "泛希腊竞赛修改", false, false); Pump(host);
            Check((bool)Field(rows["panhellenic-competition"], "Visible") &&
                rows.Values.Cast<object>().Count(r => (bool)Field(r, "Visible")) == 1, "gameplay search locates renamed competition");
            Call(page, "ApplyFeatureFilter", String.Empty, false, false);
            foreach (int width in new[] { 520, 1480 })
            {
                host.ClientSize = new Size(width, 800); Pump(host); Call(page, "LayoutRows"); Pump(host);
                foreach (string key in new[] { "all-industry-fast", "sanctuary-no-prayer-interval", "panhellenic-competition", "production-fast-gardener" })
                    Check(LabelsFit((Control)Field(rows[key], "Card")), "edited row text fits " + key + " at " + width);
            }
            const string pauseId = "load-pause-after-load";
            object pauseRow = rows[pauseId], pending = Property(app, "PendingChanges");
            Button upgrade = (Button)Field(pauseRow, "UpgradePause");
            var states = new Dictionary<string, ExecutablePatchState> { { pauseId, ExecutablePatchState.Applied } };
            var variants = new Dictionary<string, string> { { pauseId, "enabled" } };
            var legacy = (ExecutablePatchInspection)New("ExecutablePatchInspection", "unused", new string('0', 64), true,
                "offline UI routing observation", states, variants, null, null, new[] { pauseId });
            snapshotType.GetField("Executable", Members).SetValue(snapshot, legacy);
            Call(pending, "ObserveExecutable", legacy); Call(page, "RenderStates"); Pump(host);
            Check(OwnVisible(upgrade) && upgrade.Enabled && upgrade.Text == "更新暂停修复" && !(bool)Property(pending, "HasChanges"),
                "legacy pause exposes an explicit upgrade without staging automatically");
            Check(((string)Static("ExecutableFeatureUiPresentation", "DescribeCompactCurrentState", Field(pauseRow, "Executable"), legacy)).Contains("旧版暂停"),
                "legacy pause presentation explains existing limited coverage");
            foreach (int width in new[] { 520, 1480 })
            {
                host.ClientSize = new Size(width, 800); Pump(host); Call(page, "LayoutRows"); Pump(host);
                Check(LabelsFit((Control)Field(pauseRow, "Card")), "legacy pause upgrade fits at " + width);
            }
            typeof(Button).GetMethod("OnClick", Members).Invoke(upgrade, new object[] { EventArgs.Empty }); Pump(host);
            Check((bool)Call(pending, "IsFeaturePending", pauseId) && (string)Call(pending, "GetExecutableTarget", pauseId) == "enabled" &&
                !upgrade.Enabled && upgrade.Text == "已加入待执行", "same enabled target stages legacy upgrade exactly once");
            Call(pending, "DiscardAll"); Pump(host);
            Check(!(bool)Property(pending, "HasChanges") && upgrade.Enabled && OwnVisible(upgrade), "discard restores legacy upgrade action");
            ((CheckBox)Field(pauseRow, "Target")).Checked = false; Pump(host);
            Check((string)Call(pending, "GetExecutableTarget", pauseId) == "original" && !OwnVisible(upgrade),
                "turning legacy pause off stages only disable and hides upgrade");
            Call(pending, "DiscardAll");
            var current = (ExecutablePatchInspection)New("ExecutablePatchInspection", "unused", new string('1', 64), true,
                "offline UI routing observation", states, variants, null, null, new string[0]);
            snapshotType.GetField("Executable", Members).SetValue(snapshot, current);
            Call(pending, "ObserveExecutable", current); Call(page, "RenderStates"); Pump(host);
            Check(!OwnVisible(upgrade) && !(bool)Property(pending, "HasChanges"), "current pause never offers redundant upgrade");
        }
    }

    private static void CheckLocalization(ZeusApplicationService app)
    {
        using (var owner = (Form)New("MainForm", new object[] { null }))
        using (var host = new Form())
        using (var page = (Control)New("UnifiedLocalizationPage", owner, app.TargetDirectory, null, null))
        {
            host.Controls.Add(page); host.ClientSize = new Size(1000, 800); Pump(host);
            foreach (var row in expected.Where(r => Text(r, "kind") == "Localization"))
            {
                Control card = Find(page, "FeatureRow" + Text(row, "key"));
                Check(((Label)Field(card, "title")).Text == Text(row, "name") &&
                    ((Label)Field(card, "description")).Text == Text(row, "description") &&
                    ((Label)Field(card, "notice")).Text == Text(row, "notice"), Text(row, "reference") + " actual localization row copy");
            }
            foreach (string key in new[] { "KeyboardRemapping", "CityExport" })
                Check(Find(page, "FeatureRow" + key) != null, "QOL control remains installed " + key);
            foreach (int width in new[] { 520, 1480 })
            {
                host.ClientSize = new Size(width + 50, 800); Call(page, "ResizeContent", width); Pump(host);
                Check(LabelsFit(Find(page, "FeatureRowEntityCapacity")) && LabelsFit(Find(page, "FeatureRowUncapped")),
                    "edited localization text fits " + width);
            }
        }
    }

    private static void CheckRecovery()
    {
        foreach (bool missing in new[] { false, true })
        using (Form dialog = CreateRecovery(missing))
        {
            foreach (var row in expected.Where(r => Text(r, "kind") == "Recovery"))
            {
                string action = RecoveryAction(Text(row, "key")).ToString();
                string description = Text(row, "description") + (!missing && action == "RestoreBeforeUse" ? Environment.NewLine + BackupDetail : String.Empty);
                Check(Find(dialog, "RecoveryName_" + action).Text == Text(row, "name") &&
                    Find(dialog, "RecoveryDescription_" + action).Text == description &&
                    Find(dialog, "RecoveryNotice_" + action).Text == Text(row, "notice"), Text(row, "reference") + " recovery row copy, missing=" + missing);
            }
            Button before = (Button)Find(dialog, "PreviewRecovery_RestoreBeforeUse");
            Check(before.Enabled == !missing && Find(dialog, "RecoveryUnavailable_RestoreBeforeUse").Text == (missing ? MissingReason : String.Empty),
                "backup availability and exact missing reason retained " + missing);
            if (missing)
            {
                typeof(Button).GetMethod("OnClick", Members).Invoke(before, new object[] { EventArgs.Empty });
                Check(Property(dialog, "SelectedAction").ToString() == "None" && dialog.DialogResult != DialogResult.OK,
                    "disabled missing-backup action cannot request recovery");
            }
            Font initial = dialog.Font;
            foreach (float size in new[] { 9.5F, 13F })
            using (var font = new Font("Microsoft YaHei UI", size))
            {
                dialog.Font = font; dialog.ClientSize = new Size(size > 10 ? 480 : 700, 360); Pump(dialog);
                Control canvas = Find(dialog, "RecoveryOptionsCanvas");
                Control[] rows = canvas.Controls.Cast<Control>().OrderBy(c => c.Top).ToArray();
                Check(rows.All(LabelsFit) && rows.All(r => canvas.ClientRectangle.Contains(r.Bounds)) &&
                    !rows.Any(a => rows.Any(b => a != b && a.Bounds.IntersectsWith(b.Bounds))) && canvas.Height - rows.Last().Bottom <= 12,
                    "recovery edited paragraphs and dynamic details fit " + size + "/" + missing);
                Observations.Add(new { missing_backup = missing, font_points = size, width = dialog.ClientSize.Width, content_height = canvas.Height });
                dialog.Font = initial;
            }
        }
    }

    private static Form CreateRecovery(bool missing)
    {
        Type optionType = Type("RecoveryMaintenanceOption");
        Array options = Array.CreateInstance(optionType, 3); int index = 0;
        foreach (string key in new[] { "recovery:before-use", "recovery:keep-localization", "recovery:original" })
        {
            bool first = index == 0;
            options.SetValue(New("RecoveryMaintenanceOption", RecoveryAction(key), !missing && first ? BackupDetail : null,
                !(missing && first), missing && first ? MissingReason : null), index++);
        }
        return (Form)New("RecoveryMaintenanceDialog", options, null);
    }
    private static object RecoveryAction(string key)
    {
        string action = key == "recovery:before-use" ? "RestoreBeforeUse" : key == "recovery:keep-localization" ? "KeepLocalizationAndRepairs" :
            key == "recovery:original" ? "RestoreOriginal" : null;
        if (action == null) throw new InvalidDataException("Unknown recovery key " + key);
        return Enum.Parse(Type("RecoveryMaintenanceAction"), action);
    }
    private static bool LabelsFit(Control row)
    {
        foreach (Control control in row.Controls)
        {
            if (!OwnVisible(control) || String.IsNullOrEmpty(control.Text) || !(control is Label || control is Button)) continue;
            if (!row.ClientRectangle.Contains(control.Bounds)) return false;
            Label label = control as Label;
            if (label != null && TextRenderer.MeasureText(label.Text, label.Font,
                new Size(Math.Max(1, label.Width - label.Padding.Horizontal), Int32.MaxValue),
                TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix).Height + label.Padding.Vertical > label.Height) return false;
            if (control is Button && (control.Width < control.GetPreferredSize(Size.Empty).Width || control.Height < control.GetPreferredSize(Size.Empty).Height)) return false;
        }
        return true;
    }
    private static Type Type(string name) { return Product.GetType("ZeusTweaker." + name, true); }
    private static object New(string name, params object[] args) { return Activator.CreateInstance(Type(name), Members, null, args, null); }
    private static object Static(string name, string method, params object[] args) { return Type(name).GetMethod(method, Statics).Invoke(null, args); }
    private static object Call(object value, string name, params object[] args) { return value.GetType().GetMethod(name, Members).Invoke(value, args); }
    private static object Property(object value, string name) { return value.GetType().GetProperty(name, Members).GetValue(value, null); }
    private static object Field(object value, string name) { return value.GetType().GetField(name, Members).GetValue(value); }
    private static string Text(Dictionary<string, object> row, string name) { return (string)row[name]; }
    private static Control Find(Control value, string name) { return value.Name == name ? value : value.Controls.Find(name, true).SingleOrDefault(); }
    private static bool OwnVisible(Control value) { return (bool)typeof(Control).GetMethod("GetState", Members).Invoke(value, new object[] { 2 }); }
    private static void Pump(Control value) { IntPtr handle = value.Handle; foreach (Control c in value.Controls) Pump(c); value.PerformLayout(); Application.DoEvents(); }
    private static string Hash(byte[] value) { using (var sha = SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(value)).Replace("-", "").ToLowerInvariant(); }
    private static void Check(bool ok, string name) { Checks.Add(new { name = name, passed = ok }); if (!ok) throw new InvalidDataException(name); }
    private sealed class NoGame : IGameProcessInspector { public bool IsRunning(string path) { return false; } }
    private sealed class RejectFiles : IModelFileOperations
    {
        internal int Calls; private void Reject() { Calls++; throw new InvalidOperationException("Unexpected target IO"); }
        public bool FileExists(string p) { Reject(); return false; } public byte[] ReadAllBytes(string p) { Reject(); return null; }
        public void WriteAllBytes(string p, byte[] b) { Reject(); } public void WriteAllText(string p, string s) { Reject(); }
        public void CreateDirectory(string p) { Reject(); } public void DeleteFile(string p) { Reject(); }
        public bool ReplaceContentsIfUnchanged(string p, string h, string t, byte[] b) { Reject(); return false; }
    }
}
