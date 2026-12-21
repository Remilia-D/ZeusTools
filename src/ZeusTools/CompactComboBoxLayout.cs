using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Windows.Forms;

namespace ZeusTweaker
{
    internal static class CompactComboBoxLayout
    {
        private sealed class PopupWidthBinding
        {
            internal EventHandler SizeChanged;
        }

        private static readonly ConditionalWeakTable<ComboBox, PopupWidthBinding> PopupBindings =
            new ConditionalWeakTable<ComboBox, PopupWidthBinding>();

        internal static int MeasureWidth(IEnumerable<string> itemTexts, Font font,
            int minimumWidth, int maximumWidth)
        {
            if (font == null) throw new ArgumentNullException("font");
            if (minimumWidth < 1 || maximumWidth < minimumWidth)
                throw new ArgumentOutOfRangeException("minimumWidth");

            int widestText = 0;
            foreach (string itemText in itemTexts ?? Enumerable.Empty<string>())
            {
                Size measured = TextRenderer.MeasureText(itemText ?? String.Empty, font, Size.Empty,
                    TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
                widestText = Math.Max(widestText, measured.Width);
            }

            int padding = Math.Max(20, (int)Math.Ceiling(font.Height * 0.85));
            int desiredWidth = Math.Max(minimumWidth, widestText + padding);
            return Math.Min(maximumWidth, desiredWidth);
        }

        internal static int FitToItems(ComboBox combo, int minimumWidth, int maximumWidth,
            ToolTip clippedItemToolTip)
        {
            if (combo == null) throw new ArgumentNullException("combo");
            string[] itemTexts = combo.Items.Cast<object>().Select(combo.GetItemText).ToArray();
            if (combo.DropDownStyle == ComboBoxStyle.DropDown && !String.IsNullOrEmpty(combo.Text) &&
                !itemTexts.Contains(combo.Text, StringComparer.Ordinal))
                itemTexts = itemTexts.Concat(new[] { combo.Text }).ToArray();

            int width = MeasureWidth(itemTexts, combo.Font, minimumWidth, maximumWidth);
            combo.Width = width;
            BindPopupWidthToControl(combo);

            if (clippedItemToolTip != null)
            {
                int textLimit = Math.Max(1, width - Math.Max(20, (int)Math.Ceiling(combo.Font.Height * 0.85)));
                string[] clippedItems = itemTexts.Where(item => TextRenderer.MeasureText(item, combo.Font, Size.Empty,
                    TextFormatFlags.SingleLine | TextFormatFlags.NoPadding).Width > textLimit)
                    .Distinct(StringComparer.Ordinal).ToArray();
                if (clippedItems.Length > 0)
                    clippedItemToolTip.SetToolTip(combo, String.Join(Environment.NewLine, clippedItems));
            }
            return width;
        }

        internal static void BindPopupWidthToControl(ComboBox combo)
        {
            if (combo == null || combo.DropDownStyle == ComboBoxStyle.Simple) return;
            PopupWidthBinding binding;
            if (!PopupBindings.TryGetValue(combo, out binding))
            {
                binding = new PopupWidthBinding();
                binding.SizeChanged = delegate
                {
                    if (!combo.IsDisposed && combo.DropDownStyle != ComboBoxStyle.Simple && combo.Width > 0 &&
                        combo.DropDownWidth != combo.Width)
                        combo.DropDownWidth = combo.Width;
                };
                PopupBindings.Add(combo, binding);
                combo.SizeChanged += binding.SizeChanged;
            }
            if (combo.Width > 0 && combo.DropDownWidth != combo.Width)
                combo.DropDownWidth = combo.Width;
        }
    }
}
