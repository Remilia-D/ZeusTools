using System;
using System.Collections.Generic;
using System.IO;
namespace ZeusTweaker
{
    // One material library, stored after the original JPEG EOI. Its front remains
    // a valid original JPEG for native modes and safe image-loader fallbacks.
    internal static class ResolutionResources
    {
        internal const string Path = "DATA/Zeus_FE_MainMenu.jpg";
        private static readonly Lazy<byte[]> bytes = new Lazy<byte[]>(Read);
        private static readonly Lazy<byte[]> legacyBytes = new Lazy<byte[]>(ReadLegacy);
        internal static byte[] Bytes() { return (byte[])bytes.Value.Clone(); }
        internal static byte[] LegacyBytes() { return (byte[])legacyBytes.Value.Clone(); }
        internal static byte[] V2Bytes() { return Rebuild(ResolutionResourceV2.Length, ResolutionResourceV2.Prefix, ResolutionResourceV2.Count, ResolutionResourceV2.DataLength, ResolutionResourceV2.Hash); }
        private static byte[] ReadLegacy() { return Rebuild(ResolutionResourceV1.Length, ResolutionResourceV1.Prefix, ResolutionResourceV1.Count, ResolutionResourceV1.DataLength, ResolutionResourceV1.Hash); }
        private static byte[] Rebuild(int length, int prefix, int count, int dataLength, string hash)
        {
            // V1 entries keep their original order and offsets in the new library.
            // Reconstruct exact shipped bytes instead of embedding a second copy.
            byte[] current = bytes.Value, result = new byte[length];
            int currentCount = BitConverter.ToInt32(current, prefix + 8);
            Buffer.BlockCopy(current, 0, result, 0, prefix + 16 + count * 72);
            Buffer.BlockCopy(BitConverter.GetBytes(count), 0, result, prefix + 8, 4);
            Buffer.BlockCopy(BitConverter.GetBytes(dataLength), 0, result, prefix + 12, 4);
            Buffer.BlockCopy(current, prefix + 16 + currentCount * 72, result, prefix + 16 + count * 72, dataLength);
            Buffer.BlockCopy(BitConverter.GetBytes(prefix), 0, result, result.Length - 16, 4);
            Buffer.BlockCopy(BitConverter.GetBytes(result.Length - prefix - 16), 0, result, result.Length - 12, 4);
            Buffer.BlockCopy(System.Text.Encoding.ASCII.GetBytes("ZTRTAIL1"), 0, result, result.Length - 8, 8);
            if (ModelEditService.Sha256(result) != hash)
                throw new InvalidDataException("旧版共用素材重建身份不符。");
            return result;
        }
        private static byte[] Read()
        {
            using (Stream input = typeof(ResolutionResources).Assembly.GetManifestResourceStream("ZeusTools.shared-mainmenu.jpg.gz"))
            {
                if (input == null || input.Length != ResolutionResourceIdentity.PackedLength)
                    throw new InvalidDataException("共用分辨率素材缺失或长度不符。");
                byte[] packed = new byte[input.Length]; int at = 0;
                while (at < packed.Length) { int n = input.Read(packed, at, packed.Length - at); if (n == 0) throw new EndOfStreamException(); at += n; }
                if (ModelEditService.Sha256(packed) != ResolutionResourceIdentity.PackedHash)
                    throw new InvalidDataException("共用分辨率素材压缩包身份不符。");
                return CompressedTextResources.Inflate(packed, 0, packed.Length, ResolutionResourceIdentity.Length,
                    ResolutionResourceIdentity.Hash, 64 * 1024 * 1024);
            }
        }
        internal static IDictionary<string, string> References(bool chinese, bool legacy = false, bool previous = false)
        {
            var result = new Dictionary<string, string>(UnifiedPayload.Shared.ResourceReferences(chinese, null), StringComparer.OrdinalIgnoreCase);
            result[Path] = legacy ? ResolutionResourceV1.Hash : previous ? ResolutionResourceV2.Hash : ResolutionResourceIdentity.Hash;
            return result;
        }
    }
}
