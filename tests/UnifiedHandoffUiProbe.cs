using System;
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

// Standalone hidden controls; only sparse EXE fixtures and source-authored target
// metadata are written. The product is invoked through Inspect/Preview, never Apply.
// argv: actual-candidate.exe gog.exe.bin new-fixture-root report.json [restore-only]
internal static class UnifiedHandoffUiProbe
{
    private static readonly BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
    private static readonly List<object> Checks = new List<object>();
    private static readonly List<object> Observations = new List<object>();
    private static Assembly product;
    private static byte[] gog;
    private static int failed;

    private sealed class View : IDisposable
    {
        internal Form Main;
        internal Control Page;
        internal object Inspection;
        internal string Root;
        public void Dispose() { Main.Dispose(); }
    }

    [STAThread]
    private static int Main(string[] args)
    {
        string candidateHash = null, inputHash = null, error = null;
        bool restoreOnly = args.Length == 5 && args[4] == "restore-only";
        try
        {
            if (args.Length != 4 && !restoreOnly) throw new ArgumentException("candidate.exe gog.exe.bin new-fixture-root report.json [restore-only]");
            if (Thread.CurrentThread.GetApartmentState() != ApartmentState.STA) throw new InvalidOperationException("STA required");
            byte[] candidate = File.ReadAllBytes(args[0]); candidateHash = Hash(candidate);
            product = Assembly.Load(candidate);
            gog = File.ReadAllBytes(args[1]); inputHash = Hash(gog);
            if (Directory.Exists(args[2]) || File.Exists(args[2])) throw new IOException("Fixture root must be new");
            Directory.CreateDirectory(args[2]);

            if (restoreOnly) RunRestoreOnly(args[2]);
            else
            {
            using (View fresh = CreateView(Path.Combine(args[2], "fresh"), gog, null))
            {
                Check(!File.Exists(Path.Combine(fresh.Root, ".zeus-mod-installer/state.json")), "fresh fixture has no saved target", "no configured flags are inferred from a missing new API");
                bool actualFreeze = (bool)Get(Get(fresh.Inspection, "State"), "AnimationFreeze");
                bool actualAdventure = (bool)Get(Get(fresh.Inspection, "State"), "CustomAdventure");
                bool targetFreeze = ((CheckBox)Find(fresh.Page, "UnifiedAnimationFreeze")).Checked;
                bool targetAdventure = ((CheckBox)Find(fresh.Page, "UnifiedCustomAdventure")).Checked;
                Observations.Add(new { fixture = "fresh", actual_animation_freeze = actualFreeze, target_animation_freeze = targetFreeze,
                    actual_custom_adventure = actualAdventure, target_custom_adventure = targetAdventure, saved_target_exists = false });
                Check(!actualFreeze && targetFreeze, "first animation-freeze choice defaults enabled", "actual bytes remain disabled; checkbox is the pending target");
                Check(!actualAdventure && targetAdventure, "first custom-adventure choice defaults enabled", "independent pending default from legacy UI");
                if (failed != 0) throw new InvalidDataException("Baseline default choices differ from the inherited UI requirements");
                foreach (string name in new[] { "UnifiedChinese", "UnifiedAnimation", "UnifiedDDraw", "UnifiedUncapped", "UnifiedEntityCapacity" })
                    Require(!((CheckBox)Find(fresh.Page, name)).Checked, "unrelated initial choice remains off: " + name);
                foreach (string name in new[] { "UnifiedChinese", "UnifiedAnimation", "UnifiedAnimationFreeze", "UnifiedDDraw", "UnifiedUncapped", "UnifiedEntityCapacity", "UnifiedCustomAdventure" })
                    Require(Find(fresh.Page, name).Enabled && Find(fresh.Page, name).TabStop, "switch accessible: " + name);
                Require(AllControls(fresh.Page).Count(c => c.Text == "扩展与修复") == 1, "inherited repair group name");
                Require(AllControls(fresh.Page).Count(c => c.Text == "开启后存档不能被原版读取") == 1, "one colocated exact entity warning");
                Require(!AllControls(fresh.Page).Any(c => c.Text == "同一预览统一计算汉化、显示与已识别修改。" || c.Text == "所有写入均需预览和明确应用。"), "no repeated static preview footer");
                Require(!Find(fresh.Page, "ApplyUnifiedChanges").Enabled, "inspection cannot apply without preview");
                Require(Find(fresh.Page, "PreviewRestoreInitial") != null && Find(fresh.Page, "RecoverUnifiedTransaction") != null, "two historical and transaction recovery entries retained");

                ((CheckBox)Find(fresh.Page, "UnifiedAnimationFreeze")).Checked = false;
                ((CheckBox)Find(fresh.Page, "UnifiedCustomAdventure")).Checked = false;
                Require((bool)GetHidden(fresh.Page, "HasUnappliedChanges"), "explicit default-off choices remain dirty even when actual is off");
                Activate(fresh);
                Require(!((CheckBox)Find(fresh.Page, "UnifiedAnimationFreeze")).Checked && !((CheckBox)Find(fresh.Page, "UnifiedCustomAdventure")).Checked, "cross-page reread retains explicit off choices");
                Invoke(fresh.Page, "BeginPreview", false); Pump(fresh.Main);
                Require(GetHidden(fresh.Page, "PendingPlan") != null, "real preview plan reaches the page");
                Activate(fresh);
                Require(GetHidden(fresh.Page, "PendingPlan") == null && !Find(fresh.Page, "ApplyUnifiedChanges").Enabled, "reread invalidates old preview");
                Require(!((CheckBox)Find(fresh.Page, "UnifiedAnimationFreeze")).Checked, "reread preserves explicit freeze off");
                Invoke(fresh.Page, "BeginPreview", false); Pump(fresh.Main);
                ((CheckBox)Find(fresh.Page, "UnifiedChinese")).Checked = true;
                Require(GetHidden(fresh.Page, "PendingPlan") == null && !Find(fresh.Page, "ApplyUnifiedChanges").Enabled, "target change invalidates old preview");
                Require(!((CheckBox)Find(fresh.Page, "UnifiedAnimationFreeze")).Checked, "language choice does not enable the independent freeze switch");
                Require(Hash(File.ReadAllBytes(Path.Combine(fresh.Root, "Zeus.exe"))) == inputHash && !File.Exists(Path.Combine(fresh.Root, ".zeus-mod-installer/state.json")), "read and preview leave fixture bytes and state untouched");
                Require(!fresh.Main.Visible, "fresh probe never displays window");
            }

            using (View configured = CreateView(Path.Combine(args[2], "configured-off"), gog,
                new Dictionary<string, object> { { "custom_adventure", false }, { "animation_freeze", false } }))
            {
                Require((bool)Get(configured.Inspection, "CustomAdventureConfigured") && (bool)Get(configured.Inspection, "AnimationFreezeConfigured"), "real saved metadata marks existing choices");
                Require(!((CheckBox)Find(configured.Page, "UnifiedAnimationFreeze")).Checked && !((CheckBox)Find(configured.Page, "UnifiedCustomAdventure")).Checked, "saved disabled choices remain disabled");
                Require(!(bool)GetHidden(configured.Page, "HasUnappliedChanges"), "configured unchanged choices do not create a draft");
            }

            using (View partial = CreateView(Path.Combine(args[2], "independent-default"), gog,
                new Dictionary<string, object> { { "animation_freeze", false } }))
            {
                Require(!((CheckBox)Find(partial.Page, "UnifiedAnimationFreeze")).Checked && ((CheckBox)Find(partial.Page, "UnifiedCustomAdventure")).Checked, "default flags are independent");
            }

            Type targetType = product.GetType("ZeusTweaker.UnifiedTargetState", true);
            object target = Activator.CreateInstance(targetType);
            targetType.GetProperty("AnimationFreeze").SetValue(target, true, null);
            targetType.GetProperty("CustomAdventure").SetValue(target, true, null);
            byte[] enabled = (byte[])product.GetType("ZeusTweaker.UnifiedExecutableCore", true).GetMethod("Render").Invoke(null, new object[] { gog, target });
            using (View existing = CreateView(Path.Combine(args[2], "actual-enabled"), enabled,
                new Dictionary<string, object> { { "custom_adventure", false }, { "animation_freeze", false } }))
            {
                Require((bool)Get(Get(existing.Inspection, "State"), "AnimationFreeze") && (bool)Get(Get(existing.Inspection, "State"), "CustomAdventure"), "current executable is the source of actual state");
                Require(((CheckBox)Find(existing.Page, "UnifiedAnimationFreeze")).Checked && ((CheckBox)Find(existing.Page, "UnifiedCustomAdventure")).Checked, "actual enabled choices are retained despite older saved values");
            }

            string unknownRoot = Path.Combine(args[2], "unknown-ddraw");
            Directory.CreateDirectory(unknownRoot);
            File.WriteAllBytes(Path.Combine(unknownRoot, "ddraw.dll"), Encoding.ASCII.GetBytes("unknown external component fixture"));
            using (View unknown = CreateView(unknownRoot, gog, null))
            {
                var choice = (CheckBox)Find(unknown.Page, "UnifiedDDraw");
                Require(!(bool)Get(unknown.Inspection, "DDrawKnown") && choice.ThreeState && choice.CheckState == CheckState.Indeterminate, "unknown ddraw has no implicit enable or disable choice");
                Require(Find(unknown.Page, "UnifiedInspection").Text.Contains("cnc-ddraw未识别"), "unknown ddraw actual state is described accurately");
                Require(!Find(unknown.Page, "PreviewUnifiedChanges").Enabled, "unknown ddraw blocks normal preview until explicit choice");
                Invoke(unknown.Page, "BeginPreview", false);
                Require(GetHidden(unknown.Page, "PendingPlan") == null, "direct preview path also refuses unresolved ddraw");
                choice.CheckState = CheckState.Unchecked;
                Require(Find(unknown.Page, "PreviewUnifiedChanges").Enabled, "explicit ddraw disable enables preview");
                Invoke(unknown.Page, "BeginPreview", false); Pump(unknown.Main);
                Require(GetHidden(unknown.Page, "PendingPlan") != null, "explicit unknown component removal reaches conflict preview");
                choice.CheckState = CheckState.Checked;
                Require(Find(unknown.Page, "PreviewUnifiedChanges").Enabled && GetHidden(unknown.Page, "PendingPlan") == null, "explicit ddraw enable invalidates previous plan");
                choice.CheckState = CheckState.Indeterminate;
                Require(!Find(unknown.Page, "PreviewUnifiedChanges").Enabled && GetHidden(unknown.Page, "PendingPlan") == null, "CheckStateChanged also handles checked to unresolved transition");
                Require(File.Exists(Path.Combine(unknownRoot, "ddraw.dll")), "unresolved external component is never deleted by inspection");
            }

            byte[] legacy = (byte[])product.GetType("ZeusTweaker.ExecutableCompatibilityLayers", true).GetMethod("AttachFps", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, new object[] { gog });
            using (View fps = CreateView(Path.Combine(args[2], "legacy-fps"), legacy, null))
            {
                Require((bool)Get(fps.Inspection, "LegacyFps60") && !(bool)Get(Get(fps.Inspection, "State"), "Uncapped"), "real legacy 60FPS state is distinguished from uncapped");
                Require(((CheckBox)Find(fps.Page, "UnifiedUncapped")).Checked, "legacy 60FPS defaults to uncapped migration");
                Require(Find(fps.Page, "UnifiedInspection").Text.Contains("旧60FPS（待迁移）"), "inspection describes actual legacy frame state");
                ((CheckBox)Find(fps.Page, "UnifiedUncapped")).Checked = false;
                Activate(fps);
                Require(!((CheckBox)Find(fps.Page, "UnifiedUncapped")).Checked, "cross-page reread retains explicit legacy frame disable");
                Require(Hash(File.ReadAllBytes(Path.Combine(fps.Root, "Zeus.exe"))) == Hash(legacy), "legacy preview fixture is never applied");
            }
            }
        }
        catch (Exception failure)
        {
            error = Unwrap(failure).ToString();
            if (failed == 0) { failed++; Checks.Add(new { name = "probe completed", passed = false, detail = error }); }
        }
        if (args.Length == 4 || args.Length == 5)
        {
            var report = new { schema = 1, role = restoreOnly ? "ui-handoff-restore" : "ui-handoff", mode = restoreOnly ? "restore-only" : "full",
                passed = failed == 0, candidate_sha256 = candidateHash,
                original_fixture_sha256 = inputHash, checks_count = Checks.Count, failed = failed, checks = Checks,
                observations = Observations, error = error, product_apply_invoked = false, visible_windows_shown = false,
                scope = "Actual hidden C# controls and Inspect/Preview; sparse offline fixtures; no game deployment or visible UI acceptance" };
            File.WriteAllText(args[3], new JavaScriptSerializer().Serialize(report), new UTF8Encoding(false));
        }
        Console.WriteLine((failed == 0 ? "PASS" : "FAIL") + " handoff UI: " + Checks.Count + " checks, " + failed + " failed");
        if (error != null) Console.Error.WriteLine(error);
        return failed == 0 ? 0 : 1;
    }

