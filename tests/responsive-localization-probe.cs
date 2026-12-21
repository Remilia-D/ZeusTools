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
internal static class ResponsiveLocalizationProbe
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
        CheckTextMetrics();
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
            Check(Find(page,"PreviewUnifiedChanges") == null, "no separate check changes action");
            Check(Find(page,"FeatureRowResolution").Controls.OfType<Label>().Any(c=>c.Text=="取代原版1024x768分辨率并自动应用。"), "exact requested resolution description");
            Check(!(bool)Call(session,"IsFeatureDisabled","Chinese") && !(bool)Call(session,"IsFeatureDisabled","DDraw"),"unobserved state is not labeled disabled");
            Check(combo.Items.Count == 10 && combo.Items[0].ToString() == "原版" && !combo.Items.Cast<object>().Any(item => ChoiceValue(item) == "1024x768"),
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
            Check(((System.Collections.IDictionary)page.GetType().GetField("groupHeaders", Members).GetValue(page)).Keys.Cast<string>().SequenceEqual(new[] { "汉化", "显示", "修复" }), "three requested groups in order");
            Check(Find(page, "FeatureRowAnimationFreeze") == null && Find(page, "FeatureRowAnimation") != null, "one visible animation repair feature");
            Check(Find(page, "FeatureRowDDraw").Controls.OfType<Label>().All(x => !x.Text.StartsWith("组件")) &&
                Find(page, "FeatureRowUncapped").Controls.OfType<Label>().All(x => !x.Text.StartsWith("旧版")), "removed recurring component and legacy warnings");
            TestAnimation(page, session, original);
            Call(page,"ApplyFeatureFilter","慢动画",false,false);
            Check(OwnVisible(Find(page,"FeatureRowAnimation")),"former feature search remains visible after navigation filter");
            Call(page,"ApplyFeatureFilter",String.Empty,false,false);
            var reset = new UnifiedInstallInspection(); Set(reset, "Supported", true); Set(reset, "DDrawKnown", true);
            Set(reset, "State", new UnifiedTargetState { Resolution = "1920x1080" });
            page.GetType().GetField("inspection", Members).SetValue(page, reset); Call(session, "DiscardAll"); Call(page, "BindPendingChanges", session); Call(page, "UpdateButtonState");
            Check(Find(page, "UnifiedTargetChoices").Controls.Cast<Control>().Where(c => c.Name.StartsWith("FeatureRow")).All(c => c.Controls.OfType<Label>().All(l => !OwnVisible(l) || !l.Text.StartsWith("当前："))), "all seven functions avoid redundant current-state paragraphs at rest");
            Check(combo.GetType().Name == "CompactChoiceComboBox" && combo.FlatStyle == FlatStyle.Standard,
                "resolution uses the clear bordered compact selector");
            Check(!OwnVisible(Find(page,"UnifiedOperationStatus")) && Find(page,"UnifiedOperationStatus").Text.Length == 0,
                "normal page does not display redundant read or staging footer");
            Check(Find(page,"FeatureRowAnimation").Controls.OfType<Label>().Any(x=>x.Text=="修复动画速度不正常和长期开机后的动画静止问题。") &&
                Find(page,"UnifiedEntityCapacityWarning").Text=="开启后存档无法被原版读取，关闭此功能也不会转换存档。",
                "requested animation and capacity wording exact");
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
            foreach (var scenario in new[] { new Size(400, 95), new Size(1000, 95), new Size(760, 145), new Size(1500, 145), new Size(1600, 95), new Size(2500, 145) })
            using (var font = new Font("Microsoft YaHei UI", scenario.Height / 10F))
            {
                page.Font = font; host.ClientSize = new Size(scenario.Width + 60, 900); Layout(host);
                Call(page, "ResizeContent", scenario.Width); Layout(page);
                int columns = rows.Select(c => c.Left).Distinct().Count();
                Check(columns == (scenario.Width == 1600 || scenario.Width == 2500 ? 3 : scenario.Width >= 1000 ? 2 : 1) && rows.All(c => choices.ClientRectangle.Contains(c.Bounds)) &&
                    rows.All(c => c.Controls.OfType<Label>().Where(OwnVisible).All(label => c.ClientRectangle.Contains(label.Bounds))) &&
                    !rows.Any(a => rows.Any(b => a != b && a.Bounds.IntersectsWith(b.Bounds))),
                    "page columns and nonoverlapping text bounds " + scenario);
                int required = combo.Items.Cast<object>().Max(item => TextRenderer.MeasureText(combo.GetItemText(item), combo.Font, Size.Empty, TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix).Width);
                Check(combo.Width - SystemInformation.VerticalScrollBarWidth - 20 >= required && combo.DropDownWidth >= combo.Width && combo.ItemHeight >= combo.Font.Height + 6,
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
            Check(rows.Count(OwnVisible) == 6 && !OwnVisible(Find(page, "FeatureRowResolution")), "disabled filter uses actual off states, not staged targets");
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
    private static void TestAnimation(Control page, object session, byte[] original)
    {
        Type core = Product.GetType("ZeusTweaker.UnifiedExecutableCore");
        Type registry = Product.GetType("ZeusTweaker.FeatureNavigationCatalog");
        object entry = registry.GetMethod("Find", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, new object[] { "Animation" });
        Check((bool)Call(entry, "Matches", "慢动画") && (bool)Call(entry, "Matches", "动画静止"), "both former feature names find the single merged search entry");
        var identity = new GameVersionIdentity("known", 1, GameVersionFamily.EngGog, "GOG", "English", "original", true, true, true, "", "", "", "", "", "");
        PlayerFeatureStatus incomplete = (PlayerFeatureStatus)Product.GetType("ZeusTweaker.PlayerVersionStatusPresentation").GetMethod("DescribeInstallation", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, new object[] { entry, identity, null });
        Check(incomplete.IsEnabled && incomplete.State == PlayerFeatureState.Unknown && incomplete.StateText.Contains("未知") && !incomplete.StateText.Contains("部分启用"), "failed installation read preserves known component without claiming the other is disabled");
        var combined = (CheckBox)Find(page, "UnifiedAnimationRepair");
        int notifications = 0; EventHandler changed = delegate { notifications++; };
        EventInfo evt = session.GetType().GetEvent("Changed", Members); evt.GetAddMethod(true).Invoke(session, new object[] { changed });
        try
        {
            foreach (int bits in Enumerable.Range(0, 4))
            {
                var target = new UnifiedTargetState { Animation = (bits & 1) != 0, AnimationFreeze = (bits & 2) != 0 };
                byte[] bytes = (byte[])core.GetMethod("Render").Invoke(null, new object[] { original, target });
                object state = core.GetMethod("Inspect").Invoke(null, new object[] { bytes });
                Check((bool)Property(state, "Supported") && (bool)Property(state, "Animation") == target.Animation && (bool)Property(state, "AnimationFreeze") == target.AnimationFreeze,
                    "real animation combination remains separately identified " + bits);
                var observed = new UnifiedInstallInspection(); Set(observed, "Supported", true); Set(observed, "DDrawKnown", true); Set(observed, "State", target);
                page.GetType().GetField("inspection", Members).SetValue(page, observed);
                Call(session, "DiscardAll"); Call(page, "BindPendingChanges", session); Call(page, "UpdateButtonState");
                Check(!(bool)Property(session, "HasChanges") && combined.CheckState == (bits == 0 ? CheckState.Unchecked : bits == 3 ? CheckState.Checked : CheckState.Indeterminate), "read actual combination without staging " + bits);
                PlayerFeatureStatus summary = (PlayerFeatureStatus)Product.GetType("ZeusTweaker.PlayerVersionStatusPresentation").GetMethod("DescribeInstallation", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, new[] { entry, null, observed });
                Check(summary.IsEnabled == (bits != 0) && summary.DisplayName == "动画修复" && summary.State == (bits == 0 ? PlayerFeatureState.Disabled : bits == 3 ? PlayerFeatureState.Enabled : PlayerFeatureState.Partial), "overview merges actual animation state " + bits);
                var language = (CheckBox)Find(page, "UnifiedChinese"); language.Checked = true;
                var unrelated = (UnifiedTargetState)Property(session, "InstallationTarget");
                Check(unrelated.Animation == target.Animation && unrelated.AnimationFreeze == target.AnimationFreeze, "unrelated choice preserves partial animation state " + bits);
                language.Checked = false;
                foreach (bool enable in new[] { true, false })
                {
                    notifications = 0;
                    Button button = (Button)Find(page, "UnifiedAnimationRepairToggle");
                    if (combined.CheckState == CheckState.Indeterminate && !enable)
                        typeof(Button).GetMethod("OnClick", Members).Invoke(button, new object[] { EventArgs.Empty });
                    notifications = 0;
                    if (combined.CheckState != (enable ? CheckState.Checked : CheckState.Unchecked))
                        typeof(Button).GetMethod("OnClick", Members).Invoke(button, new object[] { EventArgs.Empty });
                    var staged = (UnifiedTargetState)Property(session, "InstallationTarget");
                    Check(staged.Animation == enable && staged.AnimationFreeze == enable && notifications <= 1, "single click stages both animation targets with one notification " + bits + "/" + enable);
                    bool pending = enable != target.Animation || enable != target.AnimationFreeze;
                    Check((bool)registry.GetMethod("IsPending", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, new object[] { session, "Animation" }) == pending &&
                        (bool)registry.GetMethod("IsEnabled", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, new object[] { session, "Animation" }) == (bits != 0), "search and filters aggregate both underlying flags " + bits + "/" + enable);
                    Check((bool)registry.GetMethod("IsDisabled", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, new object[] { session, "Animation" }) == (bits != 3), "disabled search finds incomplete animation pair " + bits + "/" + enable);
                    string status = ((Label)Find(page, "FeatureRowAnimation").GetType().GetField("state", Members).GetValue(Find(page, "FeatureRowAnimation"))).AccessibleDescription;
                    Check(status.Contains(bits == 0 ? "当前：关闭" : bits == 3 ? "当前：启用" : "当前：部分启用") && status.Contains("待执行") == pending, "current state remains actual during target selection " + bits + "/" + enable);
                    Call(session, "DiscardAll");
                    Check(((UnifiedTargetState)Call(page, "CurrentTargetChoices")).Animation == target.Animation && ((UnifiedTargetState)Call(page, "CurrentTargetChoices")).AnimationFreeze == target.AnimationFreeze, "discard restores exact historical pair " + bits + "/" + enable);
                }
            }
            var unknown = new UnifiedInstallInspection(); Set(unknown, "Supported", true); Set(unknown, "DDrawKnown", false); Set(unknown, "State", new UnifiedTargetState());
            page.GetType().GetField("inspection", Members).SetValue(page, unknown); Call(page, "BindPendingChanges", session);
            typeof(Button).GetMethod("OnClick", Members).Invoke(Find(page, "UnifiedAnimationRepairToggle"), new object[] { EventArgs.Empty });
            Check(((CheckBox)Find(page, "UnifiedDDraw")).CheckState == CheckState.Indeterminate && !(bool)Call(session, "HasInstallationFieldTarget", "DDraw"), "merged animation choice never adopts unknown window component");
            Call(session, "DiscardAll");
        }
        finally { evt.GetRemoveMethod(true).Invoke(session, new object[] { changed }); }
    }
    private static void CheckTextMetrics()
    {
        using (var button = (Button)New("ModernButton"))
        using (var combo = (ComboBox)New("CompactChoiceComboBox"))
        using (var large = new Font("Microsoft YaHei UI", 16F))
        {
            button.Text = "关闭";
            Size small = (Size)Property(button, "RequiredTextSize");
            button.Text = "恢复当前选中的全部原版数值";
            Check(((Size)Property(button, "RequiredTextSize")).Width > small.Width, "button measurement changes with caption");
            button.Font = large;
            button.UseMnemonic = false; button.Text = "显示 & 字符";
            Size actual = (Size)Property(button, "RequiredTextSize");
            Check(actual == TextRenderer.MeasureText(button.Text, button.Font, Size.Empty, TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix),
                "button metrics honor changed font and mnemonic flags");
            combo.Items.Add("原版"); combo.SelectedIndex = 0;
            int initial = (int)Property(combo, "RequiredContentWidth");
            combo.Items[0] = "保持当前已安装的完整分辨率设置"; combo.SelectedIndex = 0;
            Check((int)Property(combo, "RequiredContentWidth") > initial, "same-count choice replacement invalidates text width");
            combo.Items.Clear(); combo.Items.Add("原版"); combo.SelectedIndex = 0; combo.Font = large;
            int expected = Math.Max(124, TextRenderer.MeasureText(combo.Text, large, Size.Empty, TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix).Width + 24 + SystemInformation.VerticalScrollBarWidth);
            Check((int)Property(combo, "RequiredContentWidth") == expected, "choice removal and font change discard stale metrics");
            var mutable = new MutableCaption { Text = "原版" }; combo.Items[0] = mutable;
            int shortWidth = (int)Property(combo, "RequiredContentWidth"); mutable.Text = "同一对象修改后需要完整显示的长档位";
            Check((int)Property(combo, "RequiredContentWidth") > shortWidth, "same choice object caption mutation refreshes cached measurement");
        }
    }
    private sealed class MutableCaption { internal string Text; public override string ToString() { return Text; } }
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
