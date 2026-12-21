using System;
using System.Drawing;
using System.Windows.Forms;

namespace ZeusTweaker
{
    internal static partial class EditorVisualTheme
    {
        internal static Color PageBack { get { return palette[ThemeColor.PageBack]; } }
        internal static Color SidebarBack { get { return palette[ThemeColor.SidebarBack]; } }
        internal static Color CardBack { get { return palette[ThemeColor.CardBack]; } }
        internal static Color CardBorder { get { return palette[ThemeColor.CardBorder]; } }
        internal static Color BorderStrong { get { return palette[ThemeColor.BorderStrong]; } }
        internal static Color GroupHeaderBack { get { return palette[ThemeColor.GroupHeaderBack]; } }
        internal static Color Text { get { return palette[ThemeColor.Text]; } }
        internal static Color MutedText { get { return palette[ThemeColor.MutedText]; } }
        internal static Color Accent { get { return palette[ThemeColor.Accent]; } }
        internal static Color AccentSoft { get { return palette[ThemeColor.AccentSoft]; } }
        internal static Color HoverBack { get { return palette[ThemeColor.HoverBack]; } }
        internal static Color NavigationBack { get { return palette[ThemeColor.NavigationBack]; } }
        internal static Color EnabledBack { get { return palette[ThemeColor.EnabledBack]; } }
        internal static Color EnabledText { get { return palette[ThemeColor.EnabledText]; } }
        internal static Color DisabledBack { get { return palette[ThemeColor.DisabledBack]; } }
        internal static Color DisabledText { get { return palette[ThemeColor.DisabledText]; } }
        internal static Color NoticeBack { get { return palette[ThemeColor.NoticeBack]; } }
        internal static Color NoticeText { get { return palette[ThemeColor.NoticeText]; } }
        internal static Color PrimaryText { get { return palette[ThemeColor.PrimaryText]; } }
        internal static Color PrimaryHover { get { return palette[ThemeColor.PrimaryHover]; } }
        internal static Color PrimaryPressed { get { return palette[ThemeColor.PrimaryPressed]; } }
        internal static Color GridLine { get { return palette[ThemeColor.GridLine]; } }
        internal static Color AlternateBack { get { return palette[ThemeColor.AlternateBack]; } }
        internal static Font BodyFont() { return new Font("Microsoft YaHei UI",9.5F,FontStyle.Regular,GraphicsUnit.Point); }
        internal static void StyleAction(Button button,bool selected)
        {
            var modern=button as ModernButton;
            if(modern!=null)
            {if(modern.Kind==ModernButtonKind.Segment||modern.Kind==ModernButtonKind.Navigation)modern.Selected=selected;else modern.Kind=selected?ModernButtonKind.Primary:ModernButtonKind.Standard;return;}
            button.FlatStyle=FlatStyle.Flat;button.FlatAppearance.BorderColor=selected?Accent:CardBorder;button.FlatAppearance.BorderSize=1;
            button.BackColor=selected?Accent:CardBack;button.ForeColor=selected?PrimaryText:Text;button.UseVisualStyleBackColor=false;
        }
        internal static void StyleCombo(ComboBox box)
        {
            box.FlatStyle=FlatStyle.Flat;box.BackColor=CardBack;box.ForeColor=Text;box.IntegralHeight=true;
            if(box.DrawMode!=DrawMode.OwnerDrawFixed)
            {
                box.DrawMode=DrawMode.OwnerDrawFixed;
                box.DrawItem+=delegate(object sender,DrawItemEventArgs e)
                {
                    if(e.Index<0)return;bool selected=(e.State&DrawItemState.Selected)!=0;
                    using(var brush=new SolidBrush(selected?AccentSoft:CardBack))e.Graphics.FillRectangle(brush,e.Bounds);
                    TextRenderer.DrawText(e.Graphics,box.GetItemText(box.Items[e.Index]),e.Font,new Rectangle(e.Bounds.X+8,e.Bounds.Y,e.Bounds.Width-12,e.Bounds.Height),box.Enabled?Text:SystemColors.GrayText,TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine|TextFormatFlags.EndEllipsis);
                    e.DrawFocusRectangle();
                };
            }
            box.ItemHeight=Math.Max(28,box.Font.Height+10);
        }
        internal static void StyleGrid(DataGridView grid)
        {
            grid.BackgroundColor=CardBack;grid.BorderStyle=BorderStyle.None;grid.CellBorderStyle=DataGridViewCellBorderStyle.SingleHorizontal;
            grid.GridColor=GridLine;grid.EnableHeadersVisualStyles=false;
            grid.ColumnHeadersBorderStyle=DataGridViewHeaderBorderStyle.None;
            grid.ColumnHeadersDefaultCellStyle.BackColor=SidebarBack;grid.ColumnHeadersDefaultCellStyle.ForeColor=Text;
            grid.ColumnHeadersDefaultCellStyle.Font=new Font(grid.Font,FontStyle.Bold);grid.ColumnHeadersDefaultCellStyle.Padding=new Padding(8,6,8,6);
            grid.DefaultCellStyle.BackColor=CardBack;grid.DefaultCellStyle.ForeColor=Text;grid.DefaultCellStyle.SelectionBackColor=Accent;grid.DefaultCellStyle.SelectionForeColor=PrimaryText;grid.DefaultCellStyle.Padding=new Padding(7,4,7,4);
            grid.RowTemplate.Height=Math.Max(32,grid.Font.Height+14);grid.ColumnHeadersHeight=Math.Max(38,grid.Font.Height+18);
            grid.AlternatingRowsDefaultCellStyle.BackColor=AlternateBack;
        }
    }
}
