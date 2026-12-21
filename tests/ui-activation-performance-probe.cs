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
// Phase measurements of actual page activation and post-commit recreation seams.
// No Apply, Preview, full-game copy, game launch, visible Form or product writes.
internal static class UiActivationPerformanceProbe
{
    const BindingFlags Instance=BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic;
    const BindingFlags Static=BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic;
    static readonly Assembly Product=typeof(ZeusApplicationService).Assembly;
    static readonly List<object> Results=new List<object>();
    static readonly List<object> Inventory=new List<object>();
    static int uiThread;static TrackedFiles files;static Counters counters;
    static Control currentRoot;
    [STAThread]static int Main(string[]args)
    {
        string error=null,sha=Hash(File.ReadAllBytes(Product.Location));
        try{
            if(args.Length!=4)throw new ArgumentException("model-reference fresh-fixture report expected-DLL-sha");
            if(sha!=args[3])throw new InvalidDataException("Actual candidate hash mismatch");
            if(Directory.Exists(args[1]))throw new IOException("Fresh sparse fixture required");
            Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
            Control.CheckForIllegalCrossThreadCalls=true;uiThread=Thread.CurrentThread.ManagedThreadId;
            CreateFixture(args[0],args[1]);Run(args[1]);
        }catch(Exception e){while(e is TargetInvocationException&&e.InnerException!=null)e=e.InnerException;error=e.ToString();}
        if(args.Length==4){var json=new JavaScriptSerializer{MaxJsonLength=20000000};File.WriteAllText(args[2],json.Serialize(new{
            completed=error==null,candidate_sha256=sha,measurements=Results,inventory=Inventory,error=error,
            environment=new{machine=Environment.MachineName,os=Environment.OSVersion.ToString(),clr=Environment.Version.ToString(),processors=Environment.ProcessorCount},
            scope="Measured actual MainForm freeze/unfreeze, activation preparation, UI construction/attachment, snapshot publication and filter completion. The removed full disposal/recreation path is not replayed as if it were current behavior; normal commit retention has a separate real-transaction probe. Full target availability and real compositor are intentionally not measured. Instrumented hidden controls, default font/DPI, all existing handles forced for consistency; no game/visible windows or product writes.",
            interpretation="UI elapsed includes one message-pump drain; worker phases are separately timed and not UI blocking. Counts locate repeated work; 50ms/100ms UI phases are diagnostic flags, not acceptance thresholds. Native painting residue requires visible desktop follow-up, not proved by hidden timing."
        }),new UTF8Encoding(false));}
        Console.WriteLine((error==null?"COMPLETED":"FAILED")+" activation phases "+Results.Count);if(error!=null)Console.Error.WriteLine(error);return error==null?0:1;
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
        using(var main=(Form)Activator.CreateInstance(Product.GetType("ZeusTweaker.MainForm",true),new object[]{null}))
        {
            currentRoot=main;IntPtr handle=main.Handle;
            ((TextBox)Field(main,"targetPath")).Text=root;
            Set(main,"activeApplication",app);Call(main,"BindPendingChanges");
            counters=new Counters();counters.Attach(main);
            var pages=(IDictionary)Field(main,"pageContents");
            foreach(string id in new[]{"Exe","Model"})
            {
                Func<Control> create=null;
                MeasureWorker("first-"+id+"-prepare",delegate{create=Factory(app,id);});
                Control page=null;
                MeasureUi("first-"+id+"-construct-attach",delegate{page=create();pages.Add(id,page);Call(main,"AttachPageContent",id,page);EnsureHandles(page);});
                Inventory.Add(new{page=id,controls=Descendants(page).Count(),own_visible=Descendants(page).Count(OwnVisible),
                    handles=Descendants(page).Count(c=>c.IsHandleCreated),types=Descendants(page).GroupBy(c=>c.GetType().Name).OrderByDescending(g=>g.Count()).Select(g=>new{type=g.Key,count=g.Count()}).ToArray(),
                    grids=Descendants(page).OfType<DataGridView>().Select(g=>new{name=g.Name,rows=g.Rows.Count,columns=g.Columns.Count,virtual_mode=g.VirtualMode}).ToArray()});
            }
            for(int pass=0;pass<2;pass++)foreach(string id in new[]{"Exe","Model"})
            {
                Set(main,"changingSelectedPage",true);Set(main,"modelPageAvailable",true);Set(main,"exePageAvailable",true);
                ((TabControl)Field(main,"mainPages")).SelectedTab=(TabPage)Field(main,id=="Exe"?"exeTab":"modelTab");
                Set(main,"changingSelectedPage",false);
                Control page=(Control)pages[id];Func<Action> read=null;Action publish=null;
                MeasureUi("switch-"+id+"-"+pass+"-capture",delegate{read=(Func<Action>)Call(page,"PreparePageRefresh");});
                MeasureUi("switch-"+id+"-"+pass+"-freeze-all",delegate{Call(main,"SetReadOnlyOperation",true);});
                MeasureWorker("switch-"+id+"-"+pass+"-identity",delegate{app.InspectTarget();app.InspectVersionIdentity();});
                MeasureWorker("switch-"+id+"-"+pass+"-read",delegate{publish=read();});
                MeasureUi("switch-"+id+"-"+pass+"-unfreeze-all",delegate{Call(main,"SetReadOnlyOperation",false);});
                MeasureUi("switch-"+id+"-"+pass+"-publish-filter",delegate{if(publish!=null)publish();Call(main,"ApplyPageFilter",page);});
                MeasureUi("switch-"+id+"-"+pass+"-finished-global-filter",delegate{Call(main,"OperationFinished");});
                // Flush the custom field search debounce, which can be queued by global filters.
                var custom=pages["Model"];MeasureUi("switch-"+id+"-"+pass+"-custom-filter-tail",delegate{Call(custom,"ApplyPendingSearch",null,EventArgs.Empty);});
            }
            // Normal post-commit retention is exercised by ui-retained-commit-probe with real writes.
            if(main.Visible||files.Writes!=0)throw new InvalidDataException("Hidden/no-product-write boundary violated");
            counters.Detach();
        }
    }
    static Func<Control> Factory(ZeusApplicationService app,string id)
    {return(Func<Control>)Product.GetType("ZeusTweaker.MainForm",true).GetMethod("PrepareEditorPageFactory",Static).Invoke(null,new object[]{app,id,1});}
    static void MeasureWorker(string name,Action action)
    {
        files.Reset();var timer=Stopwatch.StartNew();Worker(action);timer.Stop();
        Results.Add(new{phase=name,thread="worker",elapsed_ms=timer.Elapsed.TotalMilliseconds,reads=files.Reads,ui_reads=files.UiReads,writes=files.Writes});
        Console.WriteLine(name+" "+timer.Elapsed.TotalMilliseconds.ToString("F2")+"ms");
    }
    static void MeasureUi(string name,Action action)
    {
        files.Reset();counters.Reset();long heap=GC.GetTotalMemory(false);int gc=GC.CollectionCount(0);
        var timer=Stopwatch.StartNew();action();double direct=timer.Elapsed.TotalMilliseconds;Application.DoEvents();timer.Stop();
        Results.Add(new{phase=name,thread="ui",elapsed_ms=timer.Elapsed.TotalMilliseconds,direct_ms=direct,
            layouts=counters.Layouts,sizes=counters.Sizes,invalidations=counters.Invalidations,added=counters.Added,disposed=counters.Disposed,
            hottest=counters.Hot.OrderByDescending(p=>p.Value).Take(8).Select(p=>new{control=p.Key,count=p.Value}).ToArray(),
            heap_delta_bytes=GC.GetTotalMemory(false)-heap,gen0_collections=GC.CollectionCount(0)-gc,reads=files.Reads,ui_reads=files.UiReads,writes=files.Writes});
        Console.WriteLine(name+" "+timer.Elapsed.TotalMilliseconds.ToString("F2")+"ms layouts="+counters.Layouts+" invalidations="+counters.Invalidations);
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
        private readonly PhysicalModelFileOperations inner=new PhysicalModelFileOperations();internal int Reads,UiReads,Writes;internal void Reset(){Reads=UiReads=Writes=0;}
        public bool FileExists(string p){return inner.FileExists(p);}public byte[] ReadAllBytes(string p){Reads++;if(Thread.CurrentThread.ManagedThreadId==uiThread)UiReads++;return inner.ReadAllBytes(p);}
        private void Reject(){Writes++;throw new InvalidOperationException("Product write prohibited");}
        public void WriteAllBytes(string p,byte[] b){Reject();}public void WriteAllText(string p,string s){Reject();}public void CreateDirectory(string p){Reject();}public void DeleteFile(string p){Reject();}public bool ReplaceContentsIfUnchanged(string p,string e,string o,byte[] b){Reject();return false;}
    }
    private static void Worker(Action action){Exception error=null;var thread=new Thread(delegate(){try{action();}catch(Exception e){error=e;}});thread.Start();if(!thread.Join(60000))throw new TimeoutException();if(error!=null)throw error;}
    static IEnumerable<Control> Descendants(Control root){yield return root;foreach(Control c in root.Controls)foreach(Control x in Descendants(c))yield return x;}
    static void EnsureHandles(Control root){foreach(Control c in Descendants(root)){IntPtr h=c.Handle;}root.PerformLayout();}
    static bool OwnVisible(Control c){return(bool)typeof(Control).GetMethod("GetState",Instance).Invoke(c,new object[]{2});}
    static object Field(object o,string n){return o.GetType().GetField(n,Instance).GetValue(o);}
    static object Call(object o,string n,params object[]args){return o.GetType().GetMethod(n,Instance).Invoke(o,args);}
    static void Set(object o,string n,object v){o.GetType().GetField(n,Instance).SetValue(o,v);}
    static string Hash(byte[] bytes){using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-","").ToLowerInvariant();}
}
