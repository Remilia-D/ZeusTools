using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;
using ZeusTweaker;

// argv: fixed-model-reference new-run-root report.json candidate-sha256
// Offline fixtures contain only managed files; no UI or game process is opened.
internal static class UnifiedRecoveryProbe
{
    private static readonly List<object> checks = new List<object>();
    private static readonly BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
    private static readonly FieldInfo fault = typeof(UnifiedInstallationTransaction).GetField("FaultForTesting", All);
    private static int failed;
    private static string candidateHash;
    private static string modifiedFamily, restoredFamily, restoredExecutableHash;
    private static Dictionary<string, string> modelHashes;

    private static int Main(string[] args)
    {
        string error = null;
        try
        {
            if (args.Length != 4) throw new ArgumentException("model-reference new-root report candidate-sha");
            candidateHash = Hash(File.ReadAllBytes(typeof(ZeusApplicationService).Assembly.Location));
            Require(candidateHash == args[3], "actual candidate identity");
            if (Directory.Exists(args[1])) throw new IOException("Fixture root must be new");
            string root = CreateFixture(args[0], args[1]);
            CheckCapacityInstall(CreateFixture(args[0], args[1]+"-install"));
            CheckCore(root);
        }
        catch (Exception failure)
        {
            while (failure is TargetInvocationException && failure.InnerException != null) failure = failure.InnerException;
            error = failure.ToString();
            if (failed == 0) { failed++; checks.Add(new { name = "probe completion", passed = false, detail = error }); }
        }
        finally { if (fault != null) fault.SetValue(null, null); }
        if (args.Length == 4) File.WriteAllText(args[2], new JavaScriptSerializer().Serialize(new {
            passed = failed == 0, role = "unified-recovery", candidate_sha256 = candidateHash,
            modified_family = modifiedFamily, restored_family = restoredFamily, restored_executable_sha256 = restoredExecutableHash,
            checks_count = checks.Count, failed = failed, checks = checks, error = error,
            scope = "Real managed GOG files; keep-current localization/fixes; one-transaction original EXE/resource/Model restore; no-op, preview conflicts, stale input, rollback, recovery gate, no UI/game."
        }), new UTF8Encoding(false));
        Console.WriteLine((failed == 0 ? "PASS" : "FAIL") + " recovery: " + checks.Count + " checks");
        if (error != null) Console.Error.WriteLine(error);
        return failed == 0 ? 0 : 1;
    }

    private static string CreateFixture(string source, string root)
    {
        Directory.CreateDirectory(root);
        modelHashes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        object[] rows = (object[])new JavaScriptSerializer().DeserializeObject(File.ReadAllText(Path.Combine(source, "source-manifest.json")));
        foreach (Dictionary<string, object> row in rows)
        {
            string relative = (string)row["path"];
            if (!relative.StartsWith("Model/", StringComparison.Ordinal) || relative.Contains("..")) throw new InvalidDataException("Unexpected input path");
            byte[] bytes = File.ReadAllBytes(Path.Combine(source, relative));
            if (bytes.Length != Convert.ToInt32(row["bytes"]) || Hash(bytes) != (string)row["sha256"]) throw new InvalidDataException("Fixture identity differs");
            Put(root, relative, bytes); modelHashes.Add(relative, Hash(bytes));
        }
        foreach (var file in UnifiedPayload.Shared.Resources(false, null)) Put(root, file.Key, file.Value);
        Put(root, "Zeus.exe", UnifiedPayload.Shared.ReadCanonical(UnifiedPayload.Shared.GetCanonical(false, null, false)));
        Put(root, ".zeus-tools.transaction.lock", new byte[0]);
        Put(root, "savegame-preservation-marker.sav", Encoding.UTF8.GetBytes("untouched save marker"));
        return root;
    }

