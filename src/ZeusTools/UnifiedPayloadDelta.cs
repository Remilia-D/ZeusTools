using System;
using System.IO;
using System.Text;

namespace ZeusTweaker
{
    // A single full, SHA-verified object followed by explicit replacement ranges.
    // Delta objects never serve as another delta object's base.
    internal static class UnifiedPayloadDelta
    {
        internal const int MaximumEncodedLength = 8 * 1024 * 1024;
        private static readonly byte[] Magic = Encoding.ASCII.GetBytes("ZTDLT01\0");

        internal static byte[] Apply(byte[] basis, byte[] encoded, int expectedLength)
        {
            if (basis == null || encoded == null || basis.Length != expectedLength || encoded.Length < 16 || encoded.Length > MaximumEncodedLength)
                throw new InvalidDataException("基础图像差分长度不符。");
            using (MemoryStream input = new MemoryStream(encoded, false))
            using (BinaryReader reader = new BinaryReader(input))
            {
                for (int i = 0; i < Magic.Length; i++)
                    if (reader.ReadByte() != Magic[i]) throw new InvalidDataException("基础图像差分格式无效。");
                uint length = reader.ReadUInt32(), ranges = reader.ReadUInt32();
                if (length != expectedLength || ranges > expectedLength) throw new InvalidDataException("基础图像差分声明超出上限。");
                byte[] output = (byte[])basis.Clone(); int end = 0;
                for (uint i = 0; i < ranges; i++)
                {
                    if (input.Length - input.Position < 8) throw new InvalidDataException("基础图像差分条目不完整。");
                    uint offset = reader.ReadUInt32(), count = reader.ReadUInt32();
                    if (count == 0 || offset < end || offset > output.Length || count > output.Length - offset || count > input.Length - input.Position)
                        throw new InvalidDataException("基础图像差分越界、重叠或数据不足。");
                    byte[] value = reader.ReadBytes((int)count);
                    Buffer.BlockCopy(value, 0, output, (int)offset, value.Length); end = (int)(offset + count);
                }
                if (input.Position != input.Length) throw new InvalidDataException("基础图像差分有尾随数据。");
                return output;
            }
        }
    }
}
