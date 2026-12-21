using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace ZeusTweaker
{
    internal enum ModernButtonKind { Standard, Primary, Quiet, Navigation, Segment, Disclosure }
    internal enum ModernIcon { None, Home, Display, Adjust, Grid, Restore, Folder, Search, Refresh, ArrowDown, Export, ArrowRight }

    internal static class ModernDrawing
    {
        internal static GraphicsPath Rounded(RectangleF rect, float radius)
        {
            var path = new GraphicsPath();
            float d = Math.Max(1, Math.Min(radius * 2, Math.Min(rect.Width, rect.Height)));
            path.AddArc(rect.X, rect.Y, d, d, 180, 90);
            path.AddArc(rect.Right - d, rect.Y, d, d, 270, 90);
            path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
            path.AddArc(rect.X, rect.Bottom - d, d, d, 90, 90); path.CloseFigure();
            return path;
        }
        internal static void Icon(Graphics g, ModernIcon icon, Rectangle bounds, Color color)
        {
            if (icon == ModernIcon.None) return;
            GraphicsState saved = g.Save();
            g.TranslateTransform(bounds.X, bounds.Y); g.ScaleTransform(bounds.Width / 20F, bounds.Height / 20F);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var pen = new Pen(color, 1.6F) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            {
                switch (icon)
                {
                    case ModernIcon.Home:
                        g.DrawLines(pen, new[] { new PointF(2,9),new PointF(10,2),new PointF(18,9) });
                        g.DrawLines(pen, new[] { new PointF(4,8),new PointF(4,18),new PointF(8,18),new PointF(8,12),new PointF(12,12),new PointF(12,18),new PointF(16,18),new PointF(16,8) }); break;
                    case ModernIcon.Display:
                        g.DrawRectangle(pen, 2,3,16,11); g.DrawLine(pen,10,14,10,18);g.DrawLine(pen,6,18,14,18); break;
                    case ModernIcon.Adjust:
                        for (int n=0;n<3;n++) { float x=4+n*6; g.DrawLine(pen,x,2,x,18); float y=n==1?6:13; using(var brush=new SolidBrush(EditorVisualTheme.CardBack))g.FillEllipse(brush,x-2,y-2,4,4);g.DrawEllipse(pen,x-2,y-2,4,4); } break;
                    case ModernIcon.Grid:
                        g.DrawRectangle(pen,2,2,16,16);g.DrawLine(pen,2,8,18,8);g.DrawLine(pen,8,2,8,18);g.DrawLine(pen,2,13,18,13); break;
                    case ModernIcon.Restore:
                    case ModernIcon.Refresh:
                        g.DrawArc(pen,3,3,14,14,215,295);g.DrawLines(pen,new[]{new PointF(2,3),new PointF(2,8),new PointF(7,8)});
                        if(icon==ModernIcon.Restore){g.DrawLine(pen,10,6,10,10);g.DrawLine(pen,10,10,13,12);}break;
                    case ModernIcon.Folder:
                        g.DrawLines(pen,new[]{new PointF(2,6),new PointF(2,3),new PointF(8,3),new PointF(10,6),new PointF(18,6),new PointF(18,17),new PointF(2,17),new PointF(2,6),new PointF(18,6)});break;
                    case ModernIcon.Search:
                        g.DrawEllipse(pen,2,2,11,11);g.DrawLine(pen,12,12,18,18);break;
                    case ModernIcon.ArrowDown:
                        g.DrawLines(pen,new[]{new PointF(5,8),new PointF(10,13),new PointF(15,8)});break;
                    case ModernIcon.ArrowRight:
                        g.DrawLines(pen,new[]{new PointF(8,5),new PointF(13,10),new PointF(8,15)});break;
                    case ModernIcon.Export:
                        g.DrawLines(pen,new[]{new PointF(3,10),new PointF(3,17),new PointF(17,17),new PointF(17,10)});g.DrawLine(pen,10,13,10,2);g.DrawLines(pen,new[]{new PointF(6,6),new PointF(10,2),new PointF(14,6)});break;
                }
            }
            g.Restore(saved);
        }
    }

    // Native Button behavior (keyboard, dialogs, accessibility) with a shared visual layer.
    internal sealed class ModernButton : Button
    {
        private ModernButtonKind kind;
        private ModernIcon icon;
        private bool selected, hover, pressed, pendingTarget;
        private Font measuredFont;
        private string measuredText;
        private bool measuredMnemonic;
        private Size measuredTextSize;
        internal ModernButtonKind Kind { get { return kind; } set { if(kind==value)return;kind=value; Invalidate(); } }
        internal ModernIcon Icon { get { return icon; } set { if(icon==value)return;icon=value; PerformLayout(); if(Parent!=null)Parent.PerformLayout(this,"PreferredSize"); Invalidate(); } }
        internal bool PendingTarget { get { return pendingTarget; } set { if(pendingTarget==value)return;pendingTarget=value; Invalidate(); } }
        internal bool Selected { get { return selected; } set { if(selected==value)return;selected=value; AccessibleDescription=value?"已选中":null; Invalidate(); } }
        internal ModernButton()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            FlatStyle=FlatStyle.Flat; FlatAppearance.BorderSize=0; UseVisualStyleBackColor=false;
            BackColor=EditorVisualTheme.CardBack; ForeColor=EditorVisualTheme.Text;
            MinimumSize=new Size(64,34); Padding=new Padding(12,5,12,5); Cursor=Cursors.Hand;
            AutoSize=true; AutoSizeMode=AutoSizeMode.GrowAndShrink;
        }
        internal Size RequiredTextSize
        {
            get
            {
                if (!Object.ReferenceEquals(measuredFont, Font) || measuredText != Text || measuredMnemonic != UseMnemonic)
                {
                    measuredFont = Font; measuredText = Text; measuredMnemonic = UseMnemonic;
                    measuredTextSize = TextRenderer.MeasureText(Text, Font, Size.Empty,
                        TextFormatFlags.SingleLine | (UseMnemonic ? TextFormatFlags.Default : TextFormatFlags.NoPrefix));
                }
                return measuredTextSize;
            }
        }
        protected override void OnHandleCreated(EventArgs e) { measuredFont = null; base.OnHandleCreated(e); }
        internal Rectangle TextContentBounds { get { int glyph=icon==ModernIcon.None?0:28;
            return new Rectangle(Padding.Left+glyph,Padding.Top,Math.Max(1,Width-Padding.Horizontal-glyph),Math.Max(1,Height-Padding.Vertical)); } }
        public override Size GetPreferredSize(Size proposedSize)
        {
            Size text=RequiredTextSize;
            return new Size(Math.Max(MinimumSize.Width,text.Width+Padding.Horizontal+(icon==ModernIcon.None?0:28)),Math.Max(MinimumSize.Height,text.Height+Padding.Vertical));
        }
        protected override void OnMouseEnter(EventArgs e){base.OnMouseEnter(e);hover=true;Invalidate();}
        protected override void OnMouseLeave(EventArgs e){base.OnMouseLeave(e);hover=false;pressed=false;Invalidate();}
        protected override void OnMouseDown(MouseEventArgs e){base.OnMouseDown(e);if(e.Button==MouseButtons.Left)pressed=true;Invalidate();}
        protected override void OnMouseUp(MouseEventArgs e){base.OnMouseUp(e);pressed=false;Invalidate();}
        protected override void OnKeyDown(KeyEventArgs e){if(e.KeyCode==Keys.Space)pressed=true;base.OnKeyDown(e);Invalidate();}
        protected override void OnKeyUp(KeyEventArgs e){pressed=false;base.OnKeyUp(e);Invalidate();}
        protected override void OnGotFocus(EventArgs e){base.OnGotFocus(e);Invalidate();}
        protected override void OnLostFocus(EventArgs e){base.OnLostFocus(e);pressed=false;Invalidate();}
        protected override void OnEnabledChanged(EventArgs e){base.OnEnabledChanged(e);Invalidate();}
        protected override void OnPaint(PaintEventArgs e)
        {
            if(Width<3||Height<3)return;
            Graphics g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;
            Color parent=Parent==null?EditorVisualTheme.PageBack:Parent.BackColor;
            if(parent.A==0)parent=EditorVisualTheme.CardBack;
            g.Clear(parent);
            bool navigation=kind==ModernButtonKind.Navigation, segment=kind==ModernButtonKind.Segment || kind==ModernButtonKind.Disclosure;
            Color fill=EditorVisualTheme.CardBack, line=EditorVisualTheme.CardBorder, ink=EditorVisualTheme.Text;
            if(kind==ModernButtonKind.Primary){fill=EditorVisualTheme.Accent;line=fill;ink=EditorVisualTheme.PrimaryText;}
            else if(navigation||kind==ModernButtonKind.Quiet){fill=selected?EditorVisualTheme.AccentSoft:parent;line=fill;ink=selected?EditorVisualTheme.Accent:EditorVisualTheme.Text;}
            else if(segment){fill=selected?EditorVisualTheme.AccentSoft:parent;line=selected?EditorVisualTheme.Accent:EditorVisualTheme.CardBorder;ink=selected?EditorVisualTheme.Accent:EditorVisualTheme.MutedText;}
            if(pendingTarget){fill=EditorVisualTheme.NoticeBack;line=EditorVisualTheme.NoticeText;ink=EditorVisualTheme.NoticeText;}
            if(hover&&Enabled&&!pendingTarget)fill=kind==ModernButtonKind.Primary?EditorVisualTheme.PrimaryHover:EditorVisualTheme.HoverBack;
            if(pressed&&Enabled&&!pendingTarget)fill=kind==ModernButtonKind.Primary?EditorVisualTheme.PrimaryPressed:EditorVisualTheme.AccentSoft;
            bool retainedSelection=selected&&(segment||navigation);
            if(!Enabled)
            {
                fill=pendingTarget?EditorVisualTheme.NoticeBack:retainedSelection?EditorVisualTheme.AccentSoft:EditorVisualTheme.DisabledBack;
                line=pendingTarget?EditorVisualTheme.NoticeText:retainedSelection?EditorVisualTheme.Accent:EditorVisualTheme.CardBorder;
                ink=pendingTarget?EditorVisualTheme.NoticeText:retainedSelection?EditorVisualTheme.Accent:EditorVisualTheme.MutedText;
            }
            if(SystemInformation.HighContrast)
            {
                bool highlighted=pendingTarget||retainedSelection||(Enabled&&kind==ModernButtonKind.Primary);
                fill=highlighted?SystemColors.Highlight:SystemColors.Control;
                ink=highlighted?SystemColors.HighlightText:Enabled?SystemColors.ControlText:SystemColors.GrayText;
                line=SystemColors.ControlText;
            }
            using(var path=ModernDrawing.Rounded(new RectangleF(.5F,.5F,Width-1,Height-1),6))
            using(var brush=new SolidBrush(fill))using(var pen=new Pen(line)){g.FillPath(brush,path);g.DrawPath(pen,path);}
            if(navigation&&selected)using(var pen=new Pen(EditorVisualTheme.Accent,3){StartCap=LineCap.Round,EndCap=LineCap.Round})g.DrawLine(pen,3,12,3,Height-12);
            Rectangle textBounds=TextContentBounds;
            if(icon!=ModernIcon.None){int glyph=20;ModernDrawing.Icon(g,icon,new Rectangle(Padding.Left,(Height-glyph)/2,glyph,glyph),ink);}
            TextFormatFlags flags=TextFormatFlags.SingleLine|TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis;
            flags|=navigation||TextAlign==ContentAlignment.MiddleLeft?TextFormatFlags.Left:TextFormatFlags.HorizontalCenter;
            if(!UseMnemonic)flags|=TextFormatFlags.NoPrefix;else if(!ShowKeyboardCues)flags|=TextFormatFlags.HidePrefix;
            TextRenderer.DrawText(g,Text,Font,textBounds,ink,flags);
            if(Focused&&ShowFocusCues)ControlPaint.DrawFocusRectangle(g,new Rectangle(5,5,Width-10,Height-10),ink,fill);
        }
    }

    // Keep native selection, popup, keyboard and accessibility. In dark mode the
    // closed field is painted as well: the Windows visual-style arrow ignores BackColor.
    internal sealed class CompactChoiceComboBox : ComboBox
    {
        private const TextFormatFlags ItemTextFlags = TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix;
        private Font measuredFont;
        private string[] measuredItems;
        private string measuredSelection;
        private int measuredWidth;
        private bool hover;
        internal CompactChoiceComboBox()
        {
            DropDownStyle = ComboBoxStyle.DropDownList; DrawMode = DrawMode.OwnerDrawFixed;
            FlatStyle = FlatStyle.Standard; BackColor = EditorVisualTheme.CardBack; ForeColor = EditorVisualTheme.Text;
            IntegralHeight = true; Margin = Padding.Empty; RefreshMetrics();
        }
        internal int RequiredContentWidth
        {
            get
            {
                // Captions may change without changing the item count (including the
                // legacy resolution placeholder). Compare them before reusing widths.
                bool changed = !Object.ReferenceEquals(measuredFont, Font) ||
                    measuredItems == null || measuredItems.Length != Items.Count || measuredSelection != Text;
                if (!changed)
                    for (int i = 0; i < Items.Count; i++)
                        if (measuredItems[i] != GetItemText(Items[i])) { changed = true; break; }
                if (changed)
                {
                    measuredFont = Font; measuredSelection = Text;
                    measuredItems = new string[Items.Count];
                    int width = TextRenderer.MeasureText(Text ?? String.Empty, Font, Size.Empty, ItemTextFlags).Width;
                    for (int i = 0; i < Items.Count; i++)
                    {
                        measuredItems[i] = GetItemText(Items[i]);
                        width = Math.Max(width, TextRenderer.MeasureText(measuredItems[i], Font, Size.Empty, ItemTextFlags).Width);
                    }
                    measuredWidth = width;
                }
                return Math.Max(124, measuredWidth + 24 + SystemInformation.VerticalScrollBarWidth);
            }
        }
        internal void RefreshMetrics()
        {
            int height = Math.Max(26, Font.Height + 8);
            if (ItemHeight != height) ItemHeight = height;
            int width = Math.Max(Width, RequiredContentWidth);
            if (DropDownWidth != width) DropDownWidth = width;
        }
        public override Size GetPreferredSize(Size proposedSize)
        { return new Size(Math.Max(MinimumSize.Width, RequiredContentWidth), Math.Max(MinimumSize.Height, PreferredHeight)); }
        protected override void OnFontChanged(EventArgs e)
        { base.OnFontChanged(e); RefreshMetrics(); if (Parent != null) Parent.PerformLayout(this, "PreferredSize"); }
        protected override void OnHandleCreated(EventArgs e) { measuredFont = null; base.OnHandleCreated(e); }
        protected override void OnSizeChanged(EventArgs e) { base.OnSizeChanged(e); RefreshMetrics(); }
        protected override void OnDropDown(EventArgs e) { RefreshMetrics(); base.OnDropDown(e); Invalidate(); }
        protected override void OnDropDownClosed(EventArgs e) { base.OnDropDownClosed(e); Invalidate(); }
        protected override void OnSelectedIndexChanged(EventArgs e)
        { base.OnSelectedIndexChanged(e); AccessibleDescription = SelectedIndex < 0 ? "尚未选择档位" : GetItemText(SelectedItem); Invalidate(); }
        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hover = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hover = false; Invalidate(); }
        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
        protected override void OnEnabledChanged(EventArgs e) { base.OnEnabledChanged(e); Invalidate(); }

        [StructLayout(LayoutKind.Sequential)]
        private struct PaintInfo
        {
            internal IntPtr Hdc;
            internal int Erase;
            internal int Left, Top, Right, Bottom;
            internal int Restore, IncUpdate;
            internal uint Reserved1, Reserved2, Reserved3, Reserved4, Reserved5, Reserved6, Reserved7, Reserved8;
        }
        [DllImport("user32.dll")] private static extern IntPtr BeginPaint(IntPtr window, out PaintInfo info);
        [DllImport("user32.dll")] private static extern bool EndPaint(IntPtr window, ref PaintInfo info);
        protected override void WndProc(ref Message m)
        {
            bool custom = DropDownStyle == ComboBoxStyle.DropDownList && EditorVisualTheme.IsDark &&
                !EditorVisualTheme.IsHighContrast;
            if (custom && m.Msg == 0x0014) { m.Result = new IntPtr(1); return; } // WM_ERASEBKGND
            if (custom && (m.Msg == 0x0317 || m.Msg == 0x0318) && m.WParam != IntPtr.Zero)
            { // WM_PRINT / WM_PRINTCLIENT: also used by offscreen rendering.
                long flags = m.LParam.ToInt64();
                if ((flags & 0x04) != 0 && ((flags & 0x01) == 0 || Visible))
                    using (var g = Graphics.FromHdc(m.WParam)) PaintDarkField(g);
                m.Result = IntPtr.Zero; return;
            }
            if (custom && m.Msg == 0x000F)
            {
                PaintInfo info; IntPtr dc = BeginPaint(Handle, out info);
                try
                {
                    if (dc != IntPtr.Zero && ClientSize.Width > 0 && ClientSize.Height > 0)
                        using (var g = Graphics.FromHdc(dc))
                        using (var buffer = BufferedGraphicsManager.Current.Allocate(g, ClientRectangle))
                        { PaintDarkField(buffer.Graphics); buffer.Render(g); }
                }
                finally { EndPaint(Handle, ref info); }
                m.Result = IntPtr.Zero; return;
            }
            base.WndProc(ref m);
        }
        private void PaintDarkField(Graphics g)
        {
            if (Width < 2 || Height < 2) return;
            Color fill = Enabled ? (hover || DroppedDown ? EditorVisualTheme.HoverBack : EditorVisualTheme.CardBack) : EditorVisualTheme.DisabledBack;
            Color ink = Enabled ? EditorVisualTheme.Text : EditorVisualTheme.MutedText;
            Color border = Enabled && (Focused || DroppedDown) ? EditorVisualTheme.Accent : EditorVisualTheme.BorderStrong;
            g.Clear(fill);
            float scale = g.DpiX / 96F;
            int inset = Math.Max(6, (int)Math.Round(8 * scale));
            int arrow = Math.Max(24, (int)Math.Round(28 * scale));
            bool rtl = RightToLeft == RightToLeft.Yes;
            Rectangle text = new Rectangle(rtl ? arrow : inset, 1, Math.Max(1, Width - arrow - inset), Height - 2);
            string caption = SelectedIndex >= 0 ? GetItemText(SelectedItem) : Text;
            TextRenderer.DrawText(g, caption, Font, text, ink, ItemTextFlags | TextFormatFlags.VerticalCenter |
                TextFormatFlags.EndEllipsis | (rtl ? TextFormatFlags.Right | TextFormatFlags.RightToLeft : TextFormatFlags.Left));
            int glyph = Math.Max(12, (int)Math.Round(16 * scale));
            int x = rtl ? (arrow - glyph) / 2 : Width - (arrow + glyph) / 2;
            ModernDrawing.Icon(g, ModernIcon.ArrowDown, new Rectangle(x, (Height - glyph) / 2, glyph, glyph), ink);
            using (var pen = new Pen(border)) g.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
            if (Focused && ShowFocusCues)
                ControlPaint.DrawFocusRectangle(g, new Rectangle(text.X - 2, 3, text.Width + 2, Height - 6), ink, fill);
        }
        protected override void OnDrawItem(DrawItemEventArgs e)
        {
            bool selected = (e.State & DrawItemState.Selected) != 0;
            Color fill = selected ? EditorVisualTheme.AccentSoft : EditorVisualTheme.CardBack;
            Color ink = Enabled ? selected ? EditorVisualTheme.Accent : EditorVisualTheme.Text : EditorVisualTheme.MutedText;
            if (SystemInformation.HighContrast)
            { fill = selected ? SystemColors.Highlight : SystemColors.Window; ink = selected ? SystemColors.HighlightText : SystemColors.WindowText; }
            using (var brush = new SolidBrush(fill)) e.Graphics.FillRectangle(brush, e.Bounds);
            string text = e.Index >= 0 && e.Index < Items.Count ? GetItemText(Items[e.Index]) : Text;
            var bounds = new Rectangle(e.Bounds.X + 8, e.Bounds.Y, Math.Max(1, e.Bounds.Width - 16), e.Bounds.Height);
            TextRenderer.DrawText(e.Graphics, text, Font, bounds, ink, ItemTextFlags | TextFormatFlags.VerticalCenter);
            if ((e.State & DrawItemState.Focus) != 0) e.DrawFocusRectangle();
            base.OnDrawItem(e);
        }
    }

    internal class ModernSurface : Panel
    {
        private Color fill=EditorVisualTheme.CardBack, border=EditorVisualTheme.CardBorder;
        private int radius=8; private bool accent;
        internal Color FillColor { get{return fill;} set{if(fill==value)return;fill=value;Invalidate();} }
        internal Color BorderColor { get{return border;} set{if(border==value)return;border=value;Invalidate();} }
        internal int CornerRadius { get{return radius;} set{if(radius==value)return;radius=value;Invalidate();} }
        internal bool AccentLine { get{return accent;} set{if(accent==value)return;accent=value;Invalidate();} }
        internal ModernSurface(){SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.ResizeRedraw,true);BackColor=EditorVisualTheme.CardBack;Padding=new Padding(1);}
        protected override void OnPaintBackground(PaintEventArgs e)
        {
            Color backdrop=Parent==null?EditorVisualTheme.PageBack:Parent.BackColor;if(backdrop.A==0)backdrop=EditorVisualTheme.PageBack;
            e.Graphics.Clear(backdrop);
            if(Width<3||Height<3)return;e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;
            using(var path=ModernDrawing.Rounded(new RectangleF(.5F,.5F,Width-1,Height-1),radius))using(var brush=new SolidBrush(fill))using(var pen=new Pen(border)){e.Graphics.FillPath(brush,path);e.Graphics.DrawPath(pen,path);}
        }
        protected override void OnPaint(PaintEventArgs e)
        {base.OnPaint(e);if(accent&&Height>24)using(var pen=new Pen(EditorVisualTheme.Accent,3){StartCap=LineCap.Round,EndCap=LineCap.Round})e.Graphics.DrawLine(pen,2,12,2,Height-12);}
    }

    internal sealed class ModernInputFrame : ModernSurface
    {
        private readonly Control input;private readonly ModernIcon icon;
        internal ModernInputFrame(Control input,ModernIcon icon)
        {
            this.input=input;this.icon=icon;Name=input.Name+"Frame";Height=38;MinimumSize=new Size(60,34);CornerRadius=6;
            input.Dock=DockStyle.None;input.Margin=Padding.Empty;input.BackColor=EditorVisualTheme.CardBack;input.ForeColor=EditorVisualTheme.Text;
            var text=input as TextBox;if(text!=null)text.BorderStyle=BorderStyle.None;
            input.GotFocus+=delegate{BorderColor=EditorVisualTheme.Accent;};input.LostFocus+=delegate{BorderColor=EditorVisualTheme.CardBorder;};
            Controls.Add(input);
        }
        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);if(input==null)return;int left=icon==ModernIcon.None?12:38;
            int h=input is TextBox&&!((TextBox)input).Multiline?input.PreferredSize.Height:Math.Max(1,Height-16);
            input.SetBounds(left,Math.Max(2,(Height-h)/2),Math.Max(1,Width-left-12),Math.Min(h,Math.Max(1,Height-4)));
        }
        protected override void OnPaint(PaintEventArgs e){base.OnPaint(e);if(icon!=ModernIcon.None)ModernDrawing.Icon(e.Graphics,icon,new Rectangle(12,(Height-18)/2,18,18),EditorVisualTheme.MutedText);}
    }

    internal sealed class ModernFilterCheckBox : CheckBox
    {
        private bool hover;
        internal ModernFilterCheckBox(){SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.ResizeRedraw,true);AutoSize=true;MinimumSize=new Size(80,34);Cursor=Cursors.Hand;Padding=new Padding(12,5,12,5);}
        public override Size GetPreferredSize(Size proposedSize){var s=TextRenderer.MeasureText(Text,Font);return new Size(Math.Max(MinimumSize.Width,s.Width+42),Math.Max(34,s.Height+10));}
        protected override void OnMouseEnter(EventArgs e){base.OnMouseEnter(e);hover=true;Invalidate();}
        protected override void OnMouseLeave(EventArgs e){base.OnMouseLeave(e);hover=false;Invalidate();}
        protected override void OnCheckedChanged(EventArgs e){base.OnCheckedChanged(e);Invalidate();}
        protected override void OnPaint(PaintEventArgs e)
        {
            if(Width<3||Height<3)return;var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;
            Color fill=Checked?EditorVisualTheme.AccentSoft:hover?EditorVisualTheme.HoverBack:EditorVisualTheme.CardBack;
            Color ink=Enabled?(Checked?EditorVisualTheme.Accent:EditorVisualTheme.MutedText):SystemColors.GrayText;
            g.Clear(Parent==null?EditorVisualTheme.PageBack:Parent.BackColor);
            using(var path=ModernDrawing.Rounded(new RectangleF(.5F,.5F,Width-1,Height-1),6))using(var brush=new SolidBrush(fill))using(var pen=new Pen(Checked?EditorVisualTheme.Accent:EditorVisualTheme.CardBorder)){g.FillPath(brush,path);g.DrawPath(pen,path);}
            int y=Height/2;using(var pen=new Pen(ink,1.5F)){g.DrawRectangle(pen,12,y-5,10,10);if(Checked)g.DrawLines(pen,new[]{new Point(14,y),new Point(17,y+3),new Point(21,y-3)});}
            TextRenderer.DrawText(g,Text,Font,new Rectangle(30,3,Math.Max(1,Width-36),Height-6),ink,TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine|TextFormatFlags.EndEllipsis);
            if(Focused&&ShowFocusCues)ControlPaint.DrawFocusRectangle(g,new Rectangle(4,4,Width-8,Height-8),ink,fill);
        }
    }

    internal sealed class ModernBrand : Control
    {
        internal ModernBrand(){SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer,true);AccessibleName="宙斯与波塞冬游戏工具";}
        protected override void OnPaint(PaintEventArgs e)
        {
            var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;
            using(var path=ModernDrawing.Rounded(new RectangleF(4,14,36,40),9))using(var brush=new SolidBrush(EditorVisualTheme.Accent))g.FillPath(brush,path);
            using(var pen=new Pen(EditorVisualTheme.PrimaryText,1.8F){StartCap=LineCap.Round,EndCap=LineCap.Round,LineJoin=LineJoin.Round})
            {g.DrawLine(pen,22,22,22,47);g.DrawLines(pen,new[]{new Point(14,25),new Point(14,32),new Point(22,37),new Point(30,32),new Point(30,25)});g.DrawLine(pen,19,25,22,21);g.DrawLine(pen,22,21,25,25);}
            using(var heading=new Font(Font.FontFamily,14F,FontStyle.Bold))
            {TextRenderer.DrawText(g,"游戏工具",heading,new Rectangle(50,14,Math.Max(1,Width-50),25),EditorVisualTheme.Text,TextFormatFlags.Left|TextFormatFlags.SingleLine);}
            TextRenderer.DrawText(g,"宙斯与波塞冬",Font,new Rectangle(50,40,Math.Max(1,Width-50),22),EditorVisualTheme.MutedText,TextFormatFlags.Left|TextFormatFlags.SingleLine);
        }
    }
}
