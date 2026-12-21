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

// Actual candidate reference; args: report.json actual-candidate-sha256.
// Hidden controls only: no Show/ShowDialog, popup opening, screenshots, target files or recipes.
internal static class CompactControlsProbe
{
    private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private const BindingFlags Static = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
    private static readonly Assembly Product = typeof(ZeusApplicationService).Assembly;
    private static readonly List<object> Checks = new List<object>();
    private static readonly List<object> Observations = new List<object>();

    [STAThread]
    private static int Main(string[] args)
    {
        Exception error = null; string candidate = null;
        try
        {
            if (args.Length != 2) throw new ArgumentException("report.json actual-candidate-sha256");
            candidate = Hash(File.ReadAllBytes(Product.Location));
            Check(candidate == args[1], "actual candidate identity");
            Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
            Control.CheckForIllegalCrossThreadCalls = true;
            StatesAndClickReversal();
            foreach (float size in new[] { 9.5F, 14F, 19F })
            using (var font = new Font("Microsoft YaHei UI", size))
            {
                foreach (int width in new[] { 200, 440, 760 }) LayoutAt(font, width);
                DisabledFeedback(font);
                CompleteChoiceValues(font);
            }
        }
        catch (Exception caught)
        { while (caught is TargetInvocationException && caught.InnerException != null) caught = caught.InnerException; error = caught; }
        if (args.Length == 2) File.WriteAllText(args[0], new JavaScriptSerializer().Serialize(new
        {
            role = "compact-controls", passed = error == null, candidate_sha256 = candidate,
            checks_count = Checks.Count, failed = error == null ? 0 : 1, checks = Checks, observations = Observations,
            error = error == null ? null : error.ToString(),
            scope = "Shared single toggle observation and click binding, pending reversal, unknown and partial, hidden geometry and disabled paint, native dropdown complete values; no service/target IO, visible UI or game"
        }), new UTF8Encoding(false));
        Console.WriteLine(error == null ? "PASS compact controls " + Checks.Count : error.ToString());
        return error == null ? 0 : 1;
    }

