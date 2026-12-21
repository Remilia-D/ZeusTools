using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;
using ZeusTweaker;

// argv: fixed-model-reference new-run-root report.json candidate-sha256 baseline-dll
// The baseline DLL generates historical bytes independently; no window or game is opened.
internal static class NightCatalogProbe
{
    private const string Retired = "global-resource-unlock";
    private const string Kept = "map-desirability-maximum";
    private const string OldHash = "29b54a5448843d9a9f8a1ea4c5b34f5229736a0b50928b45cbba8aa0907d7de6";
    private const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
    private static Assembly current, baseline;
    private static readonly List<object> checks = new List<object>();
    private static string candidateHash;
    private static int failed;

    private static int Main(string[] args)
    {
        string error = null;
        try
        {
            if (args.Length != 5) throw new ArgumentException("model-reference new-root report current-sha baseline-dll");
            current = typeof(ZeusApplicationService).Assembly;
            candidateHash = Hash(File.ReadAllBytes(current.Location));
            Require(candidateHash == args[3], "candidate SHA matches actual compiled input");
            Require(Hash(File.ReadAllBytes(args[4])) == OldHash, "historical builder is fixed delivered gameplay-grouping3 DLL");
            baseline = Assembly.LoadFile(Path.GetFullPath(args[4]));
            Require(!Object.ReferenceEquals(current, baseline), "historical generator loaded separately from current assembly");
            if (Directory.Exists(args[1])) throw new IOException("Fixture root must be new");
            Directory.CreateDirectory(args[1]);
            CheckCatalog();
            byte[] english = CheckExecutable(false, Path.Combine(args[1], "english"));
            CheckExecutable(true, Path.Combine(args[1], "chinese"));
            CheckProfiles(args[0], Path.Combine(args[1], "profile-target"), english);
        }
        catch (Exception failure)
        {
            error = Unwrap(failure).ToString();
            if (failed == 0) { failed++; checks.Add(new { name = "probe completion", passed = false, detail = error }); }
        }
        if (args.Length == 5)
            File.WriteAllText(args[2], new JavaScriptSerializer().Serialize(new {
                passed = failed == 0, role = "night-catalog", candidate_sha256 = candidateHash,
                historical_builder_sha256 = OldHash, checks_count = checks.Count, checks = checks, failed = failed, error = error,
                scope = "Six names; exact 21 notices; retired UI/profile write removal; historical English/compact bytes, same/cross-language and entity-layer rebuild, tamper rejection, real sparse-fixture managed restore. No visible UI/game."
            }), new UTF8Encoding(false));
        Console.WriteLine((failed == 0 ? "PASS" : "FAIL") + " catalog: " + checks.Count + " checks");
        if (error != null) Console.Error.WriteLine(error);
        return failed == 0 ? 0 : 1;
    }