    private static void CheckCapacityInstall(string root) {
        var service=new UnifiedInstallerService(root);string original=Hash(File.ReadAllBytes(Path.Combine(root,"Zeus.exe")));
        var target=new UnifiedTargetState { EntityCapacity=true,CapacityRevision=1 };
        var plan=service.Preview(target);Require(plan.CanApply&&service.Apply(plan).Succeeded&&service.Inspect().State.EffectiveCapacityRevision==1,"installer legacy baseline transaction");
        target=service.Inspect().State;target.Uncapped=true;plan=service.Preview(target);Require(plan.CanApply&&service.Apply(plan).Succeeded&&service.Inspect().State.EffectiveCapacityRevision==1,"installer unrelated change keeps legacy version");
        target=service.Inspect().State;target.CapacityRevision=2;plan=service.Preview(target);Require(plan.CanApply&&service.Apply(plan).Succeeded&&service.Inspect().State.EffectiveCapacityRevision==2,"installer explicit revision2 upgrade transaction");
        var same=service.Preview(service.Inspect().State);Require(same.CanApply&&!same.Changes.Any(row=>row.StartsWith("替换 ")||row.StartsWith("新增 ")||row.StartsWith("删除 ")),"installer upgraded target is no-op");
        plan=service.PreviewRestoreInitial();Require(plan.CanApply&&service.Apply(plan).Succeeded&&Hash(File.ReadAllBytes(Path.Combine(root,"Zeus.exe")))==original,"installer initial restore exact original");
        Require(File.ReadAllText(Path.Combine(root,"savegame-preservation-marker.sav"))=="untouched save marker","capacity transaction never writes save files");
    }

