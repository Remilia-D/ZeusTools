using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;

// Compile this probe separately and pass the actual candidate EXE as argv[0].
// It never invokes Program.Main, a window or any game process.
internal static class UnifiedCoreProbe
{
    private static readonly List<Dictionary<string, object>> Checks = new List<Dictionary<string, object>>();
    private static readonly List<Dictionary<string, object>> Cases = new List<Dictionary<string, object>>();
    private static Type coreType, targetType;
    private static MethodInfo inspectMethod, renderMethod;
    private static int failed;

    private static int Main(string[] args)
    {
        if (args.Length != 3 && (args.Length != 4 || args[3] != "smoke")) throw new ArgumentException("candidate.exe offline-input-directory report.json [smoke]");
        string candidatePath = Path.GetFullPath(args[0]);
        string inputsRoot = Path.GetFullPath(args[1]);
        string reportPath = Path.GetFullPath(args[2]);
        string candidateHash = Hash(File.ReadAllBytes(candidatePath));
        var serializer = new JavaScriptSerializer { MaxJsonLength = 32 * 1024 * 1024 };
        try
        {
            Assembly assembly = Assembly.LoadFrom(candidatePath);
            coreType = assembly.GetType("ZeusTweaker.UnifiedExecutableCore", true);
            targetType = assembly.GetType("ZeusTweaker.UnifiedTargetState", true);
            inspectMethod = coreType.GetMethod("Inspect", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            renderMethod = coreType.GetMethod("Render", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            if (inspectMethod == null || renderMethod == null) throw new InvalidDataException("Candidate lacks core API");
            string manifestPath = Path.Combine(inputsRoot, "expectations.json");
            byte[] manifestBytes = File.ReadAllBytes(manifestPath);
            var manifest = Obj(serializer.DeserializeObject(Encoding.UTF8.GetString(manifestBytes)));
            Check("reference schema", manifest.ContainsKey("schema") && Convert.ToInt32(manifest["schema"], CultureInfo.InvariantCulture) == 1,
                "Expectations are produced offline by the original installer runtime");
            var inputBytes = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
            foreach (var pair in Obj(manifest["inputs"]))
            {
                string inputPath = Path.GetFullPath(Path.Combine(inputsRoot, pair.Key));
                if (!inputPath.StartsWith(inputsRoot.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar,
                    StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Input escaped fixture directory");
                byte[] bytes = File.ReadAllBytes(inputPath);
                var identity = Obj(pair.Value);
                string fixtureHash = Hash(bytes);
                bool known = bytes.Length == Convert.ToInt32(identity["bytes"], CultureInfo.InvariantCulture) &&
                    fixtureHash == Convert.ToString(identity["sha256"], CultureInfo.InvariantCulture);
                Check(pair.Key + ": actual fixture identity", known, fixtureHash);
                if (!known) throw new InvalidDataException("Fixture identity mismatch: " + pair.Key);
                inputBytes.Add(inputPath, bytes);
            }
            byte[] firstInput = null, layeredOutput = null;
            object firstTarget = null;
            IEnumerable<object> entries = (object[])manifest["cases"];
            if (args.Length == 4) entries = entries.Take(6);
            foreach (object entry in entries)
            {
                var item = Obj(entry);
                string name = Convert.ToString(item["name"], CultureInfo.InvariantCulture);
                string relative = Convert.ToString(item["input"], CultureInfo.InvariantCulture);
                string path = Path.GetFullPath(Path.Combine(inputsRoot, relative));
                if (!path.StartsWith(inputsRoot.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar,
                    StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Input escaped fixture directory");
                byte[] input;
                if (!inputBytes.TryGetValue(path, out input)) throw new InvalidDataException("Case input has no fixed identity: " + relative);
                string beforeHash = Hash(input);
                var targetValues = Obj(item["target"]);
                object target = NewTarget(targetValues);
                var result = new Dictionary<string, object> { { "name", name }, { "input_sha256", beforeHash } };
                Cases.Add(result);
                try
                {
                    object state = Inspect(input);
                    bool supported = Bool(state, "Supported");
                    Check(name + ": input recognized", supported, Text(state, "Message"));
                    if (!supported) continue;
                    byte[] output = Render(input, target);
                    string outputHash = Hash(output);
                    result["output_sha256"] = outputHash;
                    string expectedHash = Convert.ToString(item["expected_sha256"], CultureInfo.InvariantCulture);
                    Check(name + ": original-runtime byte equality", outputHash == expectedHash,
                        "expected=" + expectedHash + "; actual=" + outputHash);
                    Check(name + ": input immutable", beforeHash == Hash(input), beforeHash);
                    object after = Inspect(output);
                    Check(name + ": output recognized", Bool(after, "Supported"), Text(after, "Message"));
                    if (!Bool(after, "Supported")) continue;
                    var mismatches = new List<string>();
                    foreach (string flag in new[] { "Chinese", "Animation", "Uncapped", "EntityCapacity", "CustomAdventure", "AnimationFreeze" })
                        if (Bool(after, flag) != Convert.ToBoolean(targetValues[flag], CultureInfo.InvariantCulture)) mismatches.Add(flag);
                    string expectedResolution = Resolution(targetValues.ContainsKey("Resolution") ? targetValues["Resolution"] : null);
                    if (Resolution(Get(after, "Resolution")) != expectedResolution) mismatches.Add("Resolution");
                    if (Bool(after, "TextBounds") != Convert.ToBoolean(targetValues["Chinese"], CultureInfo.InvariantCulture)) mismatches.Add("TextBounds");
                    if (Bool(after, "Full4k") != (expectedResolution == "3840x2160")) mismatches.Add("Full4k");
                    if (Bool(after, "LegacyFps60")) mismatches.Add("LegacyFps60");
                    Check(name + ": target state", mismatches.Count == 0, String.Join(",", mismatches.ToArray()));
                    if (item.ContainsKey("expected_features"))
                    {
                        Dictionary<string, string> expectedFeatures = FeatureMap(Obj(item["expected_features"]));
                        Dictionary<string, string> actualFeatures = FeatureMap((IDictionary)Get(after, "FeatureVariants"));
                        bool equal = expectedFeatures.Count == actualFeatures.Count && expectedFeatures.All(pair =>
                            actualFeatures.ContainsKey(pair.Key) && actualFeatures[pair.Key] == pair.Value);
                        result["active_features"] = actualFeatures.Count;
                        Check(name + ": modifier choices", equal,
                            "expected active=" + expectedFeatures.Count + "; actual active=" + actualFeatures.Count +
                            (equal ? "" : "; actual=" + serializer.Serialize(actualFeatures)));
                    }
                    if (firstInput == null) { firstInput = input; firstTarget = target; }
                    if (layeredOutput == null && new[] { "Animation", "EntityCapacity", "CustomAdventure" }.Any(flag => Bool(after, flag)))
                        layeredOutput = output;
                }
                catch (Exception error) { Check(name + ": completed", false, Error(error)); }
            }
            if (firstInput != null)
            {
                byte[] unknown = (byte[])firstInput.Clone(); unknown[0x1200] ^= 1;
                Reject("unknown ordinary code byte", unknown, firstTarget);
                byte[] branch = (byte[])firstInput.Clone(); branch[0x10C1F6] = 0x90;
                Reject("unknown submit branch byte", branch, firstTarget);
                byte[] truncated = new byte[firstInput.Length - 1]; Array.Copy(firstInput, truncated, truncated.Length);
                Reject("truncated executable", truncated, firstTarget);
                byte[] overlay = new byte[firstInput.Length + 1]; Array.Copy(firstInput, overlay, firstInput.Length); overlay[overlay.Length - 1] = 0x4D;
                Reject("unknown executable overlay", overlay, firstTarget);
                if (layeredOutput != null)
                {
                    byte[] damaged = (byte[])layeredOutput.Clone(); damaged[damaged.Length - 1] ^= 1;
                    Reject("damaged appended layer", damaged, firstTarget);
                }
                object invalidTarget = Activator.CreateInstance(targetType, true);
                targetType.GetProperty("Resolution").SetValue(invalidTarget, "1234x567", null);
                bool rejected = false;
                try { Render(firstInput, invalidTarget); } catch (Exception) { rejected = true; }
                Check("unregistered target resolution refused", rejected, "1234x567");
            }
            else Check("at least one actual reference input", false, "No case completed");
            var report = new Dictionary<string, object> {
                { "schema", 1 }, { "passed", failed == 0 }, { "candidate_sha256", candidateHash }, { "actual_candidate_sha256", candidateHash },
                { "reference_sha256", Hash(manifestBytes) }, { "checks_count", Checks.Count }, { "passed_checks", Checks.Count - failed }, { "executed_cases", Cases.Count }, { "reused_cases", 0 }, { "failed", failed },
                { "cases", Cases }, { "checks", Checks },
                { "scope", "Actual candidate assembly; pure byte transforms only; no Program.Main, UI or game invoked" }
            };
            Directory.CreateDirectory(Path.GetDirectoryName(reportPath));
            File.WriteAllText(reportPath, serializer.Serialize(report), new UTF8Encoding(false));
            Console.WriteLine("Core checks: " + (Checks.Count - failed) + "/" + Checks.Count + "; report=" + reportPath);
            return failed == 0 ? 0 : 1;
        }
        catch (Exception error)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(reportPath));
            File.WriteAllText(reportPath, serializer.Serialize(new Dictionary<string, object> {
                { "schema", 1 }, { "passed", false }, { "candidate_sha256", candidateHash }, { "actual_candidate_sha256", candidateHash }, { "error", Error(error) },
                { "checks_count", Checks.Count }, { "checks", Checks }, { "cases", Cases }
            }), new UTF8Encoding(false));
            Console.Error.WriteLine(Error(error)); return 1;
        }
    }

    private static object Inspect(byte[] bytes) { return inspectMethod.Invoke(null, new object[] { bytes }); }
    private static byte[] Render(byte[] bytes, object target) { return (byte[])renderMethod.Invoke(null, new object[] { bytes, target }); }
    private static object NewTarget(Dictionary<string, object> values)
    {
        object target = Activator.CreateInstance(targetType, true);
        foreach (var pair in values)
        {
            PropertyInfo property = targetType.GetProperty(pair.Key, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (property == null) throw new InvalidDataException("Unknown target property " + pair.Key);
            property.SetValue(target, pair.Value, null);
        }
        return target;
    }
    private static object Get(object value, string name) { return value.GetType().GetProperty(name).GetValue(value, null); }
    private static bool Bool(object value, string name) { return Convert.ToBoolean(Get(value, name), CultureInfo.InvariantCulture); }
    private static string Text(object value, string name) { return Convert.ToString(Get(value, name), CultureInfo.InvariantCulture); }
    private static string Resolution(object value) { string text = Convert.ToString(value, CultureInfo.InvariantCulture); return text == "original" ? "" : text; }
    private static Dictionary<string, object> Obj(object value) { return (Dictionary<string, object>)value; }
    private static Dictionary<string, string> FeatureMap(IDictionary values)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (DictionaryEntry pair in values)
        {
            string value = Convert.ToString(pair.Value, CultureInfo.InvariantCulture);
            if (value != "original") result.Add(Convert.ToString(pair.Key, CultureInfo.InvariantCulture), value);
        }
        return result;
    }
    private static Dictionary<string, string> FeatureMap(Dictionary<string, object> values)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var pair in values)
        {
            string value = Convert.ToString(pair.Value, CultureInfo.InvariantCulture);
            if (value != "original") result.Add(pair.Key, value);
        }
        return result;
    }
    private static void Reject(string name, byte[] bytes, object target)
    {
        object state = Inspect(bytes); bool renderRefused = false;
        try { Render(bytes, target); } catch (TargetInvocationException error) {
            renderRefused = error.InnerException is InvalidDataException || error.InnerException is InvalidOperationException ||
                error.InnerException is ArgumentException || error.InnerException is OverflowException;
        }
        Check(name + ": inspect refused", !Bool(state, "Supported"), Text(state, "Message"));
        Check(name + ": render refused", renderRefused, "Unknown bytes must not be overwritten");
    }
    private static void Check(string name, bool passed, string detail)
    {
        Checks.Add(new Dictionary<string, object> { { "name", name }, { "passed", passed }, { "detail", detail } });
        if (!passed) { failed++; Console.Error.WriteLine("FAIL " + name + ": " + detail); }
    }
    private static string Error(Exception error)
    {
        while (error is TargetInvocationException && error.InnerException != null) error = error.InnerException;
        return error.GetType().FullName + ": " + error.Message;
    }
    private static string Hash(byte[] bytes)
    {
        using (SHA256 sha = SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant();
    }
}
