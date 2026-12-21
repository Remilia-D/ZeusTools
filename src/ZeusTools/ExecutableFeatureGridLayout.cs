using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace ZeusTweaker
{
    /// <summary>Responsive layout rules used only by the EXE feature page.</summary>
    internal static class ExecutableFeatureGridLayout
    {
        internal const int DualColumnMinimumWidth = 820;
        internal const int ColumnGap = 12;
        internal const int CardVerticalGap = 10;
        internal const int FeatureColumnCount = 3;
        internal const int SelectorColumn = 2;
        internal const int ExpandButtonColumnSpan = 2;

        internal struct RowColumnWidths
        {
            internal readonly int Name;
            internal readonly int Action;
            internal readonly int Option;

            internal RowColumnWidths(int name, int action, int option)
            {
                Name = name;
                Action = action;
                Option = option;
            }
        }

        internal static int ResolveColumnCount(int availableWidth)
        {
            return ResolveColumnCount(availableWidth, 17);
        }

        internal static int ResolveColumnCount(int availableWidth, int fontHeight)
        {
            if (fontHeight < 1) fontHeight = 17;
            int breakpoint = Scale(fontHeight, 404) * 2 + ColumnGap;
            return availableWidth >= breakpoint ? 2 : 1;
        }

        internal static int ResolveCardWidth(int availableWidth, int columnCount)
        {
            if (availableWidth < 1) return 1;
            if (columnCount < 1 || columnCount > 2)
                throw new ArgumentOutOfRangeException("columnCount");
            int gaps = (columnCount - 1) * ColumnGap;
            return Math.Max(1, (availableWidth - gaps) / columnCount);
        }

        internal static RowColumnWidths ResolveRowColumns(int availableWidth, int fontHeight)
        {
            return ResolveRowColumns(availableWidth, fontHeight, true);
        }

        internal static RowColumnWidths ResolveRowColumns(int availableWidth, int fontHeight, bool hasChoice)
        {
            if (availableWidth < 0) availableWidth = 0;
            if (fontHeight < 1) fontHeight = 17;
            if (availableWidth < FeatureColumnCount)
                return ResolveCompressedRowColumns(availableWidth);

            int action = Math.Min(Scale(fontHeight, 78), availableWidth / 3);
            if (!hasChoice)
                return new RowColumnWidths(availableWidth - action, action, 0);
            int name = (availableWidth - action) / 2;
            int option = availableWidth - name - action;

            int minimumOption = Scale(fontHeight, 96);
            if (option < minimumOption)
                return ResolveCompressedRowColumns(availableWidth);

            return new RowColumnWidths(name, action, option);
        }

        internal static int RowHeight(Font font)
        {
            if (font == null) throw new ArgumentNullException("font");
            using (var measure = new Button { Font = font, Text = "清理旧补丁", AutoSize = true })
                return Math.Max(font.Height + 16, measure.GetPreferredSize(Size.Empty).Height + 8);
        }

        internal static Label NameLabel(string name, string text, int indent)
        {
            return new Label
            {
                Name = name,
                Text = text,
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft,
                AutoEllipsis = true,
                Margin = Padding.Empty,
                Padding = new Padding(indent, 0, 8, 0),
                BackColor = Color.Transparent,
                ForeColor = EditorVisualTheme.Text,
                AccessibleName = text,
                AccessibleDescription = text
            };
        }

        internal static void ApplyCardWidths(FlowLayoutPanel container,
            IList<Panel> cards, int availableWidth, Font font)
        {
            if (container == null) throw new ArgumentNullException("container");
            if (cards == null) throw new ArgumentNullException("cards");
            if (font == null) throw new ArgumentNullException("font");

            int columns = ResolveColumnCount(availableWidth, font.Height);
            int cardWidth = ResolveCardWidth(availableWidth, columns);
            container.SuspendLayout();
            for (int index = 0; index < cards.Count; index++)
            {
                Panel card = cards[index];
                if (card == null) continue;
                card.Width = cardWidth;
                int column = index % columns;
                card.Margin = new Padding(0, 0,
                    column == columns - 1 ? 0 : ColumnGap, CardVerticalGap);
            }
            container.ResumeLayout(true);
        }

        internal static void ConfigureRowColumns(TableLayoutPanel grid, Font font, bool hasChoice)
        {
            if (grid == null) throw new ArgumentNullException("grid");
            if (font == null) throw new ArgumentNullException("font");

            RowColumnWidths widths = ResolveRowColumns(grid.ClientSize.Width, font.Height, hasChoice);
            int requiredAction = widths.Action;
            foreach (Control control in grid.Controls)
            {
                Button button = control as Button;
                if (button == null || grid.GetColumn(button) != 1) continue;
                int required = button.GetPreferredSize(Size.Empty).Width + button.Margin.Horizontal;
                if (grid.GetColumnSpan(button) > 1 && hasChoice)
                    required = Math.Max(0, required * 2 - grid.ClientSize.Width);
                requiredAction = Math.Max(requiredAction, required);
            }
            int remaining = Math.Max(0, grid.ClientSize.Width - requiredAction);
            int name = hasChoice ? remaining / 2 : remaining;
            widths = new RowColumnWidths(name, requiredAction, hasChoice ? remaining - name : 0);
            if (grid.ColumnStyles.Count != FeatureColumnCount)
            {
                grid.ColumnCount = FeatureColumnCount;
                grid.ColumnStyles.Clear();
                grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, widths.Name));
                grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, widths.Action));
                grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, widths.Option));
            }
            else
            {
                grid.ColumnStyles[0].SizeType = SizeType.Absolute;
                grid.ColumnStyles[0].Width = widths.Name;
                grid.ColumnStyles[1].SizeType = SizeType.Absolute;
                grid.ColumnStyles[1].Width = widths.Action;
                grid.ColumnStyles[2].SizeType = SizeType.Absolute;
                grid.ColumnStyles[2].Width = widths.Option;
            }
            grid.CellBorderStyle = TableLayoutPanelCellBorderStyle.None;
        }

        internal static int SelectorMaximumWidth(TableLayoutPanel grid, Font font)
        {
            if (grid == null) throw new ArgumentNullException("grid");
            if (font == null) throw new ArgumentNullException("font");
            float option = grid.ColumnStyles.Count >= FeatureColumnCount
                ? grid.ColumnStyles[SelectorColumn].Width
                : ResolveRowColumns(grid.ClientSize.Width, font.Height).Option;
            return Math.Max(1, (int)option - Scale(font.Height, 6));
        }

        internal static int Scale(Font font, int pixels)
        {
            if (font == null) throw new ArgumentNullException("font");
            return Scale(font.Height, pixels);
        }

        private static int Scale(int fontHeight, int pixels)
        {
            return Math.Max(1, (int)Math.Ceiling(pixels * fontHeight / 17.0));
        }

        private static RowColumnWidths ResolveCompressedRowColumns(int availableWidth)
        {
            if (availableWidth <= 0) return new RowColumnWidths(0, 0, 0);
            if (availableWidth < FeatureColumnCount)
            {
                int name = 1;
                int action = availableWidth >= 2 ? 1 : 0;
                int option = availableWidth - name - action;
                return new RowColumnWidths(name, action, option);
            }
            if (availableWidth == FeatureColumnCount)
                return new RowColumnWidths(1, 1, 1);

            int compressedName = availableWidth * 32 / 100;
            int compressedAction = availableWidth * 36 / 100;
            compressedName = Math.Max(1, compressedName);
            compressedAction = Math.Max(1, compressedAction);
            int compressedOption = availableWidth - compressedName - compressedAction;
            return new RowColumnWidths(compressedName, compressedAction, compressedOption);
        }

    }
}