    private static void CheckCore(string root)
    {
        var app = Application(root);
        var recovery = new UnifiedRecoveryService(app);
        string clean = GameHash(root);
        UnifiedRecoveryPreparation none = recovery.PrepareOriginal();
        Require(!none.CanApply && !none.HasChanges && none.Issues.Count == 0 && GameHash(root) == clean,
            "original baseline is a read-only no-op without metadata-only work");
        UnifiedRecoveryPreparation keepNone = recovery.PrepareKeepLocalizationAndFixes();
        Require(!keepNone.CanApply && !keepNone.HasChanges && keepNone.Issues.Count == 0,
            "keep-localization on baseline is a no-op");

        InstallModifiedFixture(root);
        string modified = GameHash(root);
        var fixedState = new UnifiedInstallerService(root).Inspect();
        Require(fixedState.Supported && fixedState.State.Chinese && fixedState.State.EntityCapacity && fixedState.State.AnimationFreeze,
            "modified fixture has actual Chinese/high-resolution/entity/animation layers");
        app = Application(root); recovery = new UnifiedRecoveryService(app);
        modifiedFamily = app.InspectVersionIdentity().Family.ToString();
        Require(modifiedFamily == GameVersionFamily.ChineseCompact.ToString(),
            "supported localized fixture is ChineseCompact, distinct from read-only OfficialChinese");
        UnifiedRecoveryPreparation keep = recovery.PrepareKeepLocalizationAndFixes();
        Require(keep.CanApply && keep.HasChanges && keep.ChangedFiles.Contains("Zeus.exe") && keep.ChangedFiles.Any(p => p.StartsWith("Model/")),
            "keep-current preparation covers executable and Model originals");
        Require(GameHash(root) == modified, "keep-current preparation is read-only");
        Dictionary<string, string> resourcesBefore = ResourceHashes(root);
        UnifiedOperationResult kept = recovery.Apply(keep);
        Require(kept.Succeeded && ModelsOriginal(root), "keep-current commits Model original values");
        var keptState = new UnifiedInstallerService(root).Inspect();
        Require(keptState.Supported && SameOptions(fixedState.State, keptState.State), "keep-current preserves every localization/fix target");
        Require(ResourceHashes(root).All(p => resourcesBefore[p.Key] == p.Value), "keep-current does not rewrite resources/components");
        var keptExe = ExecutablePatchService.InspectBytes(File.ReadAllBytes(Path.Combine(root, "Zeus.exe")), ExecutablePatchCatalog.ForChineseCompact());
        Require(keptExe.SupportedVersion && keptExe.StateFor("map-desirability-maximum") == ExecutablePatchState.Original,
            "keep-current removes gameplay patch");
        Require(!recovery.Apply(keep).Succeeded, "a consumed recovery plan cannot execute twice");

        AddGameplayAndModel(root);
        app = Application(root); recovery = new UnifiedRecoveryService(app);
        UnifiedRecoveryPreparation stale = recovery.PrepareOriginal();
        Require(stale.CanApply && stale.HasChanges && stale.Conflicts.Count == 0, "full restore composes localization/gameplay/Model into one plan");
        string modelPath = app.LoadModelCapabilities().Capabilities.First().ModelRelativePath;
        byte[] oldModel = File.ReadAllBytes(Path.Combine(root, modelPath));
        byte[] outside = (byte[])oldModel.Clone(); outside[0] ^= 1; Put(root, modelPath, outside);
        string external = GameHash(root);
        Require(!recovery.Apply(stale).Succeeded && GameHash(root) == external, "stale Model input blocks all files before any write");
        Put(root, modelPath, oldModel);

        byte[] text = File.ReadAllBytes(Path.Combine(root, "Zeus_Text.eng")); byte[] custom = (byte[])text.Clone(); custom[custom.Length - 1] ^= 1;
        Put(root, "Zeus_Text.eng", custom);
        string beforeConflict = GameHash(root);
        UnifiedRecoveryPreparation conflict = recovery.PrepareOriginal();
        Require(!conflict.CanApply && conflict.Conflicts.Contains("Zeus_Text.eng") && conflict.Issues.Count == 0,
            "unknown external resource requires explicit existing conflict approval");
        Require(!recovery.Apply(conflict).Succeeded && GameHash(root) == beforeConflict, "unapproved plan cannot write");
        UnifiedRecoveryPreparation approved = recovery.PrepareOriginal(new[] { "Zeus_Text.eng" });
        Require(approved.CanApply && approved.Conflicts.Count == 0, "fresh explicit approval permits only listed external resource");

        string beforeFailure = GameHash(root); int transactions = 0, written = 0; bool injected = false;
        fault.SetValue(null, (Action<string, string>)delegate(string stage, string path) {
            if (stage == "journal_prepared") transactions++;
            if (stage == "after_write") { written++; if (!injected) { injected = true; throw new IOException("fixed recovery write failure"); } }
        });
        UnifiedOperationResult failedResult;
        try { failedResult = recovery.Apply(approved); }
        finally { fault.SetValue(null, null); }
        Require(injected && written > 0 && transactions == 1 && !failedResult.Succeeded, "failure enters exactly one unified transaction");
        Require(GameHash(root) == beforeFailure && !UnifiedInstallationTransaction.NeedsRecovery(root), "failed recovery rolls all game bytes back together");

        UnifiedRecoveryPreparation final = recovery.PrepareOriginal(new[] { "Zeus_Text.eng" });
        Require(final.CanApply, "rollback leaves a freshly preparable full restore");
        transactions = 0;
        fault.SetValue(null, (Action<string, string>)delegate(string stage, string path) { if (stage == "journal_prepared") transactions++; });
        UnifiedOperationResult applied;
        try { applied = recovery.Apply(final); }
        finally { fault.SetValue(null, null); }
        Require(applied.Succeeded && transactions == 1, "successful full restore uses exactly one unified transaction");
        restoredExecutableHash = Hash(File.ReadAllBytes(Path.Combine(root, "Zeus.exe")));
        restoredFamily = Application(root).InspectVersionIdentity().Family.ToString();
        Require(restoredExecutableHash == ExecutablePatchCatalog.EngGogBaselineSha256 && restoredFamily == GameVersionFamily.EngGog.ToString(),
            "full restore produces exact registered GOG EXE bytes");
        Require(UnifiedPayload.Shared.ResourceReferences(false, null).All(p => Hash(File.ReadAllBytes(Path.Combine(root, p.Key))) == p.Value),
            "all managed language/display resources match original payload");
        Require(ModelsOriginal(root), "full restore restores all managed Model file hashes");
        Require(UnifiedPayload.Shared.DDrawReferences().Keys.All(p => !File.Exists(Path.Combine(root, p))), "full restore removes bundled window components");
        Require(File.ReadAllText(Path.Combine(root, "savegame-preservation-marker.sav")) == "untouched save marker", "save and unrelated file marker remains unchanged");
        Require(!File.Exists(Path.Combine(root, ".zeus-mod-installer/initial-backup.json")), "recovery does not fabricate legacy first-install history");
        Require(!File.Exists(Path.Combine(root, ".zeus-mod-installer/before-use/manifest.json")),
            "recovery does not fabricate a new first-use snapshot from already modified files");
        var again = new UnifiedRecoveryService(Application(root)).PrepareOriginal();
        Require(!again.HasChanges && !again.CanApply && again.Issues.Count == 0, "repeated full restore is a no-op");

        Put(root, modelPath, outside);
        var unknown = new UnifiedRecoveryService(Application(root)).PrepareOriginal();
        Require(!unknown.CanApply && unknown.Issues.Count != 0, "unrecognized Model bytes cannot be normalized as a repair");
        Put(root, modelPath, oldModel);
        string marker = ".zeus-mod-installer/transactions/0123456789abcdef0123456789abcdef/journal.json";
        Put(root, marker, Encoding.UTF8.GetBytes("{}"));
        var blockedService = new UnifiedRecoveryService(Application(root));
        Require(!blockedService.PrepareOriginal().CanApply && !blockedService.PrepareKeepLocalizationAndFixes().CanApply,
            "unfinished or unreadable transaction blocks both ordinary recovery choices");
    }

