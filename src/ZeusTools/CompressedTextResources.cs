using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Reflection;

namespace ZeusTweaker
{
    internal sealed class CompressedTextRecord
    {
        internal readonly int PackedLength, Length;
        internal readonly string PackedSha256, Sha256;
        internal CompressedTextRecord(int packedLength, string packedSha256, int length, string sha256)
        { PackedLength = packedLength; PackedSha256 = packedSha256; Length = length; Sha256 = sha256; }
    }

    /// <summary>Only fixed embedded text uses this codec; external JSON keeps its existing readers.</summary>
    internal static class CompressedTextResources
    {
        internal const int MaximumTextLength = 8 * 1024 * 1024;

        internal static byte[] ReadBytes(Assembly assembly, string name)
        {
            if (assembly == null) throw new ArgumentNullException("assembly");
            CompressedTextRecord record;
            if (String.IsNullOrWhiteSpace(name) || !CompressedTextIdentity.Records.TryGetValue(name, out record))
                throw new InvalidDataException("压缩文本资源未登记：" + name);
            if (record.PackedLength <= 0 || record.PackedLength > MaximumTextLength || record.Length < 0 || record.Length > MaximumTextLength)
                throw new InvalidDataException("压缩文本资源长度超出上限。");
            byte[] packed;
            using (Stream input = assembly.GetManifestResourceStream(name))
            {
                if (input == null || input.Length != record.PackedLength) throw new InvalidDataException("压缩文本资源缺失或长度不符：" + name);
                packed = new byte[record.PackedLength];
                int at = 0;
                while (at < packed.Length)
                { int count = input.Read(packed, at, packed.Length - at); if (count == 0) throw new InvalidDataException("压缩文本资源提前结束。"); at += count; }
            }
            return Decode(packed, record.PackedLength, record.PackedSha256, record.Length, record.Sha256, MaximumTextLength);
        }

        internal static byte[] Decode(byte[] packed, int packedLength, string packedSha256,
            int length, string sha256, int limit)
        {
            if (packed == null || packed.Length != packedLength || ModelEditService.Sha256(packed) != packedSha256)
                throw new InvalidDataException("压缩文本资源长度或 SHA-256 不符。");
            return Inflate(packed, 0, packed.Length, length, sha256, limit);
        }

        internal static byte[] Inflate(byte[] packed, int offset, int count, int length, string sha256, int limit)
        {
            if (packed == null || offset < 0 || count <= 0 || offset > packed.Length - count || length < 0 || length > limit || limit < 0)
                throw new InvalidDataException("压缩资源范围或解压长度超出上限。");
            // The manifest bounds the output before allocation. Fill one exact-sized
            // array instead of growing a MemoryStream and copying it with ToArray.
            byte[] raw = new byte[length];
            using (MemoryStream source = new MemoryStream(packed, offset, count, false))
            using (GZipStream gzip = new GZipStream(source, CompressionMode.Decompress))
            {
                int at = 0;
                while (at < raw.Length)
                {
                    int read = gzip.Read(raw, at, Math.Min(32768, raw.Length - at));
                    if (read == 0) throw new InvalidDataException("资源解压不足登记长度。");
                    at += read;
                }
                // A full destination is not proof of EOF, including an empty output.
                byte[] extra = new byte[1];
                if (gzip.Read(extra, 0, 1) != 0) throw new InvalidDataException("资源解压超出登记长度。");
            }
            if (raw.Length != length || ModelEditService.Sha256(raw) != sha256)
                throw new InvalidDataException("资源解压长度或 SHA-256 不符。");
            return raw;
        }
    }
}
