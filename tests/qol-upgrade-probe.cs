using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using ZeusTweaker;

// export-old output-root report expected-DLL-sha
// verify old-root output-root report expected-DLL-sha
// ui-only old-image current-image report expected-DLL-sha (reuse fixed images)
// Run export-old against the actual prior DLL; verify against the current DLL.
internal static class QolUpgradeProbe
{
    const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
    static readonly Assembly Product = typeof(ZeusApplicationService).Assembly;
    static readonly List<object> Checks = new List<object>(), Files = new List<object>();
    static readonly List<object> Diagnostics = new List<object>();
    static readonly JavaScriptSerializer Json = new JavaScriptSerializer();
    static string candidate;

    [STAThread] static int Main(string[] args)
    {
        string error = null, report = args.Length >= 4 ? args[args.Length - 2] : "qol-upgrade-error.json";
        try
        {
            Require(args.Length == (args[0] == "export-old" ? 4 : 5), "argument count");
            candidate = Hash(File.ReadAllBytes(Product.Location));
            Require(candidate == args[args.Length - 1], "actual loaded assembly identity");
            string output = args[0] == "export-old" ? args[1] : args[2];
            if (args[0] != "ui-only")
            {
                if (Directory.Exists(output)) throw new IOException("Use a new isolated output directory");
                Directory.CreateDirectory(output);
            }
            if (args[0] == "export-old") ExportOld(output);
            else
            {
                Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
                Control.CheckForIllegalCrossThreadCalls = true;
                if (args[0] == "ui-only") CheckUi(File.ReadAllBytes(args[1]), File.ReadAllBytes(args[2]));
                else Verify(args[1], output);
            }
        }
        catch (Exception e) { error = Unwrap(e).ToString(); }
        File.WriteAllText(report, Json.Serialize(new {
            passed = error == null, role = "qol-upgrade", candidate_sha256 = candidate,
            checks_count = Checks.Count, checks = Checks, exported_files = Files, diagnostics = Diagnostics, error = error,
            scope = "Actual prior/current DLL outputs, strict v1/v2 identification and full-byte removal, independent options, modifier-only preservation, corrupt-byte rejection and hidden upgrade controls. No game/native execution or target writes."
        }), new UTF8Encoding(false));
        Console.WriteLine((error == null ? "PASS" : "FAIL") + " QOL upgrade " + Checks.Count);
        if (error != null) Console.Error.WriteLine(error);
        return error == null ? 0 : 1;
    }

    static void ExportOld(string output)
    {
        byte[] original = UnifiedPayload.Shared.ReadCanonical(UnifiedPayload.Shared.GetCanonical(false, null, false));
        Require(Hash(original) == ExecutablePatchCatalog.EngGogBaselineSha256, "fixed canonical GOG input");
        foreach (bool chinese in new[] { false, true })
        {
            string language = chinese ? "chinese" : "english";
            byte[] basis = Render(original, Target(chinese, 0));
            basis = Apply(basis, chinese, "load-pause-after-load", "enabled");
            Put(output, "base-" + language + ".bin", basis);
            foreach (int flags in new[] { 1, 2, 3 })
            {
                byte[] legacy = Render(basis, Target(chinese, flags));
                Require(Revision(legacy, "QolRuntimePayload") == 1, "prior actual DLL generates v1 " + language + flags);
                Put(output, "legacy-" + language + "-" + flags + ".bin", legacy);
            }
        }
        File.WriteAllText(Path.Combine(output, "export-manifest.json"), Json.Serialize(new { candidate_sha256 = candidate, files = Files }), new UTF8Encoding(false));
    }

