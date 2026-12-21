using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace ZeusTweaker
{
    // The exact recovery-only archive is decoded into the same typed records.
    // Definition/range construction and all historic checks still run afterward.
    internal static class RetiredMarketDataReader
    {
        private const int MaximumExpandedLength = 8 * 1024 * 1024;
        private const int MaximumCount = 100000;
        private static readonly Encoding Utf8 = new UTF8Encoding(false, true);

        internal static FrozenMarketRecovery.Root LoadEmbedded()
        {
            byte[] packed;
            using (Stream input = typeof(RetiredMarketDataReader).Assembly.GetManifestResourceStream(RetiredMarketPayload.Resource))
            {
                if (input == null || input.Length != RetiredMarketPayload.Length)
                    throw new InvalidDataException("旧市场恢复树缺失或长度不符。");
                packed = new byte[RetiredMarketPayload.Length];
                int read = 0;
                while (read < packed.Length)
                {
                    int count = input.Read(packed, read, packed.Length - read);
                    if (count == 0) throw new EndOfStreamException();
                    read += count;
                }
            }
            return DecodePayload(packed);
        }

        private static FrozenMarketRecovery.Root DecodePayload(byte[] packed)
        {
            if (packed == null || packed.Length != RetiredMarketPayload.Length ||
                ModelEditService.Sha256(packed) != RetiredMarketPayload.PayloadSha256)
                throw new InvalidDataException("旧市场恢复树长度或SHA-256不符。");
            using (MemoryStream input = new MemoryStream(packed, false))
            using (GZipStream gzip = new GZipStream(input, CompressionMode.Decompress))
            using (MemoryStream output = new MemoryStream())
            {
                byte[] buffer = new byte[32768];
                int count;
                while ((count = gzip.Read(buffer, 0, buffer.Length)) != 0)
                {
                    if (output.Length + count > MaximumExpandedLength ||
                        output.Length + count > RetiredMarketPayload.ExpandedLength)
                        throw new InvalidDataException("旧市场恢复树超出登记长度。");
                    output.Write(buffer, 0, count);
                }
                if (output.Length != RetiredMarketPayload.ExpandedLength)
                    throw new InvalidDataException("旧市场恢复树解压长度不符。");
                return ReadRoot(output.ToArray());
            }
        }

        private static FrozenMarketRecovery.Root ReadRoot(byte[] bytes)
        {
            if (bytes == null || bytes.Length > MaximumExpandedLength)
                throw new InvalidDataException("旧市场恢复树长度无效。");
            using (MemoryStream stream = new MemoryStream(bytes, false))
            using (BinaryReader reader = new BinaryReader(stream, Utf8))
            {
                if (Encoding.ASCII.GetString(ReadBytes(reader, 8)) != "ZTMR0001" ||
                    Hex(ReadBytes(reader, 32)) != RetiredMarketPayload.SourceArchiveSha256 ||
                    reader.ReadInt32() != 1 || Hex(ReadBytes(reader, 32)) != RetiredMarketPayload.SourceExeSha256)
                    throw new InvalidDataException("旧市场恢复树版本或来源指纹不符。");
                int count = ReadCount(reader, 4);
                string[] strings = new string[count];
                var unique = new HashSet<string>(StringComparer.Ordinal);
                for (int i = 0; i < count; i++)
                {
                    int length = ReadCount(reader, 1, MaximumExpandedLength);
                    strings[i] = Utf8.GetString(ReadBytes(reader, length));
                    if (!unique.Add(strings[i])) throw new InvalidDataException("旧市场恢复树字符串重复。");
                }
                if (reader.ReadInt32() != 2) throw new InvalidDataException("旧市场恢复树家族数量不符。");
                var root = new FrozenMarketRecovery.Root
                {
                    families = new Dictionary<string, FrozenMarketRecovery.FamilyData>(StringComparer.Ordinal),
                    logistics_maps = new Dictionary<string, FrozenMarketRecovery.MapData>(StringComparer.Ordinal)
                };
                foreach (string family in new[] { "EngGog", "ChineseCompact" })
                    root.families.Add(family, ReadFamily(reader, strings));
                if (reader.ReadInt32() != 4) throw new InvalidDataException("旧市场恢复树物流表数量不符。");
                foreach (string version in new[] { "V4", "V5", "V6", "Current" })
                {
                    int[] offsets = ReadArray(reader, 4, delegate { return reader.ReadInt32(); });
                    uint[] targets = ReadArray(reader, 4, delegate { return reader.ReadUInt32(); });
                    if (offsets.Length != targets.Length)
                        throw new InvalidDataException("旧市场恢复树物流引用数量不符。");
                    root.logistics_maps.Add(version, new FrozenMarketRecovery.MapData { offsets = offsets, targets = targets });
                }
                if (stream.Position != stream.Length) throw new InvalidDataException("旧市场恢复树存在未知尾部。");
                return root;
            }
        }

        private static FrozenMarketRecovery.FamilyData ReadFamily(BinaryReader reader, string[] strings)
        {
            return new FrozenMarketRecovery.FamilyData
            {
                features = ReadArray(reader, 24, delegate
                {
                    return new FrozenMarketRecovery.FeatureData
                    {
                        id = ReadString(reader, strings), name = ReadString(reader, strings),
                        original = ReadVariant(reader, strings),
                        history = ReadArray(reader, 12, delegate { return ReadVariant(reader, strings); })
                    };
                }),
                walker_history = ReadArray(reader, 12, delegate { return ReadVariant(reader, strings); }),
                stock_without_cargo = ReadArray(reader, 12, delegate { return ReadVariant(reader, strings); }),
                walker_frame_original = ReadArray(reader, 12, delegate { return ReadRange(reader, strings); }),
                walker_selection = ReadArray(reader, 8, delegate { return ReadSelection(reader, strings); }),
                supply_shapes = ReadArray(reader, 8, delegate { return ReadSelection(reader, strings); }),
                walker_core = ReadArray(reader, 16, delegate { return ReadShape(reader, strings); }),
                walker_assistant = ReadArray(reader, 16, delegate { return ReadShape(reader, strings); }),
                walker_frame = ReadArray(reader, 16, delegate { return ReadShape(reader, strings); })
            };
        }

        private static FrozenMarketRecovery.VariantData ReadVariant(BinaryReader reader, string[] strings)
        {
            return new FrozenMarketRecovery.VariantData
            {
                id = ReadString(reader, strings), name = ReadString(reader, strings),
                ranges = ReadArray(reader, 12, delegate { return ReadRange(reader, strings); })
            };
        }

        private static FrozenMarketRecovery.RangeData ReadRange(BinaryReader reader, string[] strings)
        {
            return new FrozenMarketRecovery.RangeData
            {
                offset = reader.ReadInt32(), original = ReadString(reader, strings), patched = ReadString(reader, strings)
            };
        }

        private static FrozenMarketRecovery.SelectionData ReadSelection(BinaryReader reader, string[] strings)
        {
            return new FrozenMarketRecovery.SelectionData
            {
                name = ReadString(reader, strings), ranges = ReadArray(reader, 12, delegate { return ReadRange(reader, strings); })
            };
        }

        private static FrozenMarketRecovery.ShapeData ReadShape(BinaryReader reader, string[] strings)
        {
            return new FrozenMarketRecovery.ShapeData
            {
                name = ReadString(reader, strings), start = reader.ReadInt32(), code = ReadString(reader, strings),
                refs = ReadArray(reader, 8, delegate
                {
                    return new FrozenMarketRecovery.RefData { offset = reader.ReadInt32(), target = reader.ReadUInt32() };
                })
            };
        }

        private static T[] ReadArray<T>(BinaryReader reader, int minimumBytes, Func<T> read)
        {
            int count = ReadCount(reader, minimumBytes);
            T[] values = new T[count];
            for (int i = 0; i < count; i++) values[i] = read();
            return values;
        }

        private static int ReadCount(BinaryReader reader, int minimumBytes, int maximum = MaximumCount)
        {
            int count = reader.ReadInt32();
            if (count < 0 || count > maximum || count > (reader.BaseStream.Length - reader.BaseStream.Position) / minimumBytes)
                throw new InvalidDataException("旧市场恢复树条目数或长度无效。");
            return count;
        }

        private static string ReadString(BinaryReader reader, string[] strings)
        {
            int index = reader.ReadInt32();
            if (index == -1) return null; // Absent supply name/original in the pinned archive.
            if (index < 0 || index >= strings.Length) throw new InvalidDataException("旧市场恢复树字符串索引无效。");
            return strings[index];
        }

        private static byte[] ReadBytes(BinaryReader reader, int count)
        {
            byte[] value = reader.ReadBytes(count);
            if (value.Length != count) throw new EndOfStreamException();
            return value;
        }

        private static string Hex(byte[] value)
        {
            return BitConverter.ToString(value).Replace("-", "").ToLowerInvariant();
        }
    }
}
