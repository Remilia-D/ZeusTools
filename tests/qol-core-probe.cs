using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;
using ZeusTweaker;

// argv: fixed-model-reference new-run-root report.json expected-candidate-sha256
// Uses sparse offline fixtures only; never executes game/native payload code.
internal static class QolCoreProbe
{
    private const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
    private static readonly Type Core = typeof(ZeusApplicationService).Assembly.GetType("ZeusTweaker.UnifiedExecutableCore", true);
    private static readonly List<object> Checks = new List<object>();
    private static string candidateHash;

    private static int Main(string[] args)
    {
        string error = null;
        try
        {
            if (args.Length != 4) throw new ArgumentException("model-reference new-run-root report expected-candidate-sha");
            candidateHash = Hash(File.ReadAllBytes(typeof(ZeusApplicationService).Assembly.Location));
            Require(candidateHash == args[3], "actual candidate SHA matches fixed build");
            if (Directory.Exists(args[1])) throw new IOException("Fixture root must be new");
            CheckImages();
            CheckRecovery(args[0], args[1]);
        }
        catch (Exception failure)
        {
            while (failure is TargetInvocationException && failure.InnerException != null) failure = failure.InnerException;
            error = failure.ToString();
        }
        if (args.Length == 4) File.WriteAllText(args[2], new JavaScriptSerializer().Serialize(new {
            passed = error == null, role = "qol-core", candidate_sha256 = candidateHash,
            checks_count = Checks.Count, checks = Checks, error = error,
            scope = "Real fixed canonical English/Chinese EXE; independent flags, exact removal, existing gameplay/fix layers, language/resolution rebuild, corrupt bytes rejection and all three recovery choices; no game or native execution."
        }), new UTF8Encoding(false));
        Console.WriteLine((error == null ? "PASS" : "FAIL") + " qol-core: " + Checks.Count + " checks");
        if (error != null) Console.Error.WriteLine(error);
        return error == null ? 0 : 1;
    }