    static void Verify(string oldRoot, string output)
    {
        var manifest = (Dictionary<string, object>)Json.DeserializeObject(File.ReadAllText(Path.Combine(oldRoot, "export-manifest.json")));
        var fixtures = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        foreach (Dictionary<string, object> row in (object[])manifest["files"])
        {
            string name = (string)row["name"];
            if (Path.GetFileName(name) != name || fixtures.ContainsKey(name)) throw new InvalidDataException("Invalid prior fixture name");
            byte[] bytes = File.ReadAllBytes(Path.Combine(oldRoot, name));
            Require(bytes.Length == Convert.ToInt32(row["bytes"]) && Hash(bytes) == (string)row["sha256"], "prior DLL fixture identity " + name);
            fixtures.Add(name, bytes);
        }
        Require(fixtures.Count == 8, "two prior bases and six independently enabled outputs");
        foreach (bool chinese in new[] { false, true })
        {
            string language = chinese ? "chinese" : "english"; byte[] basis = fixtures["base-" + language + ".bin"];
            foreach (int flags in new[] { 1, 2, 3 })
            {
                string label = language + "-" + flags; byte[] old = fixtures["legacy-" + label + ".bin"];
                Require(State(old, chinese, flags, true) && Revision(old, "QolRuntimePayloadV1") == 1, "exact v1 recognized with upgrade flag " + label);
                Require(Render(old, Target(chinese, 0)).SequenceEqual(basis), "v1 disable restores exact prior inner image " + label);
                byte[] upgraded = Render(old, Target(chinese, flags));
                Require(State(upgraded, chinese, flags, false) && Revision(upgraded, "QolRuntimePayload") == 2 && !upgraded.SequenceEqual(old),
                    "explicit render upgrades while preserving independent switches " + label);
                Require(Render(upgraded, Target(chinese, flags)).SequenceEqual(upgraded), "v2 repeat render is byte identical " + label);
                Require(Render(upgraded, Target(chinese, 0)).SequenceEqual(basis), "v2 disable restores exact prior inner image " + label);
                Require(ExecutablePatchService.InspectBytes(upgraded, Catalog(chinese)).StateFor("load-pause-after-load") == ExecutablePatchState.Applied,
                    "upgrade preserves previous new-adventure pause fix " + label);
                Put(output, "current-" + label + ".bin", upgraded);
            }
        }
        byte[] oldBoth = fixtures["legacy-english-3.bin"];
        byte[] changed = Apply(oldBoth, false, "map-desirability-maximum", "enabled");
        Require(State(changed, false, 3, true) && Revision(changed, "QolRuntimePayloadV1") == 1,
            "modifier-only transaction preserves legacy QOL revision and flags");
        Require(Apply(changed, false, "map-desirability-maximum", "original").SequenceEqual(oldBoth),
            "modifier-only enable/disable returns exact prior v1 bytes");
        byte[] currentBoth = File.ReadAllBytes(Path.Combine(output, "current-english-3.bin"));
        foreach (int flags in new[] { 1, 2 })
            Require(State(Render(currentBoth, Target(false, flags)), false, flags, false), "turning off one current feature preserves the other " + flags);
        RejectUnknown(oldBoth, "QolRuntimePayloadV1", "v1");
        RejectUnknown(currentBoth, "QolRuntimePayload", "v2");
        byte[] mixed = (byte[])oldBoth.Clone();
        object[] priorHooks = ((Array)Type("QolRuntimePayloadV1").GetField("Hooks", All).GetValue(null)).Cast<object>().ToArray();
        object hook = ((Array)Type("QolRuntimePayload").GetField("Hooks", All).GetValue(null)).Cast<object>().First(h =>
            !((byte[])Field(h,"PatchedBytes")).SequenceEqual((byte[])Field(priorHooks.Single(p =>
                (uint)Field(p,"Address") == (uint)Field(h,"Address")),"PatchedBytes")));
        byte[] patched = (byte[])Field(hook, "PatchedBytes");
        Buffer.BlockCopy(patched, 0, mixed, Offset(mixed, (uint)Field(hook, "Address")), patched.Length);
        Require(!mixed.SequenceEqual(oldBoth), "mixed-generation corruption actually changes an existing hook");
        Rejected(mixed, "v1 payload with a changed v2 hook is not softly repaired");
        CheckUi(oldBoth, currentBoth);
    }

