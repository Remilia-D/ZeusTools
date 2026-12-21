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

// Fixed-candidate hidden benchmark. Args: model-reference fresh-fixture report expected-sha.
internal static class ResizePerformanceProbe
{
    private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private const BindingFlags Static = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
    private static readonly Assembly Product = typeof(ZeusApplicationService).Assembly;
    private static readonly List<object> Results = new List<object>();
    private static readonly int[] Widths = { 900,1050,1100,1150,1200,1250,1300,1350,1400,1450,1500,1600,1700,1800,1900,1800,1600,1400,1250,1100,1050,1000,900 };
    private static string candidate;
    private static int uiThread;
    private static TrackedFiles files;
    [STAThread] private static int Main(string[] args)
    {
        Exception error = null;
        try
        {
            if (args.Length != 4) throw new ArgumentException("model-reference fresh-fixture report expected-sha");
            candidate = Hash(File.ReadAllBytes(Product.Location));
            if (candidate != args[3]) throw new InvalidDataException("Actual assembly SHA does not match fixed candidate");
            if (Directory.Exists(args[1])) throw new IOException("Fresh fixture required");
            Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
            Control.CheckForIllegalCrossThreadCalls = true; uiThread = Thread.CurrentThread.ManagedThreadId;
            CreateFixture(args[0], args[1]);
            Run(args[1]);
        }
        catch (Exception ex) { while (ex is TargetInvocationException && ex.InnerException != null) ex = ex.InnerException; error = ex; }
        if (args.Length == 4)
        {
            var serializer = new JavaScriptSerializer(); serializer.MaxJsonLength = 10000000;
            File.WriteAllText(args[2], serializer.Serialize(new {
                completed = error == null, candidate_sha256 = candidate, scenarios = Results, error = error == null ? null : error.ToString(),
                environment = new { machine = Environment.MachineName, os = Environment.OSVersion.ToString(), clr = Environment.Version.ToString(), processors = Environment.ProcessorCount,
                    stopwatch_frequency = Stopwatch.Frequency, primary_dpi_scope = "hidden default desktop scale; 9.5pt and 13pt fonts, no DPI switch" },
                method = "Identical fixed width sequence; actual hidden host panel.ClientSize -> Dock/SizeChanged/Layout path (native child of hidden Form avoids remote desktop top-level tracking limits) with all native child handles created; custom editor resizes its original root table to avoid hidden child Form tracking clamp; warmup excluded; synchronous resize plus one Application.DoEvents timed, queued tail separately sampled; event counters on unchanged product controls; no product modifications or game/visible UI.",
                threshold = "p95 synchronous resize > 33.3ms marks more than one 30fps frame; max >100ms marks visible-pause risk. Hidden measurements do not include real compositor repaint or prove manual dragging acceptance.",
                fixture_policy = "Only manifest-bound Model files and decoded canonical Zeus.exe in sparse task fixture; target I/O during timed resize is recorded and all product writes rejected."
            }), new UTF8Encoding(false));
        }
        Console.WriteLine(error == null ? "COMPLETED resize benchmark " + Results.Count : error.ToString());
        return error == null ? 0 : 1;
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
    private static void Run(string root)
    {
        files = new TrackedFiles();
        var app = new ZeusApplicationService(root,files,new NoGame());
        Func<Control> gameplayFactory=null;
        Worker(delegate { gameplayFactory=(Func<Control>)Product.GetType("ZeusTweaker.GameplayAdjustmentPage",true).GetMethod("Prepare",Static).Invoke(null,new object[]{app}); });
        using(var gameplay=gameplayFactory())
        using(var host = Host(gameplay))
        {
            Measure(host,gameplay,"gameplay-collapsed",9.5F);
            Measure(host,gameplay,"gameplay-collapsed",13F);
            SetFontTree(gameplay,9.5F);
            var rows=(IDictionary)Field(gameplay,"rows");
            object walker=rows["walker-speed-maximum"];
            Click((Button)Field(walker,"Expand"));
            if (!(bool)Field(walker,"ChildrenExpanded")) throw new InvalidDataException("Walker subgroup did not expand");
            Measure(host,gameplay,"gameplay-walker-expanded",9.5F);
            Measure(host,gameplay,"gameplay-walker-expanded",13F);
        }
        var catalog=app.LoadModelCapabilities();var schema=app.LoadModelFieldSchema();var model=app.CreateModelBatchEditor(catalog,schema);var inventory=app.CreateModelInventory(catalog,schema);
        Type modelType=Product.GetType("ZeusTweaker.ModelBatchEditorForm",true);object initial=null;
        Worker(delegate { initial=modelType.GetMethod("ReadInitialRows",Static).Invoke(null,new object[]{model,inventory}); });
        using(var custom=(Form)Activator.CreateInstance(modelType,Instance,null,new object[]{model,inventory,1,app.CreateModelQuickToggleService(catalog,schema),app.LoadModelDisplayCatalog(),schema,null,initial},null))
        {
            Call(custom,"ConfigureCustomOnly",Property(app,"PendingChanges"));
            custom.TopLevel=false;custom.FormBorderStyle=FormBorderStyle.None;
            // A hidden child Form still inherits the remote desktop's maximum tracking size.
            // Resize its actual root table directly; all real editor SizeChanged handlers remain attached.
            Control editorRoot=(Control)Field(custom,"root");custom.Controls.Remove(editorRoot);
            using(var host=Host(editorRoot)) { Measure(host,editorRoot,"custom-editor",9.5F);Measure(host,editorRoot,"custom-editor",13F); }
        }
        using(var owner=(Form)Activator.CreateInstance(Product.GetType("ZeusTweaker.MainForm",true),new object[]{null}))
        using(var page=(Control)Activator.CreateInstance(Product.GetType("ZeusTweaker.UnifiedLocalizationPage",true),Instance,null,new object[]{owner,root,null,null},null))
        using(var host=Host(page))
        {
            var inspection=new UnifiedInstallInspection();Set(inspection,"Supported",true);Set(inspection,"DDrawKnown",true);Set(inspection,"State",new UnifiedTargetState());
            Set(page,"inspection",inspection);Call(page,"BindPendingChanges",Property(app,"PendingChanges"));Call(page,"UpdateButtonState");
            Measure(host,page,"localization",9.5F);Measure(host,page,"localization",13F);
        }
    }
    private sealed class Counters
    {
        internal long Layouts, Sizes;
        internal readonly List<Action> Detach = new List<Action>();
        internal readonly Dictionary<string,long> ByLayout=new Dictionary<string,long>(StringComparer.Ordinal);
        internal void Attach(Control control)
        {
            string name=control.GetType().Name+":"+(String.IsNullOrEmpty(control.Name)?"(unnamed)":control.Name);
            LayoutEventHandler onLayout = delegate { Layouts++;long n;ByLayout.TryGetValue(name,out n);ByLayout[name]=n+1; };
            EventHandler onSize = delegate { Sizes++; };
            control.Layout += onLayout; control.SizeChanged += onSize;
            Detach.Add(delegate { control.Layout -= onLayout; control.SizeChanged -= onSize; });
            foreach(Control child in control.Controls)Attach(child);
        }
        internal void Reset() { Layouts=Sizes=0;ByLayout.Clear(); }
    }
    private static void Measure(Control host,Control page,string name,float points)
    {
        SetFontTree(page,points);EnsureHandles(host);
        host.ClientSize=new Size(900,900);host.PerformLayout();Application.DoEvents();
        host.ClientSize=new Size(1900,900);Application.DoEvents();host.ClientSize=new Size(901,900);Application.DoEvents();
        var counters=new Counters();counters.Attach(page);counters.Reset();
        var times=new List<double>();var samples=new List<object>();
        long heapBefore=GC.GetTotalMemory(false);int gen0=GC.CollectionCount(0);files.Reset();
        var whole=Stopwatch.StartNew();
        foreach(int width in Widths)
        {
            long l=counters.Layouts,s=counters.Sizes;var watch=Stopwatch.StartNew();
            host.ClientSize=new Size(width,900);Application.DoEvents();watch.Stop();
            if (host.ClientSize.Width != width || page.Width != width) throw new InvalidDataException("Resize fixture clamped width: requested="+width+", host="+host.ClientSize.Width+", page="+page.Width);
            double ms=watch.Elapsed.TotalMilliseconds;times.Add(ms);
            samples.Add(new { width=width, actual_host_width=host.ClientSize.Width, actual_page_width=page.Width, elapsed_ms=ms, layout_events=counters.Layouts-l,size_events=counters.Sizes-s });
        }
        whole.Stop();
        double settleWork=0;long settleLayouts=counters.Layouts,settleSizes=counters.Sizes;var settle=Stopwatch.StartNew();
        while(settle.ElapsedMilliseconds<80) { var watch=Stopwatch.StartNew();Application.DoEvents();watch.Stop();settleWork+=watch.Elapsed.TotalMilliseconds;Thread.Sleep(4); }
        double[] sorted=times.OrderBy(n=>n).ToArray();double p95=sorted[(int)Math.Ceiling(sorted.Length*.95)-1];double maximum=sorted[sorted.Length-1];
        object result=new {
            scenario=name,font_points=points,frames=times.Count,p50_ms=sorted[sorted.Length/2],p95_ms=p95,max_ms=maximum,
            frames_over_33ms=times.Count(n=>n>33.3),frames_over_100ms=times.Count(n=>n>100),slow=p95>33.3||maximum>100,
            burst_ms=whole.Elapsed.TotalMilliseconds,queued_tail_work_ms=settleWork,queued_tail_layout_events=counters.Layouts-settleLayouts,queued_tail_size_events=counters.Sizes-settleSizes,
            layout_events=counters.Layouts,size_events=counters.Sizes,hot_layout_controls=counters.ByLayout.OrderByDescending(kv=>kv.Value).Take(12).Select(kv=>new {control=kv.Key,count=kv.Value}).ToArray(),
            heap_delta_bytes=GC.GetTotalMemory(false)-heapBefore,gen0_collections=GC.CollectionCount(0)-gen0,product_reads=files.Reads,product_ui_reads=files.UiReads,product_writes=files.Writes,
            own_visible_controls=Descendants(page).Count(OwnVisible),total_controls=Descendants(page).Count(),samples=samples
        };
        Results.Add(result);
        foreach(Action detach in counters.Detach) detach();
        Console.WriteLine(name+" "+points+"pt p95="+p95.ToString("F2")+"ms max="+maximum.ToString("F2")+"ms layouts="+counters.Layouts+" sizes="+counters.Sizes+" IO="+files.Reads+"/"+files.Writes);
        if(host.Visible||files.Writes>0)throw new InvalidDataException("Benchmark violated hidden/no-write boundary");
    }
    private sealed class HiddenResizeHost : Panel
    {
        private readonly Form owner = new Form();
        internal HiddenResizeHost(Control page)
        {
            owner.Controls.Add(this); Size = new Size(1200,900); page.Dock=DockStyle.Fill; Controls.Add(page);
            if(page is Form)((Form)page).Show(); IntPtr h=owner.Handle;h=Handle; PerformLayout();
        }
        protected override void Dispose(bool disposing) { base.Dispose(disposing); if(disposing&&!owner.IsDisposed&&!owner.Disposing)owner.Dispose(); }
    }
    private static HiddenResizeHost Host(Control page) { return new HiddenResizeHost(page); }
    private static readonly List<Font> Fonts=new List<Font>();
    private static void SetFontTree(Control root,float size)
    {
        Control[] controls=Descendants(root).ToArray();foreach(Control c in controls)c.SuspendLayout();
        var styles=new Dictionary<FontStyle,Font>();
        foreach(Control c in controls) {Font font;if(!styles.TryGetValue(c.Font.Style,out font)){font=new Font("Microsoft YaHei UI",size,c.Font.Style);styles.Add(c.Font.Style,font);Fonts.Add(font);}c.Font=font;}
        foreach(Control c in controls.Reverse())c.ResumeLayout(false);root.PerformLayout();
    }
    private static IEnumerable<Control> Descendants(Control root){yield return root;foreach(Control c in root.Controls)foreach(Control child in Descendants(c))yield return child;}
    private static void EnsureHandles(Control root){foreach(Control c in Descendants(root)){IntPtr h=c.Handle;}root.PerformLayout();}
    private sealed class NoGame:IGameProcessInspector{public bool IsRunning(string path){return false;}}
    private sealed class TrackedFiles:IModelFileOperations
    {
        private readonly PhysicalModelFileOperations inner=new PhysicalModelFileOperations();internal int Reads,UiReads,Writes;internal void Reset(){Reads=UiReads=Writes=0;}
        public bool FileExists(string p){return inner.FileExists(p);}public byte[] ReadAllBytes(string p){Reads++;if(Thread.CurrentThread.ManagedThreadId==uiThread)UiReads++;return inner.ReadAllBytes(p);}
        private void Reject(){Writes++;throw new InvalidOperationException("Product write prohibited");}
        public void WriteAllBytes(string p,byte[] b){Reject();}public void WriteAllText(string p,string s){Reject();}public void CreateDirectory(string p){Reject();}public void DeleteFile(string p){Reject();}public bool ReplaceContentsIfUnchanged(string p,string e,string o,byte[] b){Reject();return false;}
    }
    private static void Worker(Action action){Exception error=null;var thread=new Thread(delegate(){try{action();}catch(Exception e){error=e;}});thread.Start();if(!thread.Join(60000))throw new TimeoutException();if(error!=null)throw error;}
    private static bool OwnVisible(Control c){return(bool)typeof(Control).GetMethod("GetState",Instance).Invoke(c,new object[]{2});}
    private static void Click(Button button){typeof(Button).GetMethod("OnClick",Instance).Invoke(button,new object[]{EventArgs.Empty});}
    private static object Field(object o,string n){return o.GetType().GetField(n,Instance).GetValue(o);}
    private static object Property(object o,string n){return o.GetType().GetProperty(n,Instance).GetValue(o,null);}
    private static void Set(object o,string n,object v){var f=o.GetType().GetField(n,Instance);if(f!=null){f.SetValue(o,v);return;}o.GetType().GetProperty(n,Instance).GetValue(o,null);o.GetType().GetProperty(n,Instance).GetSetMethod(true).Invoke(o,new[]{v});}
    private static object Call(object o,string n,params object[] args){return o.GetType().GetMethod(n,Instance).Invoke(o,args);}
    private static string Hash(byte[] bytes){using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-","").ToLowerInvariant();}
}
