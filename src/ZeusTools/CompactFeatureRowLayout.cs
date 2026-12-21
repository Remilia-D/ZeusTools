using System;
using System.Drawing;
using System.Windows.Forms;

namespace ZeusTweaker
{
    /// <summary>Shared compact columns for Model presets and EXE features.</summary>
    internal static class CompactFeatureRowLayout
    {
        internal const int NameColumn = 0;
        internal const int ActionColumn = 1;
        internal const int OptionColumn = 2;
        internal const int StateColumn = 3;

        internal static int RowHeight(Font font) { return font.Height + 17; }
        private static int Scale(Font font, int pixels)
        {
            return (int)Math.Ceiling(pixels * font.Height / 17.0);
        }

        internal static void Configure(TableLayoutPanel grid, Font font)
        {
            grid.ColumnCount = 4;
            grid.ColumnStyles.Clear();
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, Scale(font, 296)));
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, Scale(font, 76)));
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, Scale(font, 184)));
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            grid.MinimumSize = new Size(Scale(font, 736), 0);
            grid.CellBorderStyle = TableLayoutPanelCellBorderStyle.None;
        }

        internal static Label NameLabel(string name, string text, int indent)
        {
            return new Label
            {
                Name = name, Text = text, Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true,
                Margin = new Padding(indent, 0, 8, 0), AccessibleName = text,
                AccessibleDescription = text
            };
        }
    }
}
