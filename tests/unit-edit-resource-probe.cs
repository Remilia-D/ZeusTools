using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using ZeusTweaker;

// Hidden real MainForm + embedded custom page. No visible UI, no product writes.
internal static class UnitResourceProbe
{
    private const BindingFlags Members = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private const BindingFlags Statics = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
    private static readonly List<object> checks = new List<object>();
    private static Assembly product; private static Type runner; private static int uiThread,failed;
    private static string candidateHash, reportPath, phase="starting";
    private static long heartbeat; private static int limit=30000;
    private static int layouts,selections,formats,editControls; private static bool hiddenManagedVisibility;
    private static readonly List<object> timings=new List<object>();
    private static void Phase(string next,int milliseconds)
    {
        phase=next;limit=milliseconds;Interlocked.Exchange(ref heartbeat,DateTime.UtcNow.Ticks);
        File.AppendAllText(reportPath+".progress.log",DateTime.UtcNow.ToString("o")+" "+next+Environment.NewLine,new UTF8Encoding(false));
    }
    private static void Report(string error,bool timeout)
    {
        File.WriteAllText(reportPath,new JavaScriptSerializer().Serialize(new {role="unit-edit-resources",passed=error==null&&failed==0,
            candidate_sha256=candidateHash,checks_count=checks.Count,checks=checks,error=error,timeout=timeout,phase=phase,
            managed_visibility_simulation=hiddenManagedVisibility,counters=new{layouts=layouts,selections=selections,formats=formats,editing_controls=editControls},timings=timings,
            scope="Hidden actual MainForm/custom unit grid with native double-click and BeginEdit; managed Visible state simulated solely for cell layout; sparse hash-bound files, no visible UI/game/product writes."}),new UTF8Encoding(false));
    }
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern uint GetGuiResources(IntPtr process,uint flags);
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h,int m,IntPtr w,IntPtr l);
    [STAThread] private static int Main(string[] args)
    {
        if(args.Length!=4)throw new ArgumentException("model-reference fresh-root report candidate-sha");
        reportPath=args[2];Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(reportPath)));
        Phase("setup",30000);
        using(var watchdog=new System.Threading.Timer(delegate{
            if((DateTime.UtcNow.Ticks-Interlocked.Read(ref heartbeat))/TimeSpan.TicksPerMillisecond>limit)
            {try{Report("UI phase exceeded "+limit+"ms at "+phase,true);}finally{Environment.Exit(124);}}
        },null,200,200))
        {
            string error=null;
            try
            {
                uiThread=Thread.CurrentThread.ManagedThreadId;Control.CheckForIllegalCrossThreadCalls=true;
                Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
                Application.ThreadException+=delegate(object sender,ThreadExceptionEventArgs failure){try{Report(failure.Exception.ToString(),false);}finally{Environment.Exit(125);}};
                Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
                product=typeof(ZeusApplicationService).Assembly;runner=product.GetType("ZeusTweaker.UiOperationRunner",true);
                candidateHash=Hash(File.ReadAllBytes(product.Location));Require(candidateHash==args[3],"actual candidate identity");
                if(Directory.Exists(args[1]))throw new IOException("fresh fixture root required");
                string target=CreateFixture(args[0],args[1]);Phase("create-main",30000);
                using(var context=CreateMain(target))
                {
                    Form main=context.Main;main.ClientSize=new Size(1250,900);
                    var mainTabs=(TabControl)Find(main,"MainPages");
                    typeof(Control).GetMethod("SetState",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(main,new object[]{2,true});hiddenManagedVisibility=true;
                    Resources(main,"baseline");
                    foreach(string id in new[]{"Localization","Exe"})
                    {
                        Phase("prewarm-"+id,30000);mainTabs.SelectedTab=(TabPage)Find(main,id+"Page");
                        if(id=="Localization")Call(main,"RefreshSelectedPage");else Call(main,"BeginCheckedPageActivation",id);
                        PumpBusy(main);Control page=(Control)((IDictionary)Field(main,"pageContents"))[id];
                        if(page==null)throw new InvalidOperationException("prewarm page was not created: "+id);
                        for(Control node=page;node!=null;node=node.Parent)typeof(Control).GetMethod("SetState",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(node,new object[]{2,true});
                        page.Size=new Size(1000,650);LayoutTree(page);EnsureNormallyVisibleHandles(page);Application.DoEvents();
                        Require(!IsWindowVisible(main.Handle),"prewarmed native window remains hidden "+id);Resources(main,"prewarm-"+id);
                    }
                    Phase("activate-model",30000);
                    var tabs=(TabControl)Find(main,"MainPages");tabs.SelectedTab=(TabPage)Find(main,"ModelPage");
                    Call(main,"BeginCheckedPageActivation","Model");PumpBusy(main);
                    Control custom=(Control)((IDictionary)Field(main,"pageContents"))["Model"];
                    custom.Dock=DockStyle.None;custom.Size=new Size(1000,650);LayoutTree(custom);
                    Phase("select-units",10000);
                    Call(custom,"FocusFeature","custom:ALL FIGURES");LayoutTree(custom);
                    var grid=(DataGridView)Field(custom,"fields");IntPtr handle=grid.Handle;
                    // Managed layout only: keep HWNDs hidden, never call Show/Visible setter.
                    Phase("simulate-visible-layout-with-hidden-hwnd",10000);
                    var setState=typeof(Control).GetMethod("SetState",BindingFlags.Instance|BindingFlags.NonPublic);
                    for(Control node=grid;node!=null;node=node.Parent)setState.Invoke(node,new object[]{2,true});
                    hiddenManagedVisibility=true;LayoutTree(main);LayoutTree(custom);grid.PerformLayout();
                    typeof(DataGridView).GetMethod("OnVisibleChanged",Members).Invoke(grid,new object[]{EventArgs.Empty});
                    Require(!IsWindowVisible(main.Handle)&&!IsWindowVisible(grid.Handle),"native windows remain hidden despite managed layout state");
                    grid.Layout+=delegate{layouts++;};grid.SelectionChanged+=delegate{selections++;};grid.CellFormatting+=delegate{formats++;};grid.EditingControlShowing+=delegate{editControls++;};
                    Require(!IsWindowVisible(main.Handle)&&grid.Width>100&&grid.Height>100,"hidden real embedded unit grid has useful viewport");
                    EnsureNormallyVisibleHandles(custom);Resources(main,"before-unit-edit");
                    DataGridViewCell cell=grid.Rows.Cast<DataGridViewRow>().Where(r=>r.Visible).SelectMany(r=>r.Cells.Cast<DataGridViewCell>()).First(c=>c.Tag!=null&&!c.ReadOnly);
                    var positions=grid.Rows.Cast<DataGridViewRow>().Where(r=>r.Visible).SelectMany(r=>r.Cells.Cast<DataGridViewCell>())
                        .Where(c=>c.Tag!=null&&!c.ReadOnly).ToArray();
                    int[] picks={0,Math.Min(positions.Length-1,3),positions.Length/3,positions.Length/2,positions.Length-2,positions.Length-1};
                    Type theme=product.GetType("ZeusTweaker.EditorVisualTheme",true);
                    foreach(bool dark in new[]{false,true})
                    {
                        Phase("theme-"+dark,5000);theme.GetMethod("ApplyResolved",Statics).Invoke(null,new object[]{dark,false});Application.DoEvents();
                        foreach(int pick in picks.Distinct())
                        {
                            cell=positions[pick];string spot=(dark?"dark":"light")+"-r"+cell.RowIndex+"-c"+cell.ColumnIndex;
                            Phase("select-"+spot,5000);grid.CurrentCell=cell;grid.ClearSelection();cell.Selected=true;
                            if(!cell.OwningRow.Frozen)grid.FirstDisplayedScrollingRowIndex=cell.RowIndex;
                            if(!cell.OwningColumn.Frozen)grid.FirstDisplayedScrollingColumnIndex=cell.ColumnIndex;
                            Phase("begin-"+spot,5000);var watch=Stopwatch.StartNew();bool began=grid.BeginEdit(true);watch.Stop();
                            timings.Add(new{name="BeginEdit-"+spot,milliseconds=watch.Elapsed.TotalMilliseconds});
                            Require(began&&grid.EditingControl is TextBox&&watch.ElapsedMilliseconds<2000,"BeginEdit within 2s "+spot);
                            Phase("cancel-"+spot,5000);grid.CancelEdit();grid.EndEdit();Application.DoEvents();
                            Phase("double-click-"+spot,5000);Rectangle bounds=grid.GetCellDisplayRectangle(cell.ColumnIndex,cell.RowIndex,true);
                            Require(bounds.Width>2&&bounds.Height>2,"target unit cell has real native hit rectangle "+spot);
                            int x=bounds.X+bounds.Width/2,y=bounds.Y+bounds.Height/2;IntPtr point=new IntPtr((y<<16)|(x&65535));watch.Restart();
                            SendMessage(handle,0x0201,new IntPtr(1),point);SendMessage(handle,0x0202,IntPtr.Zero,point);
                            SendMessage(handle,0x0203,new IntPtr(1),point);SendMessage(handle,0x0202,IntPtr.Zero,point);Application.DoEvents();watch.Stop();
                            timings.Add(new{name="double-click-"+spot,milliseconds=watch.Elapsed.TotalMilliseconds, editing=grid.IsCurrentCellInEditMode, edit_mode=grid.EditMode.ToString(), current_row=grid.CurrentCell==null?-1:grid.CurrentCell.RowIndex, current_column=grid.CurrentCell==null?-1:grid.CurrentCell.ColumnIndex});
                            Require(watch.ElapsedMilliseconds<2000,"hidden native mouse dispatch returns within 2s "+spot);
                            // A hidden HWND has no actual focus: mouse dispatch is observation, not a claim of visible double-click behavior.
                            if(!grid.IsCurrentCellInEditMode)Require(grid.BeginEdit(true),"explicit editor fallback after hidden mouse dispatch "+spot);
                            Phase("invalid-"+spot,5000);((TextBox)grid.EditingControl).Text="invalid";grid.NotifyCurrentCellDirty(true);
                            Require(!(bool)Call(custom,"TryEndGridEdit")&&grid.EditingControl.Text=="invalid","invalid input retained "+spot);
                            Phase("cancel-invalid-"+spot,5000);grid.CancelEdit();grid.EndEdit();Application.DoEvents();
                            Phase("edit-repaint-"+spot,5000);Require(grid.BeginEdit(true),"repeat editor begins "+spot);
                            LayoutTree(custom);grid.Invalidate();grid.Update();Application.DoEvents();
                            using(var bitmap=new Bitmap(grid.Width,grid.Height))grid.DrawToBitmap(bitmap,new Rectangle(Point.Empty,bitmap.Size));
                            Application.DoEvents();
                            grid.CancelEdit();grid.EndEdit();Application.DoEvents();
                        }
                    }
                    int[] fontSizes={12,16,20};Size[] viewports={new Size(560,400),new Size(900,650),new Size(1400,850)};
                    for(int scale=0;scale<fontSizes.Length;scale++)
                    {
                        string scene="font"+fontSizes[scale]+"-"+viewports[scale].Width;
                        Phase("layout-"+scene,5000);main.ClientSize=new Size(viewports[scale].Width+250,viewports[scale].Height+220);custom.Size=viewports[scale];
                        custom.Font=new Font(custom.Font.FontFamily,fontSizes[scale]);grid.Font=custom.Font;
                        ((Control)Field(custom,"selectedDetails")).Font=custom.Font;
                        LayoutTree(main);LayoutTree(custom);
                        foreach(int pick in new[]{0,positions.Length-1})
                        {
                            cell=positions[pick];Phase("scaled-select-"+scene+"-"+pick,5000);
                            int beforeLayouts=layouts;var watch=Stopwatch.StartNew();grid.CurrentCell=cell;
                            grid.ClearSelection();cell.Selected=true;grid.FirstDisplayedScrollingRowIndex=cell.RowIndex;
                            if(!cell.OwningColumn.Frozen)grid.FirstDisplayedScrollingColumnIndex=cell.ColumnIndex;
                            Require(grid.BeginEdit(true),"scaled unit editor begins "+scene+"-"+pick);
                            Call(custom,"ResizeAdvancedFilterArea",custom,EventArgs.Empty);LayoutTree(custom);Application.DoEvents();
                            using(var bitmap=new Bitmap(grid.Width,grid.Height))grid.DrawToBitmap(bitmap,new Rectangle(Point.Empty,bitmap.Size));
                            Application.DoEvents();watch.Stop();
                            timings.Add(new{name="scaled-edit-"+scene+"-"+pick,milliseconds=watch.Elapsed.TotalMilliseconds,layout_count=layouts-beforeLayouts});
                            Require(watch.ElapsedMilliseconds<2000&&grid.IsCurrentCellInEditMode,"scaled edit/layout stays responsive "+scene+"-"+pick);
                            grid.CancelEdit();grid.EndEdit();Application.DoEvents();
                        }
                    }
                    Phase("valid-input",5000);cell=positions.First(c=>Next(c).HasValue);grid.CurrentCell=cell;Require(grid.BeginEdit(true),"valid input editor begins");
                    int next=Next(cell).Value;((TextBox)grid.EditingControl).Text=next.ToString();grid.NotifyCurrentCellDirty(true);
                    Require((bool)Call(custom,"TryEndGridEdit"),"valid unit input commits to draft");Application.DoEvents();
                    Require((bool)Property(Field(custom,"service"),"HasUnappliedDrafts"),"valid unit input is a pending draft");
                    Resources(main,"after-unit-edit");
                    Phase("cleanup-editor",5000);grid.CancelEdit();grid.EndEdit();grid.CurrentCell=null;Application.DoEvents();
                    Require(!IsWindowVisible(main.Handle),"no native window became visible during input simulation");
                    Require(context.Files.Writes==0,"editing never writes target files");
                    Phase("dispose",10000);
                }
                Phase("complete",30000);
            }
            catch(Exception ex){error=Unwrap(ex).ToString();}
            Report(error,false);Console.WriteLine(error==null?"PASS unit edit":error);return error==null?0:1;
        }
    }
    private static IEnumerable<Control> Controls(Control root){yield return root;foreach(Control child in root.Controls)foreach(Control value in Controls(child))yield return value;}
    private static void EnsureNormallyVisibleHandles(Control control)
    { if(!control.Visible)return;IntPtr handle=control.Handle;foreach(Control child in control.Controls)EnsureNormallyVisibleHandles(child); }
    private static void Resources(Control main,string name)
    { var controls=Controls(main).ToArray();timings.Add(new{name="resources-"+name,user=GetGuiResources(Process.GetCurrentProcess().Handle,1),gdi=GetGuiResources(Process.GetCurrentProcess().Handle,0),controls=controls.Length,handles=controls.Count(c=>c.IsHandleCreated)}); }
    private static int? Next(DataGridViewCell cell)
    {
        int current;Int32.TryParse(Convert.ToString(cell.Value),out current);
        var caps=((IEnumerable)Field(cell.Tag,"TargetCapabilities")).Cast<object>().ToArray();
        foreach(int value in new[]{current+1,current-1,0,1,2,10,32,100})
            if(value!=current&&caps.Length>0&&caps.All(c=>(bool)c.GetType().GetMethod("IsValueAllowed",Members).Invoke(c,new object[]{value})))return value;
        return null;
    }
    private static void LayoutTree(Control c){c.PerformLayout();foreach(Control child in c.Controls)LayoutTree(child);}
    private static string CreateFixture(string source, string root)
    {
        Directory.CreateDirectory(root);
        var rows = (object[])new JavaScriptSerializer().DeserializeObject(File.ReadAllText(Path.Combine(source, "source-manifest.json")));
        foreach (Dictionary<string, object> row in rows)
        {
            string relative = (string)row["path"];
            if (!relative.StartsWith("Model/", StringComparison.Ordinal) || relative.Contains("..")) throw new InvalidDataException("Unexpected fixture path");
            byte[] bytes = File.ReadAllBytes(Path.Combine(source, relative));
            if (bytes.Length != Convert.ToInt32(row["bytes"]) || Hash(bytes) != (string)row["sha256"])
                throw new InvalidDataException("Fixed fixture mismatch: " + relative);
            string target = Path.Combine(root, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(target)); File.WriteAllBytes(target, bytes);
        }
        Require(rows.Length > 0, "fixed sparse Model inputs match manifest lengths and SHA");
        File.WriteAllBytes(Path.Combine(root, "Zeus.exe"), UnifiedPayload.Shared.ReadCanonical(UnifiedPayload.Shared.GetCanonical(false, null, false)));
        File.WriteAllBytes(Path.Combine(root, ".zeus-tools.transaction.lock"), new byte[0]);
        return root;
    }

    private sealed class MainFixture : IDisposable
    {
        internal Form Main;
        internal ZeusApplicationService Application;
        internal IModelFileOperations Owned;
        internal TrackedFiles Files;
        internal NoGame Processes;
        public void Dispose()
        {
            Files.Release.Set();
            PumpBusy(Main);
            if (!Main.IsDisposed) Main.Dispose();
            Files.Entered.Dispose(); Files.Release.Dispose();
        }
    }

    private static MainFixture CreateMain(string root)
    {
        var tracked = new TrackedFiles();
        var processes = new NoGame();
        PreparedTargetInitialization prepared = null;
        Exception failure = null;
        bool ticket = false;
        var worker = new Thread(delegate()
        {
            try
            {
                MethodInfo prepare = typeof(TargetInitializationInspection).GetMethods(Statics)
                    .Single(method => method.Name == "Prepare" && method.GetParameters().Length == 5);
                prepared = (PreparedTargetInitialization)prepare.Invoke(null, new object[] { root, false, false, tracked, processes });
                ticket = (bool)Call(prepared, "PrepareTransferToThread", uiThread);
            }
            catch (Exception error) { failure = error; }
        });
        worker.Start(); PumpUntil(() => !worker.IsAlive);
        if (failure != null) throw failure;
        Require(ticket && prepared != null && prepared.TryTransferToCurrentThread(), "real initialized file service transfers from worker to UI");
        var main = (Form)Activator.CreateInstance(product.GetType("ZeusTweaker.MainForm", true), new object[] { null });
        IntPtr handle = main.Handle;
        Call(main, "DisplayTarget", prepared.Inspection);
        Set(main, "activeApplication", prepared.Application);
        Set(main, "currentVersionIdentity", prepared.Identity);
        Set(main, "lastModelBindingKey", typeof(ZeusApplicationService).GetMethod("ModelBindingKey", Statics).Invoke(null, new object[] { prepared.Identity }));
        // Production initialization binds here; direct hidden fixture construction must do so too.
        Call(main, "BindPendingChanges");
        Call(main, "ApplyInspectionStatus", prepared);
        var owned = (IModelFileOperations)Property(prepared.Application, "OperationFiles");
        Require(owned.GetType().Name == "TargetInitializationFileOperations" && !main.Visible,
            "hidden MainForm uses the transferred production owner wrapper");
        Require(Object.ReferenceEquals(Field(main, "boundPending"), Property(prepared.Application, "PendingChanges")),
            "MainForm binds exactly the current target pending session");
        return new MainFixture { Main = main, Application = prepared.Application, Owned = owned, Files = tracked, Processes = processes };
    }


    private sealed class NoGame : IGameProcessInspector { public bool IsRunning(string p){return false;} }
    private sealed class TrackedFiles : IModelFileOperations
    {
        internal int Writes; internal readonly ManualResetEvent Entered=new ManualResetEvent(false),Release=new ManualResetEvent(true);
        public bool FileExists(string p){return File.Exists(p);}public byte[] ReadAllBytes(string p){return File.ReadAllBytes(p);}
        private void Reject(){Writes++;throw new InvalidOperationException("Product write rejected by edit probe");}
        public void WriteAllBytes(string p,byte[] b){Reject();}public void WriteAllText(string p,string s){Reject();}
        public void CreateDirectory(string p){Reject();}public void DeleteFile(string p){Reject();}
        public bool ReplaceContentsIfUnchanged(string p,string h,string s,byte[] b){Reject();return false;}
    }
    private static object Property(object value, string name) { return value.GetType().GetProperty(name, Members).GetValue(value, null); }
    private static object Field(object value, string name) { return value.GetType().GetField(name, Members).GetValue(value); }
    private static void Set(object value, string name, object target) { value.GetType().GetField(name, Members).SetValue(value, target); }
    private static object Call(object value, string name, params object[] args)
    { return value.GetType().GetMethods(Members | BindingFlags.DeclaredOnly).Single(method => method.Name == name && method.GetParameters().Length == args.Length).Invoke(value, args); }
    private static void Click(Button button)
    { typeof(Button).GetMethod("OnClick", BindingFlags.Instance | BindingFlags.NonPublic, null, new[] { typeof(EventArgs) }, null).Invoke(button, new object[] { EventArgs.Empty }); }
    private static Control Find(Control root, string name)
    { if (root.Name == name) return root; foreach (Control child in root.Controls) { Control result = Find(child, name); if (result != null) return result; } return null; }
    private static bool BoolRunner(string name, Control owner)
    { return (bool)runner.GetMethod(name, Statics).Invoke(null, new object[] { owner }); }
    private static void PumpBusy(Form form) { PumpUntil(() => form.IsDisposed || !BoolRunner("IsBusy", form)); }
    private static void PumpSettled(Form form)
    { PumpUntil(() => form.IsDisposed || (!BoolRunner("IsBusy", form) && !(bool)Field(form, "initializationPending"))); }
    private static void PumpUntil(Func<bool> ready)
    {
        var watch = Stopwatch.StartNew();
        while (!ready()) { Application.DoEvents(); Thread.Sleep(5); if (watch.Elapsed.TotalSeconds > 30) throw new TimeoutException("session probe timeout"); }
        Application.DoEvents();
    }
    private static Exception Unwrap(Exception error)
    { while (error is TargetInvocationException && error.InnerException != null) error = error.InnerException; return error; }
    private static void Require(bool ok, string name)
    { checks.Add(new { name = name, passed = ok }); if (!ok) { failed++; throw new InvalidDataException(name); } }
    private static string Hash(byte[] bytes)
    { using (var hash = SHA256.Create()) return BitConverter.ToString(hash.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant(); }
}
