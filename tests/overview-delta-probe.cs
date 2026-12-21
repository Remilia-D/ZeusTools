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
using System.Web.Script.Serialization;
using System.Windows.Forms;
using ZeusTweaker;

// report.json expected-candidate-sha256
// Actual OverviewStatusView and EditorThemeSession, hidden controls only. No target/game IO.
internal static class OverviewDeltaProbe
{
    private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private const BindingFlags Static = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
    private static readonly Assembly Product = typeof(ZeusApplicationService).Assembly;
    private static readonly List<object> Checks = new List<object>();
    private static readonly List<object> Measurements = new List<object>();
    [STAThread] private static int Main(string[] args)
    {
        string error = null, candidate = Hash(File.ReadAllBytes(Product.Location));
        try
        {
            if (args.Length != 2) throw new ArgumentException("report.json expected-candidate-sha256");
            if (File.Exists(args[0])) throw new IOException("Fresh report required");
            Require(candidate == args[1], "actual candidate hash matches input");
            Control.CheckForIllegalCrossThreadCalls = true;
            Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
            Run();
        }
        catch (Exception ex)
        {
            while (ex is TargetInvocationException && ex.InnerException != null) ex = ex.InnerException;
            error = ex.ToString();
        }
        if (args.Length == 2 && !File.Exists(args[0])) File.WriteAllText(args[0], new JavaScriptSerializer().Serialize(new {
            role = "overview-delta", passed = error == null, candidate_sha256 = candidate,
            checks_count = Checks.Count, checks = Checks, measurements = Measurements, error = error,
            scope = "Actual hidden overview controls and theme session; identical/new immutable values, text and color updates, additions/removals, ordering, group transfer, empty/unread transitions, resize/font/theme. No file targets, writes, visible UI or game. Hidden elapsed times are engineering observations, not screen-latency acceptance."
        }), new UTF8Encoding(false));
        Console.WriteLine((error == null ? "PASS" : "FAIL") + " overview-delta " + Checks.Count);
        if (error != null) Console.Error.WriteLine(error);
        return error == null ? 0 : 1;
    }

