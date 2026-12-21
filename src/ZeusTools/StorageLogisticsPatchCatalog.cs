using System;
using System.Collections.Generic;
using System.Linq;

namespace ZeusTweaker
{
    /// <summary>
    /// 仓储人员的单趟载量候选。直接改写原版数量立即数，保留原有取货、扣库、卸货、预约和返库状态机。
    /// </summary>
    internal static class StorageLogisticsPatchCatalog
    {
        internal const string StorageLogisticsId = "storage-logistics-load";
        internal const int CodeStart = 0x3000;
        internal const int CodeEnd = 0x3080;
        private const int GuardSlotSize = 0x40;

        private const uint ImageBase = 0x00400000;
        private const int OriginalLoad = 400;

        private sealed class QuantityOperand
        {
            internal readonly uint ImageVa;
            internal readonly string OriginalInstruction;
            internal readonly int ImmediateOffset;
            internal readonly int ImmediateSize;
            internal readonly string Purpose;

            internal QuantityOperand(uint imageVa, string originalInstruction, int immediateOffset,
                int immediateSize, string purpose)
            {
                ImageVa = imageVa;
                OriginalInstruction = originalInstruction;
                ImmediateOffset = immediateOffset;
                ImmediateSize = immediateSize;
                Purpose = purpose;
            }
        }

        private sealed class ReservationGuard
        {
            internal readonly uint ImageVa;
            internal readonly uint ReservationFieldOffset;
            internal readonly uint ContinueRva;
            internal readonly uint RejectRva;
            internal readonly string OriginalInstruction;

            internal ReservationGuard(uint imageVa, uint reservationFieldOffset, uint continueRva,
                uint rejectRva, string originalInstruction)
            {
                ImageVa = imageVa;
                ReservationFieldOffset = reservationFieldOffset;
                ContinueRva = continueRva;
                RejectRva = rejectRva;
                OriginalInstruction = originalInstruction;
            }
        }

        // GOG 原版逐字节锚来自 T150。文件偏移与代码 RVA 相同（两者的节起始均为 0x1000）。
        // 每处只改写原 400 点数量操作数，保留完整指令和原有条件分支。
        private static readonly QuantityOperand[] QuantityOperands =
        {
            new QuantityOperand(0x005B4E0C, "3D 90 01 00 00", 1, 4, "Figure 36 主动送货数量比较"),
            new QuantityOperand(0x005B4E13, "B8 90 01 00 00", 1, 4, "Figure 36 主动送货数量上限"),
            new QuantityOperand(0x005B4FAD, "66 3D 90 01", 2, 2, "Figure 9 粮仓主动出货比较"),
            new QuantityOperand(0x005B4FB3, "C7 44 24 40 90 01 00 00", 4, 4, "Figure 9 粮仓主动出货上限"),
            new QuantityOperand(0x005B4FD0, "3D 90 01 00 00", 1, 4, "Figure 9 货栈主动出货比较"),
            new QuantityOperand(0x005B4FD7, "C7 44 24 40 90 01 00 00", 4, 4, "Figure 9 货栈主动出货上限"),
            new QuantityOperand(0x005B59F3, "3D 90 01 00 00", 1, 4, "贸易仓储主动出货比较"),
            new QuantityOperand(0x005B59FA, "B8 90 01 00 00", 1, 4, "贸易仓储主动出货上限"),

            new QuantityOperand(0x004B0235, "68 90 01 00 00", 1, 4, "Figure 9 首次源选择请求"),
            new QuantityOperand(0x004B02EF, "68 90 01 00 00", 1, 4, "Figure 9 资源源选择请求"),
            new QuantityOperand(0x004B0659, "68 90 01 00 00", 1, 4, "Figure 9 到源仓后的实际取货请求"),
            new QuantityOperand(0x004B0691, "3D 90 01 00 00", 1, 4, "Figure 9 未取余量比较"),
            new QuantityOperand(0x004B06C9, "66 C7 80 FC D7 DB 00 90 01", 7, 2, "Figure 9 满载实载写入"),
            new QuantityOperand(0x004B06D4, "B9 90 01 00 00", 1, 4, "Figure 9 部分装货差值基数")
        };

        // 两类 Figure 9 预约和当前货量都累加在有符号 WORD 中。正常准入时先限制
        // 已预约总量，使本次最大载量加入后不超过 Int16.MaxValue。
        // 这两个 guard 只覆盖原 movsx，不引用人物偏移或人物数组步长。
        private static readonly ReservationGuard[] ReservationGuards =
        {
            new ReservationGuard(0x0048A970, 0x0092E74A, 0x0008A977, 0x0008A97F,
                "0F BF 89 4A E7 92 00"),
            new ReservationGuard(0x0048A9AE, 0x0092E76E, 0x0008A9B5, 0x0008A9BD,
                "0F BF 89 6E E7 92 00")
        };

        internal static bool IsCandidateId(string id)
        {
            return String.Equals(id, StorageLogisticsId, StringComparison.Ordinal);
        }

