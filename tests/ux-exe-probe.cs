using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using ZeusTweaker;

// Compile against the actual candidate plus System/Core/Windows.Forms/Drawing/Web.Extensions.
// Args: new-fixture-root report.json expected-candidate-sha256. No visible UI or game.
internal static class UxExeProbe
{
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    private static readonly List<string> checks = new List<string>();
    private static Assembly product;
    private static int uiThread;
    private static string candidateSha;
    [STAThread]
    private static int Main(string[] args)
    {
        string error = null;
        try
        {
            if (args.Length != 3) throw new ArgumentException("new-fixture-root report.json expected-candidate-sha256");
            uiThread = Thread.CurrentThread.ManagedThreadId;
            product = typeof(ZeusApplicationService).Assembly;
            candidateSha = Hash(File.ReadAllBytes(product.Location));
            Check(candidateSha == args[2], "actual candidate identity");
            if (Directory.Exists(args[0])) throw new IOException("Fixture root must be new");
            Directory.CreateDirectory(args[0]);
            byte[] original = UnifiedPayload.Shared.ReadCanonical(UnifiedPayload.Shared.GetCanonical(false, null, false));
            File.WriteAllBytes(Path.Combine(args[0], "Zeus.exe"), original);
            Verify(args[0], original);
        }
        catch (Exception failure) { error = Unwrap(failure).ToString(); Console.Error.WriteLine(error); }
        if (args.Length == 3)
        {
            string report = Path.GetFullPath(args[1]); Directory.CreateDirectory(Path.GetDirectoryName(report));
            File.WriteAllText(report, new JavaScriptSerializer().Serialize(new {
                passed = error == null, actual_candidate_sha256 = candidateSha, checks_count = checks.Count,
                checks = checks.ToArray(), error = error,
                scope = "Hidden EXE controls: prepare/worker/publish split, read-only freezing and dynamic expansion, cancellation, view-only restore and external change invalidation. No visible UI or game."
            }), new UTF8Encoding(false));
        }
        Console.WriteLine((error == null ? "PASS" : "FAIL") + " UX EXE: " + checks.Count + " checks");
        return error == null ? 0 : 1;
    }