    private static void CheckCatalog()
    {
        var names = new Dictionary<string, string> {
            {"production-ordinary-all", "产量修改"}, {"all-industry-fast", "快速生产"},
            {"all-industry-input", "生产原料自动补充"}, {"all-housing-supply", "住宅物资自动补充"},
            {Kept, "最大吸引力"}, {"diplomatic-request-autocomplete", "自动完成物资请求"}
        };
        var notices = new HashSet<string>(new[] {
            "production-ordinary-all", "market-stall-stock", "annual-trade-quantity", "trade-storage-capacity",
            "storage-logistics-load", "trade-logistics-load", "model:single:military-max-health@player-combat",
            "model:single:military-max-attack@player-combat", "walker-speed-maximum", "advanced-housing-no-build-requirements",
            "city-no-plague", "all-housing-supply", "auto-defense-tactics", "enemy-invasion-size",
            "enemy-invasion-frequency", "new-storage-default-reject", "sanctuary-free-sacrifice",
            "panhellenic-competition", "city-favor-maximum", Kept, "diplomatic-request-autocomplete"
        });
        Type oldType = TypeOf(baseline, "FeatureNavigationCatalog"), newType = TypeOf(current, "FeatureNavigationCatalog");
        var oldRows = ((IEnumerable)Get(oldType, "Entries")).Cast<object>().ToDictionary(r => (string)Get(r, "StableKey"));
        var newRows = ((IEnumerable)Get(newType, "Entries")).Cast<object>().ToDictionary(r => (string)Get(r, "StableKey"));
        Require(oldRows.ContainsKey(Retired) && !newRows.ContainsKey(Retired) && newRows.Count == oldRows.Count - 1,
            "only retired feature removed from navigation, search and overview source");
        var mismatches = new List<string>();
        foreach (var pair in oldRows.Where(p => p.Key != Retired))
        {
            object actual;
            if (!newRows.TryGetValue(pair.Key, out actual)) { mismatches.Add("missing " + pair.Key); continue; }
            foreach (string property in new[] { "Description", "PageId", "Group", "ParentKey", "Kind" })
                if (!Object.Equals(Get(pair.Value, property), Get(actual, property))) mismatches.Add(pair.Key + ":" + property);
            string name = names.ContainsKey(pair.Key) ? names[pair.Key] : (string)Get(pair.Value, "DisplayName");
            if ((string)Get(actual, "DisplayName") != name) mismatches.Add(pair.Key + ":name");
            string notice = notices.Contains(pair.Key) ? "" : (string)Get(pair.Value, "ImportantNotice");
            if ((string)Get(actual, "ImportantNotice") != notice) mismatches.Add(pair.Key + ":notice");
        }
        Require(mismatches.Count == 0, "six names and exactly 21 notices changed; descriptions and other metadata retained: " + String.Join(",", mismatches));
        Require(notices.Count == 21 && notices.All(newRows.ContainsKey), "all 21 requested notice identities covered");
        foreach (var pair in names)
        {
            object ui = Call(TypeOf(current, "ExecutableFeatureUiPresentation"), "Find", pair.Key);
            Require(ui != null && (string)Get(ui, "DisplayName") == pair.Value &&
                (bool)Call(newRows[pair.Key], "Matches", (string)Get(oldRows[pair.Key], "DisplayName")),
                "UI name and old-name search alias agree: " + pair.Key);
        }
        Require(Call(TypeOf(current, "ExecutableFeatureUiPresentation"), "Find", Retired) == null,
            "retired feature has no user-operable UI definition");
    }

