using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;

// Standalone .NET Framework 4.5 probe; never opens UI or writes a game directory.
internal static class UxMemoryProbe
{
    private static readonly List<string> checks = new List<string>();
    private static readonly List<object> allocations = new List<object>();
    private static readonly JavaScriptSerializer json = new JavaScriptSerializer { MaxJsonLength = 16 * 1024 * 1024, RecursionLimit = 128 };
    private static Assembly product;
    private static MethodInfo inflate, decode;
    private static string candidateSha, manifestSha;

    private static int Main(string[] args)
    {
        try
        {
            if (args.Length != 3) throw new ArgumentException("Candidate PayloadDirectory Report.json");
            candidateSha = HashFile(args[0]);
            product = Assembly.LoadFrom(Path.GetFullPath(args[0]));
            Type codec = product.GetType("ZeusTweaker.CompressedTextResources", true);
            inflate = codec.GetMethod("Inflate", BindingFlags.Static | BindingFlags.NonPublic);
            decode = codec.GetMethod("Decode", BindingFlags.Static | BindingFlags.NonPublic);
            BoundaryCases();
            FixedResources(args[1], codec);
            WriteReport(args[2], true, null);
            Console.WriteLine("PASS UX memory: " + checks.Count + " checks; fixed resources and strict length/hash boundaries");
            return 0;
        }
        catch (Exception error)
        {
            if (args.Length == 3) WriteReport(args[2], false, error.ToString());
            Console.Error.WriteLine(error);
            return 1;
        }
    }

    private static void BoundaryCases()
    {
        foreach (int length in new[] { 0, 1, 32767, 32768, 32769, 65537 })
        {
            byte[] raw = new byte[length]; new Random(1024 + length).NextBytes(raw);
            byte[] packed = Gzip(raw);
            byte[] framed = new byte[packed.Length + 12];
            Buffer.BlockCopy(packed, 0, framed, 5, packed.Length);
            Check(Read(framed, 5, packed.Length, raw.Length, Hash(raw), raw.Length).SequenceEqual(raw), "exact output and bounded source slice: " + length);
            Check(Read(packed, 0, packed.Length, raw.Length, Hash(raw), raw.Length).SequenceEqual(raw), "exact output and EOF: " + length);
        }
        byte[] body = new byte[65537]; new Random(64).NextBytes(body);
        byte[] compressed = Gzip(body); string hash = Hash(body), packedHash = Hash(compressed);
        Reject(() => Read(compressed, 0, compressed.Length, body.Length - 1, hash, body.Length), "reject output longer than declared length");
        Reject(() => Read(compressed, 0, compressed.Length, body.Length + 1, hash, body.Length + 1), "reject output shorter than declared length");
        Reject(() => Read(compressed, 0, compressed.Length, 0, hash, body.Length), "reject nonempty output declared empty");
        Reject(() => Read(compressed, 0, compressed.Length / 2, body.Length, hash, body.Length), "reject truncated compressed body");
        Reject(() => Read(compressed, 0, compressed.Length, body.Length, new string('0', 64), body.Length), "reject final SHA mismatch");
        Reject(() => Read(compressed, 0, compressed.Length, body.Length, hash, body.Length - 1), "reject output beyond allowed limit before allocation");
        Reject(() => Read(compressed, 0, compressed.Length, -1, hash, body.Length), "reject negative declared length");
        Reject(() => Read(compressed, 0, compressed.Length, body.Length, hash, -1), "reject negative limit");
        Reject(() => Read(compressed, -1, compressed.Length, body.Length, hash, body.Length), "reject negative packed offset");
        Reject(() => Read(compressed, 1, compressed.Length, body.Length, hash, body.Length), "reject out-of-bounds packed slice");
        Reject(() => Read(compressed, 0, 0, body.Length, hash, body.Length), "reject zero packed length");
        Reject(() => Read(null, 0, compressed.Length, body.Length, hash, body.Length), "reject missing packed bytes");
        byte[] truncated = compressed.Take(compressed.Length - 1).ToArray();
        Reject(() => decode.Invoke(null, new object[] { truncated, compressed.Length, packedHash, body.Length, hash, body.Length }), "registered compressed length rejects missing trailer byte");
        byte[] corrupt = (byte[])compressed.Clone(); corrupt[corrupt.Length / 2] ^= 1;
        Reject(() => decode.Invoke(null, new object[] { corrupt, compressed.Length, packedHash, body.Length, hash, body.Length }), "registered compressed SHA rejects corruption before decode");
    }

