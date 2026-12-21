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

// Compile against actual ZeusTools.Dev.dll + System.Core, Drawing, Windows.Forms, Web.Extensions.
// argv: fixed-model-reference new-run-root report.json expected-candidate-sha256
// Reuses the sparse fixture and production ownership-transfer path from ux-interaction-probe.
internal static class CompactOverviewProbe
{
    private const BindingFlags Members = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private const BindingFlags Statics = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
    private static readonly List<object> checks = new List<object>();
    private static Assembly product;
    private static Type runner;
    private static int uiThread, failed;
    private static string candidateHash;

    [STAThread]
    private static int Main(string[] args)
    {
        string error = null;
        try
        {
            if (args.Length != 4) throw new ArgumentException("model-reference new-run-root report.json candidate-sha256");
            uiThread = Thread.CurrentThread.ManagedThreadId;
            Control.CheckForIllegalCrossThreadCalls = true;
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            product = typeof(ZeusApplicationService).Assembly;
            runner = product.GetType("ZeusTweaker.UiOperationRunner", true);
            candidateHash = Hash(File.ReadAllBytes(product.Location));
            Require(candidateHash == args[3], "actual candidate SHA matches requested input");
            if (Directory.Exists(args[1])) throw new IOException("Probe fixture directory must be new");
            CreateFixture(args[0], args[1]);
            Run(args[1]);
        }
        catch (Exception failure)
        {
            error = Unwrap(failure).ToString();
            if (failed == 0) { failed++; checks.Add(new { name = "probe completion", passed = false }); }
        }
        if (args.Length == 4) File.WriteAllText(args[2], new JavaScriptSerializer().Serialize(new
        {
            role = "compact-overview", passed = failed == 0, candidate_sha256 = candidateHash,
            checks_count = checks.Count, failed = failed, checks = checks, error = error,
            scope = "Hidden real target initialization and all ordinary pages: button text metrics, compact overview, help and profile import/export; no visible UI or game"
        }), new UTF8Encoding(false));
        Console.WriteLine((failed == 0 ? "PASS" : "FAIL") + " overview layout: " + checks.Count + " checks");
        if (error != null) Console.Error.WriteLine(error);
        return failed == 0 ? 0 : 1;
    }