    private static void CheckImages()
    {
        byte[] original = UnifiedPayload.Shared.ReadCanonical(UnifiedPayload.Shared.GetCanonical(false, null, false));
        Require(Hash(original) == ExecutablePatchCatalog.EngGogBaselineSha256, "fixed original GOG baseline identity");
        foreach (bool chinese in new[] { false, true })
        {
            string label = chinese ? "Chinese" : "English";
            byte[] basis = Render(original, Target(chinese, false, false));
            foreach (int flags in new[] { 0, 1, 2, 3 })
            {
                var target = Target(chinese, (flags & 1) != 0, (flags & 2) != 0);
                byte[] output = Render(basis, target);
                Require(Options(output, target.KeyboardRemapping, target.CityExport), label + " independently recognizes flag combination " + flags);
                Require(Render(output, target).SequenceEqual(output), label + " repeat render is identical for flags " + flags);
                Require(Render(output, Target(chinese, false, false)).SequenceEqual(basis), label + " both off restores exact previous registered image " + flags);
                if (flags != 0)
                {
                    PeImageInfo pe = PeSectionService.Parse(output);
                    var code = pe.Sections.Single(s => s.Name == ".zqolc");
                    var data = pe.Sections.Single(s => s.Name == ".zqold");
                    Require((code.Characteristics & 0xA0000000) == 0x20000000 &&
                        (data.Characteristics & 0xA0000000) == 0x80000000 &&
                        PeSectionService.Parse(basis).Sections.Single(s => s.Name == ".text").Characteristics ==
                        pe.Sections.Single(s => s.Name == ".text").Characteristics,
                        label + " RX/RW separation and unchanged original text permissions " + flags);
                }
            }
        }
        byte[] both = Render(original, Target(false, true, true));
        Require(Options(Render(both, Target(false, false, true)), false, true), "disabling keyboard keeps export");
        Require(Options(Render(both, Target(false, true, false)), true, false), "disabling export keeps keyboard");
        byte[] gameplay = ExecutablePatchService.CreateCombinedPlan(both, ExecutablePatchCatalog.ForEngGog(),
            new Dictionary<string, string> { { "map-desirability-maximum", "enabled" } }).OutputBytes;
        Require(Options(gameplay, true, true) && ExecutablePatchService.InspectBytes(gameplay,
            ExecutablePatchCatalog.ForEngGog()).StateFor("map-desirability-maximum") == ExecutablePatchState.Applied,
            "existing gameplay edit preserves shared QOL layer");
        var layeredTarget = Target(true, true, true);
        layeredTarget.Resolution = "1920x1080";
        layeredTarget.Animation = layeredTarget.AnimationFreeze = layeredTarget.Uncapped =
            layeredTarget.EntityCapacity = layeredTarget.CustomAdventure = true;
        byte[] layered = Render(gameplay, layeredTarget);
        Require(Options(layered, true, true) && Get<bool>(Inspect(layered), "Chinese") &&
            Get<bool>(Inspect(layered), "EntityCapacity") && Get<bool>(Inspect(layered), "CustomAdventure") &&
            Get<bool>(Inspect(layered), "Animation") && Get<bool>(Inspect(layered), "AnimationFreeze"),
            "Chinese resolution animation entity adventure and gameplay coexist with QOL");
        layeredTarget.Chinese = false; layeredTarget.Resolution = "3840x2160";
        byte[] full4k = Render(layered, layeredTarget);
        Require(Options(full4k, true, true) && !Get<bool>(Inspect(full4k), "Chinese") &&
            Get<bool>(Inspect(full4k), "Full4k"), "language and full4k rebuild retain both choices");
        byte[] noGameplay = ExecutablePatchService.CreateCombinedPlan(full4k, ExecutablePatchCatalog.ForEngGog(),
            new Dictionary<string, string> { { "map-desirability-maximum", "original" } }).OutputBytes;
        Require(Options(noGameplay, true, true) && Get<bool>(Inspect(noGameplay), "Full4k") &&
            Get<bool>(Inspect(noGameplay), "EntityCapacity"), "gameplay removal retains QOL and all outer display fixes");

        PeImageInfo image = PeSectionService.Parse(both);
        int codeRaw = checked((int)image.Sections.Single(s => s.Name == ".zqolc").PointerToRawData);
        int dataRaw = checked((int)image.Sections.Single(s => s.Name == ".zqold").PointerToRawData);
        int dataHeader = image.SectionTableOffset + (image.Sections.Count - 1) * 40;
        foreach (var damaged in new[] {
            new KeyValuePair<string,int>("native code", codeRaw),
            new KeyValuePair<string,int>("initialized state", dataRaw),
            new KeyValuePair<string,int>("trailing payload padding", both.Length - 1),
            new KeyValuePair<string,int>("section permissions", dataHeader + 36),
            new KeyValuePair<string,int>("section name", dataHeader),
            new KeyValuePair<string,int>("unrelated original byte", 0x500) })
        {
            byte[] copy = (byte[])both.Clone(); copy[damaged.Value] ^= 0x40;
            Require(!Get<bool>(Inspect(copy), "Supported"), "unknown " + damaged.Key + " rejected");
        }
        Type payload = typeof(ZeusApplicationService).Assembly.GetType("ZeusTweaker.QolRuntimePayload", true);
        byte[] nativeCode = (byte[])payload.GetField("CodeBytes", All).GetValue(null);
        int metadata = codeRaw + ((nativeCode.Length + 15) / 16) * 16;
        byte[] corruptSourceHash = (byte[])both.Clone(); corruptSourceHash[metadata + 40] ^= 1;
        Require(!Get<bool>(Inspect(corruptSourceHash), "Supported"), "source identity metadata corruption rejected");
        byte[] wrongLanguage = (byte[])both.Clone(); wrongLanguage[metadata + 32] |= 4;
        int chineseFlag = (int)payload.GetField("ChineseFlagOffset", All).GetValue(null);
        Buffer.BlockCopy(BitConverter.GetBytes(1), 0, wrongLanguage, dataRaw + chineseFlag, 4);
        Require(!Get<bool>(Inspect(wrongLanguage), "Supported"), "consistent but forged menu language flags rejected");
        Array hookTable = (Array)payload.GetField("Hooks", All).GetValue(null);
        object firstHook = hookTable.GetValue(0);
        uint hookAddress = (uint)firstHook.GetType().GetField("Address", All).GetValue(firstHook);
        byte[] damagedHook = (byte[])both.Clone();
        int hookAt = checked((int)image.Sections.Single(s => s.ContainsRvaInRawData(hookAddress - 0x400000)).RvaToFileOffset(hookAddress - 0x400000));
        damagedHook[hookAt] ^= 1;
        Require(!Get<bool>(Inspect(damagedHook), "Supported"), "partially changed shared hook rejected");
        Require(!Get<bool>(Inspect(both.Take(both.Length - 1).ToArray()), "Supported"), "truncated shared layer rejected");
        byte[] overlay = new byte[both.Length + 1]; Buffer.BlockCopy(both, 0, overlay, 0, both.Length);
        Require(!Get<bool>(Inspect(overlay), "Supported"), "unknown overlay rejected");
        ExecutableRegionRegistry.ValidateNoLocalizationOverlap();
        Require(ExecutableRegionRegistry.AllRegions.Any(r => r.FeatureId == "qol-runtime"), "shared hooks and separate native regions are registered");
    }

