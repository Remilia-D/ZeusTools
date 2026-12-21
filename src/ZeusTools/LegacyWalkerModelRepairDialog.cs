using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace ZeusTweaker
{
    internal sealed class LegacyWalkerModelRepairDialog : Form
    {
        private readonly CheckedListBox choices;
        private readonly List<ModelBatchValueSnapshot> candidates;
        internal IEnumerable<string> SelectedIds {
            get { return choices.CheckedIndices.Cast<int>().Select(index => candidates[index].CapabilityId).ToArray(); }
        }
        internal LegacyWalkerModelRepairDialog(IEnumerable<ModelBatchValueSnapshot> values)
        {
            candidates = values.ToList();
            Text = "选择旧版行人 Model 移速字段";
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(720, 510);
            MinimumSize = new Size(560, 400);
            AutoScaleMode = AutoScaleMode.Dpi;
            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3,
                Padding = new Padding(12) };
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.Controls.Add(new Label { AutoSize = true, MaximumSize = new Size(680, 0),
                Text = "以下行人字段当前为 18。无法区分旧预设与自定义值，请只勾选确认要恢复的字段；默认均不勾选。\r\n" +
                    "按各难度原版值恢复。EXE 移速增强仍需在功能页关闭，然后退出游戏再重开。" }, 0, 0);
            choices = new CheckedListBox { Dock = DockStyle.Fill, CheckOnClick = true,
                IntegralHeight = false, HorizontalScrollbar = true };
            foreach (var item in candidates)
                choices.Items.Add(item.Difficulty + " · " + item.ObjectName + " · Speed：18 → " + item.BaselineValue, false);
            layout.Controls.Add(choices, 0, 1);
            var buttons = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft };
            var cancel = new Button { Text = "取消", DialogResult = DialogResult.Cancel, AutoSize = true };
            var preview = new Button { Text = "预览所选修复", AutoSize = true, Enabled = false };
            preview.Click += (sender, args) => { DialogResult = DialogResult.OK; Close(); };
            choices.ItemCheck += (sender, args) => {
                int count = choices.CheckedItems.Count + (args.NewValue == CheckState.Checked ? 1 : -1);
                preview.Enabled = count > 0;
            };
            var all = new Button { Text = "全选", AutoSize = true };
            all.Click += (sender, args) => { for (int i = 0; i < choices.Items.Count; i++) choices.SetItemChecked(i, true); };
            var none = new Button { Text = "全不选", AutoSize = true };
            none.Click += (sender, args) => { for (int i = 0; i < choices.Items.Count; i++) choices.SetItemChecked(i, false); };
            buttons.Controls.AddRange(new Control[] { cancel, preview, all, none });
            layout.Controls.Add(buttons, 0, 2);
            Controls.Add(layout);
            CancelButton = cancel;
        }
    }
}
