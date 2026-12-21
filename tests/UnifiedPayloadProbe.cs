using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;

internal static class UnifiedPayloadProbe
{
    private static string Hash(byte[] raw) { using (var h = SHA256.Create()) return BitConverter.ToString(h.ComputeHash(raw)).Replace("-", "").ToLowerInvariant(); }
    private static void Require(bool ok, string message) { if (!ok) throw new InvalidDataException(message); }
    private static object Get(object instance, string name) { return instance.GetType().GetProperty(name).GetValue(instance, null); }
    private static int Main(string[] args)
    {
        try
        {
            var json = new JavaScriptSerializer { MaxJsonLength = 16 * 1024 * 1024 };
            var source = json.Deserialize<Dictionary<string, object>>(File.ReadAllText(args[1], Encoding.UTF8));
            Assembly product = Assembly.LoadFrom(args[0]); Type type = product.GetType("ZeusTweaker.UnifiedPayload", true);
            object payload = type.GetProperty("Shared").GetValue(null, null);
            int objects = 0, images = 0, sets = 0;
            var records = (Dictionary<string, object>)source["objects"];
            foreach (string digest in (IEnumerable<string>)Get(payload, "ObjectDigests"))
            {
                byte[] raw = (byte[])type.GetMethod("ReadObject").Invoke(payload, new object[] { digest });
                var record = (Dictionary<string, object>)records[digest];
                Require(Hash(raw) == digest && raw.Length == Convert.ToInt32(record["bytes"]), "Decoded resource differs from frozen input: " + digest);
                objects++;
            }
            foreach (object image in (IEnumerable)Get(payload, "CanonicalImages"))
            {
                byte[] raw = (byte[])type.GetMethod("ReadCanonical").Invoke(payload, new object[] { image });
                Require(Hash(raw) == (string)Get(image, "Sha256"), "Canonical image differs: " + Get(image, "Key")); images++;
            }
            foreach (bool chinese in new[] { false, true })
            foreach (string resolution in new[] { (string)null }.Concat((string[])Get(payload, "Resolutions")))
            {
                var actual = (Dictionary<string, byte[]>)type.GetMethod("Resources").Invoke(payload, new object[] { chinese, resolution });
                string key = (chinese ? "zh:" : "en:") + (resolution ?? "original");
                var expected = (Dictionary<string, object>)((Dictionary<string, object>)source["resources"])[key];
                Require(actual.Count == expected.Count && actual.All(row => expected.ContainsKey(row.Key) && Hash(row.Value) == (string)expected[row.Key]), "Resource set differs: " + key); sets++;
            }
            var report = new { passed = true, candidate_sha256 = Hash(File.ReadAllBytes(args[0])), objects_verified = objects, canonical_images_verified = images,
                resource_sets_verified = sets, scope = "actual compiled C# resource reader, frozen original decoded hashes" };
            File.WriteAllText(args[2], json.Serialize(report), new UTF8Encoding(false));
            Console.WriteLine("PASS payload: " + objects + " objects, " + images + " canonical images, " + sets + " resource sets"); return 0;
        }
        catch (Exception error) { Console.Error.WriteLine(error.ToString()); return 1; }
    }
}
