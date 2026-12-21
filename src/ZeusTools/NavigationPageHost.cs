using System;
using System.Drawing;
using System.Windows.Forms;

namespace ZeusTweaker
{
    // Preserve native page selection/focus contracts; the sidebar is the sole tab header.
    internal sealed class NavigationPageHost : TabControl
    {
        internal NavigationPageHost()
        {
            Appearance = TabAppearance.FlatButtons;
            SizeMode = TabSizeMode.Fixed;
            ItemSize = new Size(1, 1);
            Padding = Point.Empty;
        }
        public override Rectangle DisplayRectangle { get { return ClientRectangle; } }
        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            foreach (TabPage page in TabPages) page.Bounds = ClientRectangle;
        }
        protected override void WndProc(ref Message message)
        {
            if (message.Msg == 0x1328) { message.Result = new IntPtr(1); return; }
            base.WndProc(ref message);
        }
    }
}