    private static void Run()
    {
        Type theme = Product.GetType("ZeusTweaker.EditorVisualTheme", true);
        theme.GetMethod("ApplyResolved", Static).Invoke(null, new object[] { false, false });
        using (var font = new Font("Microsoft YaHei UI", 9.5F))
        using (var largeFont = new Font("Microsoft YaHei UI", 14F))
        using (var host = new Form { ShowInTaskbar = false })
        using (var diagnosis = new TextBox())
        using (var view = (Control)Activator.CreateInstance(Product.GetType("ZeusTweaker.OverviewStatusView", true), Instance,
            null, new object[] { diagnosis, font }, null))
        using (var session = (IDisposable)Activator.CreateInstance(Product.GetType("ZeusTweaker.EditorThemeSession", true), Instance,
            null, new object[] { view, false }, null))
        {
            host.Controls.Add(view);
            view.Dock = DockStyle.None; view.Size = new Size(1100, 900); CreateHandles(view);
            Require(!host.Visible, "hidden control host is never shown");
            IList<PlayerFeatureStatus> values = SmallValues(); Bind(view, values);
            Control content = view.Controls.Find("OverviewFeatureStatusGrid", true).Single();
            Require(Cells(view).Count == 4 && content.Controls.Count == 6,
                "only four enabled main features render under two first-level headings");
            Require(Headings(view).SequenceEqual(new[] { "汉化与修复", "修改与扩展" }),
                "group order follows first-level navigation, not incoming feature order");
            Require(!diagnosis.Visible && !All(view).Any(control => control.Text == "隐藏版本说明"),
                "technical diagnosis and populated-grid version hint remain hidden");
            var original = Cells(view); var counter = new Counters(); counter.Attach(view);
            var timer = Stopwatch.StartNew();
            for (int i = 0; i < 40; i++) Bind(view, SmallValues());
            timer.Stop();
            Measurements.Add(new { phase = "40-identical-binds", elapsed_ms = timer.Elapsed.TotalMilliseconds,
                layout = counter.Layout, added = counter.Added, removed = counter.Removed, disposed = counter.Disposed,
                text_changed = counter.Text, geometry_changed = counter.Geometry });
            Require(counter.Layout == 0 && counter.Added == 0 && counter.Removed == 0 && counter.Disposed == 0 &&
                counter.Text == 0 && counter.Geometry == 0 && SameCells(original, Cells(view)),
                "new identical observation objects cause zero layout, allocation/disposal and text/bounds changes");

            values = SmallValues(); values[0] = State("storage-storehouse-capacity", PlayerFeatureState.Value, "256 单位");
            counter.Reset(); Bind(view, values);
            Require(SameCells(original, Cells(view)) && counter.Added == 0 && counter.Removed == 0 && counter.Disposed == 0,
                "one changed tier reuses every feature and group control");
            Require(counter.Text == 1 && Value(original["storage-storehouse-capacity"]).Text == "256 单位" &&
                original["storage-storehouse-capacity"].AccessibleName.EndsWith("：256 单位", StringComparison.Ordinal),
                "single tier update changes only its label and accessible state");
            Require(Copied(view).Select(state => state.StateText).SequenceEqual(values.Where(Shown).Select(state => state.StateText)),
                "copy menu source tracks latest observed values");

            Control renamed = original["trade-port-count"]; int shortHeight = renamed.Height;
            values[2] = Renamed("trade-port-count", new String('宽', 130), "Executable", PlayerFeatureState.Enabled, "启用");
            counter.Reset(); Bind(view, values);
            Require(Object.ReferenceEquals(renamed, Cells(view)["trade-port-count"]) && renamed.Height > shortHeight &&
                renamed.AccessibleName.StartsWith(new String('宽', 130), StringComparison.Ordinal),
                "renaming a stable feature reuses its cell and recomputes wrapping height");
            Require(counter.Added == 0 && counter.Disposed == 0, "rename does not recreate controls");

            values[2] = Renamed("trade-port-count", "分组迁移测试", "Localization", PlayerFeatureState.Enabled, "启用");
            Bind(view, values);
            Require(Object.ReferenceEquals(renamed, Cells(view)["trade-port-count"]) &&
                renamed.Top < content.Controls.Cast<Control>().Single(control => control.Name == "StatusGroup修改与扩展").Top,
                "same stable feature can move between first-level groups without stale placement");
            values = new List<PlayerFeatureStatus> {
                State("trade-port-count", PlayerFeatureState.Enabled, "启用"),
                State("storage-storehouse-capacity", PlayerFeatureState.Value, "256 单位"),
                State("Chinese", PlayerFeatureState.Disabled, "关闭"),
                State("Resolution", PlayerFeatureState.Value, "1920 × 1080"),
                State("Animation", PlayerFeatureState.Enabled, "启用") };
            Control removed = original["Chinese"], retained = original["Resolution"];
            counter.Reset(); Bind(view, values);
            var next = Cells(view);
            Require(next.Count == 4 && !next.ContainsKey("Chinese") && removed.IsDisposed && next.ContainsKey("Animation") &&
                Object.ReferenceEquals(retained, next["Resolution"]), "enable/disable diff removes only the disappearing row and adds the new row");
            Require(counter.ContentAdded == 1 && counter.ContentRemoved == 1 && counter.Disposed == 3,
                "one structural replacement changes one cell and disposes only its two labels");
            Control first = next["trade-port-count"], second = next["storage-storehouse-capacity"];
            Require(first.Top < second.Top || (first.Top == second.Top && first.Left < second.Left),
                "reordering observations updates feature order within a retained group");
            Require(Headings(view).SequenceEqual(new[] { "汉化与修复", "修改与扩展" }) && Fits(view),
                "structural diff retains correct first-level order and complete bounds");

            values[0] = State("trade-port-count", PlayerFeatureState.Partial, "部分启用");
            Bind(view, values);
            Require(Object.ReferenceEquals(first, Cells(view)["trade-port-count"]) &&
                Value(first).ForeColor == ThemeColor("NoticeText"), "partial observed state updates the retained value color");
            theme.GetMethod("ApplyResolved", Static).Invoke(null, new object[] { true, false });
            Require(view.BackColor == ThemeColor("CardBack") && Value(first).ForeColor == ThemeColor("NoticeText") &&
                All(view).OfType<Label>().Where(label => label.Name == "FeatureName").All(label => label.ForeColor == ThemeColor("Text")) && Fits(view),
                "retained controls follow night theme with correct partial color and complete geometry");
            values[0] = State("trade-port-count", PlayerFeatureState.Enabled, "启用"); Bind(view, values);
            Require(Value(first).ForeColor == ThemeColor("Accent"), "state color updates remain correct after a theme change");
            theme.GetMethod("ApplyResolved", Static).Invoke(null, new object[] { false, false });
            Require(Value(first).ForeColor == ThemeColor("Accent") && Fits(view), "retained state follows the return to light theme");

            Bind(view, new List<PlayerFeatureStatus>());
            Control placeholder = content.Controls.Cast<Control>().Single();
            Require(next.Values.All(control => control.IsDisposed) && placeholder.Name == "OverviewStatusPlaceholder" &&
                placeholder.Text == "当前没有已确认开启的主功能。", "observed empty snapshot disposes stale features and shows accurate empty state");
            counter.Reset(); Bind(view, new List<PlayerFeatureStatus>());
            Require(counter.Layout == 0 && counter.Added == 0 && counter.Disposed == 0 && counter.Text == 0,
                "repeated empty snapshot is also a no-op");
            Call(view, "Bind", null, "正在读取游戏状态…");
            Require(Object.ReferenceEquals(placeholder, content.Controls.Cast<Control>().Single()) &&
                placeholder.Text == "正在读取游戏状态…", "unread state reuses the placeholder and remains distinct from observed empty state");
            counter.Reset(); Call(view, "Bind", null, "正在读取游戏状态…");
            Require(counter.Layout == 0 && counter.Text == 0 && counter.Added == 0, "repeated unread hint is a no-op");

            object[] registry = ((IEnumerable)Product.GetType("ZeusTweaker.FeatureNavigationCatalog", true)
                .GetProperty("Entries", Static).GetValue(null, null)).Cast<object>().ToArray();
            values = registry.Select(entry => FromEntry(entry, PlayerFeatureState.Enabled, "启用", true)).ToList();
            Bind(view, values);
            Require(Cells(view).Count == values.Count(Shown) && Cells(view).Count > 40 && placeholder.IsDisposed,
                "complete current feature registry replaces placeholder without children/custom entries");
            var fullCells = Cells(view);
            int wideHeight = 0;
            foreach (int width in new[] { 390, 740, 1160 })
            {
                view.Width = width;
                Require(Fits(view) && SameCells(fullCells, Cells(view)), "resize preserves all row objects and complete bounds at width " + width);
                int columns = Cells(view).Values.Select(control => control.Left).Distinct().Count();
                Require(columns == (width == 390 ? 1 : width == 740 ? 2 : 3), "responsive columns update without another Bind at width " + width);
                if (width == 1160) wideHeight = (int)Property(view, "PreferredOverviewHeight");
            }
            view.Font = largeFont;
            Require((int)Property(view, "PreferredOverviewHeight") > wideHeight && Fits(view) && SameCells(fullCells, Cells(view)),
                "font increase refreshes cached row heights and fitting bounds without rebuilding");
            var bounds = content.Controls.Cast<Control>().Select(control => control.Bounds).ToArray();
            int measured = (int)Call(view, "MeasureOverviewHeight", 420);
            Require(measured > (int)Property(view, "PreferredOverviewHeight") &&
                bounds.SequenceEqual(content.Controls.Cast<Control>().Select(control => control.Bounds)),
                "alternate-width parent measurement does not reposition live controls");
            view.Width = 420;
            Require((int)Property(view, "PreferredOverviewHeight") == measured && Fits(view),
                "subsequent placement agrees with alternate-width measurement");
            view.Font = font; view.Width = 1160;
            Require((int)Property(view, "PreferredOverviewHeight") == wideHeight && Fits(view),
                "font and width restoration recomputes and restores compact height");
            counter.Detach();
        }
    }

