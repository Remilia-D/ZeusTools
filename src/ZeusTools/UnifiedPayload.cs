using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;

namespace ZeusTweaker
{
    public sealed class UnifiedCanonicalImage
    {
        public string Key { get; internal set; }
        public string Layout { get; internal set; }
        public bool Chinese { get; internal set; }
        public string Resolution { get; internal set; }
        public bool Animation { get; internal set; }
        public string Sha256 { get; internal set; }
        internal string BaseObject;
        internal object[] Patches;
    }

    public sealed class UnifiedPayload
    {
        private static readonly Lazy<UnifiedPayload> shared = new Lazy<UnifiedPayload>(() => new UnifiedPayload());
        public static UnifiedPayload Shared { get { return shared.Value; } }
        private readonly Dictionary<string, object> metadata;
        private readonly Dictionary<string, object> objects;
        private readonly byte[] packed;
        private readonly List<UnifiedCanonicalImage> canonical;
        private readonly Dictionary<string, byte[]> cache = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        private readonly Queue<string> order = new Queue<string>();
        private long cacheBytes;
        private const long CacheLimit = 48L * 1024 * 1024;
        private const int ObjectLimit = 64 * 1024 * 1024;

        private UnifiedPayload()
        {
            byte[] raw = CompressedTextResources.ReadBytes(typeof(UnifiedPayload).Assembly, "ZeusTools.unified-payload.json");
            if (CompressedTextIdentity.Records["ZeusTools.unified-payload.json"].Sha256 != UnifiedPayloadIdentity.ManifestSha256)
                throw new InvalidDataException("整合资源清单 SHA-256 不符。");
            JavaScriptSerializer json = new JavaScriptSerializer { MaxJsonLength = 16 * 1024 * 1024, RecursionLimit = 128 };
            metadata = Object(json.DeserializeObject(new UTF8Encoding(false, true).GetString(raw)));
            if (Number(metadata["schema"]) != 2) throw new InvalidDataException("未知整合资源格式。");
            packed = Embedded("ZeusTools.unified-payload.bin", 512 * 1024 * 1024);
            if (packed.LongLength != UnifiedPayloadIdentity.PackLength ||
                ModelEditService.Sha256(packed) != UnifiedPayloadIdentity.PackSha256 ||
                Number(metadata["pack_bytes"]) != packed.LongLength ||
                Text(metadata["pack_sha256"]) != UnifiedPayloadIdentity.PackSha256)
                throw new InvalidDataException("整合资源包长度或 SHA-256 不符。");
            objects = Object(metadata["objects"]);
            ValidateObjects();
            foreach (var state in Object(metadata["resources"]).Values) ReadReferences(Object(state));
            ReadReferences(Object(metadata["ddraw"]));
            canonical = Array(metadata["canonical_images"]).Select(item => {
                var row = Object(item);
                string basis = Text(row["base_object"]), hash = Text(row["sha256"]);
                if (!objects.ContainsKey(basis) || !Digest(hash)) throw new InvalidDataException("基础图像对象或身份未登记。");
                return new UnifiedCanonicalImage { Key = Text(row["key"]), Layout = Text(row["layout"]),
                    Chinese = (bool)row["chinese"], Resolution = row["resolution"] as string,
                    Animation = (bool)row["animation"], Sha256 = hash,
                    BaseObject = basis, Patches = Array(row["patches"]) };
            }).ToList();
            if (canonical.Select(c => c.Key).Distinct().Count() != canonical.Count)
                throw new InvalidDataException("资源包有重复的基础图像身份。");
        }

        private void ValidateObjects()
        {
            if (objects.Count == 0 || objects.Count > 4096) throw new InvalidDataException("资源对象数量超出上限。");
            long cursor = 0;
            foreach (var row in objects.OrderBy(p => Number(Object(p.Value)["offset"])))
            {
                var record = Object(row.Value); long at = Number(record["offset"]), count = Number(record["packed_bytes"]);
                long size = Number(record["bytes"]);
                if (!Digest(row.Key) || at != cursor || count <= 0 || at > packed.LongLength - count || size < 0 || size > ObjectLimit)
                    throw new InvalidDataException("资源对象范围不连续、越界或长度异常。");
                string encoding = Text(record["encoding"]);
                if (encoding == "gzip-delta-ranges-v1")
                {
                    string basis = Text(record["base_object"]);
                    object baseValue;
                    if (!Digest(basis) || basis == row.Key || !objects.TryGetValue(basis, out baseValue))
                        throw new InvalidDataException("基础差分对象的原始基底未登记。");
                    var baseRecord = Object(baseValue);
                    if (Text(baseRecord["encoding"]) != "gzip" || Number(baseRecord["bytes"]) != size)
                        throw new InvalidDataException("基础差分只允许引用同长度的完整对象，不能形成递归链。");
                    long deltaLength = Number(record["delta_bytes"]);
                    if (deltaLength < 16 || deltaLength > UnifiedPayloadDelta.MaximumEncodedLength || !Digest(Text(record["delta_sha256"])))
                        throw new InvalidDataException("基础差分长度或身份无效。");
                }
                else if (encoding != "gzip") throw new InvalidDataException("未知资源对象编码。");
                cursor += count;
            }
            if (cursor != packed.LongLength) throw new InvalidDataException("资源包有尾随数据。");
        }