    private static void StatesAndClickReversal()
    {
        using (var font = new Font("Microsoft YaHei UI", 9.5F))
        using (var host = Host(font))
        using (var value = new CheckBox { Name = "CompactState", ThreeState = true, CheckState = CheckState.Indeterminate })
        using (var action = (Control)New("TargetToggleButtons", value))
        using (var row = (Control)New("GreekFeatureRow", "StateProbe", "动画修复", "改善动画播放。", action, null))
        {
            host.Controls.Add(row); row.Width = 760; Prepare(host);
            Button button = action.Controls.OfType<Button>().Single();
            Label state = (Label)Field(row, "state"), actual = (Label)Field(action, "actual");
            int changes = 0; value.CheckStateChanged += delegate { changes++; };
            var cases = new[]
            {
                new { Current = "启用", Expected = "已开启", Known = true, Enabled = true },
                new { Current = "关闭", Expected = "已关闭", Known = true, Enabled = false },
                new { Current = "启用 · 16 倍", Expected = "已开启", Known = true, Enabled = true },
                new { Current = "已开启 · 128", Expected = "已开启", Known = true, Enabled = true },
                new { Current = "已开启；当前档位：128 单位", Expected = "已开启", Known = true, Enabled = true },
                new { Current = "已开启；旧3倍（选择档位后更新，或关闭恢复原版）", Expected = "已开启", Known = true, Enabled = true },
                new { Current = "已开启；旧移速布局（点击精简更新；恢复原版可关闭）", Expected = "已开启", Known = true, Enabled = true },
                new { Current = "全部已开启", Expected = "全部已开启", Known = true, Enabled = true },
                new { Current = "全部已开启 · 32 单位；马匹6匹、战车4辆", Expected = "全部已开启", Known = true, Enabled = true },
                new { Current = "自定义状态；部分子项已开启", Expected = "部分启用", Known = true, Enabled = true },
                new { Current = "状态不可用", Expected = "状态不可用", Known = false, Enabled = false },
                new { Current = "状态不可用；组内子项状态不可确认", Expected = "状态不可用", Known = false, Enabled = false },
                new { Current = "部分应用；操作不可用", Expected = "状态不可用", Known = false, Enabled = false },
                new { Current = "检测到冲突；操作不可用", Expected = "冲突不可用", Known = false, Enabled = false },
                new { Current = "状态未知；操作不可用", Expected = "状态未知", Known = false, Enabled = false },
                new { Current = "版本未知；操作不可用", Expected = "版本未知", Known = false, Enabled = false },
                new { Current = "部分启用", Expected = "未识别", Known = false, Enabled = false },
                new { Current = "不可用 · 原始数据缺失，无法识别当前文件", Expected = "不可用", Known = false, Enabled = false },
                new { Current = "部分启用", Expected = "部分启用", Known = true, Enabled = true },
                new { Current = "自定义状态 · 部分开启", Expected = "部分启用", Known = true, Enabled = true },
                new { Current = "已关闭（原版值）", Expected = "已关闭", Known = true, Enabled = false },
                new { Current = "混合状态 · 开启 1/15", Expected = "混合状态", Known = true, Enabled = true },
                new { Current = "自定义", Expected = "自定义", Known = true, Enabled = false },
                new { Current = "混合状态", Expected = "混合状态", Known = true, Enabled = true },
                new { Current = "尚未读取", Expected = "未读取", Known = false, Enabled = false },
                new { Current = "未知", Expected = "未读取", Known = false, Enabled = false },
                new { Current = "未识别", Expected = "未识别", Known = false, Enabled = false },
                new { Current = "不可用", Expected = "不可用", Known = false, Enabled = false },
                new { Current = "读取失败", Expected = "读取失败", Known = false, Enabled = false }
            };
            foreach (var item in cases)
            {
                Call(row, "SetState", item.Current, "未执行目标", item.Known, false, item.Enabled); Layout(row);
                Check(button.Text == item.Expected && !OwnVisible(state) && !OwnVisible(actual), "one compact actual state " + item.Current);
                Check(!(bool)Get(button, "PendingTarget") && button.AccessibleDescription.Contains("当前：" + item.Current), "no draft claimed " + item.Current);
                Check((bool)Call(row, "Matches", "", false, true) == (item.Known && item.Enabled), "enabled filter remains actual " + item.Current);
                if (!item.Known) Check(!(bool)Get(button, "Selected") && button.Text != "部分启用" && button.Text != "已开启",
                    "unavailable or unknown is never shown as confirmed enabled " + item.Current);
            }
            Check(changes == 0 && value.CheckState == CheckState.Indeterminate, "all observations leave hidden target and binding untouched");
            Call(row, "SetState", "关闭", "自定义／混合值", true, true, false);
            Check(button.Text == "待调整" && actual.Text == "当前：关闭", "indeterminate custom target is never called pending disable");
            Call(row, "SetState", "启用 · 4 倍", "部分开启／档位混合", true, true, true);
            Check(button.Text == "待部分启用" && actual.Text == "当前：启用 · 4 倍", "indeterminate partial target retains actual tier");
            Call(row, "SetState", "关闭", "启用", true, true, false); Layout(row);
            Check(button.Text == "待开启" && actual.Text == "当前：关闭" && OwnVisible(actual) && !OwnVisible(state), "pending enable has visible actual beside single button");
            Check((bool)Get(button, "PendingTarget") && !(bool)Call(row, "Matches", "", false, true) && (bool)Call(row, "Matches", "", true, false), "pending style and filters preserve actual disabled state");
            Call(row, "SetState", "4 倍", "关闭", true, true, true);
            Check(button.Text == "待关闭" && actual.Text == "当前：4 倍" && (bool)Call(row, "Matches", "", false, true), "pending disable retains actual tier");

            value.CheckState = CheckState.Unchecked; changes = 0;
            Call(row, "SetState", "关闭", "关闭", true, false, false);
            EventHandler stage = delegate { Call(row, "SetState", "关闭", value.Checked ? "启用" : "关闭", true, value.Checked, false); };
            value.CheckStateChanged += stage;
            Call(button, "OnClick", EventArgs.Empty);
            Check(changes == 1 && value.Checked && button.Text == "待开启", "single enable click changes one bound target");
            Call(button, "OnClick", EventArgs.Empty);
            Check(changes == 2 && !value.Checked && button.Text == "已关闭" && !OwnVisible(actual), "second click returns ordinary disabled state without draft");
            value.CheckStateChanged -= stage;

            value.CheckState = CheckState.Checked; changes = 0;
            Call(row, "SetState", "启用", "启用", true, false, true);
            stage = delegate { Call(row, "SetState", "启用", value.Checked ? "启用" : "关闭", true, !value.Checked, true); };
            value.CheckStateChanged += stage;
            Call(button, "OnClick", EventArgs.Empty);
            Check(changes == 1 && !value.Checked && button.Text == "待关闭", "single disable click changes one bound target");
            Call(button, "OnClick", EventArgs.Empty);
            Check(changes == 2 && value.Checked && button.Text == "已开启" && !OwnVisible(actual), "second click returns ordinary enabled state without draft");
            value.CheckStateChanged -= stage;

            value.CheckState = CheckState.Indeterminate; changes = 0;
            Call(row, "SetState", "部分启用", "部分启用", true, false, true);
            Call(button, "OnClick", EventArgs.Empty);
            Check(changes == 1 && value.Checked && button.Text == "待开启" && actual.Text == "当前：部分启用", "partial first click explicitly enables all and retains actual");
            Call(button, "OnClick", EventArgs.Empty);
            Check(changes == 2 && !value.Checked && button.Text == "待关闭", "partial next click explicitly disables all");
            value.CheckState = CheckState.Indeterminate;
            Call(row, "SetState", "部分启用", "部分启用", true, false, true);
            Check(button.Text == "部分启用" && !OwnVisible(actual), "discard restores partial observation without choosing enabled or disabled");
            Check(button is IButtonControl && button.TabStop && !value.TabStop && !OwnVisible(value) && button.AccessibleName.Contains("切换待执行目标"), "single native keyboard target with explicit accessible purpose");
            Check(!host.Visible, "state and binding checks stay hidden");
        }
    }

