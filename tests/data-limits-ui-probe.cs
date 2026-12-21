using System;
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

// Hidden page only; canonical bytes are decoded in memory, target access is rejected.
internal static class DataLimitsUiProbe
{
    private const BindingFlags Members = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private static readonly Assembly Product = typeof(ZeusApplicationService).Assembly;
    private static readonly List<object> Checks = new List<object>();
    private static readonly List<object> Observations = new List<object>();
    [STAThread] private static int Main(string[] args)
    {
        Exception error = null; string candidate = null;
        try
        {
            if (args.Length != 3) throw new ArgumentException("candidate report hash");
            candidate = Hash(File.ReadAllBytes(Product.Location)); Check(candidate == args[2], "actual candidate hash");
            Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
            Control.CheckForIllegalCrossThreadCalls = true;
            Run();
        }
        catch (Exception e) { while (e is TargetInvocationException && e.InnerException != null) e = e.InnerException; error = e; }
        if (args.Length == 3) File.WriteAllText(args[1], new JavaScriptSerializer().Serialize(new {
            passed = error == null, candidate_sha256 = candidate, checks_count = Checks.Count,
            checks = Checks, observations = Observations, error = error == null ? null : error.ToString(),
            scope = "Real canonical in-memory observations, hidden localization page, target IO rejected; no writes, visible UI or game acceptance"
        }), new UTF8Encoding(false));
        Console.WriteLine(error == null ? "PASS QOL UI " + Checks.Count : error.ToString());
        return error == null ? 0 : 1;
    }
    private static void Run()
    {
        var files = new RejectFiles();
        var app = new ZeusApplicationService(Path.Combine(Path.GetTempPath(), "zeus-qol-layout-unused"), files, new NoGame());
        object session = New("UnifiedPendingChanges", app);
        using (var owner = (Form)New("MainForm", new object[] { null }))
        using (var host = new Form())
        using (var page = (Control)New("UnifiedLocalizationPage", owner, app.TargetDirectory, null, null))
        {
            host.Controls.Add(page); host.ClientSize = new Size(1280, 900); Layout(host);
            var catalog = Product.GetType("ZeusTweaker.FeatureNavigationCatalog");
            Check(((System.Collections.IDictionary)page.GetType().GetField("groupHeaders", Members).GetValue(page)).Keys.Cast<string>().SequenceEqual(new[] { "汉化", "显示", "修复", "便捷功能" }), "four groups in order");
            foreach(int capacity in new[]{0,1,2}) {
                var capState=new UnifiedTargetState { EntityCapacity=capacity!=0,CapacityRevision=capacity,CityExport=true };
                var capObserved=new UnifiedInstallInspection();Set(capObserved,"Supported",true);Set(capObserved,"DDrawKnown",true);Set(capObserved,"State",capState);
                page.GetType().GetField("inspection",Members).SetValue(page,capObserved);Call(session,"DiscardAll");Call(page,"BindPendingChanges",session);Call(page,"UpdateButtonState");
                Check(!(bool)Property(session,"HasChanges")&&((UnifiedTargetState)Property(session,"InstallationTarget")).EffectiveCapacityRevision==capacity,"observe capacity without implicit upgrade "+capacity);
                Call(session,"StageInstallationField","Uncapped",true);
                Check(((UnifiedTargetState)Property(session,"InstallationTarget")).EffectiveCapacityRevision==capacity,"unrelated pending change preserves capacity "+capacity);Call(session,"DiscardAll");
                var upgradeCapacity=(Button)Find(page,"UpgradeDataLimits");
                if(capacity==1){Check(upgradeCapacity.Enabled,"legacy upgrade available");typeof(Button).GetMethod("OnClick",Members).Invoke(upgradeCapacity,new object[]{EventArgs.Empty});Check(((UnifiedTargetState)Property(session,"InstallationTarget")).EffectiveCapacityRevision==2,"explicit legacy upgrade stages revision2");Call(session,"DiscardAll");Check(((UnifiedTargetState)Property(session,"InstallationTarget")).EffectiveCapacityRevision==1,"discard upgrade returns legacy");}
                typeof(Button).GetMethod("OnClick",Members).Invoke(Find(page,"UnifiedEntityCapacityToggle"),new object[]{EventArgs.Empty});
                Check(((UnifiedTargetState)Property(session,"InstallationTarget")).EffectiveCapacityRevision==(capacity==0?2:0),"capacity switch chooses current or disabled "+capacity);Call(session,"DiscardAll");
            }
            var oldResolution=new UnifiedInstallInspection();Set(oldResolution,"Supported",true);Set(oldResolution,"DDrawKnown",true);Set(oldResolution,"QolNeedsUpgrade",true);Set(oldResolution,"State",new UnifiedTargetState { Resolution="1920x1080" });
            page.GetType().GetField("inspection",Members).SetValue(page,oldResolution);Call(page,"BindPendingChanges",session);Call(page,"UpdateButtonState");
            Button upgrade=(Button)Find(page,"UpgradeQolRuntime");Check(upgrade.Enabled&&!(bool)Property(session,"HasChanges"),"old resolution only has enabled upgrade without implicit draft");
            typeof(Button).GetMethod("OnClick",Members).Invoke(upgrade,new object[]{EventArgs.Empty});
            Check((bool)Call(session,"HasInstallationFieldTarget","Resolution")&&(bool)Property(session,"HasChanges")&&((UnifiedTargetState)Property(session,"InstallationTarget")).Resolution=="1920x1080","same resolution upgrade stages real user action");
            Check(!((UnifiedTargetState)Property(session,"InstallationTarget")).KeyboardRemapping&&!((UnifiedTargetState)Property(session,"InstallationTarget")).CityExport,"resolution upgrade does not enable other features");Call(session,"DiscardAll");
            Check(Find(page,"UnifiedResolution") is CheckBox && Find(page,"UnifiedResolutionToggle") is Button,"resolution uses a switch without a dropdown");
            foreach(string installed in new string[]{null,"1024x768","1920x1080","3840x2160"})
            {
                var state=new UnifiedTargetState { Resolution=installed, CityExport=true };
                var observed=new UnifiedInstallInspection();Set(observed,"Supported",true);Set(observed,"DDrawKnown",true);Set(observed,"State",state);
                page.GetType().GetField("inspection",Members).SetValue(page,observed);Call(session,"DiscardAll");Call(page,"BindPendingChanges",session);Call(page,"UpdateButtonState");
                Check(((CheckBox)Find(page,"UnifiedResolution")).Checked==(installed!=null)&&!(bool)Property(session,"HasChanges"),"resolution observes without writes "+installed);
                var entry=catalog.GetMethod("Find",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,new object[]{"Resolution"});
                var summary=(PlayerFeatureStatus)Product.GetType("ZeusTweaker.PlayerVersionStatusPresentation").GetMethod("DescribeInstallation",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,new[]{entry,null,observed});
                Check(summary.IsEnabled==(installed!=null),"overview reports enabled state "+installed);
                typeof(Button).GetMethod("OnClick",Members).Invoke(Find(page,"UnifiedResolutionToggle"),new object[]{EventArgs.Empty});
                var target=(UnifiedTargetState)Property(session,"InstallationTarget");
                Check(target.Resolution==(installed==null?"1024x768":null)&&target.CityExport,"toggle stages only enable or disable "+installed);
                Call(session,"DiscardAll");
                Check(((UnifiedTargetState)Property(session,"InstallationTarget")).Resolution==installed,"discard preserves mode identity "+installed);
                typeof(Button).GetMethod("OnClick",Members).Invoke(Find(page,"UnifiedChineseToggle"),new object[]{EventArgs.Empty});
                Check(((UnifiedTargetState)Property(session,"InstallationTarget")).Resolution==installed,"unrelated edit preserves mode identity "+installed);Call(session,"DiscardAll");
            }
            foreach (int bits in Enumerable.Range(0,4))
            {
                var state = new UnifiedTargetState { KeyboardRemapping=(bits&1)!=0, CityExport=(bits&2)!=0 };
                var observed = new UnifiedInstallInspection(); Set(observed,"Supported",true); Set(observed,"DDrawKnown",true); Set(observed,"State",state);
                page.GetType().GetField("inspection",Members).SetValue(page,observed); Call(session,"DiscardAll"); Call(page,"BindPendingChanges",session); Call(page,"UpdateButtonState");
                foreach (string id in new[]{"KeyboardRemapping","CityExport"})
                {
                    bool on=(bool)Property(state,id);
                    object entry=catalog.GetMethod("Find",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,new object[]{id});
                    Check((string)Property(entry,"PageId")=="Localization" && (string)Property(entry,"Group")=="便捷功能", "catalog category "+id);
                    Check(((CheckBox)Find(page,"Unified"+id)).Checked==on && !(bool)Property(session,"HasChanges"), "observed state "+id+bits);
                    var summary=(PlayerFeatureStatus)Product.GetType("ZeusTweaker.PlayerVersionStatusPresentation").GetMethod("DescribeInstallation",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,new[]{entry,null,observed});
                    Check(summary.IsEnabled==on, "overview actual state "+id+bits);
                    typeof(Button).GetMethod("OnClick",Members).Invoke(Find(page,"Unified"+id+"Toggle"),new object[]{EventArgs.Empty});
                    var target=(UnifiedTargetState)Property(session,"InstallationTarget");
                    string other=id=="KeyboardRemapping"?"CityExport":"KeyboardRemapping";
                    Check((bool)Property(target,id)!=on && (bool)Property(target,other)==(bool)Property(state,other) && (bool)Call(session,"IsFeaturePending","UnifiedTargetState."+id), "independent staging "+id+bits);
                    Check((bool)Call(session,"IsFeatureDisabled",id)==!on, "filter stays actual during staging "+id+bits);
                    Call(page,"ApplyFeatureFilter","",true,false);
                    Check(OwnVisible(Find(page,"FeatureRow"+id))&&!OwnVisible(Find(page,"FeatureRow"+other)), "pending filter "+id+bits);
                    Call(session,"DiscardAll");
                    Check(((CheckBox)Find(page,"Unified"+id)).Checked==on && !(bool)Property(session,"HasChanges"), "discard roundtrip "+id+bits);
                    Call(page,"ApplyFeatureFilter","",false,false);
                }
            }
            var choices=Find(page,"UnifiedTargetChoices");
            Control[] rows=choices.Controls.Cast<Control>().Where(c=>c.Name.StartsWith("FeatureRow")).ToArray();
            Check(rows.Length==9,"nine main functions");
            Font initial=page.Font;
            foreach(float size in new[]{9.5F,14F})
            using(var font=new Font("Microsoft YaHei UI",size))
            {
                page.Font=font;
                foreach(int width in new[]{420,1000,1500,2000})
                {
                    host.ClientSize=new Size(width+60,900); Layout(host); Call(page,"ResizeContent",width); Layout(page);
                    Check(rows.All(c=>choices.ClientRectangle.Contains(c.Bounds)) && !rows.Any(a=>rows.Any(b=>a!=b&&a.Bounds.IntersectsWith(b.Bounds))), "rows fit "+width+"/"+size);
                    Check(rows.All(c=>c.Controls.OfType<Label>().Where(OwnVisible).All(l=>c.ClientRectangle.Contains(l.Bounds))), "text fits "+width+"/"+size);
                    var positions=rows.Select(c=>c.Left).Distinct().Count();
                    Check(positions>=1 && positions<=4 && (width!=1500||size!=9.5F||positions==3),"bounded columns "+width+"/"+size);
                    Check(choices.Height-rows.Max(c=>c.Bottom)<=8,"no excessive trailing space "+width+"/"+size);
                    Observations.Add(new{width,font=size,columns=positions,height=choices.Height});
                }
                page.Font=initial;
            }
            Call(page,"ApplyFeatureFilter","城市全景",false,false);
            Check(rows.Count(OwnVisible)==1&&OwnVisible(Find(page,"FeatureRowCityExport")),"global search new feature");
            Call(page,"ApplyFeatureFilter","",false,true);
            Check(!OwnVisible(Find(page,"FeatureRowCityExport"))&&!OwnVisible(Find(page,"FeatureRowKeyboardRemapping")),"enabled features excluded by disabled filter");
            Check(files.Calls==0,"view and draft updates do not touch target files");
        }
    }
    private static object New(string name, params object[] args) { return Activator.CreateInstance(Product.GetType("ZeusTweaker." + name, true), Members, null, args, null); }
    private static object Call(object value, string name, params object[] args) { return value.GetType().GetMethod(name, Members).Invoke(value, args); }
    private static object Property(object value, string name) { return value.GetType().GetProperty(name, Members).GetValue(value, null); }
    private static void Set(object value, string name, object item) { value.GetType().GetProperty(name, Members).SetValue(value, item, null); }
    private static Control Find(Control value, string name) { return value.Name == name ? value : value.Controls.Find(name, true).FirstOrDefault(); }
    private static bool OwnVisible(Control value) { return (bool)typeof(Control).GetMethod("GetState", Members).Invoke(value, new object[] { 2 }); }
    private static void Layout(Control value) { value.CreateControl(); value.PerformLayout(); foreach (Control c in value.Controls) Layout(c); }
    private static string Hash(byte[] value) { using (var sha = SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(value)).Replace("-", "").ToLowerInvariant(); }
    private static void Check(bool ok, string name) { Checks.Add(new { name = name, passed = ok }); if (!ok) throw new InvalidDataException(name); }
    private sealed class NoGame : IGameProcessInspector { public bool IsRunning(string path) { return false; } }
    private sealed class RejectFiles : IModelFileOperations
    {
        internal int Calls; private void Reject() { Calls++; throw new InvalidOperationException("Unexpected target IO"); }
        public bool FileExists(string p) { Reject(); return false; } public byte[] ReadAllBytes(string p) { Reject(); return null; }
        public void WriteAllBytes(string p, byte[] b) { Reject(); } public void WriteAllText(string p, string s) { Reject(); }
        public void CreateDirectory(string p) { Reject(); } public void DeleteFile(string p) { Reject(); }
        public bool ReplaceContentsIfUnchanged(string p, string h, string t, byte[] b) { Reject(); return false; }
    }
}
