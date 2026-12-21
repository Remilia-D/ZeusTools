using System;
using System.Drawing;
using System.Windows.Forms;

namespace ZeusTweaker
{
    internal static class PendingChangesDialog
    {
        internal static bool Show(IWin32Window owner, string title, string description, string action)
        {
            return Show(owner, title, description, action, action == null ? "关闭" : "返回编辑");
        }

        private static bool Show(IWin32Window owner, string title, string description, string action, string cancelCaption)
        {
            using (Form dialog = CreateDialog(title, description, action, cancelCaption))
                return dialog.ShowDialog(owner) == DialogResult.OK;
        }

        internal static Form CreateDialog(string title, string description, string action, string cancelCaption)
        {
            var dialog = new Form { Text = title, StartPosition = FormStartPosition.CenterParent,
                Size = new Size(800, 570), MinimumSize = new Size(560, 380),
                Font = EditorVisualTheme.BodyFont(), BackColor = EditorVisualTheme.PageBack,
                ShowInTaskbar = false, MinimizeBox = false };
            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, Padding = new Padding(24) };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.Controls.Add(new Label { AutoSize = true, Dock = DockStyle.Fill, Text = title,
                ForeColor = EditorVisualTheme.Text, Font = new Font(dialog.Font.FontFamily, 14F, FontStyle.Bold),
                Margin = new Padding(0, 0, 0, 16) }, 0, 0);
            var surface = new ModernSurface { Dock = DockStyle.Fill, Padding = new Padding(16),
                Margin = Padding.Empty, FillColor = EditorVisualTheme.CardBack, BorderColor = EditorVisualTheme.CardBorder };
            surface.Controls.Add(new TextBox { Name = "PendingPreviewText", Dock = DockStyle.Fill, Multiline = true,
                ReadOnly = true, WordWrap = true, ScrollBars = ScrollBars.Vertical, Text = description,
                BorderStyle = BorderStyle.None, BackColor = EditorVisualTheme.CardBack, ForeColor = EditorVisualTheme.Text });
            layout.Controls.Add(surface, 0, 1);
            var buttons = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft,
                WrapContents = true, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Margin = Padding.Empty, Padding = new Padding(0, 16, 0, 0) };
            var cancel = new ModernButton { Text = cancelCaption, AutoSize = true, DialogResult = DialogResult.Cancel,
                Kind = ModernButtonKind.Standard, MinimumSize = new Size(88, 36), Margin = new Padding(8, 0, 0, 0) };
            if (action != null)
            {
                var accept = new ModernButton { Text = action, AutoSize = true, DialogResult = DialogResult.OK,
                    Kind = ModernButtonKind.Primary, MinimumSize = new Size(112, 36), Margin = new Padding(8, 0, 0, 0) };
                buttons.Controls.Add(accept);
            }
            buttons.Controls.Add(cancel);
            dialog.CancelButton = cancel; dialog.AcceptButton = cancel;
            layout.Controls.Add(buttons, 0, 2); dialog.Controls.Add(layout);
            EditorVisualTheme.Attach(dialog);
            return dialog;
        }
    }
}