    private static void RunRestoreOnly(string runRoot)
    {
        string root = Path.Combine(runRoot, "restore-unknown-ddraw");
        string stateRoot = Path.Combine(root, ".zeus-mod-installer");
        string snapshots = Path.Combine(stateRoot, "initial/files");
        Directory.CreateDirectory(snapshots);
        File.WriteAllBytes(Path.Combine(snapshots, "Zeus.exe"), gog);
        var initial = new Dictionary<string, object>
        {
            { "version", 1 },
            { "files", new Dictionary<string, object>
                {
                    { "Zeus.exe", new Dictionary<string, object>
                        { { "exists", true }, { "sha256", Hash(gog) }, { "bytes", gog.Length }, { "read_only", false } } }
                }
            }
        };
        File.WriteAllText(Path.Combine(stateRoot, "initial-backup.json"), new JavaScriptSerializer().Serialize(initial), new UTF8Encoding(false));
        File.WriteAllBytes(Path.Combine(root, "ddraw.dll"), Encoding.ASCII.GetBytes("unknown external component restore fixture"));
        Type targetType = product.GetType("ZeusTweaker.UnifiedTargetState", true);
        object target = Activator.CreateInstance(targetType);
        targetType.GetProperty("AnimationFreeze").SetValue(target, true, null);
        targetType.GetProperty("CustomAdventure").SetValue(target, true, null);
        byte[] enabled = (byte[])product.GetType("ZeusTweaker.UnifiedExecutableCore", true).GetMethod("Render").Invoke(null, new object[] { gog, target });
        using (View view = CreateView(root, enabled, new Dictionary<string, object> { { "animation_freeze", true }, { "custom_adventure", true } }))
        {
            var before = Directory.GetFiles(root, "*", SearchOption.AllDirectories).ToDictionary(path => path, path => Hash(File.ReadAllBytes(path)), StringComparer.OrdinalIgnoreCase);
            var choice = (CheckBox)Find(view.Page, "UnifiedDDraw");
            Require(!(bool)Get(view.Inspection, "DDrawKnown") && choice.CheckState == CheckState.Indeterminate, "restore fixture retains unresolved ddraw choice");
            Require((bool)Get(view.Inspection, "HasInitialBackup") && Find(view.Page, "PreviewRestoreInitial").Enabled, "initial restore remains accessible with unresolved ddraw");
            Require(!Find(view.Page, "PreviewUnifiedChanges").Enabled, "unresolved ddraw still blocks normal preview");
            Invoke(view.Page, "BeginPreview", true); Pump(view.Main);
            object plan = GetHidden(view.Page, "PendingPlan");
            Require(plan != null && (bool)view.Page.GetType().GetField("restoreMode", Hidden).GetValue(view.Page), "historical restore preview bypasses unresolved normal target");
            string[] conflicts = ((IEnumerable<string>)Get(plan, "Conflicts")).ToArray();
            Require(!(bool)Get(plan, "CanApply") && conflicts.SequenceEqual(new[] { "Zeus.exe" }), "unknown live executable requires explicit restore approval");
            object approvals = view.Page.GetType().GetField("approvedPaths", Hidden).GetValue(view.Page);
            approvals.GetType().GetMethod("Add").Invoke(approvals, new object[] { "Zeus.exe" });
            Invoke(view.Page, "PreviewWithApprovals", true); Pump(view.Main);
            object approved = GetHidden(view.Page, "PendingPlan");
            Require(approved != null && (bool)Get(approved, "CanApply") && !((IEnumerable<string>)Get(approved, "Conflicts")).Any(), "approved restore repreview becomes applicable");
            Require(Find(view.Page, "ApplyUnifiedChanges").Enabled && Find(view.Page, "ApplyUnifiedChanges").Text == "执行安装前恢复", "apply button accurately represents approved historical restore");
            Require(choice.CheckState == CheckState.Indeterminate && !Find(view.Page, "PreviewUnifiedChanges").Enabled, "restore approval never invents a ddraw enable or disable choice");
            Require(before.Count == Directory.GetFiles(root, "*", SearchOption.AllDirectories).Length && before.All(row => File.Exists(row.Key) && Hash(File.ReadAllBytes(row.Key)) == row.Value), "restore preview and approval leave all sparse fixture bytes unchanged");
            Require(!view.Main.Visible, "restore-only probe never displays window");
            Observations.Add(new { fixture = "restore-unknown-ddraw", normal_target_unresolved = true,
                initial_backup_present = true, conflicts_before_approval = conflicts, conflicts_after_approval = 0,
                snapshot_sha256 = Hash(gog), current_sha256 = Hash(enabled), product_apply_invoked = false });
        }
    }

