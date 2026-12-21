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
internal static class ModelRefreshProbe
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
        File.WriteAllText(reportPath,new JavaScriptSerializer().Serialize(new {role="model-refresh",passed=error==null&&failed==0,
            candidate_sha256=candidateHash,checks_count=checks.Count,checks=checks,error=error,timeout=timeout,phase=phase,
            managed_visibility_simulation=hiddenManagedVisibility,counters=new{layouts=layouts,selections=selections,formats=formats,editing_controls=editControls},timings=timings,
            scope="Hidden actual MainForm/custom unit grid; real worker refresh, same-shape identity, draft/selection preservation, read-failure gate and structural switch; managed Visible state simulated only for layout. No visible UI/game/product writes."}),new UTF8Encoding(false));
    }
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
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
                    var rows=grid.Rows.Cast<DataGridViewRow>().ToArray();var columns=grid.Columns.Cast<DataGridViewColumn>().ToArray();
                    var cells=rows.SelectMany(r=>r.Cells.Cast<DataGridViewCell>()).ToArray();var tags=cells.Select(c=>c.Tag).ToArray();
                    DataGridViewCell cell=cells.Last(c=>c.Tag!=null&&!c.ReadOnly&&Next(c).HasValue);
                    grid.CurrentCell=cell;grid.ClearSelection();cell.Selected=true;rows[0].Cells[1].Selected=true;
                    grid.FirstDisplayedScrollingRowIndex=cell.RowIndex;grid.FirstDisplayedScrollingColumnIndex=cell.ColumnIndex;
                    cell.OwningColumn.Width+=29;int width=cell.OwningColumn.Width,first=grid.FirstDisplayedScrollingRowIndex,offset=grid.HorizontalScrollingOffset;
                    var selected=grid.SelectedCells.Cast<DataGridViewCell>().ToArray();
                    int generation=(int)Field(custom,"matrixContentGeneration");
                    Phase("same-shape-worker-refresh",30000);var watch=Stopwatch.StartNew();Call(custom,"BeginRefreshRows");PumpBusy(main);watch.Stop();
                    timings.Add(new{name="same-shape-worker-refresh",milliseconds=watch.Elapsed.TotalMilliseconds});
                    Require((int)Field(custom,"matrixContentGeneration")==generation,"identical worker snapshot skips context construction and matrix update");
                    CheckSnapshotBoundaries(custom);
                    Require(rows.SequenceEqual(grid.Rows.Cast<DataGridViewRow>())&&columns.SequenceEqual(grid.Columns.Cast<DataGridViewColumn>()),"same shape reuses actual rows and columns");
                    Require(cells.SequenceEqual(grid.Rows.Cast<DataGridViewRow>().SelectMany(r=>r.Cells.Cast<DataGridViewCell>()))&&tags.SequenceEqual(cells.Select(c=>c.Tag)),"unchanged cells and contexts retain identity");
                    Require(Object.ReferenceEquals(grid.CurrentCell,cell)&&cell.OwningColumn.Width==width&&grid.FirstDisplayedScrollingRowIndex==first&&grid.HorizontalScrollingOffset==offset&&selected.All(c=>c.Selected),"refresh preserves focus selection scroll and column width");
                    Phase("changed-draft-refresh",30000);int next=Next(cell).Value;var service=(ModelEditBatchService)Field(custom,"service");
                    var caps=((IEnumerable)Field(cell.Tag,"TargetCapabilities")).Cast<ModelValidationCapability>().ToArray();
                    int valueEvents=0;grid.CellValueChanged+=delegate{valueEvents++;};
                    service.SetValues(caps.ToDictionary(c=>c.Id,c=>next,StringComparer.Ordinal));
                    Call(custom,"BeginRefreshRows");PumpBusy(main);
                    Require(Convert.ToString(cell.Value)==next.ToString()&&(bool)Property(service,"HasUnappliedDrafts"),"actual refreshed draft appears in retained cell");
                    Require(valueEvents==1&&cells.Where(c=>!Object.ReferenceEquals(c,cell)).Select(c=>c.Tag).SequenceEqual(tags.Where((t,i)=>!Object.ReferenceEquals(cells[i],cell))),"one changed aggregate updates one value and preserves other contexts");
                    Require(rows.SequenceEqual(grid.Rows.Cast<DataGridViewRow>())&&grid.CurrentCell==cell,"draft reread keeps row and focus identity");
                    Phase("refresh-failure",30000);context.Files.FailReads=true;
                    Call(custom,"BeginRefreshRows");PumpBusy(main);
                    Require((bool)Property(custom,"HasReadFailure")&&grid.ReadOnly&&!((Control)Field(custom,"bulkActionsControl")).Enabled,"failed actual read gates editing and batch actions");
                    Require((bool)Property(service,"HasUnappliedDrafts")&&Convert.ToString(cell.Value)==next.ToString()&&rows.SequenceEqual(grid.Rows.Cast<DataGridViewRow>()),"failed read keeps draft and marks previous display without clearing it");
                    Require(((Control)Field(custom,"status")).Text.Contains("旧状态")&&(bool)Call(custom,"TryDeactivatePage"),"read failure is explicit and does not trap navigation");
                    generation=(int)Field(custom,"matrixContentGeneration");
                    Phase("refresh-recovery",30000);context.Files.FailReads=false;Call(custom,"BeginRefreshRows");PumpBusy(main);
                    Require(!(bool)Property(custom,"HasReadFailure")&&!grid.ReadOnly&&(bool)Property(service,"HasUnappliedDrafts")&&rows.SequenceEqual(grid.Rows.Cast<DataGridViewRow>()),"successful reread unlocks retained matrix with draft intact");
                    Require((int)Field(custom,"matrixContentGeneration")==generation&&!((Control)Field(custom,"status")).Text.Contains("旧状态"),"unchanged recovery reuses matrix and clears stale failure text");
                    Phase("delayed-overlay-publish",30000);Action delayed=PrepareDelayedPublish(custom,main);
                    next=Next(cell).Value;service.SetValues(caps.ToDictionary(c=>c.Id,c=>next,StringComparer.Ordinal));
                    Call(custom,"RefreshDraftCells",(object)caps.Select(c=>c.Id).ToArray());generation=(int)Field(custom,"matrixContentGeneration");delayed();
                    Require((int)Field(custom,"matrixContentGeneration")==generation+1&&Convert.ToString(cell.Value)==next.ToString(),"actual intervening draft rejects shortcut and preserves latest displayed draft");
                    Phase("search-and-shape-switch",30000);var search=(TextBox)Field(custom,"search");search.Text="unlikely-no-such-unit";Call(custom,"ApplyPendingSearch",custom,EventArgs.Empty);
                    Require(grid.Rows.Cast<DataGridViewRow>().All(r=>!r.Visible),"search updates existing rows without deleting them");
                    search.Text="";Call(custom,"ApplyPendingSearch",custom,EventArgs.Empty);Require(grid.Rows.Count==rows.Length&&rows.SequenceEqual(grid.Rows.Cast<DataGridViewRow>()),"clearing search retains matrix identity");
                    delayed=PrepareDelayedPublish(custom,main);
                    var difficulty=(ComboBox)Field(custom,"difficultySelector");int originalDifficulty=difficulty.SelectedIndex;
                    difficulty.SelectedIndex=Enumerable.Range(0,difficulty.Items.Count).First(i=>i!=originalDifficulty);PumpBusy(main);
                    Require(grid.Rows.Count>0&&!Object.ReferenceEquals(grid.Rows[0],rows[0]),"difficulty structure change rebuilds matrix");
                    generation=(int)Field(custom,"matrixContentGeneration");delayed();
                    Require((int)Field(custom,"matrixContentGeneration")==generation+1&&Object.Equals(Field(custom,"renderedMatrixView"),Call(custom,"CurrentMatrixViewKey")),"view change before publish rejects previous view shortcut");
                    difficulty.SelectedIndex=originalDifficulty;PumpBusy(main);Require((bool)Property(service,"HasUnappliedDrafts"),"difficulty roundtrip preserves valid pending draft");
                    Phase("cleanup-editor",5000);grid.CancelEdit();grid.EndEdit();grid.CurrentCell=null;Application.DoEvents();
                    Require(!IsWindowVisible(main.Handle),"native window stayed hidden");Require(context.Files.Writes==0,"all edit and reread paths avoid product writes");
                    Phase("dispose",10000);
                }
                Phase("complete",30000);
            }
            catch(Exception ex){error=Unwrap(ex).ToString();}
            Report(error,false);Console.WriteLine(error==null?"PASS model refresh":error);return error==null?0:1;
        }
    }
    private static Action PrepareDelayedPublish(Control custom,Form main)
    {
        var work=(Func<Action>)Call(custom,"PreparePageRefresh");Action publish=null;Exception failure=null;
        runner.GetMethod("RunReadOnly",Statics).MakeGenericMethod(typeof(Action)).Invoke(null,new object[]{custom,"probe snapshot",(Action<string>)(text=>{}),work,(Action<Action,Exception>)((action,error)=>{publish=action;failure=error;})});
        PumpBusy(main);if(failure!=null)throw failure;if(publish==null)throw new InvalidOperationException("Missing worker publication");return publish;
    }
    private static void CheckSnapshotBoundaries(Control custom)
    {
        object previous=Call(custom,"CaptureRowsComparison");Type rowsType=custom.GetType().GetNestedType("ModelRowsSnapshot",BindingFlags.NonPublic);
        Func<object> cloneRows=()=>{object rows=Activator.CreateInstance(rowsType,true);Set(rows,"Values",new Dictionary<string,ModelBatchValueSnapshot>((Dictionary<string,ModelBatchValueSnapshot>)Field(previous,"Values"),StringComparer.Ordinal));Set(rows,"Inventory",new List<ModelFieldInventoryValue>((List<ModelFieldInventoryValue>)Field(previous,"Inventory")));return rows;};
        MethodInfo compare=custom.GetType().GetMethod("SameRowsSnapshot",Statics);
        Func<object,bool> same=rows=>(bool)compare.Invoke(null,new[]{previous,rows});
        Require(same(cloneRows()),"raw snapshot comparison accepts equal immutable values");
        Set(custom,"matrixSnapshotComplete",false);Require(Call(custom,"CaptureRowsComparison")==null,"incomplete matrix cannot supply an unchanged comparison");Set(custom,"matrixSnapshotComplete",true);
        MethodInfo clone=typeof(object).GetMethod("MemberwiseClone",Members);object changed=cloneRows();var values=(Dictionary<string,ModelBatchValueSnapshot>)Field(changed,"Values");string key=values.Keys.First();
        var value=(ModelBatchValueSnapshot)clone.Invoke(values[key],null);values[key]=value;value.GetType().GetProperty("ProposedValue").SetValue(value,(int?)(value.CurrentValue+1),null);
        Require(!same(changed),"raw snapshot comparison rejects draft change");
        changed=cloneRows();var inventory=(List<ModelFieldInventoryValue>)Field(changed,"Inventory");var item=(ModelFieldInventoryValue)clone.Invoke(inventory[0],null);inventory[0]=item;item.GetType().GetProperty("CurrentText").SetValue(item,"changed",null);
        Require(!same(changed),"raw snapshot comparison rejects observed inventory value change");
        changed=cloneRows();inventory=(List<ModelFieldInventoryValue>)Field(changed,"Inventory");item=(ModelFieldInventoryValue)clone.Invoke(inventory[0],null);inventory[0]=item;item.GetType().GetProperty("IsWritable").SetValue(item,!item.IsWritable,null);
        Require(!same(changed),"raw snapshot comparison rejects writable state change");
        changed=cloneRows();((List<ModelFieldInventoryValue>)Field(changed,"Inventory")).RemoveAt(0);Require(!same(changed),"raw snapshot comparison rejects inventory shape change");
    }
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
        internal int Writes; internal bool FailReads; internal readonly ManualResetEvent Entered=new ManualResetEvent(false),Release=new ManualResetEvent(true);
        public bool FileExists(string p){return File.Exists(p);}public byte[] ReadAllBytes(string p){if(FailReads&&p.IndexOf("Model",StringComparison.OrdinalIgnoreCase)>=0)throw new IOException("Injected model read failure");return File.ReadAllBytes(p);}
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
