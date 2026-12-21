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

// Compile against the actual ZeusTools.Dev.dll, System.Core, Drawing, Forms and Web.Extensions.
// Arguments: report.json actual-candidate-sha256. Pure controls; never calls Show or ShowDialog.
internal static class ButtonGeometryProbe
{
    private const BindingFlags StaticMembers = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
    private const BindingFlags InstanceMembers = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private static readonly List<object> checks = new List<object>();
    private static Assembly product;
    private static int failures;

    [STAThread]
    private static int Main(string[] args)
    {
        string candidate = null, error = null;
        try
        {
            if (args.Length != 2) throw new ArgumentException("report.json actual-candidate-sha256");
            product = typeof(ZeusApplicationService).Assembly;
            candidate = Hash(File.ReadAllBytes(product.Location));
            Require(candidate == args[1], "actual candidate identity");
            Control.CheckForIllegalCrossThreadCalls = true;
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            foreach (float size in new[] { 9.5F, 14F, 19F })
            using (var font = new Font("Microsoft YaHei UI", size))
            {
                CheckModernCaptions(font);
                foreach (int width in new[] { 240, 404, 700 }) CheckLegacyColumns(font, width);
                CheckPresetColumn(font);
                CheckActionPanel("ProductionCandidateEditorForm", font);
                CheckActionPanel("GranaryCandidateEditorForm", font);
                CheckDialogs(font);
            }
        }
        catch (Exception exception)
        {
            while (exception is TargetInvocationException && exception.InnerException != null) exception = exception.InnerException;
            error = exception.ToString();
            if (failures == 0) { failures++; checks.Add(new { name = "probe completion", passed = false }); }
        }
        if (args.Length == 2)
            File.WriteAllText(args[0], new JavaScriptSerializer().Serialize(new
            {
                role = "button-geometry", passed = failures == 0, candidate_sha256 = candidate,
                checks_count = checks.Count, failed = failures, checks = checks, error = error,
                scope = "Pure hidden controls: actual button factories, dynamic EXE captions, Model preset columns, narrow action bars and real recovery/confirmation builders; no target files, recipes, visible UI or game"
            }), new UTF8Encoding(false));
        Console.WriteLine((failures == 0 ? "PASS" : "FAIL") + " button geometry: " + checks.Count + " checks");
        if (error != null) Console.Error.WriteLine(error);
        return failures == 0 ? 0 : 1;
    }

    private static void CheckModernCaptions(Font font)
    {
        string[] captions = { "选择游戏目录", "查看详情", "收起详情", "更新范围", "更新数值", "导出修改后的Model文件", "批准勾选项并重预览", "✓ 启用" };
        using (var button = (Button)Activator.CreateInstance(ProductType("ModernButton"), true))
        {
            button.Font = font;
            foreach (string caption in captions)
            foreach (string icon in new[] { "None", "Export" })
            {
                button.Text = caption;
                ProductType("ModernButton").GetProperty("Icon", InstanceMembers).SetValue(button, Enum.Parse(ProductType("ModernIcon"), icon), null);
                button.Size = button.GetPreferredSize(Size.Empty);
                Size required = (Size)ProductType("ModernButton").GetProperty("RequiredTextSize", InstanceMembers).GetValue(button, null);
                Rectangle bounds = (Rectangle)ProductType("ModernButton").GetProperty("TextContentBounds", InstanceMembers).GetValue(button, null);
                Require(bounds.Width >= required.Width && bounds.Height >= required.Height,
                    "modern text and icon budget " + font.Size + "pt " + caption + " " + icon);
            }
        }
    }

