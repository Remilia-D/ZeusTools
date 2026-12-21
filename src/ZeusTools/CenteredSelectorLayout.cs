using System;
using System.Windows.Forms;

namespace ZeusTweaker
{
    internal static class CenteredSelectorLayout
    {
        internal static void Apply(ComboBox selector)
        {
            if (selector == null) throw new ArgumentNullException("selector");
            // TableLayoutPanel centers a fixed-height control when neither vertical edge is anchored.
            selector.Dock = DockStyle.None;
            selector.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            selector.Margin = new Padding(4, 0, 6, 0);
        }
    }
}
