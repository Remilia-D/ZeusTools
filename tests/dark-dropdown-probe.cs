using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows.Forms;

// Hidden HWNDs only: print the real native control, never show a form or change system preferences.
internal static class DarkDropdownProbe
{
    const BindingFlags Flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
    static Assembly product; static Type theme; static int failed;
    static readonly List<object> checks = new List<object>();
    static readonly List<object> samples = new List<object>();
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] static extern bool GetUpdateRect(IntPtr hwnd, IntPtr rect, bool erase);
    static void Check(bool ok, string name) { checks.Add(new { name=name, passed=ok }); if (!ok) failed++; }
    static Color ColorOf(string name) { return (Color)theme.GetProperty(name, Flags).GetValue(null, null); }
    static void Mode(bool dark) { theme.GetMethod("ApplyResolved", Flags).Invoke(null, new object[]{dark,false}); }
    static void Pixels(ComboBox box, string label, string directory, bool dark)
    {
        using (var bitmap = new Bitmap(box.Width, box.Height))
        {
            box.DrawToBitmap(bitmap, box.ClientRectangle);
            bitmap.Save(Path.Combine(directory, label+".png"), ImageFormat.Png);
            int bright=0,total=0; Color fill=bitmap.GetPixel(box.Width-11,5);
            // Closed arrow field corners are outside both the text and the glyph.
            for(int y=4;y<10;y++) for(int x=box.Width-17;x<box.Width-5;x++)
            {Color c=bitmap.GetPixel(x,y);if(c.R>200&&c.G>200&&c.B>200)bright++;total++;}
            samples.Add(new {name=label,bright_pixels=bright,total=total,arrow_sample=fill.ToArgb(),height=box.Height});
            Check(dark ? bright==0 : bright>total/2, label+" arrow field follows active theme");
        }
    }
    [STAThread] static int Main(string[] args)
    {
        string error=null,hash=null;
        try
        {
            if(args.Length!=3)throw new ArgumentException("assembly report expectedSHA");
            using(var h=SHA256.Create())hash=BitConverter.ToString(h.ComputeHash(File.ReadAllBytes(args[0]))).Replace("-", "").ToLowerInvariant();
            Check(hash==args[2],"actual assembly SHA");
            Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
            product=Assembly.LoadFrom(Path.GetFullPath(args[0]));theme=product.GetType("ZeusTweaker.EditorVisualTheme",true);
            Mode(false);
            using(var root=new Form {Size=new Size(480,160)})
            using(var box=(ComboBox)Activator.CreateInstance(product.GetType("ZeusTweaker.CompactChoiceComboBox",true),true))
            {
                box.Font=new Font("Microsoft YaHei UI",9.5F);box.Width=220;
                box.Items.AddRange(new object[]{"原版","1920 × 1080","3840 × 2160"});box.SelectedIndex=1;
                root.Controls.Add(box);var handle=root.Handle;handle=box.Handle;
                using(var session=(IDisposable)Activator.CreateInstance(product.GetType("ZeusTweaker.EditorThemeSession",true),Flags,null,new object[]{root,false},null))
                {
                    string output=Path.GetDirectoryName(Path.GetFullPath(args[1]));Directory.CreateDirectory(output);
                    int changed=0;box.SelectedIndexChanged+=delegate{changed++;};
                    Mode(true);Pixels(box,"dark-enabled",output,true);
                    box.Enabled=false;Pixels(box,"dark-disabled",output,true);box.Enabled=true;
                    Mode(false);Pixels(box,"light-enabled",output,false);
                    Mode(true);Pixels(box,"dark-again",output,true);
                    Check(box.SelectedIndex==1&&changed==0,"theme and enabled changes preserve selection without draft events");
                    Check(!root.Visible&&!box.DroppedDown,"probe does not display application or popup");
                    SendMessage(box.Handle,0x0100,new IntPtr((int)Keys.Down),IntPtr.Zero);
                    SendMessage(box.Handle,0x0101,new IntPtr((int)Keys.Down),IntPtr.Zero);
                    Check(box.SelectedIndex==2&&changed==1,"native down key changes selection exactly once");
                    Check(box.AccessibilityObject.Role==AccessibleRole.ComboBox,"native combo accessibility retained");
                    box.SelectedIndex=-1;Pixels(box,"dark-empty-selection",output,true);
                    box.SelectedIndex=1;box.RightToLeft=RightToLeft.Yes;Pixels(box,"dark-rtl",output,true);box.RightToLeft=RightToLeft.No;
                    box.Font=new Font("Microsoft YaHei UI",18F);box.Width=340;
                    Pixels(box,"dark-large-font",output,true);
                    Check(box.ItemHeight>=box.Font.Height+8,"scaled text fits item height");
                    int stable=changed;for(int n=0;n<12;n++)using(var frame=new Bitmap(box.Width,box.Height))box.DrawToBitmap(frame,box.ClientRectangle);
                    Check(changed==stable,"repainting does not change values or publish drafts");
                    using(var print=new Bitmap(box.Width,box.Height))using(var g=Graphics.FromImage(print))
                    {
                        g.Clear(Color.Magenta);IntPtr dc=g.GetHdc();
                        try{SendMessage(box.Handle,0x0317,dc,new IntPtr(0x05));}finally{g.ReleaseHdc(dc);}
                        Check(print.GetPixel(10,5).ToArgb()==Color.Magenta.ToArgb(),"WM_PRINT respects CHECKVISIBLE for hidden control");
                        dc=g.GetHdc();try{SendMessage(box.Handle,0x0318,dc,IntPtr.Zero);}finally{g.ReleaseHdc(dc);}
                        Check(print.GetPixel(10,5).ToArgb()==Color.Magenta.ToArgb(),"WM_PRINTCLIENT respects requested client flag");
                    }
                    box.Invalidate();SendMessage(box.Handle,0x000F,IntPtr.Zero,IntPtr.Zero);
                    Check(!GetUpdateRect(box.Handle,IntPtr.Zero,false),"WM_PAINT validates update region and releases paint DC");
                    using(var item=new Bitmap(220,box.ItemHeight)) using(var g=Graphics.FromImage(item))
                    {
                        var e=new DrawItemEventArgs(g,box.Font,new Rectangle(0,0,220,box.ItemHeight),1,DrawItemState.None);
                        box.GetType().GetMethod("OnDrawItem",Flags).Invoke(box,new object[]{e});
                        Check(item.GetPixel(210,4).ToArgb()==ColorOf("CardBack").ToArgb(),"popup item background follows dark palette");
                    }
                }
            }
        }
        catch(Exception e){error=e.ToString();failed++;}
        File.WriteAllText(args[1],new JavaScriptSerializer().Serialize(new {passed=failed==0,candidate_sha256=hash,checks_count=checks.Count,checks=checks,samples=samples,error=error,scope="Hidden native HWND DrawToBitmap and owner-draw item. No visible UI, registry preference changes or game operations."}),new UTF8Encoding(false));
        Console.WriteLine((failed==0?"PASS":"FAIL")+" dark dropdown: "+checks.Count+" checks, "+failed+" failures");
        return failed==0?0:1;
    }
}