    private static View CreateView(string root, byte[] executable, Dictionary<string, object> savedTarget)
    {
        Directory.CreateDirectory(root); File.WriteAllBytes(Path.Combine(root, "Zeus.exe"), executable);
        if (savedTarget != null)
        {
            string stateRoot = Path.Combine(root, ".zeus-mod-installer"); Directory.CreateDirectory(stateRoot);
            var state = new Dictionary<string, object> { { "version", 1 }, { "managed_files", new Dictionary<string, object>() }, { "target", savedTarget } };
            File.WriteAllText(Path.Combine(stateRoot, "state.json"), new JavaScriptSerializer().Serialize(state), new UTF8Encoding(false));
        }
        Type mainType = product.GetType("ZeusTweaker.MainForm", true);
        Form main = (Form)Activator.CreateInstance(mainType, new object[] { null });
        try
        {
            object inspected = product.GetType("ZeusTweaker.GameDirectoryService", true).GetMethod("Inspect").Invoke(null, new object[] { root });
            Invoke(main, "DisplayTarget", inspected);
            Control page = (Control)Invoke(main, "GetOrCreatePageContent", "Localization");
            var view = new View { Main = main, Page = page, Root = root };
            Activate(view);
            Require(view.Inspection != null && (bool)Get(view.Inspection, "Supported"), "real supported inspection: " + Path.GetFileName(root));
            return view;
        }
        catch { main.Dispose(); throw; }
    }