    static void RejectUnknown(byte[] image, string payloadName, string revision)
    {
        PeImageInfo pe = PeSectionService.Parse(image);
        var code = pe.Sections.Single(s => s.Name == ".zqolc");
        var data = pe.Sections.Single(s => s.Name == ".zqold");
        int metadata = Metadata(image, payloadName);
        foreach (var change in new[] {
            new KeyValuePair<string,int>("code", (int)code.PointerToRawData),
            new KeyValuePair<string,int>("initial data", (int)data.PointerToRawData),
            new KeyValuePair<string,int>("padding", image.Length - 1),
            new KeyValuePair<string,int>("permissions", pe.SectionTableOffset + (pe.Sections.Count - 1)*40 + 36),
            new KeyValuePair<string,int>("full predecessor hash", metadata + 40),
            new KeyValuePair<string,int>("reserved metadata", metadata + 36),
            new KeyValuePair<string,int>("unmanaged inner byte", 0x500) })
        {
            byte[] altered = (byte[])image.Clone(); altered[change.Value] ^= 0x40;
            Rejected(altered, revision + " unknown " + change.Key + " rejected");
        }
        byte[] version = (byte[])image.Clone(); Buffer.BlockCopy(BitConverter.GetBytes(77),0,version,metadata+8,4);
        Rejected(version, revision + " unknown metadata version rejected");
        byte[] truncated = image.Take(image.Length-1).ToArray(); Rejected(truncated, revision + " incomplete section rejected");
        byte[] overlay = image.Concat(new byte[] { 0 }).ToArray(); Rejected(overlay, revision + " unknown overlay rejected");
    }

    static void CheckUi(byte[] old, byte[] current)
    {
        var files = new RejectFiles(); var app = new ZeusApplicationService(Path.Combine(Path.GetTempPath(), "qol-upgrade-unused"), files, new NoGame());
        object pending = Property(app, "PendingChanges");
        using (var owner = (Form)New("MainForm", new object[] { null }))
        using (var host = new Form())
        using (var page = (Control)New("UnifiedLocalizationPage", owner, app.TargetDirectory, null, null))
        {
            host.Controls.Add(page); host.ClientSize = new Size(1000,800); Pump(host);
            var inspection = Installation(old);
            page.GetType().GetField("inspection", All).SetValue(page, inspection);
            Call(page, "BindPendingChanges", pending); Call(page, "UpdateButtonState"); Pump(host);
            Button upgrade = (Button)Find(page, "UpgradeQolRuntime");
            RecordUi("observed",page,pending,upgrade);
            Require(OwnVisible(upgrade) && upgrade.Enabled && !(bool)Property(pending, "HasChanges"), "observing exact old layer shows upgrade without modifying files/drafts");
            Click(upgrade); Pump(host);
            Require((bool)Call(pending, "HasInstallationFieldTarget", "KeyboardRemapping") && (bool)Call(pending, "HasInstallationFieldTarget", "CityExport") &&
                !upgrade.Enabled && upgrade.Text == "修复已加入待执行", "upgrade button stages same-value enabled flags and prevents duplicate request");
            Call(pending, "DiscardAll"); Pump(host);
            RecordUi("after-discard",page,pending,upgrade);
            Require(!(bool)Property(pending, "HasChanges") && OwnVisible(upgrade) && upgrade.Enabled, "discard re-enables explicit legacy update");
            Click((Button)Find(page, "UnifiedKeyboardRemappingToggle")); Pump(host);
            RecordUi("after-keyboard-click",page,pending,upgrade);
            Click((Button)Find(page, "UnifiedCityExportToggle")); Pump(host);
            RecordUi("after-export-click",page,pending,upgrade);
            var target = (UnifiedTargetState)Property(pending, "InstallationTarget");
            Require(!target.KeyboardRemapping && !target.CityExport && !OwnVisible(upgrade), "both off hides upgrade and keeps explicit disable draft");
            Call(pending, "DiscardAll");
            foreach (int width in new[] { 460, 1480 })
            {
                host.ClientSize = new Size(width+60,800); Call(page,"ResizeContent",width); Pump(host);
                Require(upgrade.Width >= upgrade.GetPreferredSize(Size.Empty).Width && upgrade.Height >= upgrade.GetPreferredSize(Size.Empty).Height &&
                    upgrade.Right <= upgrade.Parent.ClientSize.Width, "upgrade button fits width " + width);
            }
            page.GetType().GetField("inspection",All).SetValue(page,Installation(current));
            Call(page,"BindPendingChanges",pending); Call(page,"UpdateButtonState"); Pump(host);
            Require(!OwnVisible(upgrade) && !(bool)Property(pending,"HasChanges"), "current layer hides upgrade and observation remains read only");
            Control ddraw = Find(page,"FeatureRowDDraw");
            Require(((Label)Field(ddraw,"notice")).Text == "使用游戏目录cnc-ddraw config.exe切换显示模式。", "DDraw mode-selection notice appears on actual feature row");
            Require(files.Calls == 0 && !host.Visible && !owner.Visible, "hidden UI never touches target files or displays a window");
        }
        CheckInitialKnownToggles();
    }

