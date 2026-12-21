using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;
using ZeusTweaker;

// Sparse real EXE + installer metadata. No game process or visible window.
internal static class UnifiedHandoffServiceProbe
{
    private static readonly List<string> Checks = new List<string>();
    private static int Main(string[] args)
    {
        string error = null;
        try
        {
            if (args.Length != 2 || Directory.Exists(args[0])) throw new ArgumentException("new-fixture-root report.json");
            Directory.CreateDirectory(args[0]);
            byte[] original = UnifiedPayload.Shared.ReadCanonical(UnifiedPayload.Shared.GetCanonical(false, null, false));
            File.WriteAllBytes(Path.Combine(args[0], "Zeus.exe"), original);
            var service = new UnifiedInstallerService(args[0]);
            var scan = service.Inspect();
            Check(scan.Supported && !scan.CustomAdventureConfigured && !scan.AnimationFreezeConfigured,
                "no metadata leaves both repair choices unconfigured");
            Check(!scan.State.CustomAdventure && !scan.State.AnimationFreeze,
                "defaults do not falsify actual executable state");
            Check(scan.DDrawKnown && !scan.State.DDraw, "absent ddraw is a known disabled state");
            string dllPath = Path.Combine(args[0], "ddraw.dll");
            File.WriteAllBytes(dllPath, new byte[] { 7, 11, 13 });
            scan = service.Inspect();
            Check(scan.Supported && !scan.DDrawKnown, "unknown ddraw stays distinct from disabled");
            var conflict = service.Preview(new UnifiedTargetState());
            Check(!conflict.CanApply && conflict.Conflicts.Contains("ddraw.dll"),
                "explicit disabling unknown ddraw still requires path approval");
            File.Delete(dllPath);
            string stateDirectory = Path.Combine(args[0], ".zeus-mod-installer");
            Directory.CreateDirectory(stateDirectory);
            string statePath = Path.Combine(stateDirectory, "state.json");
            File.WriteAllText(statePath, "{\"version\":1,\"target\":{\"custom_adventure\":false}}", new UTF8Encoding(false));
            scan = service.Inspect();
            Check(scan.Supported && scan.CustomAdventureConfigured && !scan.AnimationFreezeConfigured,
                "legacy partial metadata retains configured adventure and new freeze default separately");
            File.WriteAllText(statePath, "{\"version\":1,\"target\":{\"custom_adventure\":false,\"animation_freeze\":false}}", new UTF8Encoding(false));
            scan = service.Inspect();
            Check(scan.Supported && scan.CustomAdventureConfigured && scan.AnimationFreezeConfigured &&
                !scan.State.CustomAdventure && !scan.State.AnimationFreeze, "persisted false is configured, not missing");
            File.WriteAllText(statePath, "{\"version\":1,\"target\":{\"custom_adventure\":true,\"animation_freeze\":true}}", new UTF8Encoding(false));
            scan = service.Inspect();
            Check(scan.Supported && !scan.State.CustomAdventure && !scan.State.AnimationFreeze,
                "stale target metadata never overrides actual bytes");
            foreach (string malformed in new[] { "{\"animation_freeze\":\"false\"}", "{\"custom_adventure\":1}", "null" })
            {
                byte[] raw = Encoding.UTF8.GetBytes("{\"version\":1,\"target\":" + malformed + "}");
                File.WriteAllBytes(statePath, raw);
                Check(!service.Inspect().Supported, "invalid saved target rejected by inspection: " + malformed);
                Check(!service.Preview(new UnifiedTargetState()).CanApply,
                    "invalid saved target rejected by direct preview: " + malformed);
                Check(Hash(File.ReadAllBytes(statePath)) == Hash(raw) && Hash(File.ReadAllBytes(Path.Combine(args[0], "Zeus.exe"))) == Hash(original),
                    "rejected metadata preserves all existing bytes: " + malformed);
            }
        }
        catch (Exception failure) { error = failure.ToString(); }
        var report = new Dictionary<string, object> {
            { "passed", error == null }, { "failed", error == null ? 0 : 1 }, { "checks", Checks },
            { "candidate_sha256", Hash(File.ReadAllBytes(typeof(UnifiedInstallerService).Assembly.Location)) },
            { "error", error }, { "scope", "real sparse executable and state documents; no game or visible UI" }
        };
        File.WriteAllText(args[1], new JavaScriptSerializer().Serialize(report), new UTF8Encoding(false));
        Console.WriteLine(error == null ? "PASS " + Checks.Count + " handoff service checks" : error);
        return error == null ? 0 : 1;
    }
    private static void Check(bool passed, string description)
    { if (!passed) throw new InvalidOperationException(description); Checks.Add(description); }
    private static string Hash(byte[] raw)
    { using (var hash = SHA256.Create()) return BitConverter.ToString(hash.ComputeHash(raw)).Replace("-", "").ToLowerInvariant(); }
}
