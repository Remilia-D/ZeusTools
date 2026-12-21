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
internal static class WorldMapCoreProbe
{
    private const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
    private static readonly Type Core = typeof(ZeusApplicationService).Assembly.GetType("ZeusTweaker.UnifiedExecutableCore", true);
    private static readonly List<object> Checks = new List<object>();
    private static string candidateHash;
    private static readonly List<object> RuntimeIdentities = new List<object>();

    private static int Main(string[] args)
    {
        string error = null;
        try
        {
            if (args.Length != 4 && args.Length != 5) throw new ArgumentException("model-reference new-run-root report expected-candidate-sha [--config-only]");
            candidateHash = Hash(File.ReadAllBytes(typeof(ZeusApplicationService).Assembly.Location));
            Require(candidateHash == args[3], "actual candidate SHA matches fixed build");
            if (Directory.Exists(args[1])) throw new IOException("Fixture root must be new");
            if(args.Length==5 && args[4]=="--install-only") CheckRuntimeInstall(args[0],args[1]);
            else if(args.Length==5) CheckNativeConfig(args[0],args[1]);
            else {
            CheckImages();
            CheckRuntimeModes(args[1]);
            CheckRecovery(args[0], args[1]+"-qol");
            CheckRuntimeInstall(args[0], args[1]+"-runtime");
            }
        }
        catch (Exception failure)
        {
            while (failure is TargetInvocationException && failure.InnerException != null) failure = failure.InnerException;
            error = failure.ToString();
        }
        if (args.Length >= 4) File.WriteAllText(args[2], new JavaScriptSerializer().Serialize(new {
            passed = error == null, role = "resolution-core", candidate_sha256 = candidateHash,
            checks_count = Checks.Count, checks = Checks, runtime_identities = RuntimeIdentities, error = error,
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
            "first actual transaction captures preexisting QOL and gameplay image: "+written.Message+" / "+new BeforeUseSnapshotService(root).Inspect().Reason);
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

    private static void CheckRuntimeModes(string outputRoot)
    {
        Directory.CreateDirectory(outputRoot);
        byte[] original = UnifiedPayload.Shared.ReadCanonical(UnifiedPayload.Shared.GetCanonical(false, null, false));
        string[] modes = { "1024x768", "1280x720", "1280x800", "1600x900", "1680x1050", "1920x1080", "1920x1200", "2560x1440", "2560x1600", "3840x2160" };
        var native = typeof(UnifiedPayload).Assembly.GetType("ZeusTweaker.QolRuntimePayload", true);
        int modeOffset = (int)native.GetField("InitialModeOffset", All).GetValue(null);
        foreach (bool zh in new[] { false, true }) foreach (string mode in modes)
        {
            var target = new UnifiedTargetState { Chinese = zh, Resolution = mode, KeyboardRemapping = true, CityExport = true,
                Animation = true, AnimationFreeze = true, CustomAdventure = true, EntityCapacity = true, Uncapped = true };
            byte[] image = Render(original, target); object state = Inspect(image);
            RuntimeIdentities.Add(new { chinese=zh,resolution=mode,sha256=Hash(image),bytes=image.Length,scope="both convenience flags, animation/freeze/uncapped/entity/adventure enabled" });
            Require(Get<bool>(state, "Supported") && Get<bool>(state, "RuntimeResolution") && Get<string>(state, "Resolution") == mode,
                "runtime full affected stack " + zh + "/" + mode + " " + Get<string>(state,"Message"));
            Require(Render(image, target).SequenceEqual(image), "runtime idempotent " + zh + "/" + mode);
            var pe=PeSectionService.Parse(image);var data=pe.Sections.Single(x=>x.Name==".zqold");
            Require(BitConverter.ToInt32(image,(int)data.PointerToRawData+modeOffset)==Array.IndexOf(modes,mode),"initial mode bound to exact metadata");
            byte[] bad=(byte[])image.Clone();bad[(int)data.PointerToRawData+modeOffset]^=1;
            Require(!Get<bool>(Inspect(bad),"Supported"),"forged runtime mode rejected");
            if(mode=="3840x2160")File.WriteAllBytes(Path.Combine(outputRoot,zh?"chinese-4k.exe":"english-4k.exe"),image);
        }
        Type qol=typeof(UnifiedPayload).Assembly.GetType("ZeusTweaker.QolCompatibility",true);
        byte[] old=(byte[])qol.GetMethod("AttachPreservingRevision",All).Invoke(null,new object[]{original,true,true,false,2,null});
        Require(Get<bool>(Inspect(old),"Supported") && Get<bool>(Inspect(old),"QolNeedsUpgrade"),"revision2 remains readable and upgradeable");
        Require(Render(old,new UnifiedTargetState()).SequenceEqual(original),"revision2 exact disable");
        byte[] priorBase=UnifiedPayload.Shared.ReadCanonical(UnifiedPayload.Shared.GetCanonical(false,"1920x1080",false));
        byte[] prior=(byte[])qol.GetMethod("AttachPreservingRevision",All).Invoke(null,new object[]{priorBase,false,false,false,4,"1920x1080"});
        Require(Get<bool>(Inspect(prior),"Supported")&&Get<bool>(Inspect(prior),"QolNeedsUpgrade"),"delivered revision4 remains strictly readable and upgradeable");
        byte[] upgraded=Render(prior,new UnifiedTargetState{Resolution="1920x1080"});
        Require(Get<bool>(Inspect(upgraded),"RuntimeResolution")&&!Get<bool>(Inspect(upgraded),"QolNeedsUpgrade")&&Get<string>(Inspect(upgraded),"Resolution")=="1920x1080","revision4 upgrade preserves prior initial identity");
        Require(Render(prior,new UnifiedTargetState()).SequenceEqual(original),"revision4 exact disable restores original");
    }
    private static void CheckRuntimeInstall(string models,string root)
    {
        Directory.CreateDirectory(root);
        foreach(string p in Directory.GetFiles(Path.Combine(models,"Model")))Put(root,"Model/"+Path.GetFileName(p),File.ReadAllBytes(p));
        foreach(var p in UnifiedPayload.Shared.Resources(false,null))Put(root,p.Key,p.Value);
        byte[] basis=UnifiedPayload.Shared.ReadCanonical(UnifiedPayload.Shared.GetCanonical(false,"1920x1080",false));
        Type qol=typeof(UnifiedPayload).Assembly.GetType("ZeusTweaker.QolCompatibility",true);
        byte[] before=(byte[])qol.GetMethod("AttachPreservingRevision",All).Invoke(null,new object[]{basis,false,false,false,4,"1920x1080"});Put(root,"Zeus.exe",before);
        const string legacy="d4d4fe0343077a50b77f11a3d1bae6f93dca07047b3532d5829519f32b7d54f4";
        byte[] legacyBytes=UnifiedPayload.Shared.ReadObject(legacy);Require(Hash(legacyBytes)==legacy,"legacy library rebuilt byte-exact from new shared material source");Put(root,"DATA/Zeus_FE_MainMenu.jpg",legacyBytes);
        byte[] inf=new byte[0x33c];inf[0x10]=3;Put(root,"Zeus.inf",inf);Put(root,"Zeus.res",new byte[]{1,2,3});
        var service=new UnifiedInstallerService(root);var target=new UnifiedTargetState{Resolution="1920x1080",KeyboardRemapping=true,CityExport=true};
        Require(service.Inspect().Supported&&service.Inspect().Warnings.Count==1&&service.Inspect().Warnings[0].Contains("\u5b8c\u6574\u65e7\u7248\u8d44\u6e90")&&service.Inspect().QolNeedsUpgrade,"previous revision4 and old shared Data are classified without unknown-resource warnings");
        var plan=service.Preview(target);Require(plan.CanApply,"upgrade delivered revision4 and shared resource preview: "+plan.Description+String.Join(";",plan.Warnings));
        Require(service.Apply(plan).Succeeded,"shared material upgrade commits");
        var shared=Directory.GetFiles(Path.Combine(root,"DATA")).ToDictionary(p=>Path.GetFileName(p),p=>Hash(File.ReadAllBytes(p)));
        Require(new BeforeUseSnapshotService(root).Inspect().CanRestore,"complete before-use snapshot remains available with unchanged managed path set");
        Require(service.Inspect().Supported && service.Inspect().Warnings.Count==0,"shared resources classified as one complete generation");
        foreach(string mode in new[]{"1280x720","1280x800","1600x900","1680x1050","1920x1080","1920x1200","2560x1440","2560x1600","3840x2160"})
        {target.Resolution=mode;plan=service.Preview(target);Require(plan.CanApply,"mode preview "+mode);var files=(System.Collections.IDictionary)typeof(UnifiedInstallPlan).GetField("Files",All).GetValue(plan);Require(!files.Keys.Cast<string>().Any(p=>p.StartsWith("DATA/",StringComparison.OrdinalIgnoreCase)),"no Data transition for mode "+mode);}
        target.Resolution="3840x2160";Require(service.Apply(service.Preview(target)).Succeeded,"initial mode change commits without replacing shared Data");
        Require(shared.All(p=>Hash(File.ReadAllBytes(Path.Combine(root,"DATA",p.Key)))==p.Value),"all Data bytes unchanged across applied mode change");
        byte[] image=File.ReadAllBytes(Path.Combine(root,"Zeus.exe"));image=ExecutablePatchService.CreateCombinedPlan(image,ExecutablePatchCatalog.ForEngGog(),new Dictionary<string,string>{{"map-desirability-maximum","enabled"}}).OutputBytes;Put(root,"Zeus.exe",image);
        var recovery=new UnifiedRecoveryService(new ZeusApplicationService(root,new PhysicalModelFileOperations(),new Stopped()));var keep=recovery.PrepareKeepLocalizationAndFixes();Require(keep.CanApply&&recovery.Apply(keep).Succeeded,"keep fixes recovery applies with runtime resolution");
        Require(Get<bool>(Inspect(File.ReadAllBytes(Path.Combine(root,"Zeus.exe"))),"RuntimeResolution"),"keep fixes preserves runtime resolution");
        var restore=new UnifiedRecoveryService(new ZeusApplicationService(root,new PhysicalModelFileOperations(),new Stopped()));var orig=restore.PrepareOriginal();Require(orig.CanApply&&restore.Apply(orig).Succeeded,"original recovery removes runtime and restores original Data");
        Require(UnifiedPayload.Shared.Resources(false,null).All(p=>Hash(File.ReadAllBytes(Path.Combine(root,p.Key)))==Hash(p.Value)),"original resource hashes restored");
        var snapshot=new BeforeUseSnapshotService(root);var back=snapshot.PreviewRestore();Require(back.CanApply&&snapshot.Apply(back).Succeeded,"before-use recovery restores historical shared-data installation");
        Require(File.ReadAllBytes(Path.Combine(root,"Zeus.exe")).SequenceEqual(before),"historical revision4 EXE restored exactly");
        Require(Hash(File.ReadAllBytes(Path.Combine(root,"DATA/Zeus_FE_MainMenu.jpg")))==legacy,"historical shared material bytes restored exactly");
        Require(File.ReadAllBytes(Path.Combine(root,"Zeus.res")).SequenceEqual(new byte[]{1,2,3}),"unmanaged game preference preserved by recovery");
    }

    private static void CheckNativeConfig(string models,string root)
    {
        foreach(string p in Directory.GetFiles(Path.Combine(models,"Model")))Put(root,"Model/"+Path.GetFileName(p),File.ReadAllBytes(p));
        foreach(var p in UnifiedPayload.Shared.Resources(false,null))Put(root,p.Key,p.Value);
        Put(root,"Zeus.exe",UnifiedPayload.Shared.ReadCanonical(UnifiedPayload.Shared.GetCanonical(false,null,false)));
        byte[] inf=new byte[0x33c];inf[0]=0x10;inf[0x10]=2;Put(root,"Zeus.inf",inf);
        var service=new UnifiedInstallerService(root);var target=new UnifiedTargetState{Resolution="1024x768"};
        var plan=service.Preview(target);Require(plan.CanApply,"new resolution toggle can enable from native 800");
        var files=(System.Collections.IDictionary)typeof(UnifiedInstallPlan).GetField("Files",All).GetValue(plan);
        Require(!files.Contains("Zeus.inf"),"native baseline enable leaves valid 800 preference unchanged");
        Require(service.Apply(plan).Succeeded&&File.ReadAllBytes(Path.Combine(root,"Zeus.inf")).SequenceEqual(inf),"actual enable preserves 800 game config");
        Require(service.Apply(service.Preview(new UnifiedTargetState())).Succeeded&&!Get<bool>(Inspect(File.ReadAllBytes(Path.Combine(root,"Zeus.exe"))),"RuntimeResolution"),"actual switch off removes runtime");
        Require(service.Apply(service.Preview(target)).Succeeded&&File.ReadAllBytes(Path.Combine(root,"Zeus.inf")).SequenceEqual(inf),"actual re-enable preserves native 800 config");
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
