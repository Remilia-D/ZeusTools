using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;
using ZeusTweaker;

// Sparse isolated fixture only. args: model-reference NEW-root report.json candidate-SHA
internal static class AnimationRepairFlowProbe
{
    const BindingFlags Any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    static readonly Assembly Product = typeof(ZeusApplicationService).Assembly;
    static readonly List<string> Checks = new List<string>();
    static readonly FieldInfo Fault = typeof(UnifiedInstallationTransaction).GetField("FaultForTesting", BindingFlags.Static | BindingFlags.NonPublic);
    static int Main(string[] args)
    {
        Exception error = null; string candidate = null;
        try
        {
            if (args.Length != 4 || Directory.Exists(args[1])) throw new ArgumentException("model-reference NEW-root report hash");
            candidate = Hash(File.ReadAllBytes(Product.Location)); Check(candidate == args[3], "actual candidate identity");
            Run(CreateFixture(args[0], args[1]));
        }
        catch (Exception e) { while(e is TargetInvocationException && e.InnerException != null) e=e.InnerException; error=e; }
        finally { Fault.SetValue(null, null); }
        if (args.Length == 4) File.WriteAllText(args[2], new JavaScriptSerializer().Serialize(new { passed=error==null, candidate_sha256=candidate,
            checks_count=Checks.Count, checks=Checks, error=error==null?null:error.ToString(), scope="Merged animation staging, actual preview/apply/rollback/initial restore on sparse files; no full game, launch or visible UI" }), new UTF8Encoding(false));
        Console.WriteLine(error==null?"PASS animation flow "+Checks.Count:error.ToString()); return error==null?0:1;
    }
    static void Run(string root)
    {
        byte[] canonical=UnifiedPayload.Shared.ReadCanonical(UnifiedPayload.Shared.GetCanonical(false,null,false));
        Type core=Product.GetType("ZeusTweaker.UnifiedExecutableCore");
        byte[] before=(byte[])core.GetMethod("Render").Invoke(null,new object[]{canonical,new UnifiedTargetState{Animation=true,Uncapped=true}});
        Put(root,"Zeus.exe",before);
        var app=new ZeusApplicationService(root); object pending=Get(app,"PendingChanges"); Call(pending,"RefreshObservedState");
        string baseline=ContentHash(root);
        Call(pending,"StageAnimationRepairs",true);
        Check(ContentHash(root)==baseline && ((UnifiedTargetState)Get(pending,"InstallationTarget")).Uncapped,"merged staging preserves files and unrelated applied setting");
        object plan=Call(pending,"Preview",(object)null);
        Check((bool)Get(plan,"CanApply") && ContentHash(root)==baseline,"merged preview passes and remains read-only");
        Fault.SetValue(null,new Action<string,string>((phase,path)=>{if(phase=="after_write" && path=="Zeus.exe")throw new IOException("injected merged-animation failure");}));
        var failed=(UnifiedOperationResult)Call(pending,"Apply",plan);Fault.SetValue(null,null);
        Check(!failed.Succeeded && ContentHash(root)==baseline && (bool)Get(pending,"HasChanges") && !new UnifiedInstallerService(root).Inspect().NeedsRecovery && Hash(File.ReadAllBytes(Path.Combine(root,".zeus-mod-installer/initial/files/Zeus.exe")))==Hash(before),"failed combined write rolls back exact partial starting state and keeps draft: " + failed.Message);
        plan=Call(pending,"Preview",(object)null);int exeWrites=0;
        Fault.SetValue(null,new Action<string,string>((phase,path)=>{if(phase=="after_write" && path=="Zeus.exe")exeWrites++;}));
        var success=(UnifiedOperationResult)Call(pending,"Apply",plan);Fault.SetValue(null,null);
        var installer=new UnifiedInstallerService(root);var observed=installer.Inspect();
        Check(success.Succeeded && exeWrites==1 && observed.State.Animation && observed.State.AnimationFreeze && observed.State.Uncapped && !(bool)Get(pending,"HasChanges"),"both repairs applied with one executable write and exact re-read");
        Call(pending,"RefreshObservedState"); // MainForm reinspects after every successful commit.
        Call(pending,"StageAnimationRepairs",false);plan=Call(pending,"Preview",(object)null);
        Check((bool)Get(plan,"CanApply"),"combined disable previews successfully");
        success=(UnifiedOperationResult)Call(pending,"Apply",plan);observed=installer.Inspect();
        Check(success.Succeeded && !observed.State.Animation && !observed.State.AnimationFreeze && observed.State.Uncapped,"combined disable removes only the two animation repairs");
        Call(pending,"RefreshObservedState");
        Call(pending,"StageAnimationRepairs",false);
        Check(!(bool)Get(pending,"HasChanges"),"reselecting disabled state is a no-op");
        var restore=installer.PreviewRestoreInitial();
        Check(restore.CanApply && installer.Apply(restore).Succeeded && Hash(File.ReadAllBytes(Path.Combine(root,"Zeus.exe")))==Hash(before),"initial restore retains original partial animation snapshot byte for byte");
    }
    static string CreateFixture(string source,string root)
    {
        Directory.CreateDirectory(root);
        byte[] manifest=File.ReadAllBytes(Path.Combine(source,"source-manifest.json"));
        object[] rows=(object[])new JavaScriptSerializer().DeserializeObject(Encoding.UTF8.GetString(manifest).TrimStart('\ufeff'));
        foreach(Dictionary<string,object> row in rows)
        {
            string path=(string)row["path"];
            if(!path.StartsWith("Model/",StringComparison.Ordinal)||path.Contains(".."))throw new InvalidDataException("fixture path");
            byte[] bytes=File.ReadAllBytes(Path.Combine(source,path));
            if(bytes.Length!=Convert.ToInt32(row["bytes"])||Hash(bytes)!=(string)row["sha256"])throw new InvalidDataException(path);
            Put(root,path,bytes);
        }
        foreach(var resource in UnifiedPayload.Shared.Resources(false,null))Put(root,resource.Key,resource.Value);
        return root;
    }
    static object Get(object value,string name){return value.GetType().GetProperty(name,Any).GetValue(value,null);}
    static object Call(object value,string name,params object[] args){return value.GetType().GetMethod(name,Any).Invoke(value,args);}
    static string Hash(byte[] bytes){using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-","").ToLowerInvariant();}
    static void Put(string root,string path,byte[] bytes){string file=Path.Combine(root,path);Directory.CreateDirectory(Path.GetDirectoryName(file));File.WriteAllBytes(file,bytes);}
    static string ContentHash(string root){return String.Join("\n",Directory.GetFiles(root,"*",SearchOption.AllDirectories).Where(p=>!p.Contains(".zeus-mod-installer") && !p.EndsWith(".zeus-tools.transaction.lock",StringComparison.Ordinal)).OrderBy(p=>p,StringComparer.Ordinal).Select(p=>p.Substring(root.Length)+":"+Hash(File.ReadAllBytes(p))).ToArray());}
    static void Check(bool ok,string name){if(!ok)throw new InvalidDataException(name);Checks.Add(name);}
}
