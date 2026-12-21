using System;
using System.Collections;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using ZeusTweaker;

internal static class NightLayoutProbe
{
    const BindingFlags Any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    const BindingFlags Static = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
    static Assembly product = typeof(ZeusApplicationService).Assembly;
    static readonly List<object> checks = new List<object>();
    static readonly List<object> measurements = new List<object>();
    static int failures;
    [STAThread] static int Main(string[] args)
    {
        string error = null, sha = Hash(File.ReadAllBytes(product.Location));
        try {
            if (args.Length != 2) throw new ArgumentException("report.json expected-candidate-sha");
            if (sha != args[1]) throw new InvalidDataException("candidate hash");
            Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
            Overview(); Gameplay();
        } catch (Exception ex) { while (ex is TargetInvocationException && ex.InnerException != null) ex = ex.InnerException; error = ex.ToString(); failures++; }
        if (args.Length > 0) File.WriteAllText(args[0], new JavaScriptSerializer().Serialize(new {
            candidate_sha256=sha,passed=failures==0,checks_count=checks.Count,checks=checks,measurements=measurements,error=error,
            scope="Hidden actual MainForm overview and actual gameplay controls; no game files, no visible UI; content clipping and excessive scroll extent after resize and collapse"}),new UTF8Encoding(false));
        Console.WriteLine((failures==0?"PASS":"FAIL")+" night layout "+checks.Count+" checks "+failures+" failures");
        if(error!=null) Console.Error.WriteLine(error); return failures==0?0:1;
    }
    static void Overview()
    {
        using(var main=(Form)Activator.CreateInstance(product.GetType("ZeusTweaker.MainForm"),new object[]{null}))
        using(var host=new Panel {Size=new Size(1160,820),Font=main.Font}) {
            IntPtr handle=main.Handle;
            Control layout=Find(main,"ApplicationLayout"); main.Controls.Remove(layout); host.Controls.Add(layout); handle=host.Handle;
            var status=Find(host,"OverviewStatusView");
            var registry=((IEnumerable)product.GetType("ZeusTweaker.FeatureNavigationCatalog").GetProperty("Entries",Static).GetValue(null,null)).Cast<object>().ToArray();
            var enabled=registry.Select(entry=>(PlayerFeatureStatus)Activator.CreateInstance(typeof(PlayerFeatureStatus),Any,null,
                new object[]{entry,PlayerFeatureState.Enabled,"启用",(bool?)true},null)).ToList();
            foreach(var dimensions in new[]{new Size(1160,820),new Size(820,600),new Size(1600,1000)}) {
                host.Size=dimensions; Call(status,"Bind",enabled,"请选择目录。"); Layout(host);
                CheckOverview(host,status,"initial "+dimensions);
                var viewport=(ScrollableControl)Find(host,"OverviewContent"); viewport.AutoScrollPosition=new Point(0,2000); Layout(host);
                CheckOverview(host,status,"scrolled "+dimensions);
            }
            host.Scale(new SizeF(1.5F,1.5F)); Layout(host); CheckOverview(host,status,"scaled scrolled");
            var view=(ScrollableControl)Find(host,"OverviewContent"); view.AutoScrollPosition=Point.Empty; Layout(host); CheckOverview(host,status,"scaled top");
            Call(status,"Bind",enabled.Where(x=>x.StableKey=="Chinese"||x.StableKey=="Animation").ToList(),""); Layout(host);
            CheckOverview(host,status,"scaled compact");
        }
    }
    static void CheckOverview(Control host,Control status,string scenario)
    {
        var grid=Find(status,"OverviewFeatureStatusGrid"); int wanted=(int)Property(status,"PreferredOverviewHeight");
        var outOfBounds=Descendants(grid).Where(c=>c is Label && OwnVisible(c) && !c.Parent.ClientRectangle.Contains(c.Bounds)).Select(c=>c.Name+":"+c.Bounds+" parent="+c.Parent.ClientRectangle).ToArray();
        int last=grid.Controls.Cast<Control>().Where(OwnVisible).Select(c=>c.Bottom).DefaultIfEmpty(0).Max();
        int scroll=((ScrollableControl)Find(host,"OverviewContent")).AutoScrollPosition.Y;
        var sections=(TableLayoutPanel)Find(host,"OverviewSections");
        measurements.Add(new {kind="overview",scenario=scenario,status=status.Bounds.ToString(),grid=grid.Bounds.ToString(),preferred=wanted,last=last,scroll=scroll,rowStyle=sections.RowStyles[1].Height,rowHeight=sections.GetRowHeights()[1],labels=outOfBounds});
        Check(status.ClientRectangle.Contains(grid.Bounds) && status.Height>=wanted && outOfBounds.Length==0,"overview complete content "+scenario);
    }
    static void Gameplay()
    {
        Type pageType=product.GetType("ZeusTweaker.GameplayAdjustmentPage");
        object snapshot=Activator.CreateInstance(pageType.GetNestedType("Snapshot",BindingFlags.NonPublic),true);
        var app=new ZeusApplicationService(Path.Combine(Path.GetTempPath(),"ZeusTools-hidden-layout-unused"));
        using(var page=(Control)Activator.CreateInstance(pageType,Any,null,new object[]{app,snapshot},null))
        using(var host=new Panel {Size=new Size(1000,640)}) {
            host.Controls.Add(page); IntPtr handle=host.Handle; handle=page.Handle; Layout(host);
            var area=(ScrollableControl)Field(page,"features"); var canvas=(Control)Field(page,"featureCanvas");
            var rows=(IDictionary)Field(page,"rows"); var expanded=(HashSet<string>)Field(page,"expanded");
            foreach(int width in new[]{1000,1900,820}) {
                host.Width=width; Layout(host); Call(page,"LayoutRows"); CheckGameplay(page,"collapsed at "+width);
                foreach(object row in rows.Values) if(Field(row,"Children")!=null) expanded.Add((string)Property(Field(row,"Entry"),"StableKey"));
                Call(page,"FilterRows"); Layout(host); area.AutoScrollPosition=new Point(0,100000); Layout(host); CheckGameplay(page,"expanded bottom at "+width);
                expanded.Clear(); Call(page,"FilterRows"); Layout(host); CheckGameplay(page,"collapse while scrolled at "+width);
                area.AutoScrollPosition=new Point(0,100000); Layout(host); CheckGameplay(page,"collapsed bottom at "+width);
                Call(page,"ApplyFeatureFilter","迁入移民",false,false); Layout(host); CheckGameplay(page,"filter while scrolled at "+width);
                Call(page,"ApplyFeatureFilter",String.Empty,false,false); Layout(host); CheckGameplay(page,"clear filter at "+width);
            }
            page.Font=new Font("Microsoft YaHei UI",14.25F); Layout(host); CheckGameplay(page,"font increased while scrolled");
            foreach(int width in new[]{1900,1000,1900,820}) {
                host.Width=width; Layout(host); area.AutoScrollPosition=new Point(0,100000); Layout(host);CheckGameplay(page,"larger font bottom "+width);

            }
            host.Scale(new SizeF(1.5F,1.5F)); Layout(host); CheckGameplay(page,"scaled collapsed");
            foreach(object row in rows.Values) if(Field(row,"Children")!=null) expanded.Add((string)Property(Field(row,"Entry"),"StableKey"));
            Call(page,"FilterRows"); Layout(host); area.AutoScrollPosition=new Point(0,100000); Layout(host); CheckGameplay(page,"scaled expanded bottom");
            expanded.Clear(); Call(page,"FilterRows"); Layout(host); CheckGameplay(page,"scaled collapse while scrolled");
        }
    }
    static void CheckGameplay(Control page,string scenario)
    {
        var area=(ScrollableControl)Field(page,"features"); var canvas=(Control)Field(page,"featureCanvas");
        int bottom=canvas.Controls.Cast<Control>().Where(OwnVisible).Select(c=>c.Bottom).DefaultIfEmpty(0).Max();
        int extent=area.VerticalScroll.Visible?area.VerticalScroll.Maximum+1:area.ClientSize.Height;
        int expected=Math.Max(area.ClientSize.Height,canvas.Height);
        measurements.Add(new {kind="gameplay",scenario=scenario,viewport=area.ClientSize.ToString(),canvas=canvas.Bounds.ToString(),minimum=area.AutoScrollMinSize.ToString(),scroll=area.AutoScrollPosition.ToString(),bottom=bottom,extent=extent,expected=expected});
        Check(canvas.Height-bottom>=0 && canvas.Height-bottom<=40 && Math.Abs(extent-expected)<=4,"gameplay no excess scroll below content "+scenario);
    }
    static void Check(bool ok,string name){checks.Add(new{name=name,passed=ok});if(!ok)failures++;}
    static bool OwnVisible(Control c){return (bool)typeof(Control).GetMethod("GetState",Any).Invoke(c,new object[]{2});}
    static object Field(object o,string n){return o.GetType().GetField(n,Any).GetValue(o);}
    static object Property(object o,string n){return o.GetType().GetProperty(n,Any).GetValue(o,null);}
    static object Call(object o,string n,params object[]args){return o.GetType().GetMethods(Any).Single(x=>x.Name==n&&x.GetParameters().Length==args.Length).Invoke(o,args);}
    static IEnumerable<Control> Descendants(Control c){yield return c;foreach(Control child in c.Controls)foreach(Control item in Descendants(child))yield return item;}
    static Control Find(Control c,string n){return Descendants(c).FirstOrDefault(x=>x.Name==n);}
    static void Layout(Control c){c.PerformLayout();Application.DoEvents();}
    static string Hash(byte[]bytes){using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-","").ToLowerInvariant();}
}