        internal static IEnumerable<ExecutablePatchDefinition> CreateDefinitions(GameVersionFamily family)
        {
            uint containerRva;
            uint containerRaw;
            if (family == GameVersionFamily.EngGog)
            {
                containerRva = PeSectionService.EngGogContainerRva;
                containerRaw = PeSectionService.EngGogContainerFileOffset;
            }
            else if (family == GameVersionFamily.ChineseCompact)
            {
                containerRva = PeSectionService.ChineseCompactContainerRva;
                containerRaw = PeSectionService.ChineseCompactContainerFileOffset;
            }
            else
            {
                throw new ArgumentOutOfRangeException("family", "仓储物流候选仅支持 ENG GOG 与汉化 compact 版本。");
            }

            List<ExecutablePatchVariant> variants = new List<ExecutablePatchVariant>();
            foreach (int factor in new[] { 2, 4, 8 })
                variants.Add(CreateVariant(factor, containerRva, containerRaw));

            ExecutablePatchVariant original = ExecutablePatchVariant.Create("original", "原版",
                variants[0].Ranges.Select(range => ExecutablePatchRange.Create(
                    range.FileOffset, range.OriginalBytes, range.OriginalBytes)).ToArray());
            variants.Insert(0, original);

            return new[]
            {
                ExecutablePatchDefinition.CreateVariantComposite(StorageLogisticsId,
                    "仓储物流单次运输量", false, "2", variants.ToArray())
            };
        }

        private static ExecutablePatchVariant CreateVariant(int factor, uint containerRva, uint containerRaw)
        {
            int load = checked(OriginalLoad * factor);
            if (load > Int16.MaxValue)
                throw new ArgumentOutOfRangeException("factor", "单次运输量超出人物WORD实载的有符号安全范围。");

            List<ExecutablePatchRange> ranges = new List<ExecutablePatchRange>(QuantityOperands.Length + 3);
            foreach (QuantityOperand operand in QuantityOperands)
            {
                byte[] original = PatchCode.Hex(operand.OriginalInstruction);
                if (operand.ImmediateOffset < 0 || operand.ImmediateOffset + operand.ImmediateSize > original.Length)
                    throw new InvalidOperationException("仓储物流原指令操作数范围无效：" + operand.Purpose);

                int recordedOriginal = ReadImmediate(original, operand.ImmediateOffset, operand.ImmediateSize);
                if (recordedOriginal != OriginalLoad)
                    throw new InvalidOperationException("仓储物流锚点不再是原 400 点：" + operand.Purpose);

                byte[] patched = (byte[])original.Clone();
                WriteImmediate(patched, operand.ImmediateOffset, operand.ImmediateSize, load);
                int fileOffset = checked((int)(operand.ImageVa - ImageBase));
                ranges.Add(ExecutablePatchRange.Create(fileOffset, original, patched));
            }

            for (int i = 0; i < ReservationGuards.Length; i++)
            {
                ReservationGuard guard = ReservationGuards[i];
                int slotOffset = checked(CodeStart + i * GuardSlotSize);
                uint slotRva = checked(containerRva + (uint)slotOffset);
                int largestSafeReservation = Int16.MaxValue - load;

                PatchCode routine = new PatchCode(slotRva);
                routine.Emit("9C 0F BF 89");
                routine.Dword(guard.ReservationFieldOffset);
                routine.Emit("85 C9");
                routine.NearBranch(0x88, "reject"); // 负预约代表旧数据已溢出，直接拒绝。
                routine.Emit("81 F9");
                routine.Dword(largestSafeReservation);
                routine.NearBranch(0x8F, "reject");
                routine.Emit("9D");
                routine.Jump(guard.ContinueRva);
                routine.Label("reject");
                routine.Emit("9D");
                routine.Jump(guard.RejectRva);
                byte[] body = routine.Finish(GuardSlotSize);
                ranges.Add(ExecutablePatchRange.Create(checked((int)containerRaw + slotOffset),
                    new byte[GuardSlotSize], body));

                byte[] hookOriginal = PatchCode.Hex(guard.OriginalInstruction);
                PatchCode hook = new PatchCode(checked(guard.ImageVa - ImageBase));
                hook.Jump(slotRva);
                hook.Emit("90 90");
                ranges.Add(ExecutablePatchRange.Create(checked((int)(guard.ImageVa - ImageBase)),
                    hookOriginal, hook.Finish(hookOriginal.Length)));
            }

            if (containerRva == 0 || containerRaw == 0 || CodeStart >= CodeEnd || CodeEnd > 0x3800)
                throw new InvalidOperationException("仓储物流代码区登记无效。");

            return ExecutablePatchVariant.Create(factor.ToString(),
                factor + " 倍（" + load + " 点）", ranges.ToArray());
        }

        private static int ReadImmediate(byte[] bytes, int offset, int size)
        {
            if (size == 2) return BitConverter.ToUInt16(bytes, offset);
            if (size == 4) return checked((int)BitConverter.ToUInt32(bytes, offset));
            throw new ArgumentOutOfRangeException("size", "仓储物流候选只支持 WORD 与 DWORD 操作数。");
        }

        private static void WriteImmediate(byte[] bytes, int offset, int size, int value)
        {
            if (size == 2)
            {
                byte[] encoded = BitConverter.GetBytes(checked((ushort)value));
                Buffer.BlockCopy(encoded, 0, bytes, offset, encoded.Length);
            }
            else if (size == 4)
            {
                byte[] encoded = BitConverter.GetBytes(value);
                Buffer.BlockCopy(encoded, 0, bytes, offset, encoded.Length);
            }
            else throw new ArgumentOutOfRangeException("size", "仓储物流候选只支持 WORD 与 DWORD 操作数。");
        }
    }
}