    private static void InstallModifiedFixture(string root)
    {
        AddGameplayAndModel(root);
        byte[] exe = File.ReadAllBytes(Path.Combine(root, "Zeus.exe"));
        var target = new UnifiedTargetState { Chinese = true, Resolution = "1920x1080", Animation = true,
            AnimationFreeze = true, DDraw = true, EntityCapacity = true, CapacityRevision = 2, CustomAdventure = true, Uncapped = true };
        Type core = typeof(ZeusApplicationService).Assembly.GetType("ZeusTweaker.UnifiedExecutableCore", true);
        Put(root, "Zeus.exe", (byte[])core.GetMethod("Render", All).Invoke(null, new object[] { exe, target }));
        foreach (var item in UnifiedPayload.Shared.Resources(true, target.Resolution)) Put(root, item.Key, item.Value);
        foreach (var item in UnifiedPayload.Shared.DDrawFiles()) Put(root, item.Key, item.Value);
    }
    private static void AddGameplayAndModel(string root)
    {
        var app = Application(root);
        var catalog = app.LoadModelCapabilities(); var model = app.CreateModelBatchEditor(catalog, app.LoadModelFieldSchema());
        var value = catalog.Capabilities.First(c => c.IsValueAllowed(c.BaselineValue + 1));
        model.SetValue(value.Id, value.BaselineValue + 1);
        foreach (ModelBatchFileChange file in model.CreatePlan().FileChanges)
            Put(root, file.RelativePath, (byte[])typeof(ModelBatchFileChange).GetProperty("OutputBytes", All).GetValue(file, null));
        var state = new UnifiedInstallerService(root).Inspect();
        var exeCatalog = state.State.Chinese ? ExecutablePatchCatalog.ForChineseCompact() : ExecutablePatchCatalog.ForEngGog();
        byte[] exe = File.ReadAllBytes(Path.Combine(root, "Zeus.exe"));
        Put(root, "Zeus.exe", ExecutablePatchService.CreateCombinedPlan(exe, exeCatalog,
            new Dictionary<string, string> { { "map-desirability-maximum", "enabled" } }).OutputBytes);
    }
    private static bool SameOptions(UnifiedTargetState left, UnifiedTargetState right)
    { return left.Chinese == right.Chinese && left.Resolution == right.Resolution && left.Animation == right.Animation &&
        left.AnimationFreeze == right.AnimationFreeze && left.EffectiveCapacityRevision == right.EffectiveCapacityRevision && left.CustomAdventure == right.CustomAdventure &&
        left.DDraw == right.DDraw && left.Uncapped == right.Uncapped; }
    private static Dictionary<string, string> ResourceHashes(string root)
    { return UnifiedPayload.Shared.ResourceReferences(true, "1920x1080").Keys.Concat(UnifiedPayload.Shared.DDrawReferences().Keys)
        .ToDictionary(p => p, p => File.Exists(Path.Combine(root, p)) ? Hash(File.ReadAllBytes(Path.Combine(root, p))) : null, StringComparer.OrdinalIgnoreCase); }
    private static ZeusApplicationService Application(string root)
    { return new ZeusApplicationService(root, new PhysicalModelFileOperations(), new NoGame()); }
    private sealed class NoGame : IGameProcessInspector { public bool IsRunning(string path) { return false; } }
    private static bool ModelsOriginal(string root)
    { return modelHashes.All(p => Hash(File.ReadAllBytes(Path.Combine(root, p.Key))) == p.Value); }
    private static void Put(string root, string relative, byte[] bytes)
    { string path = Path.Combine(root, relative); Directory.CreateDirectory(Path.GetDirectoryName(path)); File.WriteAllBytes(path, bytes); }
    private static string Hash(byte[] bytes)
    { using (var sha = SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant(); }
    private static string GameHash(string root)
    { return Hash(Encoding.UTF8.GetBytes(String.Join("\n", Directory.GetFiles(root, "*", SearchOption.AllDirectories)
        .Where(p => !p.Substring(root.Length).Replace('\\', '/').StartsWith("/.zeus-mod-installer/", StringComparison.Ordinal))
        .OrderBy(p => p, StringComparer.Ordinal).Select(p => p.Substring(root.Length) + ":" + Hash(File.ReadAllBytes(p)))))); }
    private static void Require(bool value, string name)
    { checks.Add(new { name = name, passed = value }); if (!value) { failed++; throw new InvalidOperationException(name); } }
}
