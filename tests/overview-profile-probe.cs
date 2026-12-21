using System;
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

// Compile against actual candidate DLL + System.Core, Drawing, Windows.Forms, Web.Extensions.
// argv: unused-target-root report.json expected-candidate-sha256
// The target facade rejects every I/O request; this is a hidden presentation-only probe.
internal static class OverviewProfileProbe
{
    private const BindingFlags Members = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private static readonly List<object> checks = new List<object>();
    private static readonly List<object> sizes = new List<object>();
    private static int failed;
    [STAThread]
    private static int Main(string[] args)
    {
        string error = null, candidate = null;
        try
        {
            if (args.Length != 3) throw new ArgumentException("unused-target-root report.json candidate-sha256");
            Assembly product = typeof(ZeusApplicationService).Assembly;
            candidate = Hash(File.ReadAllBytes(product.Location));
            Check(candidate == args[2], "actual candidate SHA identity");
            var files = new RejectFiles();
            var app = new ZeusApplicationService(Path.GetFullPath(args[0]), files, new NoGame());
            Type type = product.GetType("ZeusTweaker.PlayerProfileManagementForm", true);
            using (var host = new Form())
            using (var page = (Form)Activator.CreateInstance(type, Members, null, new object[] { app, false, false }, null))
            {
                page.TopLevel = false; page.FormBorderStyle = FormBorderStyle.None; page.MinimumSize = Size.Empty;
                host.Controls.Add(page);
                IntPtr handle = host.Handle; handle = page.Handle;
                int heightEvents = 0;
                type.GetEvent("PreferredOverviewHeightChanged", Members).GetAddMethod(true).Invoke(page,
                    new object[] { (EventHandler)((sender, e) => heightEvents++) });
                var import = (Button)Find(page, "importProfile");
                var export = (Button)Find(page, "saveProfile");
                var stage = (Button)Find(page, "applyProfile");
                var summary = (TextBox)Find(page, "ProfileSummary");
                var name = (TextBox)Find(page, "ProfileName");
                Control actions = Find(page, "ProfileActions"), group = Find(page, "ProfileNameGroup");
                Check(page.Text == "方案管理" && import.Text == "导入方案" && export.Text == "导出方案" && stage.Text == "加入待执行",
                    "profile terminology and preserved control names");
                Check(Find(page, "ProfileScopeNotice").Text == "导出【修改与扩展】【自定义编辑】方案，不包括【汉化与修复】。导入先比较再执行。",
                    "profile scope notice matches the requested primary-menu wording");
                Check(summary.Text.Length == 0 && !stage.Enabled, "default state has no empty summary content or staging action");
                Check(!page.AutoScroll && summary.ScrollBars == ScrollBars.None,
                    "overview owns scrolling while the profile and empty summary have no nested scroll bars");
                foreach (int width in new[] { 380, 760 })
                {
                    Fit(page, width);
                    int natural = (int)Property(page, "PreferredOverviewHeight");
                    sizes.Add(new { phase = "default", width = width, height = natural });
                    Check(page.ClientSize.Height == natural && !page.HorizontalScroll.Visible && !page.VerticalScroll.Visible,
                        "embedded profile accepts its natural height without body scrolling at width " + width);
                    Bounds(import, actions); Bounds(export, actions);
                    Check(import.Top < export.Top || (import.Top == export.Top && import.Left < export.Left),
                        "import precedes export at width " + width);
                    if (width == 760) Check(group.Top == import.Top && import.Top == export.Top && natural < 180,
                        "wide default state uses one compact name/import/export row");
                    if (width == 380) Check(import.Top >= group.Bottom && export.Top == import.Top,
                        "narrow state wraps both full-size actions below the name");
                }
                int normalHeight = (int)Property(page, "PreferredOverviewHeight");
                object displayCandidate = Activator.CreateInstance(product.GetType("ZeusTweaker.UnifiedPendingProfile", true), true);
                type.GetField("prepared", Members).SetValue(page, displayCandidate);
                summary.Text = "方案已读取；尚未写入游戏文件。";
                Fit(page, 760);
                Check(summary.ScrollBars == ScrollBars.None && summary.Height >= summary.Font.Height &&
                    summary.Parent.Bottom + page.Padding.Bottom <= page.ClientSize.Height,
                    "short prepared summary fits naturally without an inner scroll bar");
                string text = String.Join(Environment.NewLine, Enumerable.Range(0, 80)
                    .Select(index => "差异 " + index + "：当前 20；已有目标 30；方案 40（冲突，默认保留已有目标）").ToArray());
                summary.Text = text;
                Fit(page, 760);
                Check((int)Property(page, "PreferredOverviewHeight") > normalHeight && heightEvents > 0,
                    "prepared text expands natural height and notifies its overview host");
                Check(summary.Text == text && summary.ReadOnly && summary.WordWrap && summary.ScrollBars == ScrollBars.Vertical && summary.Height < 300,
                    "only overflowing full differences use a necessary bounded scrolling text area");
                Bounds(stage, actions);
                foreach (float fontSize in new[] { 9.5F, 13.5F, 17F })
                using (var font = new Font("Microsoft YaHei UI", fontSize))
                {
                    page.Font = font;
                    foreach (int width in new[] { 380, 760 })
                    {
                        Fit(page, width);
                        Bounds(import, actions); Bounds(export, actions); Bounds(stage, actions);
                        Check(name.Height >= name.PreferredHeight && name.Parent.Height >= name.Bottom,
                            "name input is not vertically clipped at font " + fontSize + " width " + width);
                        sizes.Add(new { phase = "prepared", font = fontSize, width = width,
                            height = (int)Property(page, "PreferredOverviewHeight") });
                    }
                    page.Font = SystemFonts.MessageBoxFont;
                }
                Call(page, "SetReadOnlyOperation", true);
                Check(!import.Enabled && !export.Enabled && !stage.Enabled && !name.Enabled && summary.Enabled,
                    "read-only work freezes profile mutations while preserving summary selection");
                Call(page, "SetReadOnlyOperation", false);
                Call(page, "DiscardPreparedProfile");
                summary.Text = "导入失败；已有待执行修改保留。";
                Fit(page, 760);
                Check(!stage.Enabled && summary.Text.Contains("导入失败") && summary.ScrollBars == ScrollBars.None,
                    "short error remains visible without scrolling after prepared state is discarded");
                summary.Text = String.Empty;
                Fit(page, 760);
                Check((int)Property(page, "PreferredOverviewHeight") < 180 && files.Calls == 0 && !host.Visible && !page.Visible,
                    "empty summary compacts again with zero target I/O and no visible UI");
            }
            TestLocalizationDetails(product, Path.GetFullPath(args[0]));
        }
        catch (Exception ex)
        {
            while (ex is TargetInvocationException && ex.InnerException != null) ex = ex.InnerException;
            error = ex.ToString();
            if (failed == 0) { failed++; checks.Add(new { name = "probe completion", passed = false }); }
        }
        if (args.Length == 3) File.WriteAllText(args[1], new JavaScriptSerializer().Serialize(new
        {
            role = "overview-profile", passed = failed == 0, candidate_sha256 = candidate,
            failed = failed, checks_count = checks.Count, checks = checks, observations = sizes, error = error,
            scope = "Hidden presentation only: profile natural embedded height without body scrolling, overflow-only profile and localization details scroll bars, captions, wrapping, full difference/error text, font/button bounds, read-only controls and zero target I/O; no services, dialogs or game acceptance"
        }), new UTF8Encoding(false));
        Console.WriteLine((failed == 0 ? "PASS" : "FAIL") + " profile overview: " + checks.Count + " checks");
        if (error != null) Console.Error.WriteLine(error);
        return failed == 0 ? 0 : 1;
    }
    private static void Fit(Form page, int width)
    {
        page.Size = new Size(width, 1000); page.PerformLayout();
        page.Height = (int)Property(page, "PreferredOverviewHeight"); page.PerformLayout();
    }
    private static void Bounds(Button button, Control parent)
    {
        var required = (Size)Property(button, "RequiredTextSize");
        var text = (Rectangle)Property(button, "TextContentBounds");
        Check(parent.ClientRectangle.Contains(button.Bounds) && text.Width >= required.Width && text.Height >= required.Height,
            button.Name + " has full text and remains inside its action row");
    }
    private static void TestLocalizationDetails(Assembly product, string root)
    {
        using (var owner = (Form)Activator.CreateInstance(product.GetType("ZeusTweaker.MainForm", true), new object[] { null }))
        using (var page = (Control)Activator.CreateInstance(product.GetType("ZeusTweaker.UnifiedLocalizationPage", true),
            Members, null, new object[] { owner, root, null, null }, null))
        {
            owner.Controls.Add(page);
            var details = (TextBox)Find(page, "UnifiedInspection");
            foreach (int width in new[] { 380, 760 })
            {
                Call(page, "ResizeContent", width);
                Call(page, "DisplayInspection", "核验失败：请检查文件。", true);
                Check(details.ScrollBars == ScrollBars.None && details.Text.Contains("核验失败") &&
                    details.Bottom <= details.Parent.ClientSize.Height,
                    "short important localization details fit without inner scrolling at width " + width);
                string error = String.Join(Environment.NewLine, Enumerable.Range(0, 80).Select(index => "文件 " + index + "：读取失败，原文件保持。").ToArray());
                Call(page, "DisplayInspection", error, true);
                Check(details.ScrollBars == ScrollBars.Vertical && details.Text == error && details.Height <= 200,
                    "long localization errors remain complete with necessary scrolling at width " + width);
            }
            Check(page.Controls.OfType<ScrollableControl>().Any(control => control.AutoScroll) && !owner.Visible && !page.Visible,
                "localization keeps its required feature-list scroll area without showing UI");
        }
    }
    private sealed class NoGame : IGameProcessInspector { public bool IsRunning(string path) { return false; } }
    private sealed class RejectFiles : IModelFileOperations
    {
        internal int Calls;
        private void Reject() { Calls++; throw new InvalidOperationException("Presentation accessed target files"); }
        public bool FileExists(string path) { Reject(); return false; }
        public byte[] ReadAllBytes(string path) { Reject(); return null; }
        public void WriteAllBytes(string path, byte[] bytes) { Reject(); }
        public void WriteAllText(string path, string text) { Reject(); }
        public void CreateDirectory(string path) { Reject(); }
        public void DeleteFile(string path) { Reject(); }
        public bool ReplaceContentsIfUnchanged(string path, string hash, string staged, byte[] recovery) { Reject(); return false; }
    }
    private static object Property(object value, string name) { return value.GetType().GetProperty(name, Members).GetValue(value, null); }
    private static object Call(object value, string name, params object[] args)
    { return value.GetType().GetMethods(Members | BindingFlags.DeclaredOnly).Single(method => method.Name == name && method.GetParameters().Length == args.Length).Invoke(value, args); }
    private static Control Find(Control root, string name)
    { if (root.Name == name) return root; foreach (Control child in root.Controls) { Control result = Find(child, name); if (result != null) return result; } return null; }
    private static void Check(bool ok, string name)
    { checks.Add(new { name = name, passed = ok }); if (!ok) { failed++; throw new InvalidOperationException(name); } }
    private static string Hash(byte[] bytes)
    { using (var sha = SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant(); }
}
