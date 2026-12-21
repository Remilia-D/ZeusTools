using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;
using ZeusTweaker;

// Compile against the actual candidate EXE. Inputs are the twelve fixed Model
// reference files only; the sparse target is created at a NEW path. No game runs.
// argv: fixture-root new-run-root report.json expected-candidate-sha256
internal static class UnifiedModifierResetProbe
{
    private static readonly List<Dictionary<string, object>> Checks = new List<Dictionary<string, object>>();
    private static readonly List<Dictionary<string, object>> Files = new List<Dictionary<string, object>>();
    private static readonly List<string> Trace = new List<string>();
    private static readonly List<Dictionary<string, object>> Commits = new List<Dictionary<string, object>>();
    private static readonly string[] RequiredPaths = {
        "Model/Zeus_Model_VeryEasy.txt", "Model/Zeus_Model_Easy.txt", "Model/Zeus_Model_Normal.txt",
        "Model/Zeus_Model_Hard.txt", "Model/Zeus_Model_Impossible.txt",
        "Model/Figure_model_veryeasy.txt", "Model/Figure_model_easy.txt", "Model/Figure_model_normal.txt",
        "Model/Figure_model_hard.txt", "Model/Figure_model_impossible.txt", "Model/Tax_Sentiment_Model.txt",
        "Model/monster_behavior_Normal.txt"
    };
    private static int failed;
    private static FieldInfo traceHook;