    private static IList<PlayerFeatureStatus> SmallValues()
    {
        return new List<PlayerFeatureStatus> {
            State("storage-storehouse-capacity", PlayerFeatureState.Value, "128 单位"),
            State("Chinese", PlayerFeatureState.Enabled, "启用"),
            State("trade-port-count", PlayerFeatureState.Enabled, "启用"),
            State("Resolution", PlayerFeatureState.Value, "1920 × 1080"),
            State("production-farm", PlayerFeatureState.Value, "16 单位"),
            State("Animation", PlayerFeatureState.Disabled, "关闭"),
            State("custom:BUILDINGS", PlayerFeatureState.Enabled, "已修改") };
    }
    private static PlayerFeatureStatus State(string key, PlayerFeatureState state, string text)
    {
        object entry = Product.GetType("ZeusTweaker.FeatureNavigationCatalog", true).GetMethod("Find", Static).Invoke(null, new object[] { key });
        return FromEntry(entry, state, text, null);
    }
    private static PlayerFeatureStatus Renamed(string key, string name, string kind, PlayerFeatureState state, string text)
    {
        object entry = Activator.CreateInstance(Product.GetType("ZeusTweaker.FeatureNavigationEntry", true), Instance, null,
            new object[] { key, name, "", "Exe", "", "", kind, "", "" }, null);
        return FromEntry(entry, state, text, null);
    }
    private static PlayerFeatureStatus FromEntry(object entry, PlayerFeatureState state, string text, bool? enabled)
    {
        return (PlayerFeatureStatus)Activator.CreateInstance(typeof(PlayerFeatureStatus), Instance, null, new object[] { entry, state, text, enabled }, null);
    }
    private static bool Shown(PlayerFeatureStatus state)
    { return state.IsEnabled && String.IsNullOrEmpty(state.ParentKey) && !state.StableKey.StartsWith("custom:", StringComparison.Ordinal); }
    private static void Bind(Control view, IList<PlayerFeatureStatus> values) { Call(view, "Bind", values, "隐藏版本说明"); }
    private static Dictionary<string, Control> Cells(Control view)
    { return All(view).Where(control => control.Name.StartsWith("StatusFeature:", StringComparison.Ordinal)).ToDictionary(control => control.Name.Substring(14)); }
    private static string[] Headings(Control view)
    { return All(view).Where(control => control.Name.StartsWith("StatusGroup", StringComparison.Ordinal)).OrderBy(control => control.Top).Select(control => control.Text).ToArray(); }
    private static Label Value(Control cell) { return cell.Controls.OfType<Label>().Single(label => label.Name == "FeatureState"); }
    private static IList<PlayerFeatureStatus> Copied(Control view) { return (IList<PlayerFeatureStatus>)view.GetType().GetField("statuses", Instance).GetValue(view); }
    private static Color ThemeColor(string name) { return (Color)Product.GetType("ZeusTweaker.EditorVisualTheme", true).GetProperty(name, Static).GetValue(null, null); }
    private static bool SameCells(Dictionary<string, Control> left, Dictionary<string, Control> right)
    { return left.Count == right.Count && left.All(pair => right.ContainsKey(pair.Key) && Object.ReferenceEquals(pair.Value, right[pair.Key])); }
    private static bool Fits(Control view)
    {
        Control content = view.Controls.Find("OverviewFeatureStatusGrid", true).Single();
        return content.Controls.Cast<Control>().All(control => content.ClientRectangle.Contains(control.Bounds)) &&
            Cells(view).Values.All(cell => cell.Controls.Cast<Control>().All(label => cell.ClientRectangle.Contains(label.Bounds))) &&
            (int)Property(view, "PreferredOverviewHeight") == content.Height + view.Padding.Vertical;
    }
    private static IEnumerable<Control> All(Control control)
    { yield return control; foreach (Control child in control.Controls) foreach (Control nested in All(child)) yield return nested; }
    private static void CreateHandles(Control view) { foreach (Control control in All(view)) { IntPtr handle = control.Handle; } }
    private static object Call(object target, string name, params object[] args) { return target.GetType().GetMethod(name, Instance).Invoke(target, args); }
    private static object Property(object target, string name) { return target.GetType().GetProperty(name, Instance).GetValue(target, null); }
    private static void Require(bool passed, string name)
    { Checks.Add(new { name = name, passed = passed }); if (!passed) throw new InvalidOperationException(name); }
    private static string Hash(byte[] bytes) { using (SHA256 algorithm = SHA256.Create()) return BitConverter.ToString(algorithm.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant(); }

    private sealed class Counters
    {
        private readonly HashSet<Control> attached = new HashSet<Control>();
        internal int Layout, Added, Removed, Disposed, Text, Geometry, ContentAdded, ContentRemoved;
        internal void Attach(Control control)
        {
            if (!attached.Add(control)) return;
            control.Layout += LayoutEvent; control.ControlAdded += AddedEvent; control.ControlRemoved += RemovedEvent;
            control.Disposed += DisposedEvent; control.TextChanged += TextEvent;
            control.SizeChanged += GeometryEvent; control.LocationChanged += GeometryEvent;
            foreach (Control child in control.Controls) Attach(child);
        }
        internal void Reset() { Layout = Added = Removed = Disposed = Text = Geometry = ContentAdded = ContentRemoved = 0; }
        internal void Detach()
        {
            foreach (Control control in attached)
            {
                control.Layout -= LayoutEvent; control.ControlAdded -= AddedEvent; control.ControlRemoved -= RemovedEvent;
                control.Disposed -= DisposedEvent; control.TextChanged -= TextEvent;
                control.SizeChanged -= GeometryEvent; control.LocationChanged -= GeometryEvent;
            }
            attached.Clear();
        }
        private void LayoutEvent(object sender, LayoutEventArgs e) { Layout++; }
        private void AddedEvent(object sender, ControlEventArgs e) { Added++; if (((Control)sender).Name == "OverviewFeatureStatusGrid") ContentAdded++; Attach(e.Control); }
        private void RemovedEvent(object sender, ControlEventArgs e) { Removed++; if (((Control)sender).Name == "OverviewFeatureStatusGrid") ContentRemoved++; }
        private void DisposedEvent(object sender, EventArgs e) { Disposed++; }
        private void TextEvent(object sender, EventArgs e) { Text++; }
        private void GeometryEvent(object sender, EventArgs e) { Geometry++; }
    }
}