    private static void LayoutAt(Font font, int width)
    {
        using (var host = Host(font))
        using (var value = new CheckBox { Name = "CompactLayout", ThreeState = true, Checked = true })
        using (var action = (Control)New("TargetToggleButtons", value))
        using (var row = (Control)New("GreekFeatureRow", "LayoutProbe", "实体上限扩容", "扩大城市可容纳的实体数量。", action,
            "重要：扩容存档不能由原版读取，关闭功能不会恢复已有存档的兼容性。"))
        {
            host.Controls.Add(row); row.Font = font; row.Width = width;
            Call(row, "SetState", "部分启用（保留已有功能状态）", "启用", true, true, true); Prepare(host);
            int pendingHeight = row.Height;
            AssertRowGeometry(row, action, font.Size + "pt " + width + "px pending");
            Label actual = (Label)Field(action, "actual");
            Check(action.ClientRectangle.Contains(actual.Bounds), "pending actual stays within toggle group");
            AssertLabel(actual, "pending actual");
            Call(row, "SetState", "关闭", "关闭", true, false, false); Layout(row);
            AssertRowGeometry(row, action, font.Size + "pt " + width + "px normal");
            Check(!OwnVisible((Label)Field(row, "state")) && !OwnVisible(actual) && row.Height <= pendingHeight, "normal row removes state paragraph and releases height");
            Observations.Add(new { font_pt = font.Size, width = width, row_width = row.Width, height = row.Height, pending_height = pendingHeight });
            Check(!host.Visible, "toggle geometry remains hidden");
        }
        using (var host = Host(font))
        using (var combo = (ComboBox)New("CompactChoiceComboBox"))
        using (var row = (Control)New("GreekFeatureRow", "ResolutionProbe", "游戏分辨率", "调整游戏画面的显示范围。", combo, null))
        {
            combo.Items.AddRange(new object[] { "原版分辨率", "1920 × 1080", "3840 × 2160" }); combo.SelectedIndex = 1;
            host.Controls.Add(row); row.Font = font; row.Width = width;
            Call(row, "SetState", "1920 × 1080", "1920 × 1080", true, false, true); Prepare(host);
            AssertRowGeometry(row, combo, font.Size + "pt " + width + "px choice");
            Check(combo.Width >= (int)Get(combo, "RequiredContentWidth") && !OwnVisible((Label)Field(row, "state")), "normal choice displays complete selected value without repeated current paragraph");
            Call(row, "SetState", "1920 × 1080", "3840 × 2160", true, true, true); Layout(row);
            Label state = (Label)Field(row, "state");
            Check(OwnVisible(state) && state.Text.Contains("当前：1920 × 1080") && state.Text.Contains("目标：3840 × 2160"), "pending choice retains actual and intended values");
            AssertLabel(state, "choice pending actual");
            Check(!host.Visible, "choice geometry remains hidden");
        }
    }