    private static void FixedResources(string directory, Type codec)
    {
        byte[] metadataBytes = File.ReadAllBytes(Path.Combine(directory, "unified-payload.json"));
        manifestSha = Hash(metadataBytes);
        Dictionary<string, object> manifest = Map(json.DeserializeObject(Encoding.UTF8.GetString(metadataBytes)));
        Type payloadType = product.GetType("ZeusTweaker.UnifiedPayload", true);
        object payload = payloadType.GetProperty("Shared").GetValue(null, null);
        Check((long)payloadType.GetField("CacheLimit", BindingFlags.Static | BindingFlags.NonPublic).GetRawConstantValue() == 48L * 1024 * 1024, "cache budget remains 48 MiB");
        Check((string)product.GetType("ZeusTweaker.UnifiedPayloadIdentity", true).GetField("ManifestSha256", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public).GetValue(null) == manifestSha, "actual payload metadata matches candidate embedded identity");
        MethodInfo readObject = payloadType.GetMethod("ReadObject");
        Dictionary<string, object> objects = Map(manifest["objects"]);
        string largest = objects.OrderByDescending(pair => Convert.ToInt32(Map(pair.Value)["bytes"])).First().Key;
        string smallest = objects.OrderBy(pair => Convert.ToInt32(Map(pair.Value)["bytes"])).First().Key;
        var selected = new[] { largest, smallest }.Concat(objects.Where(pair => (string)Map(pair.Value)["encoding"] == "gzip-delta-ranges-v1").Select(pair => pair.Key)).Distinct();
        using (FileStream input = File.OpenRead(Path.Combine(directory, "unified-payload.bin")))
        foreach (string digest in selected)
        {
            Dictionary<string, object> row = Map(objects[digest]);
            byte[] result = (byte[])readObject.Invoke(payload, new object[] { digest });
            Check(result.Length == Convert.ToInt32(row["bytes"]) && Hash(result) == digest, "real object length and SHA: " + digest);
            if (result.Length > 0) result[0] ^= 1;
            byte[] second = (byte[])readObject.Invoke(payload, new object[] { digest });
            Check(Hash(second) == digest && !Object.ReferenceEquals(result, second), "mutable caller array cannot corrupt cached object: " + digest);
            byte[] encoded = new byte[Convert.ToInt32(row["packed_bytes"])];
            input.Position = Convert.ToInt64(row["offset"]);
            int at = 0;
            while (at < encoded.Length) { int n = input.Read(encoded, at, encoded.Length - at); if (n == 0) throw new EndOfStreamException(); at += n; }
            bool delta = (string)row["encoding"] == "gzip-delta-ranges-v1";
            int length = Convert.ToInt32(row[delta ? "delta_bytes" : "bytes"]);
            string rawHash = delta ? (string)row["delta_sha256"] : digest;
            byte[] actual = Read(encoded, 0, encoded.Length, length, rawHash, 64 * 1024 * 1024);
            ReferenceAllocation(encoded, actual, "payload:" + digest);
        }
        Dictionary<string, object> text = Map(json.DeserializeObject(File.ReadAllText(Path.Combine(directory, "compressed-text-resources.json"), Encoding.UTF8)));
        MethodInfo readText = codec.GetMethod("ReadBytes", BindingFlags.Static | BindingFlags.NonPublic);
        foreach (object value in (object[])text["resources"])
        {
            Dictionary<string, object> row = Map(value);
            byte[] actual = (byte[])readText.Invoke(null, new object[] { product, row["name"] });
            Check(actual.Length == Convert.ToInt32(row["bytes"]) && Hash(actual) == (string)row["sha256"], "real embedded text length and SHA: " + row["name"]);
            ReferenceAllocation(File.ReadAllBytes(Path.Combine(directory, (string)row["packed_path"])), actual, "text:" + row["name"]);
        }
    }