    private static void CheckRecovery(string source, string root)
    {
        Directory.CreateDirectory(root);
        object[] entries = (object[])new JavaScriptSerializer().DeserializeObject(File.ReadAllText(Path.Combine(source, "source-manifest.json")));
        var modelHashes = new Dictionary<string,string>();
        foreach (Dictionary<string,object> entry in entries)
        {
            string relative = (string)entry["path"];
            if (!relative.StartsWith("Model/", StringComparison.Ordinal) || relative.Contains("..")) throw new InvalidDataException("Unexpected model fixture path");
            byte[] bytes = File.ReadAllBytes(Path.Combine(source, relative));
            if (bytes.Length != Convert.ToInt32(entry["bytes"]) || Hash(bytes) != (string)entry["sha256"]) throw new InvalidDataException("Model fixture identity differs");
            Put(root, relative, bytes); modelHashes.Add(relative, Hash(bytes));
        }
        foreach (var entry in UnifiedPayload.Shared.Resources(false, null)) Put(root, entry.Key, entry.Value);
        byte[] original = UnifiedPayload.Shared.ReadCanonical(UnifiedPayload.Shared.GetCanonical(false, null, false));
        byte[] beforeUse = ExecutablePatchService.CreateCombinedPlan(Render(original, Target(false, true, true)),
            ExecutablePatchCatalog.ForEngGog(), new Dictionary<string,string> { { "map-desirability-maximum", "enabled" } }).OutputBytes;
        Put(root, "Zeus.exe", beforeUse);
        Put(root, "Zeus.keys", Encoding.ASCII.GetBytes("user preference remains"));
        Put(root, "城市全景图/已有作品.png", new byte[] { 137, 80, 78, 71, 1, 2, 3 });
        var app = new ZeusApplicationService(root, new PhysicalModelFileOperations(), new Stopped());
        var catalog = app.LoadModelCapabilities();
        var capability = catalog.Capabilities.First(c => c.VerifiedValues.Any(v => v != c.BaselineValue));
        var editor = new ModelEditService(root, catalog, capability.Id);
        var edit = editor.CreatePlan(capability.VerifiedValues.First(v => v != capability.BaselineValue));
        byte[] altered = (byte[])typeof(ModelEditPlan).GetProperty("OutputBytes", All).GetValue(edit, null);
        var written = new GameFileTransaction(root, new PhysicalModelFileOperations(), new Stopped()).ApplyAtomically("qol-core-probe",
            new[] { new GameFileChangeSnapshot(capability.ModelRelativePath, File.ReadAllBytes(Path.Combine(root, capability.ModelRelativePath)), altered) });
        Require(written.Succeeded && new BeforeUseSnapshotService(root).Inspect().CanRestore,
            "first actual transaction captures preexisting QOL and gameplay image");
        string keys = Hash(File.ReadAllBytes(Path.Combine(root, "Zeus.keys")));
        string picture = Hash(File.ReadAllBytes(Path.Combine(root, "城市全景图/已有作品.png")));
        Put(root, "城市全景图/后来导出.png", new byte[] { 137, 80, 78, 71, 4, 5, 6 });
        var keepService = new UnifiedRecoveryService(new ZeusApplicationService(root, new PhysicalModelFileOperations(), new Stopped()));
        var keep = keepService.PrepareKeepLocalizationAndFixes();
        Require(keep.CanApply && keepService.Apply(keep).Succeeded, "keep-localization recovery commits affected model/gameplay changes");
        byte[] kept = File.ReadAllBytes(Path.Combine(root, "Zeus.exe"));
        Require(Options(kept, true, true) && ExecutablePatchService.InspectBytes(kept, ExecutablePatchCatalog.ForEngGog()).
            StateFor("map-desirability-maximum") == ExecutablePatchState.Original, "keep-localization preserves both new choices while removing gameplay");
        Require(modelHashes.All(p => Hash(File.ReadAllBytes(Path.Combine(root, p.Key))) == p.Value), "keep-localization restores modified Model bytes");
        var restoreService = new UnifiedRecoveryService(new ZeusApplicationService(root, new PhysicalModelFileOperations(), new Stopped()));
        var restore = restoreService.PrepareOriginal();
        Require(restore.CanApply && restoreService.Apply(restore).Succeeded &&
            File.ReadAllBytes(Path.Combine(root, "Zeus.exe")).SequenceEqual(original), "original recovery removes shared layer to exact GOG image");
        var snapshot = new BeforeUseSnapshotService(root); var preview = snapshot.PreviewRestore();
        Require(preview.CanApply && snapshot.Apply(preview).Succeeded &&
            File.ReadAllBytes(Path.Combine(root, "Zeus.exe")).SequenceEqual(beforeUse), "before-use recovery restores exact prior QOL plus gameplay image");
        Require(Hash(File.ReadAllBytes(Path.Combine(root, "Zeus.keys"))) == keys &&
            Hash(File.ReadAllBytes(Path.Combine(root, "城市全景图/已有作品.png"))) == picture &&
            File.Exists(Path.Combine(root, "城市全景图/后来导出.png")), "all recovery choices retain user key preferences and existing/later exported PNG");
        string[] managedPaths = (string[])typeof(BeforeUseSnapshotService).GetMethod("ManagedPaths", All).Invoke(null, null);
        Require(!managedPaths.Any(p => p.EndsWith(".keys", StringComparison.OrdinalIgnoreCase) || p.EndsWith(".png", StringComparison.OrdinalIgnoreCase)),
            "first-use backup scope excludes user-created key and picture files");
    }

