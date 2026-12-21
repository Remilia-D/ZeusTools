using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;

internal static class FinalPackageProbe
{
    private static string Hash(byte[] raw) { using (var h = SHA256.Create()) return Hex(h.ComputeHash(raw)); }
    private static string Hex(byte[] raw) { return BitConverter.ToString(raw).Replace("-", "").ToLowerInvariant(); }
    private static void Require(bool passed, string message) { if (!passed) throw new InvalidDataException(message); }
    private static byte[] StreamBytes(Stream input) { using (var output = new MemoryStream()) { input.CopyTo(output); return output.ToArray(); } }
    private static string StreamHash(Stream input) { using (var h = SHA256.Create()) return Hex(h.ComputeHash(input)); }
    private static string InputPath(string workspace, string relative)
    {
        Require(!Path.IsPathRooted(relative) && !relative.Contains(":") && !relative.Replace('\\', '/').Split('/').Any(p => p == ".." || p == "." || p.Length == 0), "Invalid build input path");
        return Path.Combine(workspace, relative.Replace('/', Path.DirectorySeparatorChar));
    }
    private static byte[] InflateText(byte[] packed, int expected)
    {
        Require(expected >= 0 && expected <= 8 * 1024 * 1024, "Invalid embedded text length");
        using (var input = new MemoryStream(packed, false))
        using (var gzip = new GZipStream(input, CompressionMode.Decompress))
        using (var output = new MemoryStream())
        {
            byte[] buffer = new byte[32768]; int count;
            while ((count = gzip.Read(buffer, 0, buffer.Length)) != 0)
            { Require(output.Length + count <= expected, "Embedded text exceeds declared length"); output.Write(buffer, 0, count); }
            Require(output.Length == expected, "Embedded text length differs"); return output.ToArray();
        }
    }
    private static Dictionary<string, string> MethodBodies(Assembly assembly)
    {
        var result = new Dictionary<string, string>();
        foreach (Type type in assembly.GetTypes())
        {
            var methods = type.GetMethods(BindingFlags.DeclaredOnly | BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic).Cast<MethodBase>()
                .Concat(type.GetConstructors(BindingFlags.DeclaredOnly | BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic));
            if (type.TypeInitializer != null) methods = methods.Concat(new[] { type.TypeInitializer });
            foreach (MethodBase method in methods.Distinct())
            {
                MethodBody body = method.GetMethodBody(); if (body == null) continue;
                string key = type.FullName + "::" + method.ToString();
                result.Add(key, Hash(body.GetILAsByteArray()));
            }
        }
        return result;
    }
    private static int Main(string[] args)
    {
        try
        {
            if (args.Length < 5 || args.Length > 6) throw new ArgumentException("exe zip tested-development.dll workspace report.json [build-manifest.json]");
            byte[] executable = File.ReadAllBytes(args[0]); string exeHash = Hash(executable);
            FileVersionInfo version = FileVersionInfo.GetVersionInfo(args[0]);
            const string productName = "宙斯与波塞冬游戏工具0.2-beta";
            Require(version.ProductName == productName && version.ProductVersion == "0.2-beta" && version.FileVersion == "0.2.0.0", "PE product identity differs");
            int pe = BitConverter.ToInt32(executable, 0x3c);
            Require(pe > 0 && BitConverter.ToUInt32(executable, pe) == 0x4550 && BitConverter.ToUInt16(executable, pe + 24 + 68) == 2, "Not a GUI PE executable");
            Assembly candidate = Assembly.Load(executable);
            byte[] testedBytes = File.ReadAllBytes(args[2]);
            Assembly baseline = Assembly.Load(testedBytes);
            Require(candidate.EntryPoint != null && candidate.EntryPoint.DeclaringType.FullName == "ZeusTweaker.Program", "Product entry point differs");
            var currentBodies = MethodBodies(candidate); var testedBodies = MethodBodies(baseline);
            Require(currentBodies.Count == testedBodies.Count && currentBodies.All(row => testedBodies.ContainsKey(row.Key) && testedBodies[row.Key] == row.Value), "Final compiled method bodies differ from the tested development assembly");
            string manifestPath = args.Length == 6 ? args[5] : Path.Combine(Path.GetDirectoryName(Path.GetFullPath(args[0])), "build-manifest.json");
            byte[] manifestBytes = File.ReadAllBytes(manifestPath);
            var build = new JavaScriptSerializer { MaxJsonLength = 16 * 1024 * 1024 }.Deserialize<Dictionary<string, object>>(Encoding.UTF8.GetString(manifestBytes).TrimStart('\uFEFF'));
            Require((string)build["executable_sha256"] == exeHash, "Build manifest executable identity differs");
            var inputs = ((IEnumerable)build["inputs"]).Cast<Dictionary<string, object>>().ToDictionary(row => (string)row["path"], StringComparer.OrdinalIgnoreCase);
            var resources = new List<object>();
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (Dictionary<string, object> row in (IEnumerable)build["embedded_resources"])
            {
                string name = (string)row["name"], path = (string)row["path"], expected = (string)row["sha256"];
                Require(names.Add(name) && inputs.ContainsKey(path), "Duplicate resource or unbound build input");
                var captured = inputs[path];
                Require(expected == (string)captured["sha256"] && Convert.ToInt64(row["bytes"]) == Convert.ToInt64(captured["bytes"]), "Embedded resource is not bound to captured build bytes");
                using (var file = File.OpenRead(InputPath(args[3], path)))
                    Require(file.Length == Convert.ToInt64(row["bytes"]) && StreamHash(file) == expected, "Captured resource file differs: " + name);
                using (Stream resource = candidate.GetManifestResourceStream(name))
                {
                    Require(resource != null && resource.Length == Convert.ToInt64(row["bytes"]), "Embedded resource length differs: " + name);
                    if ((string)row["encoding"] == "gzip-json")
                    {
                        byte[] compressed = StreamBytes(resource);
                        Require(Hash(compressed) == expected, "Compressed embedded data differs: " + name);
                        string source = (string)row["decoded_source"], rawHash = (string)row["decoded_sha256"];
                        int length = Convert.ToInt32(row["decoded_bytes"]);
                        Require(inputs.ContainsKey(source) && rawHash == (string)inputs[source]["sha256"] && length == Convert.ToInt64(inputs[source]["bytes"]), "Decoded resource is not bound to original text");
                        using (var file = File.OpenRead(InputPath(args[3], source)))
                            Require(file.Length == length && StreamHash(file) == rawHash, "Original embedded text source differs: " + name);
                        Require(Hash(InflateText(compressed, length)) == rawHash, "Decoded embedded text differs: " + name);
                    }
                    else { Require((string)row["encoding"] == "raw" && StreamHash(resource) == expected, "Embedded data differs: " + name); }
                }
                resources.Add(new { name = name, sha256 = expected, encoding = row["encoding"] });
            }
            Require(candidate.GetManifestResourceNames().Length == resources.Count, "Unexpected extra embedded resources");
            using (var zip = ZipFile.OpenRead(args[1]))
            {
                Require(zip.Entries.Count == 1 && zip.Entries[0].FullName == Path.GetFileName(args[0]), "ZIP must contain only the final EXE");
                using (var entry = zip.Entries[0].Open()) Require(Hash(StreamBytes(entry)) == exeHash, "ZIP executable differs");
            }
            string zipHash; using (var zip = File.OpenRead(args[1])) zipHash = StreamHash(zip);
            var report = new { passed = true, product = productName, file_version = version.FileVersion,
                executable_sha256 = exeHash, archive_sha256 = zipHash, executable_bytes = executable.Length,
                archive_bytes = new FileInfo(args[1]).Length, zip_executable_matches = true,
                tested_method_bodies_matched = currentBodies.Count, tested_development_sha256 = Hash(testedBytes), build_manifest_sha256 = Hash(manifestBytes),
                embedded_resources = resources, scope = "One final package check; exact tested C# code and data; no GUI or game invoked" };
            File.WriteAllText(args[4], new JavaScriptSerializer().Serialize(report), new UTF8Encoding(false));
            Console.WriteLine("PASS final package: " + currentBodies.Count + " tested method bodies, " + resources.Count + " resources, EXE/ZIP " + exeHash);
            return 0;
        }
        catch (Exception error) { Console.Error.WriteLine(error.ToString()); return 1; }
    }
}