    private static void ReferenceAllocation(byte[] packed, byte[] expected, string name)
    {
        long capacityAllocations = 0; int priorCapacity = 0, finalCapacity;
        byte[] reference;
        // Reproduce the replaced reader on the current Framework. These are tracked
        // array sizes, not GC/working-set measurements or previous-binary timings.
        using (MemoryStream source = new MemoryStream(packed, false))
        using (GZipStream gzip = new GZipStream(source, CompressionMode.Decompress))
        using (MemoryStream output = new MemoryStream())
        {
            byte[] buffer = new byte[32768]; int read;
            while ((read = gzip.Read(buffer, 0, buffer.Length)) != 0)
            {
                if (output.Length + read > expected.Length) throw new InvalidDataException("Reference expanded beyond expected length.");
                output.Write(buffer, 0, read);
                if (output.Capacity != priorCapacity) { capacityAllocations += output.Capacity; priorCapacity = output.Capacity; }
            }
            finalCapacity = output.Capacity;
            reference = output.ToArray();
        }
        Check(reference.SequenceEqual(expected), "new reader equals reproduced old reader: " + name);
        allocations.Add(new Dictionary<string, object> {
            { "name", name }, { "output_bytes", expected.Length },
            { "old_final_capacity_bytes", finalCapacity },
            { "old_capacity_arrays_allocated_bytes", capacityAllocations },
            { "old_read_buffer_bytes", 32768 }, { "new_extra_eof_buffer_bytes", 1 },
            { "removed_array_allocation_bytes", capacityAllocations + 32768 - 1 },
            { "unchanged_output_array_bytes", expected.Length }
        });
    }

    private static byte[] Read(byte[] packed, int offset, int count, int length, string hash, int limit)
    { return (byte[])inflate.Invoke(null, new object[] { packed, offset, count, length, hash, limit }); }
    private static byte[] Gzip(byte[] raw)
    {
        if (raw.Length == 0) return Convert.FromBase64String("H4sIAAAAAAAC/wMAAAAAAAAAAAA=");
        using (MemoryStream output = new MemoryStream())
        { using (GZipStream gzip = new GZipStream(output, CompressionMode.Compress, true)) gzip.Write(raw, 0, raw.Length); return output.ToArray(); }
    }
    private static void Reject(Action action, string name)
    {
        try { action(); }
        catch (Exception error)
        {
            while (error is TargetInvocationException && error.InnerException != null) error = error.InnerException;
            if (error is InvalidDataException || error is IOException) { checks.Add(name); return; }
            throw;
        }
        throw new InvalidDataException("FAIL expected rejection: " + name);
    }
    private static Dictionary<string, object> Map(object value) { return (Dictionary<string, object>)value; }
    private static void Check(bool passed, string name) { if (!passed) throw new InvalidDataException("FAIL: " + name); checks.Add(name); }
    private static string Hash(byte[] bytes) { using (SHA256 sha = SHA256.Create()) return Hex(sha.ComputeHash(bytes)); }
    private static string HashFile(string path) { using (SHA256 sha = SHA256.Create()) using (FileStream input = File.OpenRead(path)) return Hex(sha.ComputeHash(input)); }
    private static string Hex(byte[] hash) { return BitConverter.ToString(hash).Replace("-", "").ToLowerInvariant(); }
    private static void WriteReport(string path, bool passed, string error)
    {
        string full = Path.GetFullPath(path); Directory.CreateDirectory(Path.GetDirectoryName(full));
        File.WriteAllText(full, json.Serialize(new Dictionary<string, object> {
            { "passed", passed }, { "actual_candidate_sha256", candidateSha }, { "payload_manifest_sha256", manifestSha },
            { "checks_count", checks.Count }, { "checks", checks.ToArray() }, { "allocation_path_observations", allocations }, { "error", error },
            { "scope", "Fixed embedded bytes and standalone decode boundaries. Allocation-path sizes reproduce the previous MemoryStream reader; not process working set, live heap, peak memory, speed, game or visible UI measurements." }
        }), new UTF8Encoding(false));
    }
}