    private static void CreateFixture(string source, string root)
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
    }

    private sealed class MainFixture : IDisposable
    {
        internal Form Main;
        internal ZeusApplicationService Application;
        internal IModelFileOperations Owned;
        internal TrackedFiles Files;
        public void Dispose()
        {
            Files.Release.Set();
            PumpBusy(Main);
            Main.Dispose();
            Files.Entered.Dispose(); Files.Release.Dispose();
        }
    }

    private static MainFixture CreateMain(string root)
    {
        var tracked = new TrackedFiles();
        PreparedTargetInitialization prepared = null;
        Exception failure = null;
        bool ticket = false;
        var worker = new Thread(delegate()
        {
            try
            {
                MethodInfo prepare = typeof(TargetInitializationInspection).GetMethods(Statics)
                    .Single(method => method.Name == "Prepare" && method.GetParameters().Length == 5);
                prepared = (PreparedTargetInitialization)prepare.Invoke(null, new object[] { root, false, false, tracked, new NoGame() });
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
        return new MainFixture { Main = main, Application = prepared.Application, Owned = owned, Files = tracked };
    }

    private static void Run(string root)
    {
        string originalHash = DirectoryHash(root);
        using (MainFixture context = CreateMain(root))
        {
            Form main = context.Main;
            Control status = Find(main, "OverviewStatusView");
            var registry = ((IEnumerable)product.GetType("ZeusTweaker.FeatureNavigationCatalog").GetProperty("Entries", Statics).GetValue(null, null)).Cast<object>().ToArray();
            var enabled = registry.Select(entry => (PlayerFeatureStatus)Activator.CreateInstance(typeof(PlayerFeatureStatus), Members, null,
                new object[] { entry, PlayerFeatureState.Enabled, "启用", (bool?)true }, null)).ToList();
            var compact = enabled.Where(x => x.StableKey == "Chinese" || x.StableKey == "Animation" || x.StableKey == "Resolution").ToList();
            context.Files.Reset();
            foreach (Size size in new[] { new Size(820,600), new Size(1900,1050), new Size(1160,820) })
            {
                main.Size = size;
                foreach (IList<PlayerFeatureStatus> values in new IList<PlayerFeatureStatus>[] { enabled, compact, new List<PlayerFeatureStatus>() })
                {
                    Call(status,"Bind",values,"请选择目录。"); Layout(main);
                    Control grid=Find(status,"OverviewFeatureStatusGrid");
                    Require(!((ScrollableControl)status).AutoScroll, "status uses the overview outer scroll only");
                    int desired=(int)Property(status,"PreferredOverviewHeight");
                    var rows=((TableLayoutPanel)Find(main,"OverviewSections")).GetRowHeights();
                    string contextText=size+" count="+values.Count+" body="+status.ClientSize+" content="+grid.Size+" preferred="+desired+" rows="+String.Join(",",rows);
                    Require(status.Height >= desired && status.Height-desired <= 3,"status card follows measured height: "+contextText);
                    Control card=Find(main,"VersionStatusGroup"),profile=Find(main,"ProfilesGroup");
                    Require(profile.Top-card.Bottom <= 14,"profile follows status without large gap: "+contextText);
                }
            }
            Call(status,"Bind",compact,"请选择目录。"); Layout(main);
            main.Scale(new SizeF(1.5F,1.5F)); Layout(main);
            Require(status.Height-(int)Property(status,"PreferredOverviewHeight") <= 3,
                "scaled compact status does not reserve blank rows: actual="+status.Height+" preferred="+Property(status,"PreferredOverviewHeight"));
            var feedback=Find(main,"InteractionStatus"); feedback.Text=String.Empty; Layout(main);
            Require(!LocalVisible(feedback),"empty global feedback reserves no text row");
            feedback.Text="读取失败：代表错误"; Layout(main);
            Require(LocalVisible(feedback) && feedback.Parent.ClientRectangle.Contains(feedback.Bounds),"actionable feedback remains visible and fits");
            Require(context.Files.Reads == 0 && context.Files.UiExists == 0 && context.Files.Writes == 0,"overview resize and state binding perform no file IO");
            Require(DirectoryHash(root)==originalHash && !main.Visible,"hidden overview checks preserve target bytes");
        }
    }
    private static IEnumerable<Control> Descendants(Control control)
    { yield return control; foreach(Control child in control.Controls) foreach(Control nested in Descendants(child)) yield return nested; }
    private static void CheckOverview(Control main,Control profiles)
    {
        var paragraphs=Descendants(main).Where(c=>c.Name.StartsWith("OverviewUsageParagraph")).OrderBy(c=>c.Name).ToArray();
        Require(paragraphs.Length==4 && paragraphs.All(c=>LocalVisible(c) && c.Parent.ClientRectangle.Contains(c.Bounds) &&
            c.Height>=TextRenderer.MeasureText(c.Text,c.Font,new Size(c.Width,Int32.MaxValue),TextFormatFlags.WordBreak|TextFormatFlags.NoPrefix|TextFormatFlags.TextBoxControl).Height-2) &&
            paragraphs.Take(3).All(c=>c.Margin.Bottom>=8) && paragraphs.Last().Margin.Bottom==0,
            "all guidance paragraphs fit naturally with consistent spacing at "+main.Size+" | "+String.Join(" | ",paragraphs.Select(c=>c.Name+" bounds="+c.Bounds+" parent="+c.Parent.ClientRectangle+" margin="+c.Margin+" measured="+TextRenderer.MeasureText(c.Text,c.Font,new Size(c.Width,Int32.MaxValue),TextFormatFlags.WordBreak|TextFormatFlags.NoPrefix|TextFormatFlags.TextBoxControl).Height).ToArray()));
        Require(!((ScrollableControl)profiles).AutoScroll && !((ScrollableControl)profiles).VerticalScroll.Visible &&
            !((ScrollableControl)profiles).HorizontalScroll.Visible && profiles.ClientSize.Height >= (int)Property(profiles,"PreferredOverviewHeight"),
            "embedded profile module has natural content height and no nested scrolling at "+main.Size+" actual="+profiles.ClientSize+" preferred="+Property(profiles,"PreferredOverviewHeight"));
    }
    private static bool LocalVisible(Control control)
    { return (bool)typeof(Control).GetMethod("GetState",Members).Invoke(control,new object[]{2}); }
    private static bool VisibleWithin(Control control,Control root)
    { for(Control c=control;c!=null&&c!=root;c=c.Parent)if(!LocalVisible(c))return false;return true; }
    private static void Layout(Control root)
    { root.PerformLayout(); foreach(Control c in root.Controls)Layout(c); Application.DoEvents(); }
    private static void CheckButtons(Control root,string context)
    {
        var problems=new List<string>();int count=0;
        foreach(Button button in Descendants(root).OfType<Button>())
        {
            if(button.GetType().Name!="ModernButton" || !VisibleWithin(button,root))continue;
            count++;
            Size text=(Size)Property(button,"RequiredTextSize");Rectangle available=(Rectangle)Property(button,"TextContentBounds");
            if(text.Width>available.Width||text.Height>available.Height)
                problems.Add(button.Name+" ["+button.Text+"] text="+text+" available="+available+" button="+button.Bounds);
            Control parent=button.Parent;
            if(parent is FlowLayoutPanel && button.Bottom+button.Margin.Bottom>parent.ClientSize.Height-parent.Padding.Bottom)
                problems.Add(button.Name+" clipped by flow parent: "+button.Bounds+" parent="+parent.ClientSize);
        }
        Require(count>0&&problems.Count==0,"all "+count+" visible button captions fit: "+context+(problems.Count==0?"":" | "+String.Join(" | ",problems.ToArray())));
    }

    private static void WarmPage(Form main, TabControl tabs, string id)
    {
        tabs.SelectedTab = (TabPage)Find(main, id + "Page");
        Call(main, "BeginCheckedPageActivation", id); PumpBusy(main);
    }

    private sealed class NoGame : IGameProcessInspector { public bool IsRunning(string path) { return false; } }
    private sealed class TrackedFiles : IModelFileOperations
    {
        private readonly object sync = new object();
        private readonly PhysicalModelFileOperations physical = new PhysicalModelFileOperations();
        private bool block, fail;
        internal int Reads, UiReads, UiExists, Writes;
        internal readonly ManualResetEvent Entered = new ManualResetEvent(false), Release = new ManualResetEvent(true);
        internal void Reset() { lock (sync) { Reads = UiReads = UiExists = Writes = 0; } }
        internal void BlockNext() { lock (sync) { block = true; Entered.Reset(); Release.Reset(); } }
        internal void FailNextRead() { lock (sync) fail = true; }
        public bool FileExists(string path)
        { lock (sync) { if (Thread.CurrentThread.ManagedThreadId == uiThread) UiExists++; } return File.Exists(path); }
        public byte[] ReadAllBytes(string path)
        {
            bool wait, reject;
            lock (sync)
            {
                Reads++; if (Thread.CurrentThread.ManagedThreadId == uiThread) UiReads++;
                wait = block; block = false; reject = fail; fail = false;
            }
            if (wait) { Entered.Set(); if (!Release.WaitOne(15000)) throw new TimeoutException("blocked file probe timed out"); }
            if (reject) throw new IOException("Injected read failure for pending-session retention");
            return File.ReadAllBytes(path);
        }
        private void WriteObserved() { lock (sync) Writes++; }
        public void WriteAllBytes(string path, byte[] bytes) { WriteObserved(); physical.WriteAllBytes(path, bytes); }
        public void WriteAllText(string path, string value) { WriteObserved(); physical.WriteAllText(path, value); }
        public void CreateDirectory(string path) { WriteObserved(); physical.CreateDirectory(path); }
        public void DeleteFile(string path) { WriteObserved(); physical.DeleteFile(path); }
        public bool ReplaceContentsIfUnchanged(string path, string hash, string staged, byte[] recovery)
        { WriteObserved(); return physical.ReplaceContentsIfUnchanged(path, hash, staged, recovery); }
    }

    private static string DraftIdentity(object model)
    {
        var values = (IDictionary<string, int>)Property(model, "DraftValues");
        return String.Join("\n", values.OrderBy(pair => pair.Key, StringComparer.Ordinal).Select(pair => pair.Key + "=" + pair.Value).ToArray());
    }
    private static string DirectoryHash(string root)
    {
        string[] rows = Directory.GetFiles(root, "*", SearchOption.AllDirectories).OrderBy(path => path, StringComparer.Ordinal)
            .Select(path => path.Substring(root.Length).Replace('\\', '/') + ":" + Hash(File.ReadAllBytes(path))).ToArray();
        return Hash(Encoding.UTF8.GetBytes(String.Join("\n", rows)));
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
    private static void PumpUntil(Func<bool> ready)
    {
        var watch = Stopwatch.StartNew();
        while (!ready()) { Application.DoEvents(); Thread.Sleep(5); if (watch.Elapsed.TotalSeconds > 120) throw new TimeoutException("session probe timeout"); }
        Application.DoEvents();
    }
    private static Exception Unwrap(Exception error)
    { while (error is TargetInvocationException && error.InnerException != null) error = error.InnerException; return error; }
    private static void Require(bool ok, string name)
    { checks.Add(new { name = name, passed = ok }); if (!ok) { failed++; throw new InvalidDataException(name); } }
    private static string Hash(byte[] bytes)
    { using (var hash = SHA256.Create()) return BitConverter.ToString(hash.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant(); }
}
