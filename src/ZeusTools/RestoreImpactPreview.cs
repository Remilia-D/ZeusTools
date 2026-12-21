using System;
using System.Drawing;
using System.Windows.Forms;

namespace ZeusTweaker
{
    internal static class RestoreImpactPreviewDialog
    {


        internal static bool Confirm(IWin32Window owner, string description, bool canRestore, string title)
        {
            using (Form dialog = CreateDialog(description, canRestore, title))
                return dialog.ShowDialog(owner) == DialogResult.Yes;
        }

        internal static Form CreateDialog(string description, bool canRestore, string title)
        {
            Form dialog = new Form();
            dialog.Text = title ?? "恢复影响预览";
            dialog.StartPosition = FormStartPosition.CenterParent;
            dialog.Size = new Size(820, 640);
            dialog.MinimumSize = new Size(640, 480);
            dialog.Font = new Font("Microsoft YaHei UI", 9F);
            TableLayoutPanel layout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                Padding = new Padding(12),
                ColumnCount = 1,
                RowCount = 2
            };
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            dialog.Controls.Add(layout);
            TextBox detail = new TextBox
            {
                Dock = DockStyle.Fill,
                Multiline = true,
                ReadOnly = true,
                ScrollBars = ScrollBars.Both,
                WordWrap = false,
                Text = ExecutableFeatureUiPresentation.LocalizeServiceMessage(description)
            };
            layout.Controls.Add(detail, 0, 0);
            FlowLayoutPanel actions = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.RightToLeft,
                WrapContents = true,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink
            };
            Button cancel = new Button { Text = canRestore ? "取消恢复" : "关闭", AutoSize = true, DialogResult = DialogResult.Cancel };
            actions.Controls.Add(cancel);
            if (canRestore)
            {
                Button restore = new Button { Text = "按此预览恢复", AutoSize = true, DialogResult = DialogResult.Yes };
                actions.Controls.Add(restore);
                dialog.AcceptButton = restore;
            }
            dialog.CancelButton = cancel;
            layout.Controls.Add(actions, 0, 1);
            EditorVisualTheme.Attach(dialog);
            return dialog;
        }
    }
}
