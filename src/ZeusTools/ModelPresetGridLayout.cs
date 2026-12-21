using System;
using System.Drawing;
using System.Windows.Forms;

namespace ZeusTweaker
{
    /// <summary>Responsive three-column layout for Model preset cards.</summary>
    internal static class ModelPresetGridLayout
    {
        internal const int NameColumn = 0;
        internal const int ActionColumn = 1;
        internal const int ChoiceColumn = 2;

        internal static int CardHeight(Font font)
        {
            return Math.Max(56, Scale(font, 62));
        }

        internal static int MinimumCardWidth(Font font)
        {
            return Scale(font, 404);
        }

        internal static int GetColumnCount(int availableWidth, Font font, int panelPaddingWidth,
            int cardMarginWidth, int verticalScrollBarWidth)
        {
            int twoColumnWidth = GetAvailableCardWidth(availableWidth, 2, panelPaddingWidth,
                cardMarginWidth, verticalScrollBarWidth);
            return twoColumnWidth >= MinimumCardWidth(font) ? 2 : 1;
        }

        internal static int GetCardWidth(int availableWidth, int columnCount,
            int panelPaddingWidth, int cardMarginWidth, int verticalScrollBarWidth)
        {
            int columns = Math.Max(1, Math.Min(2, columnCount));
            return Math.Max(1, GetAvailableCardWidth(availableWidth, columns, panelPaddingWidth,
                cardMarginWidth, verticalScrollBarWidth));
        }

        internal static void Configure(TableLayoutPanel card, Font font, bool hasChoice)
        {
            if (card == null) throw new ArgumentNullException("card");
            card.ColumnCount = 3;
            card.RowCount = 1;
            card.ColumnStyles.Clear();
            card.RowStyles.Clear();
            int actionWidth;
            using (var measure = new ModernButton { Font = font, Text = "更新范围", Margin = new Padding(3, 4, 3, 4) })
            {
                actionWidth = measure.GetPreferredSize(Size.Empty).Width;
                measure.Text = "更新数值";
                actionWidth = Math.Max(actionWidth, measure.GetPreferredSize(Size.Empty).Width) + measure.Margin.Horizontal;
            }
            actionWidth = Math.Max(Scale(font, 78), actionWidth);
            if (hasChoice)
            {
                card.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
                card.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, actionWidth));
                card.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            }
            else
            {
                card.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
                card.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, actionWidth));
                card.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 0));
            }
            card.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            card.Height = CardHeight(font);
            card.MinimumSize = new Size(0, CardHeight(font));
            card.Padding = new Padding(6, 3, 6, 3);
            card.Margin = new Padding(5, 4, 5, 4);
            card.CellBorderStyle = TableLayoutPanelCellBorderStyle.None;
            card.BorderStyle = BorderStyle.FixedSingle;
        }

        private static int Scale(Font font, int pixels)
        {
            int fontHeight = font == null ? 17 : Math.Max(1, font.Height);
            return (int)Math.Ceiling(pixels * fontHeight / 17.0);
        }

        private static int GetAvailableCardWidth(int availableWidth, int columnCount,
            int panelPaddingWidth, int cardMarginWidth, int verticalScrollBarWidth)
        {
            int columns = Math.Max(1, Math.Min(2, columnCount));
            int usableWidth = Math.Max(0, availableWidth - Math.Max(0, panelPaddingWidth) -
                Math.Max(0, verticalScrollBarWidth) - Math.Max(0, cardMarginWidth) * columns);
            return usableWidth / columns;
        }
    }
}