    private static byte[] CheckExecutable(bool chinese, string root)
    {
        string prefix = chinese ? "compact: " : "English: ";
        Directory.CreateDirectory(root);
        ExecutablePatchCatalog catalog = chinese ? ExecutablePatchCatalog.ForChineseCompact() : ExecutablePatchCatalog.ForEngGog();
        object oldCatalog = Call(TypeOf(baseline, "ExecutablePatchCatalog"), chinese ? "ForChineseCompact" : "ForEngGog");
        byte[] original = UnifiedPayload.Shared.ReadCanonical(UnifiedPayload.Shared.GetCanonical(chinese, null, false));
        byte[] historical = OldCompose(original, oldCatalog, new Dictionary<string, string> { { Retired, "enabled" }, { Kept, "enabled" } });
        ExecutablePatchDefinition retired = Definition(catalog, Retired);
        object oldDefinition = Call(oldCatalog, "Find", Retired);
        var oldRanges = ((IEnumerable)Get(Call(oldDefinition, "FindVariant", "enabled"), "Ranges")).Cast<object>().ToArray();
        ExecutablePatchVariant recognized = retired.LegacyRecognitionVariants.Single(v => v.Id == "enabled");
        Require((bool)Get(retired, "IsRecoveryOnly") && retired.Variants.Count == 1 &&
            retired.Variants[0].Id == "original" && Call(retired, "FindVariant", "enabled") == null,
            prefix + "historical recipe only recognizes or restores; no writable enabled variant");
        Require(oldRanges.Length == recognized.Ranges.Count &&
            oldRanges.Select((r, i) => Convert.ToInt32(Get(r, "FileOffset")) == recognized.Ranges[i].FileOffset &&
                ((byte[])Get(r, "OriginalBytes")).SequenceEqual(recognized.Ranges[i].OriginalBytes) &&
                ((byte[])Get(r, "PatchedBytes")).SequenceEqual(recognized.Ranges[i].PatchedBytes)).All(v => v),
            prefix + "historical recipe bytes and offsets match independently loaded old builder");
        AssertState(historical, catalog, true, true, prefix + "authentic old bytes remain fully recognized");

        foreach (string alias in new[] { "enabled", "true" })
            RejectRetired(() => ExecutablePatchService.CreateCombinedPlan(original, catalog,
                new Dictionary<string, string> { { Retired, alias } }), prefix + "public static planner refuses " + alias);
        foreach (string alias in new[] { "original", "disabled", "false" })
        {
            byte[] restored = ExecutablePatchService.CreateCombinedPlan(historical, catalog,
                new Dictionary<string, string> { { Retired, alias } }).OutputBytes;
            AssertState(restored, catalog, false, true, prefix + "restore alias preserves other applied feature: " + alias);
        }
        File.WriteAllBytes(Path.Combine(root, "Zeus.exe"), historical);
        var files = new TrackedFiles();
        var service = new ExecutablePatchService(root, catalog, files, new NoGame());
        RejectRetired(() => service.CreatePlan(Retired, true), prefix + "public bool planner refuses retired enable");
        RejectRetired(() => Call(service, "CreateUnifiedProfilePlan", null,
            new Dictionary<string, string> { { Retired, "enabled" } }, false), prefix + "profile variant planner refuses retired enable");
        AssertState(service.CreatePlan(Retired, false).OutputBytes, catalog, false, true,
            prefix + "public bool restore still works");
        RejectRetired(() => Call(service, "CreateProductionCandidatePlan", new Dictionary<string, string> {
            { Retired, "enabled" }, { "production-farm", "64" },
            { "production-horse-maximum", Definition(catalog, "production-horse-maximum").DefaultVariantId },
            { "production-chariot-maximum", Definition(catalog, "production-chariot-maximum").DefaultVariantId }
        }), prefix + "combined production planner refuses retired enable");
        byte[] unrelated = service.CreatePlan("load-pause-after-load", true).OutputBytes;
        AssertState(unrelated, catalog, true, true, prefix + "unrelated write retains historical feature");
        Require(files.Writes == 0, prefix + "all service plans are read-only");

        var summary = ((IEnumerable)Call(TypeOf(current, "PlayerVersionStatusPresentation"), "DescribeExecutableChanges",
            ExecutablePatchService.InspectBytes(historical, catalog), catalog)).Cast<string>().ToArray();
        Require(!summary.Any(s => s.Contains("仓储货物") || s.Contains(Retired)) && summary.Any(s => s.Contains("最大吸引力")),
            prefix + "status omits removed feature and uses renamed feature name");

        foreach (int mode in new[] { 0, 1, 2 })
        {
            bool destinationChinese = mode == 0 ? chinese : !chinese;
            var target = new UnifiedTargetState { Chinese = destinationChinese, Resolution = "1920x1080", EntityCapacity = mode == 2 };
            byte[] rendered = Render(historical, target);
            ExecutablePatchCatalog destination = destinationChinese ? ExecutablePatchCatalog.ForChineseCompact() : ExecutablePatchCatalog.ForEngGog();
            AssertState(rendered, destination, true, true, prefix + "preserve known history during render mode " + mode);
            object state = Call(TypeOf(current, "UnifiedExecutableCore"), "Inspect", rendered);
            Require((bool)Get(state, "Supported") && (bool)Get(state, "Chinese") == destinationChinese &&
                (string)Get(state, "Resolution") == target.Resolution && (bool)Get(state, "EntityCapacity") == target.EntityCapacity,
                prefix + "language/resolution/entity layers recognized after mode " + mode);
            if (mode == 2)
            {
                byte[] restored = ExecutablePatchService.CreateCombinedPlan(rendered, destination,
                    new Dictionary<string, string> { { Retired, "original" } }).OutputBytes;
                AssertState(restored, destination, false, true, prefix + "retired restore works through entity relocation");
                object after = Call(TypeOf(current, "UnifiedExecutableCore"), "Inspect", restored);
                Require((bool)Get(after, "Supported") && (bool)Get(after, "EntityCapacity"),
                    prefix + "retired restore retains entity layer");
            }
        }
        byte[] cleanRender = Render(original, new UnifiedTargetState { Chinese = !chinese, Resolution = "1920x1080", EntityCapacity = true });
        ExecutablePatchCatalog other = chinese ? ExecutablePatchCatalog.ForEngGog() : ExecutablePatchCatalog.ForChineseCompact();
        Require(ExecutablePatchService.InspectBytes(cleanRender, other).StateFor(Retired) == ExecutablePatchState.Original,
            prefix + "rebuild cannot fabricate removed feature from original input");
        byte[] damaged = (byte[])historical.Clone(); damaged[checked((int)recognized.Ranges[0].FileOffset)] ^= 0x40;
        object badState = Call(TypeOf(current, "UnifiedExecutableCore"), "Inspect", damaged);
        Require(!(bool)Get(badState, "Supported"), prefix + "partially damaged historical bytes are not recognized");
        Reject(() => Render(damaged, new UnifiedTargetState { Chinese = chinese }), prefix + "render refuses damaged historical bytes");
        Reject(() => ExecutablePatchService.CreateCombinedPlan(damaged, catalog,
            new Dictionary<string, string> { { Retired, "original" } }), prefix + "restore refuses unknown bytes");
        return historical;
    }