    private static void DisabledFeedback(Font font)
    {
        using (var host = Host(font))
        using (var value = new CheckBox { Name = "DisabledProbe", Checked = true })
        using (var action = (Control)New("TargetToggleButtons", value))
        {
            host.Controls.Add(action); Prepare(host);
            Button button = action.Controls.OfType<Button>().Single();
            Call(action, "SetObservedState", "启用", "启用", true, false, true);
            action.Size = action.GetPreferredSize(Size.Empty); Layout(action); host.Enabled = false;
            using (var enabled = Paint(button))
            {
                Color expected = SystemInformation.HighContrast ? SystemColors.Highlight : Theme("AccentSoft");
                Check(!button.Enabled && button.Text == "已开启" && (bool)Get(button, "Selected"), "disabled current enabled keeps readable identity");
                Check(enabled.GetPixel(button.Width / 2, 3).ToArgb() == expected.ToArgb(), "disabled enabled retains distinct color");
            }
            Call(action, "SetObservedState", "启用", "关闭", true, true, true);
            action.Size = action.GetPreferredSize(Size.Empty); Layout(action);
            using (var pending = Paint(button))
            {
                Color expected = SystemInformation.HighContrast ? SystemColors.Highlight : Theme("NoticeBack");
                Check(button.Text == "待关闭" && button.AccessibleDescription.Contains("当前：启用") && (bool)Get(button, "PendingTarget"), "disabled pending remains explicit about actual and draft");
                Check(pending.GetPixel(button.Width / 2, 3).ToArgb() == expected.ToArgb(), "disabled pending retains amber feedback");
            }
            host.Enabled = true;
            Check(button.Enabled && value.Checked, "parent reenable never changes target binding");
        }
    }

    private static void CompleteChoiceValues(Font font)
    {
        using (var host = Host(font))
        using (var combo = (ComboBox)New("CompactChoiceComboBox"))
        {
            string[] values = { "原版", "2 倍", "4 倍", "8 倍", "16 倍", "只放宽神庙影响范围", "神祇、怪物及士兵全部放宽", "3840 × 2160" };
            combo.Items.AddRange(values); host.Controls.Add(combo); combo.Font = font;
            Call(combo, "RefreshMetrics"); combo.Size = combo.GetPreferredSize(Size.Empty); Prepare(host);
            Check(combo.DropDownStyle == ComboBoxStyle.DropDownList && combo.DrawMode == DrawMode.OwnerDrawFixed && combo.FlatStyle == FlatStyle.Standard,
                "choice keeps native list keyboard and arrow with standard border");
            Check(combo.ItemHeight >= font.Height + 8 && combo.DropDownWidth >= combo.Width, "choice height and popup cover font and full control");
            int changes = 0; combo.SelectedIndexChanged += delegate { changes++; };
            for (int i = 0; i < values.Length; i++)
            {
                combo.SelectedIndex = i;
                Check(combo.Text == values[i] && combo.AccessibleDescription == values[i] && changes == i + 1, "native complete selection and one event " + values[i]);
                int required = TextRenderer.MeasureText(values[i], font, Size.Empty, TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix).Width;
                int closedWidth = combo.Width - SystemInformation.VerticalScrollBarWidth - 8;
                Check(closedWidth - 16 >= required, "complete closed item including arrow allowance " + values[i]);
                using (var bitmap = new Bitmap(combo.Width, combo.ItemHeight))
                using (Graphics graphics = Graphics.FromImage(bitmap))
                {
                    var args = new DrawItemEventArgs(graphics, font, new Rectangle(0, 0, closedWidth, combo.ItemHeight), i, DrawItemState.ComboBoxEdit);
                    Call(combo, "OnDrawItem", args);
                }
            }
            int before = changes; Call(combo, "RefreshMetrics"); Layout(combo);
            Check(changes == before && combo.SelectedIndex == values.Length - 1 && !host.Visible && !combo.DroppedDown, "remeasure leaves selected value and popup closed");
        }
    }

