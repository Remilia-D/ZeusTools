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
// Pure hidden controls and in-memory painting. No Show/ShowDialog, target files or recipes.
internal static class FeatureStateControlsProbe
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
            StatesAndTargetSemantics();
            foreach (float size in new[] { 9.5F, 14F, 19F })
            using (var font = new Font("Microsoft YaHei UI", size))
            {
                foreach (int width in new[] { 200, 440, 760 }) LayoutAt(font, width);
                DisabledSelection(font);
            }
        }
        catch (Exception caught)
        { while (caught is TargetInvocationException && caught.InnerException != null) caught = caught.InnerException; error = caught; }
        if (args.Length == 2) File.WriteAllText(args[0], new JavaScriptSerializer().Serialize(new
        {
            role = "feature-state-controls", passed = error == null, candidate_sha256 = candidate,
            checks_count = Checks.Count, failed = error == null ? 0 : 1, checks = Checks, observations = Observations,
            error = error == null ? null : error.ToString(),
            scope = "Actual shared controls: observed current states versus target, unknown/partial/tier cases, narrow and large-font layout, disabled selection paint; no target IO, visible UI, screenshots or game"
        }), new UTF8Encoding(false));
        Console.WriteLine(error == null ? "PASS feature state controls " + Checks.Count : error.ToString());
        return error == null ? 0 : 1;
    }

    private static void StatesAndTargetSemantics()
    {
        using (var host = Host(new Font("Microsoft YaHei UI", 9.5F)))
        using (var value = new CheckBox { Name = "StateProbeTarget", ThreeState = true, CheckState = CheckState.Indeterminate })
        using (var action = (Control)New("TargetToggleButtons", value))
        using (var row = (Control)New("GreekFeatureRow", "StateProbe", "动画修复", "改善动画播放。", action, null))
        {
            host.Controls.Add(row); row.Width = 760; Prepare(host);
            Label state = (Label)Field(row, "state");
            int targetChanges = 0; value.CheckStateChanged += delegate { targetChanges++; };
            var cases = new[]
            {
                new { Current = "启用", Known = true, Enabled = true },
                new { Current = "关闭", Known = true, Enabled = false },
                new { Current = "4 倍", Known = true, Enabled = true },
                new { Current = "部分启用", Known = true, Enabled = true },
                new { Current = "自定义", Known = true, Enabled = false },
                new { Current = "未知", Known = false, Enabled = false },
                new { Current = "不可用", Known = false, Enabled = false },
                new { Current = "读取失败", Known = false, Enabled = false }
            };
            foreach (var item in cases)
            {
                Call(row, "SetState", item.Current, "未执行的目标", item.Known, false, item.Enabled); Layout(row);
                Check(OwnVisible(state) && state.Text == "当前：" + item.Current, "always show observed " + item.Current);
                Check(!state.Text.Contains("未执行的目标") && !state.Text.Contains("待执行"), "normal state does not claim a pending target");
                Check((bool)Call(row, "Matches", "", false, true) == (item.Known && item.Enabled), "enabled filter uses observed state " + item.Current);
            }
            Call(row, "SetState", "关闭", "启用", true, true, false);
            Check(state.Text == "当前：关闭 → 目标：启用 · 待执行" && !(bool)Call(row, "Matches", "", false, true) &&
                (bool)Call(row, "Matches", "", true, false), "pending enable preserves actual disabled state");
            Call(row, "SetState", "4 倍", "关闭", true, true, true);
            Check(state.Text.Contains("当前：4 倍") && state.Text.Contains("目标：关闭") && (bool)Call(row, "Matches", "", false, true), "pending disable preserves actual tier");
            Call(row, "SetState", "", "", false, false, false);
            Check(state.Text == "当前：尚未读取" && targetChanges == 0 && value.CheckState == CheckState.Indeterminate,
                "presentation never mutates target or turns missing state into disabled");
            Button on = action.Controls.OfType<Button>().First(button => button.Name.EndsWith("On"));
            Button off = action.Controls.OfType<Button>().First(button => button.Name.EndsWith("Off"));
            Check(!(bool)Get(on, "Selected") && !(bool)Get(off, "Selected"), "indeterminate target selects neither button");
            Call(on, "OnClick", EventArgs.Empty); Layout(row);
            Check(value.CheckState == CheckState.Checked && targetChanges == 1 && (bool)Get(on, "Selected") && !(bool)Get(off, "Selected"), "enable click preserves one bound target event");
            Call(off, "OnClick", EventArgs.Empty); Layout(row);
            Check(value.CheckState == CheckState.Unchecked && targetChanges == 2 && !(bool)Get(on, "Selected") && (bool)Get(off, "Selected"), "disable click preserves one bound target event");
            Check(on.AccessibleName.Contains("目标") && off.AccessibleName.Contains("目标") && off.AccessibleDescription.Contains("已选择关闭目标"), "target controls are identified separately from current state");
            value.CheckState = CheckState.Indeterminate;
            Check(!(bool)Get(on, "Selected") && !(bool)Get(off, "Selected"), "unknown target clears both selections");
            Check(!host.Visible, "state controls stay hidden");
        }
    }

    private static void LayoutAt(Font font, int width)
    {
        using (var host = Host(font))
        using (var value = new CheckBox { Name = "LayoutProbeTarget", ThreeState = true, Checked = true })
        using (var action = (Control)New("TargetToggleButtons", value))
        using (var row = (Control)New("GreekFeatureRow", "LayoutProbe", "实体上限扩容", "扩大城市可容纳的实体数量。", action,
            "重要：扩容存档不能由原版读取，关闭功能不会恢复已有存档的兼容性。"))
        {
            host.Controls.Add(row); row.Font = font; row.Width = width;
            Call(row, "SetState", "部分启用（保留当前状态）", "启用全部功能", true, true, true); Prepare(host);
            AssertRowGeometry(row, action, font.Size + "pt " + width + "px pending");
            Call(row, "SetState", "关闭", "关闭", true, false, false); Layout(row);
            AssertRowGeometry(row, action, font.Size + "pt " + width + "px current");
            Label title = (Label)Field(row, "title"), description = (Label)Field(row, "description"), state = (Label)Field(row, "state");
            Check(title.Left == description.Left && description.Left == state.Left, "title description and current state align");
            if (action.Top == row.Padding.Top)
                Check(title.Right <= action.Left && description.Right <= action.Left && state.Right <= action.Left, "wide row keeps complete left column apart from targets");
            else Check(action.Top >= state.Bottom, "narrow row puts target below readable current state");
            if (width == 200 && font.Size == 19F)
            {
                Button[] buttons = action.Controls.OfType<Button>().ToArray();
                Check(buttons[1].Top > buttons[0].Top, "large target buttons stack instead of shrinking text");
            }
            Observations.Add(new { font_pt = font.Size, width = width, height = row.Height, action = action.Bounds.ToString() });
            Check(!host.Visible, "layout remains hidden");
        }
        using (var host = Host(font))
        using (var combo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList })
        using (var row = (Control)New("GreekFeatureRow", "ResolutionProbe", "游戏分辨率", "调整游戏画面的显示范围。", combo, null))
        {
            combo.Items.AddRange(new object[] { "还原", "1920 × 1080", "3840 × 2160" }); combo.SelectedIndex = 1;
            host.Controls.Add(row); row.Font = font; row.Width = width;
            Call(row, "SetState", "1920 × 1080", "1920 × 1080", true, false, true); Prepare(host);
            AssertRowGeometry(row, combo, font.Size + "pt " + width + "px resolution");
            Check(((Label)Field(row, "state")).Text == "当前：1920 × 1080", "resolution retains actual current tier without pending changes");
        }
    }

    private static void DisabledSelection(Font font)
    {
        using (var host = Host(font))
        using (var value = new CheckBox { Name = "DisabledProbe", Checked = true })
        using (var action = (Control)New("TargetToggleButtons", value))
        {
            host.Controls.Add(action); action.Size = action.GetPreferredSize(Size.Empty); Prepare(host);
            Button on = action.Controls.OfType<Button>().First(button => button.Name.EndsWith("On"));
            Button off = action.Controls.OfType<Button>().First(button => button.Name.EndsWith("Off"));
            host.Enabled = false;
            using (var selected = Paint(on)) using (var ordinary = Paint(off))
            {
                Color expected = SystemInformation.HighContrast ? SystemColors.Highlight : Theme("AccentSoft");
                Check(!on.Enabled && !off.Enabled && (bool)Get(on, "Selected") && !(bool)Get(off, "Selected"), "parent disable keeps target identity");
                Check(selected.GetPixel(on.Width / 2, 3).ToArgb() == expected.ToArgb() &&
                    selected.GetPixel(on.Width / 2, 3).ToArgb() != ordinary.GetPixel(off.Width / 2, 3).ToArgb(), "disabled selected target retains distinct paint");
                Check(on.Text.Contains("✓") && on.AccessibleDescription.Contains("已选择"), "disabled target retains text and accessible selection feedback");
            }
            host.Enabled = true;
            Check(on.Enabled && off.Enabled && value.Checked && (bool)Get(on, "Selected"), "reenabling does not reset target");
        }
    }

    private static void AssertRowGeometry(Control row, Control action, string name)
    {
        Check(row.ClientRectangle.Contains(action.Bounds), name + " target inside row");
        foreach (Label label in row.Controls.OfType<Label>().Where(item => !String.IsNullOrEmpty(item.Text)))
        {
            Check(OwnVisible(label) && row.ClientRectangle.Contains(label.Bounds), name + " label inside row " + label.Name);
            int textHeight = TextRenderer.MeasureText(label.Text, label.Font,
                new Size(Math.Max(1, label.Width - label.Padding.Horizontal), Int32.MaxValue),
                TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl | TextFormatFlags.NoPrefix).Height;
            Check(label.Height >= textHeight + label.Padding.Vertical, name + " complete label height " + label.Name);
        }
        foreach (Button button in action.Controls.OfType<Button>())
        {
            Size required = (Size)Get(button, "RequiredTextSize"); Rectangle textBounds = (Rectangle)Get(button, "TextContentBounds");
            Check(action.ClientRectangle.Contains(button.Bounds) && textBounds.Width >= required.Width && textBounds.Height >= required.Height, name + " complete target button " + button.Name);
        }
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
