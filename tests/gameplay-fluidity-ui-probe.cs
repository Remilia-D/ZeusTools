using System;
using System.Collections;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using ZeusTweaker;

// model-reference fresh-sparse-fixture report expected-DLL-sha256
// Actual hidden controls; no game launch, transaction or product file writes.
internal static class GameplayFluidityUiProbe
{
    const BindingFlags All = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
    static readonly Assembly Product = typeof(ZeusApplicationService).Assembly;
    static readonly List<object> Checks = new List<object>();
    static readonly List<object> Resources = new List<object>();
    static int uiThread;
    static NoWrites files;
    static Control currentRoot;
    static string phase = "setup";
    [DllImport("user32.dll")] static extern uint GetGuiResources(IntPtr process, uint kind);
    [STAThread] static int Main(string[] args)
    {
        string failure = null, sha = Hash(File.ReadAllBytes(Product.Location)); int? nativeError = null;
        try
        {
            if (args.Length != 4) throw new ArgumentException("model-reference fresh-sparse-fixture report expected-DLL-sha256");
            Check(sha == args[3], "actual candidate identity");
            if (Directory.Exists(args[1])) throw new IOException("Fresh sparse fixture required");
            Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
            Control.CheckForIllegalCrossThreadCalls = true; uiThread = Thread.CurrentThread.ManagedThreadId;
            CreateFixture(args[0], args[1]); Run(args[1]);
        }
        catch (Exception e) { while (e is TargetInvocationException && e.InnerException != null) e = e.InnerException; failure = e.ToString(); var win32 = e as Win32Exception; if (win32 != null) nativeError = win32.NativeErrorCode; RecordResources("failure"); }
        if (args.Length == 4) File.WriteAllText(args[2], new JavaScriptSerializer { MaxJsonLength = 2000000 }.Serialize(new {
            passed = failure == null, candidate_sha256 = sha, checks = Checks, error = failure, phase = phase, native_error_code = nativeError, resources = Resources,
            scope = "Hidden actual gameplay controls: bounded parent creation, background model projection reuse, inactive presentation, equal snapshot, lazy children, filters, drafts, freeze and view restoration. No visible desktop/compositor/game acceptance. Product writes rejected."
        }), new UTF8Encoding(false));
        Console.WriteLine((failure == null ? "PASS " : "FAIL ") + Checks.Count);
        if (failure != null) Console.Error.WriteLine(failure);
        return failure == null ? 0 : 1;
    }
    static void Run(string root)
    {
        files = new NoWrites(); var app = new ZeusApplicationService(root, files, new NoGame());
        object pending = Property(app, "PendingChanges");
        using (var host = new Form { ClientSize = new Size(1120, 720) })
        using (Control page = Prepare(app))
        {
            currentRoot = host; phase = "initial-page";
            object[] rows = ((IEnumerable)Field(page, "orderedRows")).Cast<object>().ToArray();
            object[] parents = rows.Where(r => Parent(r).Length == 0).ToArray();
            Check(parents.Count(r => Field(r, "Card") != null) == 8 && parents.Length > 8,
                "first construction creates eight parent cards and retains all metadata");
            host.Controls.Add(page); page.Dock = DockStyle.Fill;
            Call(page, "SetPageActive", false);
            int createdBefore = parents.Count(r => Field(r, "Card") != null);
            Call(page, "MaterializeNextBatch");
            Check(parents.Count(r => Field(r, "Card") != null) == createdBefore, "inactive page suspends batch creation");
            Call(page, "SetPageActive", true);
            Call(page, "MaterializeNextBatch");
            Check(parents.Count(r => Field(r, "Card") != null) == createdBefore + 4, "one active batch creates four parent cards");
            object late = parents.Last();
            Call(page, "FocusFeature", Key(late));
            Check(Field(late, "Card") != null && ((Control)Field(late, "Card")).TabIndex == parents.Length - 1,
                "explicit focus materializes last parent with stable keyboard order");
            DrainBatches(page, parents); Pump(host);
            object[] children = rows.Where(r => Parent(r).Length > 0).ToArray();
            Check(children.Length > 30 && children.All(r => Field(r, "Card") == null), "collapsed child models exist without controls");
            Check(rows.Where(r => Parent(r).Length == 0).All(r => Field(r, "Card") != null), "all parent cards become available after bounded batches");
            Check(!(bool)Property(pending, "HasChanges"), "observing initial page creates no draft");
            int initialCount = Descendants(page).Count();
            int generation = (int)Field(page, "layoutGeneration"), layouts = 0;
            Control canvas = (Control)Field(page, "featureCanvas"); canvas.Layout += delegate { layouts++; };
            Call(page, "SetReadOnlyOperation", true); Pump(host);
            Check((int)Field(page, "layoutGeneration") == generation && layouts == 0, "freeze does not recompute layout");
            Check(rows.Where(r => Field(r, "Card") != null).All(r => !((Control)Field(r, "Toggle")).Enabled), "freeze disables instantiated actions");
            Call(page, "SetReadOnlyOperation", false); Pump(host);
            Check((int)Field(page, "layoutGeneration") == generation && layouts == 0, "unfreeze does not recompute layout");
            Check(rows.Where(r => Field(r, "Card") != null && (bool)Field(r, "Available")).All(r => ((Control)Field(r, "Toggle")).Enabled), "unfreeze restores available actions");
            layouts = 0; Call(page, "ApplyFeatureFilter", "", false, false); Call(page, "ApplyFeatureFilter", "", false, false); Pump(host);
            Check((int)Field(page, "layoutGeneration") == generation && layouts == 0, "identical filter is a no-op");
            Call(page, "RenderStates"); Pump(host);
            Check((int)Field(page, "layoutGeneration") == generation && layouts == 0, "identical state publication preserves geometry");

            Func<Action> unchangedRead = (Func<Action>)Call(page, "PreparePageRefresh"); Action unchangedPublish = null;
            Worker(delegate { unchangedPublish = unchangedRead(); }); unchangedPublish(); Pump(host);
            Check(Object.ReferenceEquals(Field(page, "snapshot"), Field(page, "renderedSnapshot")) &&
                (int)Field(page, "layoutGeneration") == generation && layouts == 0,
                "unchanged fresh snapshot skips state presentation and layout");
            object cachedTargets = Field(Field(page, "snapshot"), "ModelTargets");
            object exeParent = parents.First(r => Field(r, "Executable") != null && !(bool)Field(r, "HasChildren"));
            string oldPresentation = (string)Field(exeParent, "Presentation");
            Call(page, "SetPageActive", false); Stage(pending, exeParent, true);
            Check((string)Field(exeParent, "Presentation") == oldPresentation && (bool)Field(page, "renderQueued"),
                "inactive page defers control presentation after target change");
            Call(page, "SetPageActive", true); Pump(host);
            Check((bool)Field(exeParent, "Pending") && ((CheckBox)Field(exeParent, "Target")).Checked,
                "reactivation publishes latest target without losing draft");
            Check(Object.ReferenceEquals(cachedTargets, Field(Field(page, "snapshot"), "ModelTargets")),
                "EXE-only target change reuses model target projection");
            Call(pending, "DiscardAll"); Pump(host);

            object searched = children.First(r => Field(r, "Executable") != null && Parent(r) == "walker-speed-maximum");
            string searchedName = (string)Property(Field(searched, "Entry"), "DisplayName");
            phase = "search-child";
            Call(page, "ApplyFeatureFilter", searchedName, false, false); Pump(host);
            Check(Field(searched, "Card") != null && (bool)Field(searched, "Visible"), "search discovers and creates previously uninstantiated child");
            Check(((Label)Field(searched, "Description")).Text == "" && ((Label)Field(searched, "Notice")).Text == "", "child shows name without hidden description or notice");
            Check(((CheckBox)Field(searched, "Target")).CheckState == CheckState.Unchecked, "lazy child binds observed disabled state");
            generation = (int)Field(page, "layoutGeneration"); layouts = 0;
            Call(page, "RenderStates"); Pump(host);
            Check((int)Field(page, "layoutGeneration") == generation && layouts == 0, "identical expanded state does not layout parent");
            object searchedCard = Field(searched, "Card");
            Call(page, "ApplyFeatureFilter", "", false, false); Pump(host);
            Check(Object.ReferenceEquals(searchedCard, Field(searched, "Card")) && !(bool)Field(searched, "Visible"), "search clear retains reusable child without forcing expansion");

            object drafted = children.First(r => Field(r, "Card") == null && Field(r, "Executable") != null);
            phase = "pending-child";
            Stage(pending, drafted, true);
            Check((bool)Field(drafted, "Pending") && Field(drafted, "Card") == null, "uncreated child draft is held by data model");
            Call(page, "ApplyFeatureFilter", "", true, false); Pump(host);
            Check(Field(drafted, "Card") != null && (bool)Field(drafted, "Visible"), "pending filter discovers uncreated child");
            Check(((CheckBox)Field(drafted, "Target")).CheckState == CheckState.Checked, "lazy child binds staged target without overwriting it");
            Check((bool)Property(pending, "HasChanges"), "lazy binding preserves draft");
            Call(pending, "DiscardAll"); Pump(host);
            Check(!(bool)Field(drafted, "Pending") && !(bool)Field(drafted, "Visible"), "discard updates data and pending filter");

            Call(page, "ApplyFeatureFilter", "", false, false);
            phase = "refresh-model-tier";
            object tier = rows.First(r => Field(r, "Model") != null && Field(r, "Choice") != null && (bool)Field(r, "Available"));
            var choice = (ComboBox)Field(tier, "Choice"); object option = choice.Items[choice.Items.Count - 1];
            string optionId = (string)Property(Property(option, "Definition"), "Id");
            Call(pending, "StageGameplayModelPreset", optionId, true);
            Func<Action> read = (Func<Action>)Call(page, "PreparePageRefresh"); Action publish = null;
            Worker(delegate { publish = read(); }); publish(); Pump(host);
            Check(choice.SelectedItem != null && (string)Property(Property(choice.SelectedItem, "Definition"), "Id") == optionId,
                "fresh model option objects rebind existing tier items by stable ID");
            Check((bool)Property(pending, "HasChanges"), "snapshot refresh preserves staged model tier");
            Check(rows.Where(r => Field(r, "Model") != null).All(r =>
                (bool)Field(r, "Pending") == (bool)Call(pending, "IsFeaturePending", Key(r))),
                "batched model draft projection matches authoritative feature pending state");
            Check(rows.Where(r => Field(r, "Model") != null && (bool)Field(r, "Available")).All(r =>
                (bool)Field(r, "ActualDisabled") == (bool)Call(pending, "IsFeatureDisabled", Key(r))),
                "model disabled filter preserves existing grouped semantics");
            Call(pending, "DiscardAll"); Pump(host);

            object disabled = children.First(r => Field(r, "Card") == null && (bool)Field(r, "ActualDisabled"));
            phase = "reveal-disabled-children";
            Call(page, "ApplyFeatureFilter", "", false, true); Pump(host);
            Check(Field(disabled, "Card") != null && (bool)Field(disabled, "Visible"), "disabled filter discovers uncreated child");
            phase = "capture-expanded-view"; Call(page, "ApplyFeatureFilter", "", false, false);
            Call(page, "FocusFeature", Key(searched)); Pump(host);
            Stage(pending, searched, true); Pump(host);
            var scroll = (Panel)Field(page, "features"); scroll.AutoScrollPosition = new Point(0, 180); Pump(host);
            object view = Call(page, "CaptureViewState");
            Check(initialCount < Descendants(page).Count(), "expanded child controls are created only when needed");
            // The application retains one gameplay page. A view restoration probe
            // must not keep an entire obsolete page's native windows alive alongside
            // its replacement on the limited non-interactive Windows desktop heap.
            RecordResources("before-old-page-dispose"); host.Controls.Remove(page); page.Dispose();
            RecordResources("after-old-page-dispose"); phase = "construct-restored-page";
            using (Control restored = Prepare(app))
            {
                host.Controls.Add(restored); restored.Dock = DockStyle.Fill; Pump(host);
                phase = "restore-expanded-view";
                Call(restored, "RestoreViewState", view); Pump(host);
                object[] restoredRows = ((IEnumerable)Field(restored, "orderedRows")).Cast<object>().ToArray();
                object item = restoredRows.First(r => Key(r) == Key(searched));
                Check(Field(item, "Card") != null && (bool)Field(item, "Visible"), "restore expands matching child lazily");
                Check((bool)Field(item, "Pending") && ((CheckBox)Field(item, "Target")).CheckState == CheckState.Checked &&
                    (bool)Property(pending, "HasChanges"), "restored lazy view retains existing child draft");
                object restoredView = Call(restored, "CaptureViewState");
                Check((int)Field(restoredView, "ScrollPosition") == (int)Field(view, "ScrollPosition"), "restore retains scroll position");
                host.Controls.Remove(restored);
            }
            Check(!host.Visible && files.Writes == 0 && files.UiReads == 0, "hidden no-write boundary and background target reads");
        }
        CheckIdempotentControls();
    }
    static void CheckIdempotentControls()
    {
        using (var host = new Form { ClientSize = new Size(500, 200) })
        using (var source = new CheckBox { ThreeState = true, CheckState = CheckState.Checked })
        using (var toggle = (Control)Activator.CreateInstance(Type("TargetToggleButtons"), All, null, new object[] { source }, null))
        using (var surface = (Control)Activator.CreateInstance(Type("ModernSurface"), true))
        {
            currentRoot = host; phase = "idempotent-controls";
            host.Controls.Add(surface); surface.Controls.Add(toggle); Pump(host);
            Call(toggle, "SetObservedState", "启用", "启用", true, false, true); Pump(host);
            int layouts = 0, invalid = 0; surface.Layout += delegate { layouts++; }; surface.Invalidated += delegate { invalid++; };
            Call(toggle, "SetObservedState", "启用", "启用", true, false, true); Pump(host);
            Check(layouts == 0 && invalid == 0, "identical toggle observation does not layout or invalidate parent");
            foreach (string p in new[] { "FillColor", "BorderColor", "CornerRadius", "AccentLine" }) SetProperty(surface, p, Property(surface, p));
            Pump(host); Check(invalid == 0, "equal surface properties do not invalidate");
            SetProperty(surface, "AccentLine", !(bool)Property(surface, "AccentLine"));
            Check(invalid > 0, "changed surface property still invalidates");
            Call(Property(toggle, "ToggleButton"), "OnClick", EventArgs.Empty);
            Check(source.CheckState == CheckState.Unchecked && ((Button)Property(toggle, "ToggleButton")).Text == "待关闭", "first toggle click stages explicit opposite target");
        }
    }
    static void DrainBatches(Control page, object[] parents)
    {
        int turns = 0;
        while (parents.Any(r => Field(r, "Card") == null))
        {
            if (++turns > 30) throw new TimeoutException("batch materialization did not complete");
            Call(page, "MaterializeNextBatch");
        }
    }
    static void Stage(object pending, object row, bool enabled)
    {
        object def = Field(row, "Executable"); string variant = (string)Property(def, "EnabledVariantId");
        object intent = Type("ExecutableFeatureUiPresentation").GetMethod("BuildIntent", All).Invoke(null, new object[] { def, enabled, variant });
        Call(pending, "StageExecutable", intent);
    }
    static Control Prepare(ZeusApplicationService app)
    {
        Func<Control> factory = null; Worker(delegate { factory = (Func<Control>)Type("GameplayAdjustmentPage").GetMethod("Prepare", All).Invoke(null, new object[] { app }); });
        return factory();
    }
    static void CreateFixture(string source, string target)
    {
        Directory.CreateDirectory(target);
        foreach (Dictionary<string, object> row in (object[])new JavaScriptSerializer().DeserializeObject(File.ReadAllText(Path.Combine(source, "source-manifest.json"))))
        {
            string path = (string)row["path"];
            if (!path.StartsWith("Model/", StringComparison.Ordinal) || path.Contains("..")) throw new InvalidDataException(path);
            byte[] bytes = File.ReadAllBytes(Path.Combine(source, path));
            if (bytes.Length != Convert.ToInt32(row["bytes"]) || Hash(bytes) != (string)row["sha256"]) throw new InvalidDataException(path);
            string output = Path.Combine(target, path); Directory.CreateDirectory(Path.GetDirectoryName(output)); File.WriteAllBytes(output, bytes);
        }
        File.WriteAllBytes(Path.Combine(target, "Zeus.exe"), UnifiedPayload.Shared.ReadCanonical(UnifiedPayload.Shared.GetCanonical(false, null, false)));
    }
    sealed class NoGame : IGameProcessInspector { public bool IsRunning(string p) { return false; } }
    sealed class NoWrites : IModelFileOperations
    {
        readonly PhysicalModelFileOperations inner = new PhysicalModelFileOperations(); internal int Writes, UiReads;
        public bool FileExists(string p) { return inner.FileExists(p); }
        public byte[] ReadAllBytes(string p) { if (Thread.CurrentThread.ManagedThreadId == uiThread) UiReads++; return inner.ReadAllBytes(p); }
        void Reject() { Writes++; throw new InvalidOperationException("Product write prohibited"); }
        public void WriteAllBytes(string p, byte[] b) { Reject(); } public void WriteAllText(string p, string s) { Reject(); }
        public void CreateDirectory(string p) { Reject(); } public void DeleteFile(string p) { Reject(); }
        public bool ReplaceContentsIfUnchanged(string p, string e, string o, byte[] b) { Reject(); return false; }
    }
    static void Check(bool value, string name) { Checks.Add(new { name = name, passed = value }); RecordResources(name); if (!value) throw new InvalidDataException(name); }
    static Type Type(string name) { return Product.GetType("ZeusTweaker." + name, true); }
    static object Field(object o, string name) { return o.GetType().GetField(name, All).GetValue(o); }
    static object Property(object o, string name) { var p = o.GetType().GetProperty(name, All); return p == null ? Field(o, name) : p.GetValue(o, null); }
    static void SetProperty(object o, string name, object value) { o.GetType().GetProperty(name, All).SetValue(o, value, null); }
    static object Call(object o, string name, params object[] args) { return o.GetType().GetMethod(name, All).Invoke(o, args); }
    static string Key(object row) { return (string)Property(Field(row, "Entry"), "StableKey"); }
    static string Parent(object row) { return (string)Property(Field(row, "Entry"), "ParentKey"); }
    static IEnumerable<Control> Descendants(Control c) { yield return c; foreach (Control x in c.Controls) foreach (Control y in Descendants(x)) yield return y; }
    static void Pump(Control c) { EnsureDisplayedHandles(c); Application.DoEvents(); }
    static void EnsureDisplayedHandles(Control c)
    {
        IntPtr handle = c.Handle;
        foreach (Control x in c.Controls)
            if ((bool)typeof(Control).GetMethod("GetState", All).Invoke(x, new object[] { 2 })) EnsureDisplayedHandles(x);
    }
    static void RecordResources(string label)
    {
        using (Process process = Process.GetCurrentProcess())
        {
            Control[] controls = currentRoot == null || currentRoot.IsDisposed ? new Control[0] : Descendants(currentRoot).ToArray();
            Resources.Add(new { phase = phase, label = label, user_objects = GetGuiResources(process.Handle, 1),
                gdi_objects = GetGuiResources(process.Handle, 0), controls = controls.Length, handles = controls.Count(c => c.IsHandleCreated) });
        }
    }
    static void Worker(Action a) { Exception error = null; var t = new Thread(delegate() { try { a(); } catch (Exception e) { error = e; } }); t.Start(); if (!t.Join(60000)) throw new TimeoutException(); if (error != null) throw error; }
    static string Hash(byte[] bytes) { using (var sha = SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant(); }
}