    private static void AssertRowGeometry(Control row, Control action, string name)
    {
        Check(row.ClientRectangle.Contains(action.Bounds), name + " action inside row");
        foreach (Label label in row.Controls.OfType<Label>().Where(item => !String.IsNullOrEmpty(item.Text)))
        {
            Check(OwnVisible(label) && row.ClientRectangle.Contains(label.Bounds), name + " label inside row " + label.Name);
            AssertLabel(label, name + " " + label.Name);
        }
        foreach (Button button in action.Controls.OfType<Button>())
        {
            Size required = (Size)Get(button, "RequiredTextSize"); Rectangle bounds = (Rectangle)Get(button, "TextContentBounds");
            Check(action.ClientRectangle.Contains(button.Bounds) && bounds.Width >= required.Width && bounds.Height >= required.Height, name + " complete single button");
        }
    }
    private static void AssertLabel(Label label, string name)
    {
        int height = TextRenderer.MeasureText(label.Text, label.Font, new Size(Math.Max(1, label.Width - label.Padding.Horizontal), Int32.MaxValue),
            TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl | TextFormatFlags.NoPrefix).Height;
        Check(label.Height >= height + label.Padding.Vertical, name + " full wrapped text height");
    }
    private static Form Host(Font font) { return new Form { AutoScaleMode = AutoScaleMode.None, Font = font, ClientSize = new Size(1000, 1400), ShowInTaskbar = false }; }
    private static void Prepare(Form host) { IntPtr unused = host.Handle; Layout(host); }
    private static void Layout(Control root) { for (int i = 0; i < 3; i++) { foreach (Control child in root.Controls) child.PerformLayout(); root.PerformLayout(); } }
    private static Bitmap Paint(Control control) { var result = new Bitmap(control.Width, control.Height); control.DrawToBitmap(result, new Rectangle(Point.Empty, result.Size)); return result; }
    private static bool OwnVisible(Control control) { return (bool)typeof(Control).GetMethod("GetState", Instance, null, new[] { typeof(int) }, null).Invoke(control, new object[] { 2 }); }
    private static object New(string name, params object[] args) { return Activator.CreateInstance(Product.GetType("ZeusTweaker." + name, true), Instance, null, args, null); }
    private static object Field(object value, string name) { return value.GetType().GetField(name, Instance).GetValue(value); }
    private static object Get(object value, string name) { return value.GetType().GetProperty(name, Instance).GetValue(value, null); }
    private static object Call(object value, string name, params object[] args)
    {
        Type[] parameters = args.Select(argument => argument.GetType()).ToArray();
        for (Type type = value.GetType(); type != null; type = type.BaseType)
        {
            MethodInfo method = type.GetMethod(name, Instance | BindingFlags.DeclaredOnly, null, parameters, null);
            if (method != null) return method.Invoke(value, args);
        }
        throw new MissingMethodException(value.GetType().FullName, name);
    }
    private static Color Theme(string name) { return (Color)Product.GetType("ZeusTweaker.EditorVisualTheme").GetField(name, Static).GetValue(null); }
    private static void Check(bool condition, string name) { Checks.Add(new { name = name, passed = condition }); if (!condition) throw new InvalidOperationException(name); }
    private static string Hash(byte[] bytes) { using (var hash = SHA256.Create()) return BitConverter.ToString(hash.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant(); }
}
