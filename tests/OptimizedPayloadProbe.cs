using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;

internal static class OptimizedPayloadProbe
{
    private static readonly List<string> checks = new List<string>();
    private static readonly JavaScriptSerializer json = new JavaScriptSerializer { MaxJsonLength = 16 * 1024 * 1024, RecursionLimit = 128 };
    private static Assembly product;
    private static object payload;
    private static Type reader;
    private static string candidateSha, frozenSha, assetsBaselineSha;
    private static int objectCount, imageCount, textCount, mapCount;
    private static string Hash(byte[] raw) { using (var h = SHA256.Create()) return BitConverter.ToString(h.ComputeHash(raw)).Replace("-", "").ToLowerInvariant(); }
    private static Dictionary<string, object> Map(object value) { return (Dictionary<string, object>)value; }
    private static object[] Items(object value) { return (object[])value; }
    private static object Property(object instance, string name) { return instance.GetType().GetProperty(name).GetValue(instance, null); }
    private static object Call(string method, params object[] args) { return reader.GetMethod(method).Invoke(payload, args); }
    private static void Check(bool passed, string name) { if (!passed) throw new InvalidDataException("FAIL: " + name); checks.Add(name); }

    private static int Main(string[] args)
    {
        try
        {
            if (args.Length < 4 || args.Length > 5) throw new ArgumentException("Candidate FrozenSchema1Json NewPayloadDirectory report.json [smoke|full]");
            bool smoke = args.Length == 5 && args[4] == "smoke";
            if (args.Length == 5 && args[4] != "smoke" && args[4] != "full") throw new ArgumentException("unknown probe mode");
            byte[] frozenBytes = File.ReadAllBytes(args[1]); frozenSha = Hash(frozenBytes);
            var frozen = Map(json.DeserializeObject(Encoding.UTF8.GetString(frozenBytes)));
            var current = Map(json.DeserializeObject(File.ReadAllText(Path.Combine(args[2], "unified-payload.json"), Encoding.UTF8)));
            byte[] candidate = File.ReadAllBytes(args[0]); candidateSha = Hash(candidate); product = Assembly.Load(candidate);
            reader = product.GetType("ZeusTweaker.UnifiedPayload", true); payload = reader.GetProperty("Shared").GetValue(null, null);
            Check(Convert.ToInt32(frozen["schema"]) == 1 && Convert.ToInt32(current["schema"]) == 2, "frozen schema1 and new schema2 are explicit");
            foreach (string key in new[] { "resources", "resource_generations", "known_hashes", "identity_sizes", "ddraw", "resolutions" })
                Check(Equal(frozen[key], current[key]), "frozen identity metadata retained exactly: " + key);
            var oldObjects = Map(frozen["objects"]); var newObjects = Map(current["objects"]);
            string[] digests = ((IEnumerable<string>)Property(payload, "ObjectDigests")).ToArray();
            Check(new HashSet<string>(digests).SetEquals(oldObjects.Keys) && new HashSet<string>(newObjects.Keys).SetEquals(oldObjects.Keys), "runtime and schema2 retain every frozen object ID with no additions");
            Check(oldObjects.All(row => Convert.ToInt32(Map(row.Value)["bytes"]) == Convert.ToInt32(Map(newObjects[row.Key])["bytes"]) && (int)Call("ObjectLength", row.Key) == Convert.ToInt32(Map(row.Value)["bytes"])), "all frozen decoded object lengths retained");
            var oldImages = Items(frozen["canonical_images"]).Select(Map).ToDictionary(row => (string)row["key"]);
            var images = ((IEnumerable)Property(payload, "CanonicalImages")).Cast<object>().ToArray();
            Check(new HashSet<string>(images.Select(image => (string)Property(image, "Key"))).SetEquals(oldImages.Keys), "all frozen canonical keys retained");
            Check(images.All(image => (string)Property(image, "Sha256") == (string)oldImages[(string)Property(image, "Key")]["sha256"]), "all canonical identities equal frozen schema1 hashes");
            IEnumerable<string> selectedObjects = digests;
            if (smoke)
            {
                selectedObjects = newObjects.Where(row => (string)Map(row.Value)["encoding"] != "gzip").Select(row => row.Key)
                    .Concat(images.Where(image => (string)Property(image, "Layout") == "compact" || (string)Property(image, "Layout") == "source")
                        .Select(image => (string)image.GetType().GetField("BaseObject", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(image)))
                    .Concat(new[] { (string)Map(Map(frozen["resources"])["zh:1920x1080"])["DATA/Poseidon_FE_Registry.jpg"] }).Distinct();
            }
            foreach (string digest in selectedObjects)
            {
                byte[] raw = (byte[])Call("ReadObject", digest);
                Check(Hash(raw) == digest && raw.Length == Convert.ToInt32(Map(oldObjects[digest])["bytes"]), "actual C# object equals frozen bytes: " + digest); objectCount++;
            }
            foreach (object image in images)
            {
                string key = (string)Property(image, "Key");
                if (smoke && !new[] { "source:original:0", "compact:1920x1080:1", "compact_previous:1920x1080:1", "compact_titles_previous:3840x2160:1" }.Contains(key)) continue;
                Check(Hash((byte[])Call("ReadCanonical", image)) == (string)oldImages[key]["sha256"], "actual C# canonical equals frozen bytes: " + key); imageCount++;
            }
            foreach (bool chinese in new[] { false, true })
            foreach (string resolution in new[] { (string)null }.Concat((string[])Property(payload, "Resolutions")))
            {
                string key = (chinese ? "zh:" : "en:") + (resolution ?? "original");
                var references = (IDictionary<string, string>)Call("ResourceReferences", chinese, resolution);
                Check(ReferencesEqual(references, Map(Map(frozen["resources"])[key])), "actual resource mapping equals frozen schema1: " + key); mapCount++;
                string first = references.Keys.First(); references.Remove(first);
                Check(((IDictionary<string, string>)Call("ResourceReferences", chinese, resolution)).ContainsKey(first), "resource references are defensive copies: " + key);
            }
            Check(ReferencesEqual((IDictionary<string, string>)Call("DDrawReferences"), Map(frozen["ddraw"])), "all frozen DDraw paths and original hashes retained");
            foreach (var row in Map(frozen["known_hashes"]))
                Check(new HashSet<string>((IEnumerable<string>)Call("KnownHashes", row.Key)).SetEquals(Items(row.Value).Cast<string>()), "known historical hashes retained: " + row.Key);
            Check(Map(frozen["identity_sizes"]).All(row => (int)Call("IdentityLength", row.Key) == Convert.ToInt32(row.Value)), "all frozen historical identity lengths retained");
            TextAndConsumers(args[2]);
            NegativeCases(current);
            WriteReport(args[3], true, null, smoke);
            Console.WriteLine("PASS optimized payload: " + checks.Count + " checks; " + objectCount + " objects, " + imageCount + " canonical images, " + textCount + " texts, " + mapCount + " resource maps; frozen schema1 comparison");
            return 0;
        }
        catch (Exception error)
        {
            if (args.Length > 3) WriteReport(args[3], false, error.ToString(), args.Length == 5 && args[4] == "smoke");
            Console.Error.WriteLine(error); return 1;
        }
    }

    private static bool ReferencesEqual(IDictionary<string, string> actual, Dictionary<string, object> expected)
    { return actual.Count == expected.Count && actual.All(row => expected.ContainsKey(row.Key) && (string)expected[row.Key] == row.Value); }
    private static bool Equal(object a, object b)
    {
        if (a == null || b == null) return a == b;
        var ma = a as Dictionary<string, object>; var mb = b as Dictionary<string, object>;
        if (ma != null || mb != null) return ma != null && mb != null && ma.Count == mb.Count && ma.All(row => mb.ContainsKey(row.Key) && Equal(row.Value, mb[row.Key]));
        var aa = a as object[]; var ab = b as object[];
        if (aa != null || ab != null) return aa != null && ab != null && aa.Length == ab.Length && aa.Where((value, index) => !Equal(value, ab[index])).Count() == 0;
        return a.Equals(b);
    }

    private static void TextAndConsumers(string directory)
    {
        var rows = Items(Map(json.DeserializeObject(File.ReadAllText(Path.Combine(directory, "compressed-text-resources.json"), Encoding.UTF8)))["resources"]).Select(Map).ToArray();
        string workspace = Path.GetFullPath(Path.Combine(directory, "../../../../.."));
        byte[] baselineBytes = File.ReadAllBytes(Path.Combine(workspace, "ZeusTools/.scratch/optimization-phase1/baseline.json"));
        assetsBaselineSha = Hash(baselineBytes);
        var frozenInputs = Items(Map(json.DeserializeObject(Encoding.UTF8.GetString(baselineBytes)))["product_inputs"]).Select(Map)
            .ToDictionary(row => (string)row["path"], StringComparer.Ordinal);
        Type text = product.GetType("ZeusTweaker.CompressedTextResources", true);
        MethodInfo read = text.GetMethod("ReadBytes", BindingFlags.Static | BindingFlags.NonPublic);
        var expectedNames = new HashSet<string>(new[] { "ZeusTweaker.model-capabilities.json", "ZeusTweaker.model-field-schema.json", "ZeusTweaker.figure-field-schema.json", "ZeusTweaker.version-identities.json", "ZeusTweaker.model-bilingual-labels.json", "ZeusTweaker.entity-contract.json", "ZeusTools.unified-payload.json" });
        Check(expectedNames.SetEquals(rows.Select(row => (string)row["name"])), "compressed logical names equal established runtime resource names");
        foreach (var row in rows)
        {
            string name = (string)row["name"];
            byte[] actual = (byte[])read.Invoke(null, new object[] { product, name });
            byte[] source = File.ReadAllBytes(Path.Combine(workspace, ((string)row["source"]).Replace('/', Path.DirectorySeparatorChar)));
            Check(actual.SequenceEqual(source) && Hash(actual) == (string)row["sha256"] && actual.Length == Convert.ToInt32(row["bytes"]), "actual compressed text equals original source bytes: " + name); textCount++;
            if (name.StartsWith("ZeusTweaker.", StringComparison.Ordinal))
            {
                var original = frozenInputs[(string)row["source"]];
                Check((string)row["sha256"] == (string)original["sha256"] && actual.Length == Convert.ToInt32(original["bytes"]), "compressed text equals frozen pre-optimization asset identity: " + name);
            }
        }
        object app = Activator.CreateInstance(product.GetType("ZeusTweaker.ZeusApplicationService", true), new object[] { directory });
        object versions = app.GetType().GetMethod("LoadVersionIdentityCatalog").Invoke(app, null);
        Check(((IEnumerable)Property(versions, "Identities")).Cast<object>().Any(), "actual LoadVersionIdentityCatalog consumes established version-identities name");
        Check(product.GetType("ZeusTweaker.ModelCapabilityCatalog", true).GetMethod("LoadEmbedded", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, null) != null, "actual Model capability JSON consumer loads");
        Check(app.GetType().GetMethod("LoadModelDisplayCatalog").Invoke(app, null) != null, "actual bilingual JSON consumer loads");
        Check(product.GetType("ZeusTweaker.ExecutableCompatibilityLayers", true).GetMethod("GetEntityContract", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, null) != null, "actual entity contract JSON consumer validates original contract identity");
    }

    private static void NegativeCases(Dictionary<string, object> metadata)
    {
        Type delta = product.GetType("ZeusTweaker.UnifiedPayloadDelta", true);
        MethodInfo apply = delta.GetMethod("Apply", BindingFlags.Static | BindingFlags.NonPublic);
        Action<byte[], byte[], int> run = (basis, patch, length) => apply.Invoke(null, new object[] { basis, patch, length });
        byte[] basis4 = new byte[] { 1, 2, 3, 4 };
        Reject(() => run(new byte[3], Delta(4), 4), "delta rejects wrong base length");
        Reject(() => run(basis4, Delta(4, 4, new byte[] { 7 }), 4), "delta rejects out-of-bounds range");
        Reject(() => run(basis4, Delta(4, 1, new byte[] { 7, 8 }, 2, new byte[] { 9 }), 4), "delta rejects overlapping ranges");
        Reject(() => run(basis4, Delta(4, 1, new byte[] { 7, 8 }).Take(25).ToArray(), 4), "delta rejects truncated range bytes");
        byte[] magic = Delta(4); magic[0] ^= 1;
        Reject(() => run(basis4, magic, 4), "delta rejects invalid magic");
        Reject(() => run(basis4, Delta(4).Concat(new byte[] { 0 }).ToArray(), 4), "delta rejects trailing bytes");
        Reject(() => run(basis4, new byte[8 * 1024 * 1024 + 1], 4), "delta rejects encoded expansion limit");
        var records = Map(reader.GetField("objects", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(payload));
        var pair = records.First(row => (string)Map(row.Value)["encoding"] == "gzip-delta-ranges-v1");
        var record = Map(pair.Value); object saved = record["base_object"];
        MethodInfo validate = reader.GetMethod("ValidateObjects", BindingFlags.Instance | BindingFlags.NonPublic);
        try
        {
            record["base_object"] = new string('0', 64); Reject(() => validate.Invoke(payload, null), "object validation rejects unknown delta base");
            record["base_object"] = pair.Key; Reject(() => validate.Invoke(payload, null), "object validation rejects self-referencing delta");
            record["base_object"] = records.First(row => row.Key != pair.Key && (string)Map(row.Value)["encoding"] == "gzip-delta-ranges-v1").Key;
            Reject(() => validate.Invoke(payload, null), "object validation rejects recursive delta chain");
            record["base_object"] = records.First(row => (string)Map(row.Value)["encoding"] == "gzip" && Convert.ToInt32(Map(row.Value)["bytes"]) != Convert.ToInt32(record["bytes"])).Key;
            Reject(() => validate.Invoke(payload, null), "object validation rejects registered base of wrong length");
        }
        finally { record["base_object"] = saved; }
        object oldOffset = record["offset"];
        try { record["offset"] = -1; Reject(() => validate.Invoke(payload, null), "object validation rejects invalid packed range"); }
        finally { record["offset"] = oldOffset; }
        Type text = product.GetType("ZeusTweaker.CompressedTextResources", true); MethodInfo decode = text.GetMethod("Decode", BindingFlags.Static | BindingFlags.NonPublic);
        byte[] body = Encoding.UTF8.GetBytes("{\"source\":\"original\"}"), packed;
        using (var output = new MemoryStream())
        { using (var gzip = new System.IO.Compression.GZipStream(output, System.IO.Compression.CompressionMode.Compress, true)) gzip.Write(body, 0, body.Length); packed = output.ToArray(); }
        Action<byte[], int, string, int, string, int> unpack = (bytes, count, packedHash, length, rawHash, limit) => decode.Invoke(null, new object[] { bytes, count, packedHash, length, rawHash, limit });
        Reject(() => unpack(packed, packed.Length - 1, Hash(packed), body.Length, Hash(body), 1024), "text rejects incorrect packed length");
        byte[] corrupt = (byte[])packed.Clone(); corrupt[corrupt.Length / 2] ^= 1;
        Reject(() => unpack(corrupt, packed.Length, Hash(packed), body.Length, Hash(body), 1024), "text rejects corrupt packed SHA");
        Reject(() => unpack(packed, packed.Length, Hash(packed), body.Length - 1, Hash(body), 1024), "text rejects output beyond declared length");
        Reject(() => unpack(packed, packed.Length, Hash(packed), body.Length + 1, Hash(body), 1024), "text rejects short decoded result");
        Reject(() => unpack(packed, packed.Length, Hash(packed), body.Length, new string('0', 64), 1024), "text rejects wrong original SHA");
        Reject(() => unpack(packed, packed.Length, Hash(packed), body.Length, Hash(body), body.Length - 1), "text rejects expanded length limit");
        Reject(() => Call("ObjectLength", new string('0', 64)), "metadata object length rejects unknown digest");
        Reject(() => Call("ReadObject", "invalid"), "object reader rejects malformed digest");
    }

    private static byte[] Delta(int length, params object[] ranges)
    {
        using (var output = new MemoryStream())
        using (var writer = new BinaryWriter(output))
        {
            writer.Write(Encoding.ASCII.GetBytes("ZTDLT01\0")); writer.Write(length); writer.Write(ranges.Length / 2);
            for (int i = 0; i < ranges.Length; i += 2) { var bytes = (byte[])ranges[i + 1]; writer.Write((int)ranges[i]); writer.Write(bytes.Length); writer.Write(bytes); }
            writer.Flush(); return output.ToArray();
        }
    }
    private static void Reject(Action action, string name)
    {
        try { action(); }
        catch (Exception error)
        {
            while (error is TargetInvocationException && error.InnerException != null) error = error.InnerException;
            if (error is InvalidDataException || error is IOException || error is ArgumentException) { checks.Add(name); return; }
            throw;
        }
        throw new InvalidDataException("FAIL: invalid input accepted: " + name);
    }
    private static void WriteReport(string path, bool passed, string error, bool smoke)
    {
        File.WriteAllText(path, json.Serialize(new { passed = passed, actual_candidate_sha256 = candidateSha,
            schema1_manifest_sha256 = frozenSha, frozen_assets_baseline_sha256 = assetsBaselineSha, mode = smoke ? "smoke" : "full", check_count = checks.Count,
            objects_verified = objectCount, canonical_images_verified = imageCount, compressed_texts_verified = textCount,
            resource_maps_verified = mapCount, checks = checks.ToArray(), error = error,
            scope = "Actual new C# reader against frozen schema1 sets, original assets, consumers and codec rejection; no game or visible UI" }), new UTF8Encoding(false));
    }
}