    static void CheckInitialKnownToggles()
    {
        var files=new RejectFiles(); var app=new ZeusApplicationService(Path.Combine(Path.GetTempPath(),"qol-upgrade-known-unused"),files,new NoGame());
        object pending=Property(app,"PendingChanges");
        using(var owner=(Form)New("MainForm",new object[]{null}))
        using(var host=new Form())
        using(var page=(Control)New("UnifiedLocalizationPage",owner,app.TargetDirectory,null,null))
        {
            host.Controls.Add(page); host.ClientSize=new Size(1000,800); Pump(host);
            var inspection=new UnifiedInstallInspection();
            Set(inspection,"Supported",true);Set(inspection,"DDrawKnown",true);Set(inspection,"QolNeedsUpgrade",true);
            Set(inspection,"State",new UnifiedTargetState { Chinese=true,Animation=true,DDraw=true,Uncapped=true,
                EntityCapacity=true,CustomAdventure=true,AnimationFreeze=true,KeyboardRemapping=true,CityExport=true });
            page.GetType().GetField("inspection",All).SetValue(page,inspection);
            Call(page,"BindPendingChanges",pending);Call(page,"UpdateButtonState");Pump(host);
            foreach(string id in new[]{"Chinese","Animation","DDraw","Uncapped","EntityCapacity","CustomAdventure","AnimationFreeze","KeyboardRemapping","CityExport"})
                Require(((CheckBox)Find(page,"Unified"+id)).CheckState==CheckState.Checked,"first observation resolves known enabled source "+id);
            Require(((CheckBox)Find(page,"UnifiedAnimationRepair")).CheckState==CheckState.Checked && !(bool)Property(pending,"HasChanges"),
                "combined animation observation is checked and creates no draft");
            foreach(string id in new[]{"Chinese","DDraw","Uncapped","EntityCapacity","CustomAdventure","KeyboardRemapping","CityExport","AnimationRepair"})
            {
                Click((Button)Find(page,"Unified"+id+"Toggle"));Pump(host);
                object target=Property(pending,"InstallationTarget");
                string[] fields=id=="AnimationRepair"?new[]{"Animation","AnimationFreeze"}:new[]{id};
                Require(((CheckBox)Find(page,"Unified"+id)).CheckState==CheckState.Unchecked && fields.All(field=>
                    !(bool)Property(target,field)&&(bool)Call(pending,"HasInstallationFieldTarget",field)),
                    "first click stages known enabled feature off "+id);
                Call(pending,"DiscardAll");Pump(host);
            }
            Set(inspection,"DDrawKnown",false);Call(page,"BindPendingChanges",pending);Pump(host);
            Require(((CheckBox)Find(page,"UnifiedDDraw")).CheckState==CheckState.Indeterminate && !(bool)Property(pending,"HasChanges"),
                "unknown DDraw retains indeterminate state without implicit draft");
            Click((Button)Find(page,"UnifiedDDrawToggle"));Pump(host);
            Require(((CheckBox)Find(page,"UnifiedDDraw")).CheckState==CheckState.Checked &&
                (bool)Call(pending,"HasInstallationFieldTarget","DDraw"),"unknown DDraw first click remains an explicit enabled target");
            Require(files.Calls==0&&!host.Visible&&!owner.Visible,"known and unknown state checks remain hidden and read only");
        }
    }

