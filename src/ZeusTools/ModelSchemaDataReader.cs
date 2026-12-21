using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;

namespace ZeusTweaker
{
    // Only embedded, source-locked metadata uses this codec. External schemas
    // keep their JSON parser. Both paths run the same ModelFieldSchema checks.
    internal static class ModelSchemaDataReader
    {
        private const int MaximumExpandedLength = 8 * 1024 * 1024;
        private const int MaximumNodes = 500000;
        private const int MaximumDepth = 100;
        private static readonly Encoding Utf8 = new UTF8Encoding(false, true);

        internal static Dictionary<string, object>[] LoadEmbedded()
        {
            byte[] packed;
            using (Stream input = typeof(ModelSchemaDataReader).Assembly.GetManifestResourceStream(ModelSchemaPayload.Resource))
            {
                if (input == null) throw new InvalidDataException("缺少内嵌 Model 字段树。");
                if (input.Length != ModelSchemaPayload.Length)
                    throw new InvalidDataException("内嵌 Model 字段树长度不符。");
                packed = new byte[ModelSchemaPayload.Length];
                int read = 0;
                while (read < packed.Length)
                {
                    int count = input.Read(packed, read, packed.Length - read);
                    if (count == 0) throw new EndOfStreamException();
                    read += count;
                }
            }
            using (SHA256 hash = SHA256.Create())
            {
                if (Hex(hash.ComputeHash(packed)) != ModelSchemaPayload.PayloadSha256)
                    throw new InvalidDataException("内嵌 Model 字段树指纹不符。");
            }
            using (MemoryStream input = new MemoryStream(packed, false))
            using (GZipStream gzip = new GZipStream(input, CompressionMode.Decompress))
            using (MemoryStream output = new MemoryStream())
            {
                byte[] buffer = new byte[32768];
                int count;
                while ((count = gzip.Read(buffer, 0, buffer.Length)) != 0)
                {
                    if (output.Length + count > MaximumExpandedLength ||
                        output.Length + count > ModelSchemaPayload.ExpandedLength)
                        throw new InvalidDataException("Model 字段树超出登记长度。");
                    output.Write(buffer, 0, count);
                }
                if (output.Length != ModelSchemaPayload.ExpandedLength)
                    throw new InvalidDataException("Model 字段树解压长度不符。");
                return ReadTrees(output.ToArray());
            }
        }

        private static string Hex(byte[] value)
        {
            return BitConverter.ToString(value).Replace("-", "").ToLowerInvariant();
        }

        private static Dictionary<string, object>[] ReadTrees(byte[] bytes)
        {
            if (bytes == null || bytes.Length > MaximumExpandedLength)
                throw new InvalidDataException("Model 字段树长度无效。");
            using (MemoryStream stream = new MemoryStream(bytes, false))
            using (BinaryReader reader = new BinaryReader(stream, Utf8))
            {
                if (Encoding.ASCII.GetString(reader.ReadBytes(8)) != "ZTMS0002")
                    throw new InvalidDataException("Model 字段树版本不符。");
                foreach (string expected in new[] { ModelSchemaPayload.ModelSourceSha256, ModelSchemaPayload.FigureSourceSha256 })
                    if (Hex(reader.ReadBytes(32)) != expected)
                        throw new InvalidDataException("Model 字段树来源指纹不符。");
                int count = reader.ReadInt32();
                if (count < 0 || count > MaximumNodes || count > (stream.Length - stream.Position) / 4)
                    throw new InvalidDataException("Model 字段树字符串表数量无效。");
                string[] strings = new string[count];
                for (int i = 0; i < count; i++) strings[i] = ReadText(reader);
                int nodes = 0;
                Dictionary<string, object> model = ReadValue(reader, strings, 0, ref nodes) as Dictionary<string, object>;
                Dictionary<string, object> figure = ReadValue(reader, strings, 0, ref nodes) as Dictionary<string, object>;
                if (model == null || figure == null || stream.Position != stream.Length)
                    throw new InvalidDataException("Model 字段树根或尾部无效。");
                return new[] { model, figure };
            }
        }

        private static object ReadValue(BinaryReader reader, string[] strings, int depth, ref int nodes)
        {
            if (depth > MaximumDepth || ++nodes > MaximumNodes)
                throw new InvalidDataException("Model 字段树结构超限。");
            byte kind = reader.ReadByte();
            if (kind == 1 || kind == 2)
            {
                int count = reader.ReadInt32();
                if (count < 0 || count > MaximumNodes - nodes || count > reader.BaseStream.Length - reader.BaseStream.Position)
                    throw new InvalidDataException("Model 字段树条目数无效。");
                if (kind == 1)
                {
                    Dictionary<string, object> map = new Dictionary<string, object>(count, StringComparer.Ordinal);
                    for (int i = 0; i < count; i++)
                    {
                        string key = ReadString(reader, strings);
                        if (map.ContainsKey(key)) throw new InvalidDataException("Model 字段树键重复。");
                        map.Add(key, ReadValue(reader, strings, depth + 1, ref nodes));
                    }
                    return map;
                }
                object[] array = new object[count];
                for (int i = 0; i < count; i++) array[i] = ReadValue(reader, strings, depth + 1, ref nodes);
                return array;
            }
            if (kind == 3) return ReadString(reader, strings);
            if (kind == 4) return reader.ReadInt32();
            if (kind == 5) return false;
            if (kind == 6) return true;
            if (kind == 7) return null;
            throw new InvalidDataException("Model 字段树类型无效。");
        }

        private static string ReadString(BinaryReader reader, string[] strings)
        {
            int index = reader.ReadInt32();
            if (index < 0 || index >= strings.Length)
                throw new InvalidDataException("Model 字段树字符串索引无效。");
            return strings[index];
        }

        private static string ReadText(BinaryReader reader)
        {
            int length = reader.ReadInt32();
            if (length < 0 || length > reader.BaseStream.Length - reader.BaseStream.Position)
                throw new InvalidDataException("Model 字段树字符串长度无效。");
            byte[] bytes = reader.ReadBytes(length);
            if (bytes.Length != length) throw new EndOfStreamException();
            return Utf8.GetString(bytes);
        }
    }
}
