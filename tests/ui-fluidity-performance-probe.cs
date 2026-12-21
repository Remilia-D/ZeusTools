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

// model-reference fresh-fixture report expected-DLL-sha
// Same measurement program for previous/current DLLs. First-batch and full-page costs are separate.
// Full transaction correctness remains covered by the real retained-commit probe.
// No Apply, Preview, full-game copy, game launch, visible Form or product writes.
internal static class UiFluidityPerformanceProbe
{
    const BindingFlags Instance=BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic;
    const BindingFlags Static=BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic;
    static readonly Assembly Product=typeof(ZeusApplicationService).Assembly;
    static readonly List<object> Results=new List<object>();
    static readonly List<object> Inventory=new List<object>();
    static int uiThread;static TrackedFiles files;static Counters counters;
    static Control currentRoot;
    static bool stagedCreation, activePagePresentation;
    static int batchPumpSteps;
    static double batchMaxPumpMs;
    [STAThread]static int Main(string[]args)
    {
        string error=null,sha=Hash(File.ReadAllBytes(Product.Location));
        try{
            if(args.Length!=4)throw new ArgumentException("model-reference fresh-fixture report expected-DLL-sha");
            if(sha!=args[3])throw new InvalidDataException("Actual candidate hash mismatch");
            if(Directory.Exists(args[1]) || File.Exists(args[2]))throw new IOException("Fresh sparse fixture and report required");
            AppDomain.MonitoringIsEnabled=true;
            Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
            Control.CheckForIllegalCrossThreadCalls=true;uiThread=Thread.CurrentThread.ManagedThreadId;
            CreateFixture(args[0],args[1]);Run(args[1]);
        }catch(Exception e){while(e is TargetInvocationException&&e.InnerException!=null)e=e.InnerException;error=e.ToString();}
        if(args.Length==4 && !File.Exists(args[2])){var json=new JavaScriptSerializer{MaxJsonLength=20000000};File.WriteAllText(args[2],json.Serialize(new{
            completed=error==null,candidate_sha256=sha,probe_sha256=Hash(File.ReadAllBytes(Assembly.GetExecutingAssembly().Location)),measurements=Results,inventory=Inventory,error=error,
            capabilities=new{staged_parent_creation=stagedCreation,active_page_presentation=activePagePresentation},
            environment=new{machine=Environment.MachineName,os=Environment.OSVersion.ToString(),clr=Environment.Version.ToString(),processors=Environment.ProcessorCount},
            scope="Actual hidden MainForm/page factory, initial cards, timer-driven all-parent availability, activation publication, unchanged reread and EXE-only pending target transitions. Sparse Model/canonical EXE inputs. No Apply, Preview, transaction, visible Form/game or product writes. The real post-commit correctness path has a separate retained-commit probe.",
            interpretation="First Exe initial phase is deliberately not equivalent work across versions: new builds may create eight cards, prior builds create all parents. Compare first-Exe-full-parent-ui-total only for full parent availability, and inspect initial/remaining phases separately for first-response scheduling. Totals include actual timer/message-pump waits; folded children remain lazy in both versions. Hidden instrumentation cannot measure compositor residue or user-visible latency. Allocation deltas are AppDomain managed allocations; heap deltas are separately reported and may be negative after GC. No performance pass threshold is asserted."

        }),new UTF8Encoding(false));}
        Console.WriteLine((error==null?"COMPLETED":"FAILED")+" fluidity phases "+Results.Count);if(error!=null)Console.Error.WriteLine(error);return error==null?0:1;
    }
    private static void CreateFixture(string source, string target)
    {
        Directory.CreateDirectory(target);
        var manifest = (object[])new JavaScriptSerializer().DeserializeObject(File.ReadAllText(Path.Combine(source,"source-manifest.json")));
        foreach (Dictionary<string, object> row in manifest)
        {
            string relative = (string)row["path"];
            if (!relative.StartsWith("Model/",StringComparison.Ordinal) || relative.Contains("..")) throw new InvalidDataException(relative);
            byte[] bytes = File.ReadAllBytes(Path.Combine(source,relative));
            if (bytes.Length != Convert.ToInt32(row["bytes"]) || Hash(bytes) != (string)row["sha256"]) throw new InvalidDataException("Source mismatch " + relative);
            string output=Path.Combine(target,relative);Directory.CreateDirectory(Path.GetDirectoryName(output));File.WriteAllBytes(output,bytes);
        }
        File.WriteAllBytes(Path.Combine(target,"Zeus.exe"), UnifiedPayload.Shared.ReadCanonical(UnifiedPayload.Shared.GetCanonical(false,null,false)));
    }
    static void Run(string root)
    {
        files=new TrackedFiles();var app=new ZeusApplicationService(root,files,new NoGame());
        object pending=Property(app,"PendingChanges");
        using(var main=(Form)Activator.CreateInstance(Product.GetType("ZeusTweaker.MainForm",true),new object[]{null}))
        {
            currentRoot=main;IntPtr handle=main.Handle;
            ((TextBox)Field(main,"targetPath")).Text=root;
            Set(main,"activeApplication",app);Call(main,"BindPendingChanges");
            Set(main,"modelPageAvailable",true);Set(main,"exePageAvailable",true);
            counters=new Counters();counters.Attach(main);
            var pages=(IDictionary)Field(main,"pageContents");
            foreach(string id in new[]{"Exe","Model"})
            {
                SelectPage(main,id,false);
                Func<Control> create=null;
                MeasureWorker("first-"+id+"-prepare",delegate{create=Factory(app,id);});
                Control page=null;
                double initial=MeasureUi("first-"+id+"-initial-construct-attach",delegate{
                    page=create();pages.Add(id,page);Call(main,"AttachPageContent",id,page);EnsureHandles(page);
                },false);
                AddInventory(id+"-initial",page);
                if(id=="Exe")
                {
                    stagedCreation=page.GetType().GetMethod("MaterializeNextBatch",Instance)!=null;
                    activePagePresentation=page.GetType().GetMethod("SetPageActive",Instance)!=null;
                    Require(Field(Field(page,"snapshot"),"ExecutableError")==null && Field(Field(page,"snapshot"),"ModelError")==null,
                        "First gameplay read failed; timings would not represent full feature data");
                    SetActive(page,true);
                    double remaining=MeasureUi("first-Exe-remaining-parent-batches",delegate{CompleteParents(page);},false);
                    Results.Add(new{phase="first-Exe-full-parent-ui-total",thread="ui-and-message-pump",elapsed_ms=initial+remaining,
                        initial_ms=initial,remaining_ms=remaining,parent_count=Parents(page).Length,
                        materialized_parents=MaterializedParents(page),timer_pump_steps=batchPumpSteps,max_timer_pump_ms=batchMaxPumpMs,
                        interpretation="Sum of measured initial construction and remaining actual timer batches, including timer waits. Both versions now have every visible parent card; folded children are not forced."});
                    AddInventory("Exe-all-parents",page);
                }
                else Require(((DataGridView)Field(page,"fields")).Rows.Count>0,"Custom matrix has no rows");
            }
            // After the same complete parent inventory exists, measure normal EXE-only
            // target publications with all Model drafts empty. No game bytes are written.
            SelectPage(main,"Exe",true);Control gameplay=(Control)pages["Exe"];
            Require(!(bool)Property(pending,"HasChanges"),"Unexpected draft before EXE-only measurement");
            Require(((IDictionary)Property(Field(Field(gameplay,"snapshot"),"ModelService"),"DraftValues")).Count==0,
                "EXE-only measurement must start without numeric drafts");
            for(int repeat=0;repeat<3;repeat++)
            {
                MeasureUi("exe-only-draft-"+repeat+"-enable",delegate{StageExe(pending,true);},true);
                Require((bool)Property(pending,"HasChanges"),"EXE draft was not staged");
                MeasureUi("exe-only-draft-"+repeat+"-disable",delegate{StageExe(pending,false);},true);
                Require(!(bool)Property(pending,"HasChanges"),"Returning to observed EXE state did not clear draft");
            }
            for(int repeat=0;repeat<2;repeat++)
            {
                MeasureUi("inactive-exe-"+repeat+"-leave",delegate{SelectPage(main,"Model",true);},true);
                MeasureUi("inactive-exe-"+repeat+"-stage",delegate{StageExe(pending,true);},true);
                MeasureUi("inactive-exe-"+repeat+"-return-publish",delegate{SelectPage(main,"Exe",true);Call(main,"ApplyPageFilter",gameplay);},true);
                MeasureUi("inactive-exe-"+repeat+"-clear",delegate{StageExe(pending,false);},true);
            }
            for(int pass=0;pass<2;pass++)foreach(string id in new[]{"Exe","Model"})
            {
                Control page=(Control)pages[id];Func<Action> read=null;Action publish=null;
                MeasureUi("switch-"+id+"-"+pass+"-select-present",delegate{SelectPage(main,id,true);},true);
                MeasureUi("switch-"+id+"-"+pass+"-capture",delegate{read=(Func<Action>)Call(page,"PreparePageRefresh");},true);
                MeasureUi("switch-"+id+"-"+pass+"-freeze",delegate{Call(main,"SetReadOnlyOperation",true);},true);
                MeasureWorker("switch-"+id+"-"+pass+"-identity",delegate{app.InspectTarget();app.InspectVersionIdentity();});
                MeasureWorker("switch-"+id+"-"+pass+"-unchanged-read",delegate{publish=read();});
                // Preserve each version's real sequencing: new continuation publishes
                // before thaw; old activation thawed before publishing.
                if(!activePagePresentation)
                    MeasureUi("switch-"+id+"-"+pass+"-unfreeze",delegate{Call(main,"SetReadOnlyOperation",false);},true);
                MeasureUi("switch-"+id+"-"+pass+"-unchanged-publish-filter",delegate{if(publish!=null)publish();Call(main,"ApplyPageFilter",page);},true);
                if(activePagePresentation)
                    MeasureUi("switch-"+id+"-"+pass+"-unfreeze",delegate{Call(main,"SetReadOnlyOperation",false);},true);
                MeasureUi("switch-"+id+"-"+pass+"-finished-global-filter",delegate{Call(main,"OperationFinished");},true);
                var custom=pages["Model"];MeasureUi("switch-"+id+"-"+pass+"-custom-filter-tail",delegate{Call(custom,"ApplyPendingSearch",null,EventArgs.Empty);},true);
            }
            Require(!main.Visible && files.TotalWrites==0,"Hidden/no-product-write boundary violated");
            Require(!(bool)Property(pending,"HasChanges"),"Measurements left unexpected targets");
            counters.Detach();
        }
    }
    static void SelectPage(Form main,string id,bool present)
    {
        Set(main,"changingSelectedPage",true);
        try { ((TabControl)Field(main,"mainPages")).SelectedTab=(TabPage)Field(main,id=="Exe"?"exeTab":"modelTab"); }
        finally { Set(main,"changingSelectedPage",false); }
        var pages=(IDictionary)Field(main,"pageContents");
        if(pages.Contains("Exe"))SetActive((Control)pages["Exe"],id=="Exe");
        MethodInfo method=main.GetType().GetMethod("PresentSelectedPage",Instance);
        if(present && method!=null)method.Invoke(main,null);
    }
    static void SetActive(Control page,bool active)
    { MethodInfo method=page.GetType().GetMethod("SetPageActive",Instance);if(method!=null)method.Invoke(page,new object[]{active}); }
    static object[] Parents(Control page){return ((IEnumerable)Field(page,"parentRows")).Cast<object>().ToArray();}
    static int MaterializedParents(Control page){return Parents(page).Count(row=>Field(row,"Card")!=null);}
    static void CompleteParents(Control page)
    {
        batchPumpSteps=0;batchMaxPumpMs=0;var timer=Stopwatch.StartNew();
        while(Parents(page).Any(row=>(bool)Field(row,"Visible") && Field(row,"Card")==null))
        {
            if(timer.ElapsedMilliseconds>10000)throw new TimeoutException("Parent card timer creation did not complete");
            var slice=Stopwatch.StartNew();Application.DoEvents();slice.Stop();
            batchPumpSteps++;batchMaxPumpMs=Math.Max(batchMaxPumpMs,slice.Elapsed.TotalMilliseconds);
            Thread.Sleep(2);
        }
        EnsureHandles(page);Application.DoEvents();
        Require(Parents(page).All(row=>!(bool)Field(row,"Visible") || Field(row,"Card")!=null),"Incomplete visible parent cards");
    }
    static void AddInventory(string phase,Control page)
    {
        object parents=page.GetType().GetField("parentRows",Instance)==null?null:new{total=Parents(page).Length,materialized=MaterializedParents(page)};
        Inventory.Add(new{phase=phase,controls=Descendants(page).Count(),own_visible=Descendants(page).Count(OwnVisible),
            handles=Descendants(page).Count(c=>c.IsHandleCreated),parents=parents,
            types=Descendants(page).GroupBy(c=>c.GetType().Name).OrderByDescending(g=>g.Count()).Select(g=>new{type=g.Key,count=g.Count()}).ToArray(),
            grids=Descendants(page).OfType<DataGridView>().Select(g=>new{name=g.Name,rows=g.Rows.Count,columns=g.Columns.Count,virtual_mode=g.VirtualMode}).ToArray()});
    }
    static void StageExe(object pending,bool enabled)
    {
        Type presentation=Product.GetType("ZeusTweaker.ExecutableFeatureUiPresentation",true);
        object definition=presentation.GetMethod("Find",Static).Invoke(null,new object[]{"sanctuary-count"});
        object intent=presentation.GetMethod("BuildIntent",Static).Invoke(null,new object[]{definition,enabled,null});
        Call(pending,"StageExecutable",intent);
    }
    static Func<Control> Factory(ZeusApplicationService app,string id)
    {return(Func<Control>)Product.GetType("ZeusTweaker.MainForm",true).GetMethod("PrepareEditorPageFactory",Static).Invoke(null,new object[]{app,id,1});}
    static void MeasureWorker(string name,Action action)
    {
        files.Reset();var timer=Stopwatch.StartNew();Worker(action);timer.Stop();
        Results.Add(new{phase=name,thread="worker",elapsed_ms=timer.Elapsed.TotalMilliseconds,reads=files.Reads,ui_reads=files.UiReads,writes=files.Writes});
        Console.WriteLine(name+" "+timer.Elapsed.TotalMilliseconds.ToString("F2")+"ms");
    }
    static double MeasureUi(string name,Action action,bool pump)
    {
        files.Reset();counters.Reset();long heap=GC.GetTotalMemory(false),allocated=AppDomain.CurrentDomain.MonitoringTotalAllocatedMemorySize;int gc=GC.CollectionCount(0);
        var timer=Stopwatch.StartNew();action();double direct=timer.Elapsed.TotalMilliseconds;if(pump)Application.DoEvents();timer.Stop();
        double elapsed=timer.Elapsed.TotalMilliseconds;
        long allocationDelta=AppDomain.CurrentDomain.MonitoringTotalAllocatedMemorySize-allocated,heapDelta=GC.GetTotalMemory(false)-heap;
        Results.Add(new{phase=name,thread="ui",elapsed_ms=elapsed,direct_ms=direct,pumped=pump,
            layouts=counters.Layouts,sizes=counters.Sizes,invalidations=counters.Invalidations,added=counters.Added,disposed=counters.Disposed,
            hottest=counters.Hot.OrderByDescending(p=>p.Value).Take(8).Select(p=>new{control=p.Key,count=p.Value}).ToArray(),
            allocated_bytes=allocationDelta,heap_delta_bytes=heapDelta,gen0_collections=GC.CollectionCount(0)-gc,reads=files.Reads,ui_reads=files.UiReads,writes=files.Writes});
        Console.WriteLine(name+" "+elapsed.ToString("F2")+"ms allocations="+allocationDelta+" layouts="+counters.Layouts);
        return elapsed;
    }
    sealed class Counters
    {
        internal long Layouts,Sizes,Invalidations,Added,Disposed;
        internal readonly Dictionary<string,long> Hot=new Dictionary<string,long>();
        readonly HashSet<Control> tracked=new HashSet<Control>();readonly List<Action> detach=new List<Action>();
        internal void Attach(Control c)
        {
            if(!tracked.Add(c))return;string name=c.GetType().Name+":"+c.Name;
            LayoutEventHandler l=delegate{Layouts++;long n;Hot.TryGetValue(name,out n);Hot[name]=n+1;};
            EventHandler s=delegate{Sizes++;};InvalidateEventHandler i=delegate{Invalidations++;};
            ControlEventHandler a=delegate(object sender,ControlEventArgs e){Added++;Attach(e.Control);};
            EventHandler d=delegate{Disposed++;};c.Layout+=l;c.SizeChanged+=s;c.Invalidated+=i;c.ControlAdded+=a;c.Disposed+=d;
            detach.Add(delegate{c.Layout-=l;c.SizeChanged-=s;c.Invalidated-=i;c.ControlAdded-=a;c.Disposed-=d;});
            foreach(Control child in c.Controls)Attach(child);
        }
        internal void Reset(){Layouts=Sizes=Invalidations=Added=Disposed=0;Hot.Clear();}
        internal void Detach(){foreach(Action a in detach)a();}
    }
    private sealed class NoGame:IGameProcessInspector{public bool IsRunning(string path){return false;}}
    private sealed class TrackedFiles:IModelFileOperations
    {
        private readonly PhysicalModelFileOperations inner=new PhysicalModelFileOperations();internal int Reads,UiReads,Writes,TotalWrites;internal void Reset(){Reads=UiReads=Writes=0;}
        public bool FileExists(string p){return inner.FileExists(p);}public byte[] ReadAllBytes(string p){Reads++;if(Thread.CurrentThread.ManagedThreadId==uiThread)UiReads++;return inner.ReadAllBytes(p);}
        private void Reject(){Writes++;TotalWrites++;throw new InvalidOperationException("Product write prohibited");}
        public void WriteAllBytes(string p,byte[] b){Reject();}public void WriteAllText(string p,string s){Reject();}public void CreateDirectory(string p){Reject();}public void DeleteFile(string p){Reject();}public bool ReplaceContentsIfUnchanged(string p,string e,string o,byte[] b){Reject();return false;}
    }
    private static void Worker(Action action){Exception error=null;var thread=new Thread(delegate(){try{action();}catch(Exception e){error=e;}});thread.Start();if(!thread.Join(60000))throw new TimeoutException();if(error!=null)throw error;}
    static IEnumerable<Control> Descendants(Control root){yield return root;foreach(Control c in root.Controls)foreach(Control x in Descendants(c))yield return x;}
    static void EnsureHandles(Control root){foreach(Control c in Descendants(root)){IntPtr h=c.Handle;}root.PerformLayout();}
    static bool OwnVisible(Control c){return(bool)typeof(Control).GetMethod("GetState",Instance).Invoke(c,new object[]{2});}
    static void Require(bool condition,string message){if(!condition)throw new InvalidDataException(message);}
    static object Property(object o,string n){return o.GetType().GetProperty(n,Instance).GetValue(o,null);}
    static object Field(object o,string n){return o.GetType().GetField(n,Instance).GetValue(o);}
    static object Call(object o,string n,params object[]args){return o.GetType().GetMethod(n,Instance).Invoke(o,args);}
    static void Set(object o,string n,object v){o.GetType().GetField(n,Instance).SetValue(o,v);}
    static string Hash(byte[] bytes){using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-","").ToLowerInvariant();}
}