    private static void CheckProfiles(string modelSource, string root, byte[] historical)
    {
        Directory.CreateDirectory(root);
        object[] rows = (object[])new JavaScriptSerializer().DeserializeObject(File.ReadAllText(Path.Combine(modelSource, "source-manifest.json")));
        foreach (Dictionary<string, object> row in rows)
        {
            string relative = (string)row["path"];
            if (!relative.StartsWith("Model/", StringComparison.Ordinal) || relative.Contains("..")) throw new InvalidDataException("Unexpected fixture path");
            byte[] data = File.ReadAllBytes(Path.Combine(modelSource, relative));
            if (data.Length != Convert.ToInt32(row["bytes"]) || Hash(data) != (string)row["sha256"])
                throw new InvalidDataException("Fixed Model identity mismatch: " + relative);
            string path = Path.Combine(root, relative); Directory.CreateDirectory(Path.GetDirectoryName(path)); File.WriteAllBytes(path, data);
        }
        File.WriteAllBytes(Path.Combine(root, "Zeus.exe"), historical);
        File.WriteAllBytes(Path.Combine(root, ".zeus-tools.transaction.lock"), new byte[0]);
        var files = new TrackedFiles();
        var app = new ZeusApplicationService(root, files, new NoGame());
        var profiles = app.CreateUserProfileService(false, true);
        string before = GameHash(root);
        ZeusUserProfile saved = profiles.CaptureAppliedState("历史已应用");
        Require(saved.ExecutableIntents.All(i => i.PatchId != Retired) && saved.ExecutableIntents.Any(i => i.PatchId == Kept),
            "export excludes retired state while retaining other applied intents");
        string export = Path.Combine(Path.GetDirectoryName(root), "exported.json");
        profiles.Save(export, saved);
        Require(profiles.Load(export).ExecutableIntents.All(i => i.PatchId != Retired), "profile serialization cannot reintroduce retired enabled intent");
        GameVersionIdentity basis = app.LoadVersionIdentityCatalog().Find(ExecutablePatchCatalog.EngGogBaselineSha256);
        foreach (ProfileExecutableIntent intent in new[] { new ProfileExecutableIntent(Retired, true), new ProfileExecutableIntent(Retired, "enabled") })
        {
            var profile = new ZeusUserProfile("旧方案", basis.Edition, basis.Sha256, null,
                new[] { intent, new ProfileExecutableIntent("load-pause-after-load", true) }, null);
            ProfilePreparation preparation = (ProfilePreparation)Call(profiles, "ValidateAndPrepareIsolated", profile);
            Require(!preparation.CanApplyAll && preparation.ExecutablePlans.Count == 0 &&
                preparation.Issues.Any(i => i.Contains("已移除")), "old enable profile is rejected wholly with explicit reason");
        }
        var offProfile = new ZeusUserProfile("旧方案恢复", basis.Edition, basis.Sha256, null,
            new[] { new ProfileExecutableIntent(Retired, "original") }, null);
        ProfilePreparation off = (ProfilePreparation)Call(profiles, "ValidateAndPrepareIsolated", offProfile);
        Require(off.CanApplyAll && off.Issues.Count == 0, "old restore-only profile remains applicable");
        AssertState(off.ExecutablePlans.Single().OutputBytes, ExecutablePatchCatalog.ForEngGog(), false, true,
            "restore-only profile retains unrelated applied state");
        ManagedOriginalResetPreparation reset = new ManagedOriginalResetService(app).Prepare();
        Require(reset.CanApply && reset.HasChanges, "managed-original reset detects historical bytes");
        Require(files.Writes == 0 && GameHash(root) == before, "capture/import/reset preparation makes zero game writes");
        ProfileApplyResult result = reset.Apply(app.CreateFileTransaction());
        Require(result.Succeeded && result.TargetMatchesExpectedState && files.Writes > 0, "managed-original restore commits via existing transaction");
        byte[] after = File.ReadAllBytes(Path.Combine(root, "Zeus.exe"));
        AssertState(after, ExecutablePatchCatalog.ForEngGog(), false, false, "actual restore clears retired and active EXE features");
        Require(rows.Cast<Dictionary<string, object>>().All(r => Hash(File.ReadAllBytes(Path.Combine(root, (string)r["path"]))) == (string)r["sha256"]),
            "actual restore preserves original Model fixture bytes");
    }