    private static UnifiedTargetState Target(bool chinese, bool keyboard, bool export)
    { return new UnifiedTargetState { Chinese = chinese, KeyboardRemapping = keyboard, CityExport = export }; }
    private static byte[] Render(byte[] input, UnifiedTargetState target)
    { return (byte[])Core.GetMethod("Render", All).Invoke(null, new object[] { input, target }); }
    private static object Inspect(byte[] input) { return Core.GetMethod("Inspect", All).Invoke(null, new object[] { input }); }
    private static bool Options(byte[] input, bool keyboard, bool export)
    { object state = Inspect(input); return Get<bool>(state, "Supported") && Get<bool>(state, "KeyboardRemapping") == keyboard && Get<bool>(state, "CityExport") == export; }
    private static T Get<T>(object instance, string name) { return (T)instance.GetType().GetProperty(name, All).GetValue(instance, null); }
    private sealed class Stopped : IGameProcessInspector { public bool IsRunning(string path) { return false; } }
    private static void Put(string root, string relative, byte[] bytes)
    { string path = Path.Combine(root, relative); Directory.CreateDirectory(Path.GetDirectoryName(path)); File.WriteAllBytes(path, bytes); }
    private static string Hash(byte[] bytes)
    { using (var sha = SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant(); }
    private static void Require(bool value, string name)
    { Checks.Add(new { name = name, passed = value }); if (!value) throw new InvalidOperationException(name); }
}