    static void RecordUi(string phase,Control page,object pending,Button upgrade)
    {
        var key=(CheckBox)Field(page,"keyboardRemapping"); var export=(CheckBox)Field(page,"cityExport");
        var target=(UnifiedTargetState)Property(pending,"InstallationTarget");
        Diagnostics.Add(new { phase=phase,
            keyboard=new { check_state=key.CheckState.ToString(),@checked=key.Checked,enabled=key.Enabled,
                button_enabled=Find(page,"UnifiedKeyboardRemappingToggle").Enabled,button_text=Find(page,"UnifiedKeyboardRemappingToggle").Text },
            city_export=new { check_state=export.CheckState.ToString(),@checked=export.Checked,enabled=export.Enabled,
                button_enabled=Find(page,"UnifiedCityExportToggle").Enabled,button_text=Find(page,"UnifiedCityExportToggle").Text },
            target_keyboard=target.KeyboardRemapping,target_city_export=target.CityExport,
            pending_keyboard=Call(pending,"HasInstallationFieldTarget","KeyboardRemapping"),
            pending_city_export=Call(pending,"HasInstallationFieldTarget","CityExport"),
            upgrade_visible=OwnVisible(upgrade),upgrade_enabled=upgrade.Enabled,upgrade_text=upgrade.Text,
            reading_choices=Field(page,"readingChoices") });
    }