    private static void Verify(string root, byte[] original)
    {
        var files = new TrackedFiles();
        var service = new ExecutablePatchService(root, ExecutablePatchCatalog.ForEngGog(), files, new NoGame());
        var application = new ZeusApplicationService(root, files, new NoGame());
        ExecutablePatchInspection initial = service.Inspect();
        var form = (Form)Activator.CreateInstance(product.GetType("ZeusTweaker.ProductionCandidateEditorForm", true),
            BindingFlags.Instance | BindingFlags.NonPublic, null, new object[] { service, application, initial }, null);
        try
        {
            IntPtr handle = form.Handle;
            ComboBox tier = All(form).OfType<ComboBox>().First(c => c.Enabled && c.Items.Count > 1);
            tier.SelectedIndex = tier.SelectedIndex == 0 ? 1 : 0;
            PumpBusy(form);
            int pendingTier = tier.SelectedIndex;
            Call(form, "CreateCurrentStatePreview");
            object oldPlan = Field(form, "plan"), oldInspection = Field(form, "renderedInspection");
            Check(oldPlan != null, "real registered EXE creates an existing preview");
            files.Reset();
            Type refreshType = product.GetType("ZeusTweaker.IUiPageRefresh", true);
            Func<Action> read = (Func<Action>)refreshType.GetMethod("PreparePageRefresh").Invoke(form, null);
            Check(files.Reads == 0 && files.UiReads == 0, "prepare captures UI state without file reads");
            Action publish = null; Exception workerFailure = null;
            var worker = new Thread(delegate() { try { publish = read(); } catch (Exception e) { workerFailure = e; } });
            worker.Start(); PumpUntil(() => !worker.IsAlive);
            if (workerFailure != null) throw workerFailure;
            Check(files.Reads == 1 && files.UiReads == 0, "prepared worker performs one fresh EXE read off UI");
            Check(Object.ReferenceEquals(Field(form, "renderedInspection"), oldInspection), "worker does not publish controls");
            publish();
            Check(Object.ReferenceEquals(Field(form, "plan"), oldPlan) && tier.SelectedIndex == pendingTier,
                "same-fingerprint publish preserves pending tier and existing plan");

            Button export = (Button)Field(form, "export"); export.Enabled = false;
            var preview = (TextBox)Field(form, "preview"); string oldText = preview.Text;
            oldInspection = Field(form, "renderedInspection");
            files.Reset(); files.BlockNext();
            Call(form, "RefreshForPageActivation"); PumpUntil(() => files.Entered.WaitOne(0));
            Check(All(form).OfType<Button>().Where(b => b.Name.StartsWith("FeatureToggle_", StringComparison.Ordinal)).All(b => !b.Enabled)
                && All(form).OfType<ComboBox>().All(c => !c.Enabled), "read-only check freezes feature writes and tier selection");
            Check(preview.Enabled && ((Control)Field(form, "featureGrid")).Enabled && ((Button)Field(form, "previewDetails")).Enabled,
                "preview copy scrolling and preview expansion remain enabled");
            int count = All(form).OfType<Button>().Count(b => b.Name.StartsWith("FeatureToggle_", StringComparison.Ordinal));
            Call(form, "SetProductionSuboptionsExpanded", true);
            IDictionary groups = (IDictionary)Field(form, "suboptionGroups"); string group = groups.Keys.Cast<string>().First();
            Call(form, "SetSuboptionsExpanded", group, true);
            Check(All(form).OfType<Button>().Count(b => b.Name.StartsWith("FeatureToggle_", StringComparison.Ordinal)) > count,
                "existing snapshot can lazily expand child rows while read is blocked");
            Check(All(form).OfType<Button>().Where(b => b.Name.StartsWith("FeatureToggle_", StringComparison.Ordinal)).All(b => !b.Enabled)
                && All(form).OfType<ComboBox>().All(c => !c.Enabled), "newly expanded controls join the frozen set");
            Call(form, "TogglePreview", null, EventArgs.Empty);
            Check(((TableLayoutPanel)Field(form, "root")).RowStyles[4].Height > 0 && preview.Text == oldText,
                "read-only preview expansion keeps existing copyable content");
            Check(files.Reads == 1 && files.UiReads == 0 && files.Writes == 0, "snapshot browsing performs no extra reads or writes");
            Check((bool)Runner("CancelReadOnly").Invoke(null, new object[] { form }), "read-only check accepts cancellation");
            files.Release.Set(); PumpBusy(form);
            Check(Object.ReferenceEquals(Field(form, "renderedInspection"), oldInspection) && Object.ReferenceEquals(Field(form, "plan"), oldPlan)
                && preview.Text == oldText, "cancelled check preserves rendered snapshot and preview");
            Check(((Label)Field(form, "status")).Text.Contains("取消"), "cancelled check asks user to retry");
            Check(!export.Enabled && tier.Enabled && All(form).OfType<Button>().Where(b => b.Name.StartsWith("FeatureToggle_", StringComparison.Ordinal)).All(b => b.Enabled),
                "read-only end restores prior enabled states including new child controls");
            files.Reset(); Call(form, "RefreshForPageActivation"); PumpBusy(form);
            Check(files.Reads == 1 && files.UiReads == 0 && Object.ReferenceEquals(Field(form, "plan"), oldPlan),
                "retry performs one fresh read and preserves same-input plan");

            object savedView = Call(form, "CaptureViewState");
            var newService = new ExecutablePatchService(root, ExecutablePatchCatalog.ForEngGog(), files, new NoGame());
            var fresh = (Form)Activator.CreateInstance(form.GetType(), BindingFlags.Instance | BindingFlags.NonPublic, null,
                new object[] { newService, application, initial }, null);
            try
            {
                files.Reset(); Call(fresh, "RestoreViewState", savedView);
                Check((bool)fresh.GetType().GetProperty("ProductionSuboptionsExpanded", Private).GetValue(fresh, null)
                    && (bool)Call(fresh, "IsSuboptionsExpanded", group), "view restoration preserves expanded groups");
                Check(((TableLayoutPanel)Field(fresh, "root")).RowStyles[4].Height > 0 && Field(fresh, "plan") == null,
                    "view restoration never transfers old plan");
                Check(files.Reads == 0 && files.Writes == 0 && !fresh.Visible, "view restoration is pure hidden UI");
            }
            finally { fresh.Dispose(); }

            byte[] unknown = (byte[])original.Clone(); unknown[0] ^= 1;
            File.WriteAllBytes(Path.Combine(root, "Zeus.exe"), unknown);
            Call(form, "RefreshForPageActivation"); PumpBusy(form);
            Check(Field(form, "plan") == null, "fresh external EXE change invalidates stale plan");
            Check(All(form).OfType<Button>().Where(b => b.Name.StartsWith("FeatureToggle_", StringComparison.Ordinal)).All(b => !b.Enabled),
                "unknown current bytes keep feature writes disabled");
            File.WriteAllBytes(Path.Combine(root, "Zeus.exe"), original);
            Call(form, "RefreshForPageActivation"); PumpBusy(form);
            Check(files.Writes == 0 && !form.Visible && Hash(File.ReadAllBytes(Path.Combine(root, "Zeus.exe"))) == Hash(original),
                "product performs no fixture writes and never shows UI");
        }
        finally { files.Release.Set(); form.Dispose(); }
    }