    private static void CheckLegacyColumns(Font font, int width)
    {
        using (var host = HiddenHost(font, width, 180))
        using (var grid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1, Margin = Padding.Empty })
        using (var bold = new Font(font, FontStyle.Bold))
        {
            grid.RowStyles.Add(new RowStyle(SizeType.Absolute, (int)Call("ExecutableFeatureGridLayout", "RowHeight", font)));
            var label = new Label { Text = "代表功能", Dock = DockStyle.Fill };
            var button = new Button { Dock = DockStyle.Fill, Margin = new Padding(3, 4, 3, 4), FlatStyle = FlatStyle.Flat };
            var choice = new ComboBox { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList };
            grid.Controls.Add(label, 0, 0); grid.Controls.Add(button, 1, 0); grid.Controls.Add(choice, 2, 0);
            host.Controls.Add(grid); Prepare(host);
            foreach (string caption in new[] { "读取中", "开启", "关闭", "不可用", "更新采购", "更新绘制", "清理旧补丁", "全部开启" })
            {
                button.Text = caption; button.Font = caption == "关闭" ? bold : font;
                Call("ExecutableFeatureGridLayout", "ConfigureRowColumns", grid, font, true);
                Layout(host);
                CheckButton(button, "legacy dynamic " + width + "px " + font.Size + "pt " + caption);
                int selectorWidth = (int)Call("ExecutableFeatureGridLayout", "SelectorMaximumWidth", grid, font);
                Require(selectorWidth <= Math.Max(1, (int)grid.ColumnStyles[2].Width), "selector follows measured action column");
            }
            grid.Controls.Remove(choice); choice.Dispose();
            grid.SetColumnSpan(button, 2); button.Text = "收起 114 项";
            Call("ExecutableFeatureGridLayout", "ConfigureRowColumns", grid, font, true); Layout(host);
            CheckButton(button, "legacy expanded count " + width + "px " + font.Size + "pt");
            grid.SetColumnSpan(button, 1); button.Text = "清理旧补丁";
            Call("ExecutableFeatureGridLayout", "ConfigureRowColumns", grid, font, false); Layout(host);
            CheckButton(button, "legacy no selector " + width + "px " + font.Size + "pt");
            Require(grid.ColumnStyles[2].Width == 0, "no selector column remains empty");
        }
    }

    private static void CheckPresetColumn(Font font)
    {
        using (var host = HiddenHost(font, 404, 180))
        using (var grid = new TableLayoutPanel { Dock = DockStyle.Top })
        using (var button = (Button)Activator.CreateInstance(ProductType("ModernButton"), true))
        {
            Call("ModelPresetGridLayout", "Configure", grid, font, true);
            button.Font = font; button.Dock = DockStyle.Fill; button.Margin = new Padding(3, 4, 3, 4);
            grid.Controls.Add(new Label { Text = "代表预设", Dock = DockStyle.Fill }, 0, 0);
            grid.Controls.Add(button, 1, 0); host.Controls.Add(grid); Prepare(host);
            foreach (string caption in new[] { "开启", "关闭", "更新范围", "更新数值" })
            { button.Text = caption; Layout(host); CheckButton(button, "preset " + font.Size + "pt " + caption); }
        }
    }

    private static void CheckActionPanel(string page, Font font)
    {
        using (var host = HiddenHost(font, 280, 380))
        using (var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2 })
        using (var actions = (FlowLayoutPanel)Call(page, "CreateActionsPanel"))
        {
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100)); root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.Controls.Add(new Panel { Dock = DockStyle.Fill }, 0, 0); root.Controls.Add(actions, 0, 1); host.Controls.Add(root);
            string[] captions = page == "ProductionCandidateEditorForm"
                ? new[] { "查看预览", "导出 Zeus.exe", "撤销预览" }
                : new[] { "生成预览", "应用到当前目标", "导出 Zeus.exe", "撤销草稿" };
            foreach (string caption in captions)
                actions.Controls.Add((Button)(page == "ProductionCandidateEditorForm"
                    ? Call(page, "CreateActionButton", caption)
                    : Call(page, "NewButton", caption, new EventHandler(delegate { }))));
            Prepare(host);
            foreach (Button button in actions.Controls) CheckButton(button, page + " wrapped footer " + font.Size + "pt " + button.Text);
            Require(actions.Height >= actions.Controls.Cast<Control>().Max(control => control.Bottom + control.Margin.Bottom), page + " footer grows to last row");
            Require(!host.Visible, "legacy controls remain hidden");
        }
    }

    private static void CheckDialogs(Font font)
    {
        foreach (bool canRestore in new[] { false, true })
        using (var dialog = (Form)Call("RestoreImpactPreviewDialog", "CreateDialog", "固定恢复说明", canRestore, "恢复影响预览"))
        {
            PrepareDialog(dialog, font);
            Button[] buttons = Descendants(dialog).OfType<Button>().ToArray();
            foreach (Button button in buttons) CheckButton(button, "restore dialog " + font.Size + "pt " + button.Text);
            Require(buttons.Length == (canRestore ? 2 : 1), "restore controls preserve availability");
            Require(((Button)dialog.CancelButton).DialogResult == DialogResult.Cancel, "restore cancel result preserved");
            Require(canRestore ? ((Button)dialog.AcceptButton).DialogResult == DialogResult.Yes : dialog.AcceptButton == null,
                "restore confirmation default preserved");
            Require(!dialog.Visible, "restore dialog never displayed");
        }
        foreach (string action in new[] { null, "执行变更", "放弃待执行修改", "批准冲突并重新检查" })
        using (var dialog = (Form)Call("PendingChangesDialog", "CreateDialog", "固定确认标题", "固定说明", action, action == null ? "关闭" : "返回编辑"))
        {
            PrepareDialog(dialog, font);
            foreach (Button button in Descendants(dialog).OfType<Button>()) CheckButton(button, "pending dialog " + font.Size + "pt " + button.Text);
            Require(Object.ReferenceEquals(dialog.AcceptButton, dialog.CancelButton), "pending confirmation default remains cancel");
            Require(((Button)dialog.CancelButton).DialogResult == DialogResult.Cancel, "pending cancel result preserved");
            Require(!dialog.Visible, "pending dialog never displayed");
        }
    }

    private static Form HiddenHost(Font font, int width, int height)
    { return new Form { Font = font, AutoScaleMode = AutoScaleMode.None, ClientSize = new Size(width, height), ShowInTaskbar = false }; }
    private static void PrepareDialog(Form dialog, Font font)
    { dialog.AutoScaleMode = AutoScaleMode.None; dialog.MinimumSize = Size.Empty; dialog.Font = font; dialog.ClientSize = new Size(420, 380); Prepare(dialog); }
    private static void Prepare(Form host) { IntPtr unused = host.Handle; Layout(host); }
    private static void Layout(Control root)
    { for (int pass = 0; pass < 3; pass++) { foreach (Control item in Descendants(root).Reverse()) item.PerformLayout(); root.PerformLayout(); } }
    private static IEnumerable<Control> Descendants(Control root)
    { foreach (Control item in root.Controls) { yield return item; foreach (Control child in Descendants(item)) yield return child; } }
    private static void CheckButton(Button button, string name)
    {
        Size required = button.GetPreferredSize(Size.Empty);
        Require(button.Width >= required.Width && button.Height >= required.Height, name + " natural size");
        Require(button.Parent.ClientRectangle.Contains(button.Bounds), name + " parent contains button");
    }
    private static Type ProductType(string name) { return product.GetType("ZeusTweaker." + name, true); }
    private static object Call(string type, string method, params object[] args)
    { return ProductType(type).GetMethod(method, StaticMembers).Invoke(null, args); }
    private static void Require(bool condition, string name)
    { checks.Add(new { name = name, passed = condition }); if (!condition) { failures++; throw new InvalidOperationException(name); } }
    private static string Hash(byte[] bytes)
    { using (var hash = SHA256.Create()) return BitConverter.ToString(hash.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant(); }
}
