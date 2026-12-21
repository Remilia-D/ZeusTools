using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Win32;

// argv: candidate.dll report.json expected-sha256
// Hidden synthetic controls only. No preference-registry reads/writes or Windows-theme changes.
internal static class NightThemeProbe
{
    private const BindingFlags Static = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
    private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private static Assembly product;
    private static Type theme, mode, scopeType;
    private static readonly List<object> checks = new List<object>();
    private static int failed;

    [STAThread]
    private static int Main(string[] args)
    {
        string hash = null, error = null;
        try
        {
            if (args.Length != 3) throw new ArgumentException("candidate.dll report.json expected-sha256");
            using (SHA256 sha = SHA256.Create())
                hash = BitConverter.ToString(sha.ComputeHash(File.ReadAllBytes(args[0]))).Replace("-", "").ToLowerInvariant();
            Require(hash == args[2], "actual candidate SHA matches requested assembly");
            product = Assembly.LoadFrom(Path.GetFullPath(args[0]));
            theme = product.GetType("ZeusTweaker.EditorVisualTheme", true);
            mode = product.GetType("ZeusTweaker.EditorThemeMode", true);
            scopeType = product.GetType("ZeusTweaker.EditorThemeSession", true);
            Control.CheckForIllegalCrossThreadCalls = true;
            CheckStrategy();
            CheckControls();
        }
        catch (Exception failure)
        {
            error = Unwrap(failure).ToString();
            if (failed == 0) { failed++; checks.Add(new { name = "probe completion", passed = false }); }
        }
        if (args.Length == 3)
            File.WriteAllText(args[1], new JavaScriptSerializer().Serialize(new
            {
                role = "night-theme", passed = failed == 0, candidate_sha256 = hash, checks_count = checks.Count,
                failed = failed, checks = checks, error = error,
                scope = "Pure preference serialization/system-theme resolution; hidden forms, dynamic descendants, grid formatting, menus, managed dialogs, native message marshaling and subscription disposal. No real preference registry access, Windows-theme modification, game files or visible UI."
            }), new UTF8Encoding(false));
        Console.WriteLine((failed == 0 ? "PASS" : "FAIL") + " night theme: " + checks.Count + " checks");
        if (error != null) Console.Error.WriteLine(error);
        return failed == 0 ? 0 : 1;
    }
    private static void CheckStrategy()
    {
        object system = Enum.Parse(mode, "System"), light = Enum.Parse(mode, "Light"), dark = Enum.Parse(mode, "Dark");
        Require(Call("ParsePreference", new object[] { null }).Equals(system) &&
            Call("ParsePreference", "invalid").Equals(system), "missing and invalid preference defaults to follow system");
        foreach (object value in new[] { system, light, dark })
        {
            string serialized = (string)Call("SerializePreference", value);
            Require(Call("ParsePreference", serialized).Equals(value), "preference stable roundtrip " + serialized);
        }
        Require(!(bool)Call("ResolveDark", system, null, false) &&
            !(bool)Call("ResolveDark", system, "0", false), "Windows 7 missing key and malformed value fall back to light");
        Require((bool)Call("ResolveDark", system, 0, false) && !(bool)Call("ResolveDark", system, 1, false),
            "follow system interprets AppsUseLightTheme DWORD");
        Require(!(bool)Call("ResolveDark", light, 0, false) && (bool)Call("ResolveDark", dark, 1, false),
            "manual light and dark override the system preference");
        Require(!(bool)Call("ResolveDark", dark, 0, true), "high contrast overrides explicit dark without changing preference");
    }
    private static void CheckControls()
    {
        Call("ApplyResolved", false, false);
        int subscribersBefore = Subscribers();
        object session = null;
        Form root = null, pending = null, restore = null;
        try
        {
            root = new Form { Size = new Size(680, 480), BackColor = ColorOf("PageBack"), ForeColor = ColorOf("Text") };
            var surface = NewControl("ModernSurface"); surface.Size = new Size(540, 400); root.Controls.Add(surface);
            var muted = new Label { Text = "读取到的状态", ForeColor = ColorOf("MutedText"), BackColor = ColorOf("CardBack") };
            surface.Controls.Add(muted);
            var toggle = (Button)NewControl("ModernButton"); toggle.Text = "已开启";
            SetEnum(toggle, "Kind", "Segment"); Set(toggle, "Selected", true); surface.Controls.Add(toggle);
            var choice = (ComboBox)NewControl("CompactChoiceComboBox");
            choice.Items.AddRange(new object[] { "原版", "2 倍", "4 倍" }); choice.SelectedIndex = 1;
            int selectedEvents = 0; choice.SelectedIndexChanged += delegate { selectedEvents++; };
            surface.Controls.Add(choice);
            var grid = new DataGridView { AllowUserToAddRows = false, Size = new Size(480, 180) };
            grid.Columns.Add("value", "数值"); grid.Rows.Add("120");
            Call("StyleGrid", grid); surface.Controls.Add(grid);
            Color oldDraft = ColorOf("AccentSoft"), oldMuted = ColorOf("MutedText");
            var menu = new ContextMenuStrip(); menu.Items.Add("恢复说明"); toggle.ContextMenuStrip = menu;
            var disclosure = (Button)NewControl("ModernButton"); disclosure.Text = "子项 39";
            SetEnum(disclosure, "Kind", "Disclosure"); SetEnum(disclosure, "Icon", "ArrowRight");
            surface.Controls.Add(disclosure);
            var handle = root.Handle;
            int refreshes = 0, callbackThread = -1; bool injectedDark = false;
            int uiThread = Thread.CurrentThread.ManagedThreadId;
            Action refresh = delegate { refreshes++; callbackThread = Thread.CurrentThread.ManagedThreadId; Call("ApplyResolved", injectedDark, false); };
            session = Activator.CreateInstance(scopeType, Instance, null, new object[] { root, true, refresh }, CultureInfo.InvariantCulture);
            Require(!root.Visible && Subscribers() == subscribersBefore + 1 && (bool)Get(session, "ObservesSystem"),
                "hidden root owns exactly one theme and system event subscription");
            Call("ApplyResolved", true, false);
            Require(root.BackColor.ToArgb() == ColorOf("PageBack").ToArgb() &&
                surface.BackColor.ToArgb() == ColorOf("CardBack").ToArgb() &&
                ((Color)Get(surface, "FillColor")).ToArgb() == ColorOf("CardBack").ToArgb(), "root and painted panel switch to night backgrounds");
            Require(muted.ForeColor.ToArgb() == ColorOf("MutedText").ToArgb(), "secondary text retains its semantic tone");
            Require(choice.SelectedIndex == 1 && selectedEvents == 0 && grid.Rows[0].Cells[0].Value.Equals("120"),
                "theme switch leaves choices and table values unchanged");
            Require(grid.BackgroundColor.ToArgb() == ColorOf("CardBack").ToArgb() &&
                grid.ColumnHeadersDefaultCellStyle.ForeColor.ToArgb() == ColorOf("Text").ToArgb() &&
                grid.DefaultCellStyle.SelectionForeColor.ToArgb() == ColorOf("PrimaryText").ToArgb(), "grid body headers and selected text use night palette");
            var formatted = new DataGridViewCellFormattingEventArgs(0, 0, "120", typeof(string),
                new DataGridViewCellStyle { BackColor = oldDraft, ForeColor = oldMuted });
            typeof(DataGridView).GetMethod("OnCellFormatting", Instance, null,
                new[] { typeof(DataGridViewCellFormattingEventArgs) }, null).Invoke(grid, new object[] { formatted });
            Require(formatted.CellStyle.BackColor.ToArgb() == ColorOf("AccentSoft").ToArgb() &&
                formatted.CellStyle.ForeColor.ToArgb() == ColorOf("MutedText").ToArgb(), "existing custom or conflict cell style is remapped without rebuilding rows");
            Require(menu.BackColor.ToArgb() == ColorOf("CardBack").ToArgb() &&
                menu.Items[0].ForeColor.ToArgb() == ColorOf("Text").ToArgb(), "restoration menu uses active colors");
            var dynamicPanel = new Panel(); var dynamicInput = new TextBox { Text = "尚未执行的输入" };
            dynamicPanel.Controls.Add(dynamicInput); surface.Controls.Add(dynamicPanel);
            Require(dynamicInput.BackColor.ToArgb() == ColorOf("CardBack").ToArgb() &&
                dynamicInput.ForeColor.ToArgb() == ColorOf("Text").ToArgb(), "new subtree and native input inherit active theme immediately");
            int beforeDetach = (int)Get(session, "TrackedControlCount");
            dynamicPanel.Dispose();
            Require((int)Get(session, "TrackedControlCount") == beforeDetach - 2, "disposed dynamic subtree releases its bindings");
            Size disclosureSize = disclosure.GetPreferredSize(Size.Empty); disclosure.Size = disclosureSize;
            Rectangle text = (Rectangle)Get(disclosure, "TextContentBounds");
            Size required = (Size)Get(disclosure, "RequiredTextSize");
            Require(text.Width >= required.Width && disclosure.Text.Contains("39") &&
                Get(disclosure, "Icon").ToString() == "ArrowRight" && Get(disclosure, "Kind").ToString() == "Disclosure",
                "compact disclosure has readable count arrow and dedicated outlined style");
            SetEnum(disclosure, "Icon", "ArrowDown"); Set(disclosure, "Selected", true); disclosure.Text = "收起 39";
            Require((bool)Get(disclosure, "Selected") && Get(disclosure, "Icon").ToString() == "ArrowDown",
                "expanded disclosure presents a distinct state with the child count");
            pending = (Form)product.GetType("ZeusTweaker.PendingChangesDialog", true).GetMethod("CreateDialog", Static)
                .Invoke(null, new object[] { "说明", "恢复说明内容", null, "关闭" });
            restore = (Form)product.GetType("ZeusTweaker.RestoreImpactPreviewDialog", true).GetMethod("CreateDialog", Static)
                .Invoke(null, new object[] { "恢复影响", false, "恢复预览" });
            Require(pending.BackColor.ToArgb() == ColorOf("PageBack").ToArgb() &&
                restore.ForeColor.ToArgb() == ColorOf("Text").ToArgb() &&
                Subscribers() == subscribersBefore + 3, "both managed preview dialogs attach without being shown");
            Call("ApplyResolved", false, true);
            Require(!(bool)theme.GetProperty("IsDark", Static).GetValue(null, null) &&
                ColorOf("Text").ToArgb() == SystemColors.WindowText.ToArgb() &&
                ColorOf("CardBack").ToArgb() == SystemColors.Window.ToArgb(), "high contrast palette uses system foreground and background");
            Call("ApplyResolved", false, false);
            Require(muted.ForeColor.ToArgb() == ColorOf("MutedText").ToArgb() &&
                root.BackColor.ToArgb() == ColorOf("PageBack").ToArgb() &&
                pending.BackColor.ToArgb() == ColorOf("PageBack").ToArgb(), "return from high contrast restores existing root and dialog roles");
            pending.Dispose(); pending = null; restore.Dispose(); restore = null;
            Require(Subscribers() == subscribersBefore + 1, "closing dialogs releases their theme event subscriptions");

            injectedDark = true;
            var eventMethod = scopeType.GetMethod("UserPreferenceChanged", Instance);
            var preferenceEvent = new UserPreferenceChangedEventArgs(UserPreferenceCategory.General);
            Exception workerFailure = null;
            var worker = new Thread(delegate()
            {
                try
                {
                    eventMethod.Invoke(session, new object[] { null, preferenceEvent });
                    eventMethod.Invoke(session, new object[] { null, preferenceEvent });
                }
                catch (Exception exception) { workerFailure = exception; }
            });
            worker.Start(); worker.Join();
            Require(workerFailure == null && refreshes == 0, "system notification does not update controls on its worker thread");
            Application.DoEvents();
            Require(refreshes == 1 && callbackThread == uiThread &&
                root.BackColor.ToArgb() == ColorOf("PageBack").ToArgb(), "queued system notifications coalesce and apply on UI thread");
            eventMethod.Invoke(session, new object[] { null, preferenceEvent });
            ((IDisposable)session).Dispose();
            Application.DoEvents();
            Require(refreshes == 1 && !(bool)Get(session, "ObservesSystem") &&
                (bool)Get(session, "IsDisposed") && (int)Get(session, "TrackedControlCount") == 0 &&
                Subscribers() == subscribersBefore, "disposal cancels queued refresh and releases static/system/control subscriptions");
            menu.Dispose();
        }
        finally
        {
            if (pending != null) pending.Dispose(); if (restore != null) restore.Dispose();
            if (session != null) ((IDisposable)session).Dispose();
            if (root != null) root.Dispose();
            Call("ApplyResolved", false, false);
        }
        Require(Subscribers() == subscribersBefore, "test completion leaves no theme subscriber");
    }
    private static Control NewControl(string name)
    { return (Control)Activator.CreateInstance(product.GetType("ZeusTweaker." + name, true), true); }
    private static object Call(string name, params object[] args)
    { return theme.GetMethod(name, Static).Invoke(null, args); }
    private static Color ColorOf(string name) { return (Color)theme.GetProperty(name, Static).GetValue(null, null); }
    private static object Get(object target, string name)
    { return target.GetType().GetProperty(name, Instance).GetValue(target, null); }
    private static void Set(object target, string name, object value)
    { target.GetType().GetProperty(name, Instance).SetValue(target, value, null); }
    private static void SetEnum(object target, string name, string value)
    { var property = target.GetType().GetProperty(name, Instance); property.SetValue(target, Enum.Parse(property.PropertyType, value), null); }
    private static int Subscribers()
    { var value = (Delegate)theme.GetField("Changed", Static).GetValue(null); return value == null ? 0 : value.GetInvocationList().Length; }
    private static void Require(bool passed, string name)
    {
        checks.Add(new { name = name, passed = passed });
        if (!passed) { failed++; throw new InvalidOperationException(name); }
    }
    private static Exception Unwrap(Exception value)
    { while (value is TargetInvocationException && value.InnerException != null) value = value.InnerException; return value; }
}
