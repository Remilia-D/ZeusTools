using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;

namespace ZeusTweaker
{
    // Exact published 0.9 recipes, independently frozen before correcting the emitter.
    internal static class MarketStock09Layout
    {
        public sealed class Row { public string id { get; set; } public Span[] ranges { get; set; } }
        public sealed class Span { public int offset { get; set; } public string original { get; set; } public string patched { get; set; } }
        private static readonly Dictionary<string, Row[]> Frozen = Load();
        private static Dictionary<string, Row[]> Load()
        {
            byte[] compressed = Convert.FromBase64String(MarketStock09Data.Payload);
            using (var input = new MemoryStream(compressed))
            using (var gzip = new GZipStream(input, CompressionMode.Decompress))
            using (var output = new MemoryStream())
            {
                byte[] buffer = new byte[4096]; int count;
                while ((count = gzip.Read(buffer, 0, buffer.Length)) != 0)
                {
                    if (output.Length + count > MarketStock09Data.Length) throw new InvalidDataException("冻结市场载荷长度越界。");
                    output.Write(buffer, 0, count);
                }
                byte[] bytes = output.ToArray();
                if (bytes.Length != MarketStock09Data.Length || ModelEditService.Sha256(bytes) != MarketStock09Data.Sha256)
                    throw new InvalidDataException("冻结市场载荷身份不符。");
                return new JavaScriptSerializer { MaxJsonLength = Int32.MaxValue }.Deserialize<Dictionary<string, Row[]>>(Encoding.UTF8.GetString(bytes));
            }
        }
        private static ExecutablePatchRange[] Ranges(Row row)
        {
            return row.ranges.Select(r => ExecutablePatchRange.Create(r.offset,
                Convert.FromBase64String(r.original), Convert.FromBase64String(r.patched))).ToArray();
        }
        internal static IEnumerable<ExecutablePatchVariant> RecognitionVariants(GameVersionFamily family)
        {
            Row[] rows; if (!Frozen.TryGetValue(family.ToString(), out rows)) return new ExecutablePatchVariant[0];
            return rows.Select(r => ExecutablePatchVariant.Create(r.id + "-09", "0.9市场布局", Ranges(r))).ToArray();
        }
        internal static bool NormalizeHistorical(ref byte[] bytes, ExecutablePatchCatalog catalog)
        {
            Row[] rows; if (!Frozen.TryGetValue(catalog.Family.ToString(), out rows)) return false;
            foreach (Row row in rows)
            {
                var ranges = Ranges(row);
                byte[] candidate = bytes;
                if (!ranges.All(r => r.FileOffset <= candidate.Length - r.Length &&
                    candidate.Skip(r.FileOffset).Take(r.Length).SequenceEqual(r.PatchedBytes))) continue;
                byte[] upgraded = (byte[])bytes.Clone();
                foreach (var range in catalog.Find(RetiredMarketPatchCatalog.CargoId).FindVariant(row.id).Ranges)
                    Buffer.BlockCopy(range.PatchedBytes, 0, upgraded, range.FileOffset, range.Length);
                bytes = upgraded; return true;
            }
            return false;
        }
    }
}