    private static int Main(string[] args)
    {
        if (args.Length != 4) throw new ArgumentException("fixture-root new-run-root report.json expected-candidate-sha256");
        string fixture = Path.GetFullPath(args[0]), runRoot = Path.GetFullPath(args[1]), reportPath = Path.GetFullPath(args[2]);
        Assembly product = typeof(ZeusApplicationService).Assembly;
        string assemblyHash = Hash(File.ReadAllBytes(product.Location));
        string target = Path.Combine(runRoot, "target");
        string manifestHash = null;
        var json = new JavaScriptSerializer { MaxJsonLength = 16 * 1024 * 1024 };
        try
        {
            Require(assemblyHash == args[3], "actual candidate identity", assemblyHash);
            Require(!Directory.Exists(runRoot) && !File.Exists(runRoot), "new isolated run path", runRoot);
            string fixturePrefix = fixture.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            Require(!runRoot.StartsWith(fixturePrefix, StringComparison.OrdinalIgnoreCase) &&
                !fixture.StartsWith(runRoot.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase),
                "fixture and mutable target separated", "Read-only reference paths are never used as target");
            byte[] manifestBytes = File.ReadAllBytes(Path.Combine(fixture, "source-manifest.json")); manifestHash = Hash(manifestBytes);
            object[] manifest = (object[])json.DeserializeObject(Encoding.UTF8.GetString(manifestBytes));
            var sources = manifest.Cast<Dictionary<string, object>>().ToDictionary(row => (string)row["path"], StringComparer.OrdinalIgnoreCase);
            Require(new HashSet<string>(sources.Keys, StringComparer.OrdinalIgnoreCase).SetEquals(RequiredPaths),
                "minimal real Model fixture set", "Exactly 12 real Model files; no original EXE, assets, saves or full game copy");
            Directory.CreateDirectory(Path.Combine(target, "Model"));
            var sourceBytes = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
            foreach (string relative in RequiredPaths)
            {
                byte[] bytes = File.ReadAllBytes(Resolve(fixture, relative)); var identity = sources[relative]; string hash = Hash(bytes);
                Require(bytes.Length == Convert.ToInt32(identity["bytes"], CultureInfo.InvariantCulture) && hash == (string)identity["sha256"],
                    relative + ": fixed source identity", hash);
                sourceBytes.Add(relative, bytes);
                File.WriteAllBytes(Resolve(target, relative), bytes);
                Files.Add(new Dictionary<string, object> { { "path", relative }, { "source_sha256", hash }, { "bytes", bytes.Length } });
            }

            UnifiedCanonicalImage canonical = UnifiedPayload.Shared.GetCanonical(true, "1920x1080", true);
            UnifiedTargetState targetState = new UnifiedTargetState { Chinese = true, Resolution = "1920x1080", Animation = true,
                Uncapped = true, EntityCapacity = true, CustomAdventure = true, AnimationFreeze = true };
            Type core = product.GetType("ZeusTweaker.UnifiedExecutableCore", true);
            MethodInfo render = core.GetMethod("Render", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            MethodInfo inspect = core.GetMethod("Inspect", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            byte[] cleanExe = (byte[])render.Invoke(null, new object[] { UnifiedPayload.Shared.ReadCanonical(canonical), targetState });
            string exePath = Path.Combine(target, "Zeus.exe"), initialExeHash = Hash(cleanExe);
            File.WriteAllBytes(exePath, cleanExe);
            RequireCoreState(inspect.Invoke(null, new object[] { cleanExe }), false, "initial generated executable");

            // This real, unregistered Model file is outside the full managed
            // reset's scope. The fixed bytes establish what that distinction means.
            string unmanaged = Resolve(target, "Model/monster_behavior_Normal.txt");
            string monster = Encoding.ASCII.GetString(sourceBytes["Model/monster_behavior_Normal.txt"]);
            const string originalHydra = "Hydra,NEVER,{,16,";
            Require(monster.StartsWith(originalHydra, StringComparison.Ordinal), "unmanaged real field anchor", "Hydra first behavior value 16 -> 17");
            File.WriteAllBytes(unmanaged, Encoding.ASCII.GetBytes("Hydra,NEVER,{,17," + monster.Substring(originalHydra.Length)));
            string unmanagedCustomHash = Hash(File.ReadAllBytes(unmanaged));
            Require(unmanagedCustomHash != Hash(sourceBytes["Model/monster_behavior_Normal.txt"]), "unmanaged custom value seeded", unmanagedCustomHash);

            var physical = new PhysicalModelFileOperations(); var processes = new NoProcessInspector();
            ZeusApplicationService app = new ZeusApplicationService(target, physical, processes);
            ModelCapabilityCatalog catalog = app.LoadModelCapabilities();
            Require(catalog.Capabilities.Select(item => item.ModelRelativePath).Distinct(StringComparer.OrdinalIgnoreCase).All(path => sourceBytes.ContainsKey(path)),
                "all required current capability paths supplied", "Full reset captures current registered inputs without a complete game directory");
            foreach (var file in catalog.Capabilities.GroupBy(item => item.ModelRelativePath, StringComparer.OrdinalIgnoreCase))
                Require(Hash(sourceBytes[file.Key]) == file.First().BaselineModelSha256, file.Key + ": registered Model baseline", file.First().BaselineModelSha256);
            ModelValidationCapability selected = catalog.Capabilities.Single(item => item.Id == "eng-normal-wheat-farm-cst-46");
            ModelValidationCapability unrelated = catalog.Capabilities.Single(item => item.Difficulty == "Normal" && item.ObjectName == "BUILD_OIL_PRESS" && item.Field == "CST");
            int selectedValue = selected.VerifiedValue, unrelatedValue = unrelated.BaselineValue + 1;
            Require(selectedValue != selected.BaselineValue && unrelatedValue != unrelated.BaselineValue,
                "two independent real editable fields", selected.StableAddress + "; " + unrelated.StableAddress);

            traceHook = typeof(UnifiedInstallationTransaction).GetField("FaultForTesting", BindingFlags.Static | BindingFlags.NonPublic);
            Require(traceHook != null, "unified transaction observation seam", "Records phase names only; no failure is injected");
            traceHook.SetValue(null, new Action<string, string>((phase, path) => Trace.Add(phase + ":" + (path ?? ""))));
            ModelEditBatchService editor = app.CreateModelBatchEditor(catalog);
            editor.SetValues(new Dictionary<string, int> { { selected.Id, selectedValue }, { unrelated.Id, unrelatedValue } });
            ModelEditBatchPlan modelPlan = editor.CreatePlan();
            Require(modelPlan.FileChanges.Count == 1 && modelPlan.FileChanges[0].RelativePath == selected.ModelRelativePath,
                "real Model edit has one affected file", selected.ModelRelativePath);
            Trace.Clear(); ModelBatchOperationResult edit = editor.ApplyPendingPlan();
            Require(edit.Succeeded, "Model editor Apply through unified transaction", edit.Message);
            VerifyCommit("Model editor", 1);
            Dictionary<string, ModelBatchValueSnapshot> values = ReadValues(app, catalog);
            Require(values[selected.Id].CurrentValue == selectedValue && values[unrelated.Id].CurrentValue == unrelatedValue,
                "Model editor wrote both requested values", "Wheat CST=" + selectedValue + "; oil press CST=" + unrelatedValue);
            Require(Hash(File.ReadAllBytes(exePath)) == initialExeHash, "Model-only Apply preserves exact executable", initialExeHash);
            VerifyNoHistory(target, sourceBytes.Keys);

            GameVersionIdentity sourceIdentity = app.LoadVersionIdentityCatalog().Find(canonical.Sha256);
            Require(sourceIdentity != null, "profile source binding", canonical.Sha256);
            ZeusUserProfile profile = new ZeusUserProfile("统一事务部分恢复探针", sourceIdentity.Edition, canonical.Sha256,
                new[] { new ProfileModelValueIntent(selected.Id, selected.StableAddress, selected.Difficulty, selected.BaselineValue) },
                new[] { new ProfileExecutableIntent(ExecutablePatchService.SanctuaryPatchId, true) }, null);
            ProfilePreparation prepared = app.CreateUserProfileService(false, true).ValidateAndPrepare(profile);
            Require(prepared.CanApplyAll && prepared.Issues.Count == 0, "partial profile prepared", String.Join(";", prepared.Issues.ToArray()));
            Trace.Clear(); ProfileApplyResult profileResult = prepared.ApplyAll(app.CreateFileTransaction());
            Require(profileResult.Succeeded, "profile Model+EXE Apply through unified transaction", profileResult.Message);
            VerifyCommit("partial profile", 2);
            byte[] profileExe = File.ReadAllBytes(exePath);
            RequireCoreState(inspect.Invoke(null, new object[] { profileExe }), true, "partial profile executable");
            Type layerType = product.GetType("ZeusTweaker.ExecutableCompatibilityLayers", true);
            object layerState = layerType.GetMethod("StripAll", BindingFlags.Static | BindingFlags.NonPublic)
                .Invoke(null, new object[] { profileExe });
            byte[] compactNative = (byte[])layerState.GetType().GetProperty("BaseBytes", BindingFlags.Instance | BindingFlags.NonPublic)
                .GetValue(layerState, null);
            Require(!PeSectionService.HasContainerSection(compactNative), "real compact native-only state has no modifier container",
                "Closing an empty container retains the in-place sanctuary hook");
            GameVersionIdentity rebound = app.InspectVersionIdentity();
            Require(rebound.Family == GameVersionFamily.ChineseCompact && rebound.SupportsModelEditing &&
                rebound.BaselineSha256 == canonical.Sha256 && rebound.Resolution == "1920x1080" && rebound.AnimationFrameFix &&
                rebound.TextBoundsFix && rebound.UncappedFrameRate,
                "Model identity consumes the same strict unified state", rebound.Edition + "; " + rebound.BaselineSha256);
            byte[] englishBase = UnifiedPayload.Shared.ReadCanonical(UnifiedPayload.Shared.GetCanonical(false, null, false));
            byte[] englishNative = ExecutablePatchService.CreateCombinedPlan(englishBase, ExecutablePatchCatalog.ForEngGog(),
                new Dictionary<string, string> { { ExecutablePatchService.SanctuaryPatchId, "enabled" } }).OutputBytes;
            GameVersionIdentity englishIdentity = GameVersionIdentityService.InspectBytes(englishNative, target, physical, processes);
            Require(!PeSectionService.HasContainerSection(englishNative) && englishIdentity.Family == GameVersionFamily.EngGog &&
                englishIdentity.SupportsModelEditing, "English native-only identity control remains supported", englishIdentity.BaselineSha256);
            byte[] unknownNative = (byte[])compactNative.Clone(); unknownNative[0x1200] ^= 1;
            GameVersionIdentity unknownIdentity = GameVersionIdentityService.InspectBytes(unknownNative, target, physical, processes);
            Require(unknownIdentity.Family == GameVersionFamily.Unknown && !unknownIdentity.SupportsModelEditing,
                "unified Model identity still refuses unknown bytes", "A non-managed ordinary code byte was changed only in memory");
            values = ReadValues(app, catalog);
            Require(values[selected.Id].CurrentValue == selected.BaselineValue && values[unrelated.Id].CurrentValue == unrelatedValue,
                "partial profile restores target and preserves other managed custom field", "Wheat baseline retained; oil-press custom value retained");
            Require(Hash(File.ReadAllBytes(unmanaged)) == unmanagedCustomHash, "partial profile preserves unmanaged custom field", unmanagedCustomHash);
            VerifyNoHistory(target, sourceBytes.Keys);

            ManagedOriginalResetPreparation reset = new ManagedOriginalResetService(app).Prepare();
            Require(reset.CanApply && reset.Issues.Count == 0 && reset.ModelChangeCount == 1 && reset.ExeChangeCount == 1,
                "managed original reset prepared with exact affected counts", "Model=" + reset.ModelChangeCount + "; EXE=" + reset.ExeChangeCount + "; " + String.Join(";", reset.Issues.ToArray()));
            Trace.Clear(); ProfileApplyResult restored = reset.Apply(app.CreateFileTransaction());
            Require(restored.Succeeded, "managed original reset Apply through unified transaction", restored.Message);
            VerifyCommit("managed original reset", 2);
            values = ReadValues(app, catalog);
            Require(values[selected.Id].CurrentValue == selected.BaselineValue && values[unrelated.Id].CurrentValue == unrelated.BaselineValue,
                "complete managed reset restores both managed field baselines", "Full reset intentionally includes the other registered custom field");
            foreach (var pair in sourceBytes)
            {
                string finalHash = Hash(File.ReadAllBytes(Resolve(target, pair.Key)));
                string expected = pair.Key == "Model/monster_behavior_Normal.txt" ? unmanagedCustomHash : Hash(pair.Value);
                Require(finalHash == expected, pair.Key + ": final byte identity", finalHash);
            }
            byte[] finalExe = File.ReadAllBytes(exePath);
            Require(Hash(finalExe) == initialExeHash, "reset preserves exact localization/resolution/repair layers", initialExeHash);
            RequireCoreState(inspect.Invoke(null, new object[] { finalExe }), false, "final executable");
            ManagedOriginalResetPreparation noOp = new ManagedOriginalResetService(app).Prepare();
            Require(!noOp.HasChanges && !noOp.CanApply && noOp.Issues.Count == 0, "managed original reset is a no-op after success", noOp.Preview);
            VerifyNoHistory(target, sourceBytes.Keys);
            foreach (var pair in sourceBytes)
                Require(Hash(File.ReadAllBytes(Resolve(fixture, pair.Key))) == Hash(pair.Value), pair.Key + ": read-only fixture unchanged", "Source bytes remain fixed");
            Files.Add(new Dictionary<string, object> { { "path", "Zeus.exe" }, { "initial_sha256", initialExeHash },
                { "profile_sha256", Hash(profileExe) }, { "final_sha256", Hash(finalExe) } });
        }
        catch (Exception error) { Check("modifier reset integration completed", false, Error(error)); }
        finally { if (traceHook != null) traceHook.SetValue(null, null); }
        var report = new Dictionary<string, object> { { "schema", 1 }, { "passed", failed == 0 },
            { "actual_candidate_sha256", assemblyHash }, { "candidate_path", product.Location }, { "source_manifest_sha256", manifestHash },
            { "checks_count", Checks.Count }, { "passed_checks", Checks.Count - failed }, { "failed", failed },
            { "checks", Checks }, { "files", Files }, { "commits", Commits }, { "run_directory", runRoot },
            { "scope", "Twelve real Model files and one generated candidate executable only; two managed fields, one unmanaged field, real edit/profile/reset commits; no UI or game invoked" } };
        Directory.CreateDirectory(Path.GetDirectoryName(reportPath));
        File.WriteAllText(reportPath, json.Serialize(report), new UTF8Encoding(false));
        Console.WriteLine("Modifier reset integration: " + (Checks.Count - failed) + "/" + Checks.Count + "; report=" + reportPath);
        return failed == 0 ? 0 : 1;
    }

    private static Dictionary<string, ModelBatchValueSnapshot> ReadValues(ZeusApplicationService app, ModelCapabilityCatalog catalog)
    {
        // A fresh service goes through complete normal identity and Model-file
        // validation, rather than asserting only the in-memory proposed values.
        return new ModelEditBatchService(app.TargetDirectory, catalog, new PhysicalModelFileOperations(),
            new NoProcessInspector(), app.LoadModelFieldSchema()).ReadCurrent().ToDictionary(item => item.CapabilityId, StringComparer.Ordinal);
    }
    private static void RequireCoreState(object state, bool sanctuary, string name)
    {
        Func<string, object> get = property => state.GetType().GetProperty(property).GetValue(state, null);
        Require((bool)get("Supported") && (bool)get("Chinese") && (string)get("Resolution") == "1920x1080" &&
            (bool)get("Animation") && (bool)get("AnimationFreeze") && (bool)get("Uncapped") &&
            (bool)get("EntityCapacity") && (bool)get("CustomAdventure") && (bool)get("TextBounds"),
            name + ": localization and repair semantics", Convert.ToString(get("Message"), CultureInfo.InvariantCulture));
        var active = ((IDictionary<string, string>)get("FeatureVariants")).Where(pair => pair.Value != "original").ToArray();
        Require(sanctuary ? active.Length == 1 && active[0].Key == ExecutablePatchService.SanctuaryPatchId && active[0].Value == "enabled" : active.Length == 0,
            name + ": exact managed feature state", "active=" + active.Length);
    }
    private static void VerifyCommit(string name, int files)
    {
        int journals = Trace.Count(item => item == "journal_prepared:"), writes = Trace.Count(item => item.StartsWith("after_write:", StringComparison.Ordinal));
        Require(journals == 1 && writes == files, name + ": observed unified transaction seam", "journals=" + journals + "; files=" + writes);
        Commits.Add(new Dictionary<string, object> { { "operation", name }, { "journal_count", journals }, { "file_write_count", writes }, { "trace", Trace.ToArray() } });
    }
    private static void VerifyNoHistory(string target, IEnumerable<string> sourcePaths)
    {
        var expected = new HashSet<string>(sourcePaths, StringComparer.OrdinalIgnoreCase) { "Zeus.exe", ".zeus-tools.transaction.lock" };
        string prefix = target.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        string[] extra = Directory.GetFiles(target, "*", SearchOption.AllDirectories).Select(path => path.Substring(prefix.Length).Replace('\\', '/'))
            .Where(path => !expected.Contains(path)).ToArray();
        Require(extra.Length == 0 && !UnifiedInstallationTransaction.NeedsRecovery(target), "successful modification commit retains no backup history",
            extra.Length == 0 ? "Only exact sparse target files and zero-byte shared lock remain" : String.Join(";", extra));
        Require(new FileInfo(Path.Combine(target, ".zeus-tools.transaction.lock")).Length == 0, "shared lock remains zero bytes", "No content-bearing modification backup is retained");
    }
    private static string Resolve(string root, string relative)
    {
        if (!RequiredPaths.Contains(relative, StringComparer.OrdinalIgnoreCase)) throw new InvalidDataException("Unlisted fixture path");
        string path = Path.GetFullPath(Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar)));
        if (!path.StartsWith(root.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Fixture escaped root");
        return path;
    }
    private static void Require(bool passed, string name, string detail)
    { Check(name, passed, detail); if (!passed) throw new InvalidOperationException(name + ": " + detail); }
    private static void Check(string name, bool passed, string detail)
    {
        Checks.Add(new Dictionary<string, object> { { "name", name }, { "passed", passed }, { "detail", detail } });
        if (!passed) { failed++; Console.Error.WriteLine("FAIL " + name + ": " + detail); }
    }
    private static string Error(Exception error)
    { while (error is TargetInvocationException && error.InnerException != null) error = error.InnerException; return error.ToString(); }
    private static string Hash(byte[] bytes)
    { using (SHA256 sha = SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant(); }
    private sealed class NoProcessInspector : IGameProcessInspector { public bool IsRunning(string path) { return false; } }
}