    private sealed class NoGame : IGameProcessInspector { public bool IsRunning(string path) { return false; } }
    private sealed class TrackedFiles : IModelFileOperations
    {
        private readonly object sync = new object(); private bool block;
        internal int Reads, UiReads, Writes;
        internal readonly ManualResetEvent Entered = new ManualResetEvent(false), Release = new ManualResetEvent(true);
        internal void Reset() { lock (sync) { Reads = UiReads = 0; } }
        internal void BlockNext() { lock (sync) { block = true; Entered.Reset(); Release.Reset(); } }
        public bool FileExists(string path) { return File.Exists(path); }
        public byte[] ReadAllBytes(string path)
        {
            bool wait; lock (sync) { Reads++; if (Thread.CurrentThread.ManagedThreadId == uiThread) UiReads++; wait = block; block = false; }
            if (wait) { Entered.Set(); if (!Release.WaitOne(20000)) throw new TimeoutException("Blocked read timed out"); }
            return File.ReadAllBytes(path);
        }
        private void Deny() { Writes++; throw new InvalidOperationException("Read-only probe"); }
        public void WriteAllBytes(string p, byte[] b) { Deny(); } public void WriteAllText(string p, string s) { Deny(); }
        public void CreateDirectory(string p) { Deny(); } public void DeleteFile(string p) { Deny(); }
        public bool ReplaceContentsIfUnchanged(string p, string s, string t, byte[] b) { Deny(); return false; }
    }
    private static MethodInfo Runner(string name) { return product.GetType("ZeusTweaker.UiOperationRunner", true).GetMethod(name, BindingFlags.Static | BindingFlags.NonPublic); }
    private static object Field(object o, string n) { return o.GetType().GetField(n, Private).GetValue(o); }
    private static object Call(object o, string n, params object[] args) { return o.GetType().GetMethod(n, Private).Invoke(o, args); }
    private static IEnumerable<Control> All(Control root) { foreach (Control c in root.Controls) { yield return c; foreach (Control child in All(c)) yield return child; } }
    private static void PumpBusy(Form form) { PumpUntil(() => !(bool)Runner("IsBusy").Invoke(null, new object[] { form })); }
    private static void PumpUntil(Func<bool> ready) { var clock = Stopwatch.StartNew(); while (!ready()) { Application.DoEvents(); Thread.Sleep(5); if (clock.Elapsed.TotalSeconds > 60) throw new TimeoutException("UI probe timed out"); } Application.DoEvents(); }
    private static Exception Unwrap(Exception e) { while (e is TargetInvocationException && e.InnerException != null) e = e.InnerException; return e; }
    private static void Check(bool ok, string name) { if (!ok) throw new InvalidDataException("FAIL: " + name); checks.Add(name); }
    private static string Hash(byte[] data) { using (SHA256 sha = SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(data)).Replace("-", "").ToLowerInvariant(); }
}