    private static void Activate(View view)
    {
        Invoke(view.Page, "RefreshForPageActivation"); Pump(view.Main);
        view.Inspection = view.Page.GetType().GetField("inspection", Hidden).GetValue(view.Page);
    }
    private static void Pump(Form main)
    {
        MethodInfo busy = product.GetType("ZeusTweaker.UiOperationRunner", true).GetMethod("IsBusy", BindingFlags.Static | BindingFlags.NonPublic);
        var timer = Stopwatch.StartNew();
        while ((bool)busy.Invoke(null, new object[] { main }))
        {
            Application.DoEvents(); Thread.Sleep(10);
            if (timer.Elapsed > TimeSpan.FromMinutes(2)) throw new TimeoutException("Hidden UI operation timed out");
        }
        Application.DoEvents();
    }
    private static object Invoke(object value, string name, params object[] args)
    { return value.GetType().GetMethod(name, Hidden).Invoke(value, args); }
    private static object Get(object value, string name) { return value.GetType().GetProperty(name).GetValue(value, null); }
    private static object GetHidden(object value, string name) { return value.GetType().GetProperty(name, Hidden).GetValue(value, null); }
    private static IEnumerable<Control> AllControls(Control root)
    {
        yield return root;
        foreach (Control child in root.Controls) foreach (Control nested in AllControls(child)) yield return nested;
    }
    private static Control Find(Control root, string name) { return AllControls(root).First(c => c.Name == name); }
    private static Exception Unwrap(Exception error)
    { while (error is TargetInvocationException && error.InnerException != null) error = error.InnerException; return error; }
    private static void Require(bool passed, string name)
    { Check(passed, name, String.Empty); if (!passed) throw new InvalidDataException(name); }
    private static void Check(bool passed, string name, string detail)
    { Checks.Add(new { name = name, passed = passed, detail = detail }); if (!passed) failed++; }
    private static string Hash(byte[] raw)
    { using (var sha = SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(raw)).Replace("-", "").ToLowerInvariant(); }
}