        public IEnumerable<UnifiedCanonicalImage> CanonicalImages { get { return canonical.AsReadOnly(); } }
        public string[] Resolutions { get { return Array(metadata["resolutions"]).Select(Text).ToArray(); } }
        public UnifiedCanonicalImage GetCanonical(bool chinese, string resolution, bool animation)
        {
            return canonical.Single(c => c.Layout == (chinese ? "compact" : "source") && c.Resolution == resolution && c.Animation == animation);
        }
        public byte[] ReadCanonical(UnifiedCanonicalImage image)
        {
            if (image == null || !canonical.Contains(image)) throw new InvalidDataException("基础图像未登记。");
            byte[] raw = ReadObject(image.BaseObject); int end = 0;
            foreach (object patch in image.Patches)
            {
                object[] row = Array(patch); int at = checked((int)Number(row[0]));
                byte[] value = DecodeHex(Text(row[1]));
                if (at < end || at > raw.Length - value.Length) throw new InvalidDataException("基础图像差异越界或重叠。");
                Buffer.BlockCopy(value, 0, raw, at, value.Length); end = at + value.Length;
            }
            if (ModelEditService.Sha256(raw) != image.Sha256) throw new InvalidDataException("基础图像重建 SHA-256 不符。");
            return raw;
        }
        public Dictionary<string, byte[]> Resources(bool chinese, string resolution)
        { return ReadFiles(Object(Object(metadata["resources"])[StateKey(chinese, resolution)])); }
        public Dictionary<string, byte[]> DDrawFiles() { return ReadFiles(Object(metadata["ddraw"])); }
        public IDictionary<string, string> ResourceReferences(bool chinese, string resolution, bool runtime = false)
        { if (runtime) return ResolutionResources.References(chinese); return ReadReferences(Object(Object(metadata["resources"])[StateKey(chinese, resolution)])); }
        public IDictionary<string, string> DDrawReferences() { return ReadReferences(Object(metadata["ddraw"])); }
        internal IEnumerable<string> ManagedTargetPaths
        {
            get { return Object(metadata["resources"]).Values.SelectMany(value => Object(value).Keys)
                .Concat(Object(metadata["ddraw"]).Keys).Select(SafePath).Distinct(StringComparer.OrdinalIgnoreCase).ToArray(); }
        }
        public int ObjectLength(string digest)
        {
            if (digest == ResolutionResourceIdentity.Hash) return ResolutionResourceIdentity.Length;
            if (digest == ResolutionResourceV1.Hash) return ResolutionResourceV1.Length; if (digest == ResolutionResourceV2.Hash) return ResolutionResourceV2.Length;
            object value;
            if (!Digest(digest) || !objects.TryGetValue(digest, out value)) throw new InvalidDataException("资源对象未登记。");
            return checked((int)Number(Object(value)["bytes"]));
        }
        public IList<Dictionary<string, string>> ResourceGenerations(bool chinese, string resolution, bool runtime = false)
        {
            if (runtime) return new List<Dictionary<string, string>> {
                new Dictionary<string, string>(ResolutionResources.References(chinese), StringComparer.OrdinalIgnoreCase),
                new Dictionary<string, string>(ResolutionResources.References(chinese, false, true), StringComparer.OrdinalIgnoreCase),
                new Dictionary<string, string>(ResolutionResources.References(chinese, true), StringComparer.OrdinalIgnoreCase) };
            return Array(Object(metadata["resource_generations"])[StateKey(chinese, resolution)]).Select(g =>
                Object(g).ToDictionary(p => SafePath(p.Key), p => Text(p.Value), StringComparer.OrdinalIgnoreCase)).ToList();
        }
        public HashSet<string> KnownHashes(string path)
        {
            object values; var all = Object(metadata["known_hashes"]);
            var pair = all.FirstOrDefault(p => String.Equals(p.Key, path, StringComparison.OrdinalIgnoreCase));
            values = pair.Value;
            var result = values == null ? new HashSet<string>(StringComparer.OrdinalIgnoreCase) : new HashSet<string>(Array(values).Select(Text), StringComparer.OrdinalIgnoreCase);
            if (String.Equals(path, ResolutionResources.Path, StringComparison.OrdinalIgnoreCase)) {
                result.Add(ResolutionResourceIdentity.Hash); result.Add(ResolutionResourceV1.Hash); result.Add(ResolutionResourceV2.Hash);
            }
            return result;
        }
        public int IdentityLength(string digest) { if (digest == ResolutionResourceIdentity.Hash) return ResolutionResourceIdentity.Length; if (digest == ResolutionResourceV1.Hash) return ResolutionResourceV1.Length; if (digest == ResolutionResourceV2.Hash) return ResolutionResourceV2.Length; return checked((int)Number(Object(metadata["identity_sizes"])[digest])); }
        public IEnumerable<string> ObjectDigests { get { return objects.Keys.OrderBy(k => k).ToArray(); } }
        public byte[] ReadObject(string digest)
        {
            if (digest == ResolutionResourceIdentity.Hash) return ResolutionResources.Bytes();
            if (digest == ResolutionResourceV1.Hash) return ResolutionResources.LegacyBytes();
            if (digest == ResolutionResourceV2.Hash) return ResolutionResources.V2Bytes();
            if (!Digest(digest) || !objects.ContainsKey(digest)) throw new InvalidDataException("资源对象未登记。");
            lock (cache)
            {
                byte[] existing; if (cache.TryGetValue(digest, out existing)) return (byte[])existing.Clone();
                var row = Object(objects[digest]); int expected = checked((int)Number(row["bytes"]));
                byte[] raw;
                if (Text(row["encoding"]) == "gzip-delta-ranges-v1")
                {
                    string basis = Text(row["base_object"]);
                    var baseRecord = Object(objects[basis]);
                    if (Text(baseRecord["encoding"]) != "gzip" || Number(baseRecord["bytes"]) != expected)
                        throw new InvalidDataException("基础差分的基底不是同长度完整对象。");
                    byte[] delta = InflateRecord(row, checked((int)Number(row["delta_bytes"])), Text(row["delta_sha256"]), UnifiedPayloadDelta.MaximumEncodedLength);
                    raw = UnifiedPayloadDelta.Apply(ReadObject(basis), delta, expected);
                    if (raw.Length != expected || ModelEditService.Sha256(raw) != digest) throw new InvalidDataException("基础差分重建长度或 SHA-256 不符。");
                }
                else raw = InflateRecord(row, expected, digest, ObjectLimit);
                while (order.Count > 0 && cacheBytes + raw.LongLength > CacheLimit)
                { string old = order.Dequeue(); cacheBytes -= cache[old].LongLength; cache.Remove(old); }
                if (raw.LongLength <= CacheLimit) { cache.Add(digest, raw); order.Enqueue(digest); cacheBytes += raw.LongLength; }
                return (byte[])raw.Clone();
            }
        }
        private Dictionary<string, byte[]> ReadFiles(Dictionary<string, object> refs)
        { return ReadReferences(refs).ToDictionary(p => p.Key, p => ReadObject(p.Value), StringComparer.OrdinalIgnoreCase); }
        private Dictionary<string, string> ReadReferences(Dictionary<string, object> refs)
        {
            var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in refs)
            {
                string path = SafePath(item.Key), hash = Text(item.Value);
                ObjectLength(hash);
                result.Add(path, hash);
            }
            return result;
        }
        private byte[] InflateRecord(Dictionary<string, object> record, int length, string sha256, int limit)
        {
            return CompressedTextResources.Inflate(packed, checked((int)Number(record["offset"])),
                checked((int)Number(record["packed_bytes"])), length, sha256, limit);
        }
        private static string StateKey(bool chinese, string resolution) { return (chinese ? "zh:" : "en:") + (resolution ?? "original"); }
        private static string SafePath(string path)
        {
            string normalized = path.Replace('\\', '/');
            if (String.IsNullOrWhiteSpace(path) || normalized.StartsWith("/") || normalized.Contains(":") ||
                normalized.Split('/').Any(p => p == "" || p == "." || p == "..")) throw new InvalidDataException("资源路径无效。");
            return normalized;
        }
        private static bool Digest(string value) { return value != null && value.Length == 64 && value.All(c => "0123456789abcdef".Contains(c)); }
        private static byte[] DecodeHex(string value)
        {
            if (value.Length % 2 != 0 || value.Any(c => !"0123456789abcdef".Contains(c)))
                throw new InvalidDataException("基础图像差异不是连续十六进制字节。");
            byte[] result = new byte[value.Length / 2];
            for (int i = 0; i < result.Length; i++) result[i] = Convert.ToByte(value.Substring(i * 2, 2), 16);
            return result;
        }
        private static Dictionary<string, object> Object(object value) { return value as Dictionary<string, object> ?? throwObject(); }
        private static Dictionary<string, object> throwObject() { throw new InvalidDataException("资源清单对象格式错误。"); }
        private static object[] Array(object value) { var result = value as object[]; if (result == null) throw new InvalidDataException("资源清单数组格式错误。"); return result; }
        private static string Text(object value) { var result = value as string; if (result == null) throw new InvalidDataException("资源清单字符串格式错误。"); return result; }
        private static long Number(object value) { if (!(value is int) && !(value is long)) throw new InvalidDataException("资源清单整数格式错误。"); return Convert.ToInt64(value); }
        private static byte[] Embedded(string name, int limit)
        {
            using (Stream input = typeof(UnifiedPayload).Assembly.GetManifestResourceStream(name))
            {
                if (input == null || input.Length < 0 || input.Length > limit) throw new InvalidDataException("内嵌资源缺失或过大：" + name);
                byte[] raw = new byte[checked((int)input.Length)]; int at = 0;
                while (at < raw.Length) { int n = input.Read(raw, at, raw.Length - at); if (n == 0) throw new EndOfStreamException(); at += n; }
                return raw;
            }
        }
    }
}
