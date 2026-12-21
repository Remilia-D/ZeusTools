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

// Hidden page only; canonical bytes are decoded in memory, target access is rejected.
internal static class LocalizationLayoutProbe
{
    private const BindingFlags Members = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private static readonly Assembly Product = typeof(ZeusApplicationService).Assembly;
    private static readonly List<object> Checks = new List<object>();
    private static readonly List<object> Observations = new List<object>();
    [STAThread] private static int Main(string[] args)
    {
        Exception error = null; string candidate = null;
        try
        {
            if (args.Length != 3) throw new ArgumentException("candidate report hash");
            candidate = Hash(File.ReadAllBytes(Product.Location)); Check(candidate == args[2], "actual candidate hash");
            Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
            Control.CheckForIllegalCrossThreadCalls = true;
            Run();
        }
        catch (Exception e) { while (e is TargetInvocationException && e.InnerException != null) e = e.InnerException; error = e; }
        if (args.Length == 3) File.WriteAllText(args[1], new JavaScriptSerializer().Serialize(new {
            passed = error == null, candidate_sha256 = candidate, checks_count = Checks.Count,
            checks = Checks, observations = Observations, error = error == null ? null : error.ToString(),
            scope = "Real canonical in-memory observations, hidden localization page, target IO rejected; no writes, visible UI or game acceptance"
        }), new UTF8Encoding(false));
        Console.WriteLine(error == null ? "PASS localization layout " + Checks.Count : error.ToString());
        return error == null ? 0 : 1;
    }
    private static void Run()
    {
        var files = new RejectFiles();
        var app = new ZeusApplicationService(Path.Combine(Path.GetTempPath(), "zeus-layout-unused"), files, new NoGame());
        object session = New("UnifiedPendingChanges", app);
        using (var owner = (Form)New("MainForm", new object[] { null }))
        using (var host = new Form())
        using (var page = (Control)New("UnifiedLocalizationPage", owner, app.TargetDirectory, null, null))
        {
            host.Controls.Add(page); host.ClientSize = new Size(1280, 900); Layout(host);
            Check(Find(page, "UnifiedInspectionSurface") == null && Find(page, "UnifiedInspectionDetails") == null && Find(page, "UnifiedInspectionSummary") == null,
                "removed normal status card summary and details entry");
            var combo = (ComboBox)Find(page, "UnifiedResolution");
            Check(combo.Items.Count == 10 && combo.Items[0].ToString() == "原版（游戏内选择）" && !combo.Items.Cast<object>().Any(item => ChoiceValue(item) == "1024x768"),
                "normal menu has original and nine modes without retired 1024 option");
            Check(Find(page, "FeatureRowDDraw").Controls.OfType<Label>().Any(c => c.Text == @"无边框\窗口模式"), "requested window-mode name");
            object entry = Product.GetType("ZeusTweaker.FeatureNavigationCatalog").GetMethod("Find", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, new object[] { "DDraw" });
            Check((string)Property(entry, "DisplayName") == @"无边框\窗口模式", "search and overview use the same window-mode name");
            byte[] original = null;
            foreach (string resolution in new string[] { null, "1024x768", "1920x1080" })
            {
                byte[] bytes = UnifiedPayload.Shared.ReadCanonical(UnifiedPayload.Shared.GetCanonical(false, resolution, false));
                object observed = Product.GetType("ZeusTweaker.UnifiedExecutableCore").GetMethod("Inspect", BindingFlags.Public | BindingFlags.Static).Invoke(null, new object[] { bytes });
                Check((bool)Property(observed, "Supported") && (string)Property(observed, "Resolution") == resolution, "real canonical resolution identity " + (resolution ?? "original"));
                if (resolution == null) original = bytes;
                else if (resolution == "1024x768") Check(Hash(bytes) != Hash(original), "explicit 1024 patch is byte-distinct from original");
                var inspection = new UnifiedInstallInspection();
                Set(inspection, "Supported", true); Set(inspection, "DDrawKnown", true);
                Set(inspection, "State", new UnifiedTargetState { Resolution = resolution });
                page.GetType().GetField("inspection", Members).SetValue(page, inspection);
                Call(session, "DiscardAll"); Call(page, "BindPendingChanges", session); Call(page, "UpdateButtonState");
                Check(combo.SelectedIndex >= 0 && ((UnifiedTargetState)Call(page, "CurrentTargetChoices")).Resolution == resolution && !(bool)Property(session, "HasChanges"),
                    "observed resolution round-trips without staging or fallback " + (resolution ?? "original"));
                Check(!combo.Items.Cast<object>().Any(item => item.ToString().Contains("1024")), "1024 is never offered by name in the resolution menu");
                if (resolution == "1024x768")
                {
                    Check(combo.SelectedItem.ToString() == "保持当前设置", "installed retired patch uses a keep-current placeholder");
                    var language = (CheckBox)Find(page, "UnifiedChinese"); language.Checked = true;
                    Check(((UnifiedTargetState)Property(session, "InstallationTarget")).Resolution == "1024x768" &&
                        !(bool)Call(session, "IsFeaturePending", "UnifiedTargetState.Resolution"), "unrelated language target preserves retired resolution without staging a change");
                    language.Checked = false;
                    SelectResolution(combo, "1920x1080");
                    Check((bool)Call(session, "IsFeaturePending", "UnifiedTargetState.Resolution"), "explicit switch from retired mode stages resolution");
                    SelectResolution(combo, "1024x768");
                    Check(!(bool)Property(session, "HasChanges"), "keep current cancels only the staged resolution switch");
                    SelectResolution(combo, null);
                    Check(((UnifiedTargetState)Property(session, "InstallationTarget")).Resolution == null &&
                        (bool)Call(session, "IsFeaturePending", "UnifiedTargetState.Resolution"), "original mode explicitly targets restoration instead of silently preserving the retired patch");
                    Call(session, "DiscardAll");
                    Check(combo.SelectedItem.ToString() == "保持当前设置" && !(bool)Property(session, "HasChanges"), "discard restores observed retired mode without target IO");
                }
                else Check(combo.Items.Count == 10 && !combo.Items.Cast<object>().Any(item => ChoiceValue(item) == "1024x768"),
                    "normal observed state removes keep-current placeholder and cannot recreate retired patch");
            }
            var unsupported = new UnifiedInstallInspection();
            Set(unsupported, "Message", "不支持的版本");
            MethodInfo description = page.GetType().GetMethod("BuildInspectionDescription", BindingFlags.Static | BindingFlags.NonPublic);
            Check(!((string)description.Invoke(null, new object[] { unsupported })).Contains("选择启用或关闭"),
                "unsupported inspection does not ask for an unavailable component action");
            Set(unsupported, "Supported", true); Set(unsupported, "State", new UnifiedTargetState());
            Check(((string)description.Invoke(null, new object[] { unsupported })).Contains("选择启用或关闭"),
                "known editable version still explains an unknown component");
            Set(unsupported, "NeedsRecovery", true);
            Check(!((string)description.Invoke(null, new object[] { unsupported })).Contains("选择启用或关闭") &&
                ((string)description.Invoke(null, new object[] { unsupported })).Contains("恢复与维护"),
                "unfinished operation directs recovery before disabled feature selection");
            Call(page, "DisplayInspection", "正常读取状态不应显示", false);
            Check(!OwnVisible(Find(page, "UnifiedInspection")) && Find(page, "UnifiedInspection").Text.Length == 0,
                "normal state contributes no summary content or space");
            var choices = Find(page, "UnifiedTargetChoices");
            Control[] rows = choices.Controls.Cast<Control>().Where(c => c.Name.StartsWith("FeatureRow")).ToArray();
            int oneColumnHeight = 0, twoColumnHeight = 0;
            Font originalFont = page.Font;
            foreach (var scenario in new[] { new Size(400, 95), new Size(1000, 95), new Size(760, 145), new Size(1500, 145) })
            using (var font = new Font("Microsoft YaHei UI", scenario.Height / 10F))
            {
                page.Font = font; host.ClientSize = new Size(scenario.Width + 60, 900); Layout(host);
                Call(page, "ResizeContent", scenario.Width); Layout(page);
                int columns = rows.Select(c => c.Left).Distinct().Count();
                Check(columns == (scenario.Width >= 1000 ? 2 : 1) && rows.All(c => choices.ClientRectangle.Contains(c.Bounds)) &&
                    rows.All(c => c.Controls.OfType<Label>().Where(OwnVisible).All(label => c.ClientRectangle.Contains(label.Bounds))) &&
                    !rows.Any(a => rows.Any(b => a != b && a.Bounds.IntersectsWith(b.Bounds))),
                    "page columns and nonoverlapping text bounds " + scenario);
                int required = combo.Items.Cast<object>().Max(item => TextRenderer.MeasureText(combo.GetItemText(item), combo.Font, Size.Empty, TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix).Width);
                Check(combo.Width - SystemInformation.VerticalScrollBarWidth - 28 >= required && combo.DropDownWidth >= combo.Width && combo.ItemHeight >= combo.Font.Height + 10,
                    "longest selected and dropdown resolution fits with arrow and padding " + scenario);
                Check(rows.SelectMany(c => c.Controls.OfType<FlowLayoutPanel>()).SelectMany(c => c.Controls.OfType<Button>()).All(button =>
                    ((Rectangle)Property(button, "TextContentBounds")).Width >= ((Size)Property(button, "RequiredTextSize")).Width),
                    "toggle captions fit their buttons " + scenario);
                Observations.Add(new { width = scenario.Width, font = font.Size, columns = columns, height = choices.Height, combo_width = combo.Width, required_text = required });
                if (scenario.Width == 400) oneColumnHeight = choices.Height;
                if (scenario.Width == 1000) twoColumnHeight = choices.Height;
                using (var bitmap = new Bitmap(Math.Max(1, page.Width), Math.Max(1, page.Height))) page.DrawToBitmap(bitmap, new Rectangle(Point.Empty, bitmap.Size));
                page.Font = originalFont;
            }
            Check(twoColumnHeight < oneColumnHeight, "wide layout reduces required vertical scrolling");
            foreach (int index in Enumerable.Range(0, combo.Items.Count))
            {
                combo.SelectedIndex = index;
                string value = (string)combo.SelectedItem.GetType().GetField("Value", Members).GetValue(combo.SelectedItem);
                Check(((UnifiedTargetState)Property(session, "InstallationTarget")).Resolution == value, "resolution selection stages exact target index " + index);
            }
            SelectResolution(combo, "1920x1080"); // observed mode, independent of menu position
            Check(!(bool)Property(session, "HasChanges"), "returning to observed resolution clears the pending target");
            Call(page, "ApplyFeatureFilter", "无边框", false, false);
            Check(rows.Count(OwnVisible) == 1 && OwnVisible(Find(page, "FeatureRowDDraw")) && choices.Height < oneColumnHeight,
                "search collapses hidden rows and empty group space");
            Call(page, "FocusFeature", "entitycapacity");
            Check(OwnVisible(Find(page, "FeatureRowEntityCapacity")) && choices.ClientRectangle.Contains(Find(page, "FeatureRowEntityCapacity").Bounds),
                "search navigation reveals and lays out a previously filtered feature");
            Call(page, "ApplyFeatureFilter", "", false, true);
            Check(rows.Count(OwnVisible) == 1 && OwnVisible(Find(page, "FeatureRowResolution")), "enabled filter uses observed state only");
            Call(page, "ApplyFeatureFilter", "", true, false);
            Check(rows.All(c => !OwnVisible(c)) && choices.Height <= 1, "empty pending filter uses no empty groups");
            Call(page, "ApplyFeatureFilter", "", false, false);
            var details = (TextBox)Find(page, "UnifiedInspection");
            Call(page, "DisplayInspection", "读取失败：请重试。", true);
            Check(OwnVisible(details) && details.Text == "读取失败：请重试。" && details.ScrollBars == ScrollBars.None,
                "short actionable errors remain visible without a normal status card");
            string longError = String.Join(Environment.NewLine, Enumerable.Range(0, 80).Select(i => "文件 " + i + " 读取失败，请检查权限。").ToArray());
            Call(page, "DisplayInspection", longError, true);
            Check(details.Text == longError && details.ScrollBars == ScrollBars.Vertical, "long errors retain full text with necessary scrolling");
            Check(files.Calls == 0 && !page.Visible && !owner.Visible && !host.Visible, "layout filters and staging use no target IO or visible UI");
        }
    }
    private static string ChoiceValue(object choice)
    { return (string)choice.GetType().GetField("Value", Members).GetValue(choice); }
    private static void SelectResolution(ComboBox combo, string value)
    {
        combo.SelectedItem = combo.Items.Cast<object>().Single(item => ChoiceValue(item) == value);
    }
    private static object New(string name, params object[] args) { return Activator.CreateInstance(Product.GetType("ZeusTweaker." + name, true), Members, null, args, null); }
    private static object Call(object value, string name, params object[] args) { return value.GetType().GetMethod(name, Members).Invoke(value, args); }
    private static object Property(object value, string name) { return value.GetType().GetProperty(name, Members).GetValue(value, null); }
    private static void Set(object value, string name, object item) { value.GetType().GetProperty(name, Members).SetValue(value, item, null); }
    private static Control Find(Control value, string name) { return value.Name == name ? value : value.Controls.Find(name, true).FirstOrDefault(); }
    private static bool OwnVisible(Control value) { return (bool)typeof(Control).GetMethod("GetState", Members).Invoke(value, new object[] { 2 }); }
    private static void Layout(Control value) { value.CreateControl(); value.PerformLayout(); foreach (Control c in value.Controls) Layout(c); }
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