    private static byte[] OldCompose(byte[] input, object catalog, IDictionary<string, string> targets)
    { return (byte[])Get(Call(TypeOf(baseline, "ExecutablePatchService"), "CreateCombinedPlan", input, catalog, targets), "OutputBytes"); }
    private static byte[] Render(byte[] input, UnifiedTargetState target)
    { return (byte[])Call(TypeOf(current, "UnifiedExecutableCore"), "Render", input, target); }
    private static ExecutablePatchDefinition Definition(ExecutablePatchCatalog catalog, string id)
    { return (ExecutablePatchDefinition)Call(catalog, "Find", id); }
    private static void AssertState(byte[] input, ExecutablePatchCatalog catalog, bool retired, bool kept, string name)
    {
        ExecutablePatchInspection state = ExecutablePatchService.InspectBytes(input, catalog);
        Require(state.SupportedVersion && state.StateFor(Retired) == (retired ? ExecutablePatchState.Applied : ExecutablePatchState.Original) &&
            state.StateFor(Kept) == (kept ? ExecutablePatchState.Applied : ExecutablePatchState.Original), name);
    }
    private static void Reject(Action action, string name)
    {
        bool rejected = false;
        try { action(); } catch (Exception error) { rejected = Unwrap(error) is InvalidDataException; }
        Require(rejected, name);
    }
    private static void RejectRetired(Action action, string name)
    {
        bool rejected = false;
        try { action(); }
        catch (Exception error)
        {
            Exception actual = Unwrap(error);
            rejected = actual is InvalidDataException && actual.Message.Contains("已移除");
        }
        Require(rejected, name);
    }
    private static Type TypeOf(Assembly assembly, string name) { return assembly.GetType("ZeusTweaker." + name, true); }
    private static object Get(object target, string name)
    {
        Type type = target as Type ?? target.GetType();
        return type.GetProperty(name, All).GetValue(target is Type ? null : target, null);
    }
    private static object Call(object target, string name, params object[] args)
    {
        Type type = target as Type ?? target.GetType();
        MethodInfo method = type.GetMethods(All).Single(m => m.Name == name && m.GetParameters().Length == args.Length &&
            m.IsStatic == (target is Type));
        return method.Invoke(target is Type ? null : target, args);
    }
    private static Exception Unwrap(Exception error)
    { while (error is TargetInvocationException && error.InnerException != null) error = error.InnerException; return error; }
    private static void Require(bool value, string name)
    {
        checks.Add(new { name = name, passed = value });
        if (!value) { failed++; throw new InvalidOperationException(name); }
    }
    private static string Hash(byte[] bytes)
    { using (var hash = SHA256.Create()) return BitConverter.ToString(hash.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant(); }
    private static string GameHash(string root)
    {
        return Hash(Encoding.UTF8.GetBytes(String.Join("\n", Directory.GetFiles(root, "*", SearchOption.AllDirectories)
            .OrderBy(p => p, StringComparer.Ordinal).Select(p => p.Substring(root.Length) + ":" + Hash(File.ReadAllBytes(p))))));
    }
    private sealed class NoGame : IGameProcessInspector { public bool IsRunning(string path) { return false; } }
    private sealed class TrackedFiles : IModelFileOperations
    {
        private readonly PhysicalModelFileOperations physical = new PhysicalModelFileOperations();
        internal int Writes;
        public bool FileExists(string p) { return physical.FileExists(p); }
        public byte[] ReadAllBytes(string p) { return physical.ReadAllBytes(p); }
        public void WriteAllBytes(string p, byte[] b) { Writes++; physical.WriteAllBytes(p, b); }
        public void WriteAllText(string p, string s) { Writes++; physical.WriteAllText(p, s); }
        public void CreateDirectory(string p) { Writes++; physical.CreateDirectory(p); }
        public void DeleteFile(string p) { Writes++; physical.DeleteFile(p); }
        public bool ReplaceContentsIfUnchanged(string p, string h, string t, byte[] b)
        { Writes++; return physical.ReplaceContentsIfUnchanged(p, h, t, b); }
    }
}