    static UnifiedInstallInspection Installation(byte[] bytes)
    {
        object seen = Inspect(bytes); var result = new UnifiedInstallInspection();
        Set(result,"Supported",Get<bool>(seen,"Supported")); Set(result,"QolNeedsUpgrade",Get<bool>(seen,"QolNeedsUpgrade"));
        Set(result,"State",new UnifiedTargetState { Chinese=Get<bool>(seen,"Chinese"), KeyboardRemapping=Get<bool>(seen,"KeyboardRemapping"), CityExport=Get<bool>(seen,"CityExport") });
        Set(result,"DDrawKnown",true); return result;
    }
    static bool State(byte[] b, bool chinese, int flags, bool upgrade)
    { object s=Inspect(b); return Get<bool>(s,"Supported") && Get<bool>(s,"Chinese")==chinese && Get<bool>(s,"KeyboardRemapping")==((flags&1)!=0) && Get<bool>(s,"CityExport")==((flags&2)!=0) && Get<bool>(s,"QolNeedsUpgrade")==upgrade; }
    static int Metadata(byte[] b,string name)
    { int size=((byte[])Type(name).GetField("CodeBytes",All).GetValue(null)).Length;return (int)PeSectionService.Parse(b).Sections.Single(s=>s.Name==".zqolc").PointerToRawData+(size+15)/16*16; }
    static int Revision(byte[] b,string name) { return BitConverter.ToInt32(b,Metadata(b,name)+8); }
    static int Offset(byte[] b,uint va) { uint rva=va-0x400000;return (int)PeSectionService.Parse(b).Sections.Single(s=>s.ContainsRvaInRawData(rva)).RvaToFileOffset(rva); }
    static void Rejected(byte[] bytes,string name)
    {
        bool rejected=false;
        try { Render(bytes,Target(false,3)); } catch(Exception e) { if(Unwrap(e) is InvalidDataException) rejected=true;else throw; }
        Require(!Get<bool>(Inspect(bytes),"Supported") && rejected,name);
    }
    static Type Type(string name) { return Product.GetType("ZeusTweaker."+name,true); }
    static object New(string name,params object[] args) { return Activator.CreateInstance(Type(name),All,null,args,null); }
    static object Call(object value,string name,params object[] args) { return value.GetType().GetMethod(name,All).Invoke(value,args); }
    static object Field(object value,string name) { return value.GetType().GetField(name,All).GetValue(value); }
    static object Property(object value,string name) { return value.GetType().GetProperty(name,All).GetValue(value,null); }
    static T Get<T>(object value,string name) { return (T)Property(value,name); }
    static void Set(object value,string name,object item) { value.GetType().GetProperty(name,All).SetValue(value,item,null); }
    static byte[] Render(byte[] bytes,UnifiedTargetState target) { return (byte[])Type("UnifiedExecutableCore").GetMethod("Render",All).Invoke(null,new object[]{bytes,target}); }
    static object Inspect(byte[] bytes) { return Type("UnifiedExecutableCore").GetMethod("Inspect",All).Invoke(null,new object[]{bytes}); }
    static UnifiedTargetState Target(bool chinese,int flags) { return new UnifiedTargetState { Chinese=chinese,KeyboardRemapping=(flags&1)!=0,CityExport=(flags&2)!=0 }; }
    static ExecutablePatchCatalog Catalog(bool chinese) { return chinese?ExecutablePatchCatalog.ForChineseCompact():ExecutablePatchCatalog.ForEngGog(); }
    static byte[] Apply(byte[] bytes,bool chinese,string id,string value) { return ExecutablePatchService.CreateCombinedPlan(bytes,Catalog(chinese),new Dictionary<string,string>{{id,value}}).OutputBytes; }
    static void Put(string root,string name,byte[] bytes) { File.WriteAllBytes(Path.Combine(root,name),bytes);Files.Add(new{name=name,bytes=bytes.Length,sha256=Hash(bytes)}); }
    static string Hash(byte[] bytes) { using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-","").ToLowerInvariant(); }
    static void Require(bool value,string name) { Checks.Add(new{name=name,passed=value});if(!value)throw new InvalidDataException(name); }
    static Exception Unwrap(Exception e) { while(e is TargetInvocationException && e.InnerException!=null)e=e.InnerException;return e; }
    static Control Find(Control parent,string name) { return parent.Name==name?parent:parent.Controls.Find(name,true).SingleOrDefault(); }
    static bool OwnVisible(Control value) { return (bool)typeof(Control).GetMethod("GetState",All).Invoke(value,new object[]{2}); }
    static void Pump(Control value) { IntPtr handle=value.Handle;foreach(Control c in value.Controls)Pump(c);value.PerformLayout();Application.DoEvents(); }
    static void Click(Button button) { typeof(Button).GetMethod("OnClick",All).Invoke(button,new object[]{EventArgs.Empty}); }
    sealed class NoGame:IGameProcessInspector { public bool IsRunning(string p){return false;} }
    sealed class RejectFiles:IModelFileOperations
    {
        internal int Calls;void Reject(){Calls++;throw new InvalidOperationException("Unexpected target IO");}
        public bool FileExists(string p){Reject();return false;}public byte[] ReadAllBytes(string p){Reject();return null;}
        public void WriteAllBytes(string p,byte[] b){Reject();}public void WriteAllText(string p,string s){Reject();}
        public void CreateDirectory(string p){Reject();}public void DeleteFile(string p){Reject();}
        public bool ReplaceContentsIfUnchanged(string p,string h,string t,byte[] b){Reject();return false;}
    }
}
