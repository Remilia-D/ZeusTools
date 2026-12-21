using System;
using System.Collections.Generic;
using System.Linq;

namespace ZeusTweaker
{
    /// <summary>
    /// 陆海贸易共同的单次到访额度及完整装卸轮次数。
    /// 只重走原资格与成交块；价格、到访字段、统计更新和等待状态仍由原代码结算。
    /// </summary>
    internal static class TradeLogisticsPatchCatalog
    {
        internal const string TradeLogisticsId = "trade-logistics-load";
        internal const int CodeStart = 0x3800;
        internal const int CodeEnd = 0x3C00;

        private const uint ImageBase = 0x00400000;

        private sealed class BudgetOperand
        {
            internal readonly int FileOffset;
            internal readonly string OriginalInstruction;
            internal readonly int ImmediateOffset;
            internal readonly int LandBase;

            internal BudgetOperand(int fileOffset, string originalInstruction, int immediateOffset, int landBase)
            {
                FileOffset = fileOffset;
                OriginalInstruction = originalInstruction;
                ImmediateOffset = immediateOffset;
                LandBase = landBase;
            }
        }

        private sealed class Slot
        {
            internal readonly int Offset;
            internal readonly int Length;
            internal Slot(int offset, int length) { Offset = offset; Length = length; }
        }

        private static readonly BudgetOperand[] Budgets =
        {
            new BudgetOperand(0x1B8FD5, "80 BF F7 D7 DB 00 08", 6, 8),
            new BudgetOperand(0x1B9010, "66 83 BF FC D7 DB 00 08", 7, 8),
            new BudgetOperand(0x1B96E9, "80 B8 F7 D7 DB 00 08", 6, 8),
            new BudgetOperand(0x1B9702, "80 B8 F7 D7 DB 00 0C", 6, 12),
            new BudgetOperand(0x1B9A56, "66 83 B8 FC D7 DB 00 08", 7, 8),
            new BudgetOperand(0x1B9A71, "66 83 B8 FC D7 DB 00 0C", 7, 12),
            new BudgetOperand(0x1BA412, "80 BD F7 D7 DB 00 0C", 6, 12),
            new BudgetOperand(0x1BA449, "66 83 BD FC D7 DB 00 0C", 7, 12)
        };

        // Fixed, non-overlapping slots in 0x3800..0x3C00. The offsets are relative
        // to the newly registered container section, not to an executable VA.
        private static readonly Slot[] Slots =
        {
            new Slot(0x3800, 0x40), // land initial qualification and saved original arguments
            new Slot(0x3840, 0x40), // land repeat qualification
            new Slot(0x3880, 0x40), // land export success
            new Slot(0x38C0, 0x30), // land export failure
            new Slot(0x38F0, 0x20), // land import setup
            new Slot(0x3910, 0x40), // land import success
            new Slot(0x3950, 0x30), // land import failure
            new Slot(0x3980, 0x40), // land round completion
            new Slot(0x39C0, 0x50), // sea initial qualification and saved original arguments
            new Slot(0x3A10, 0x40), // sea repeat qualification
            new Slot(0x3A50, 0x40), // sea export success
            new Slot(0x3A90, 0x30), // sea export failure
            new Slot(0x3AC0, 0x20), // sea import setup
            new Slot(0x3AE0, 0x40), // sea import success
            new Slot(0x3B20, 0x30), // sea import failure
            new Slot(0x3B50, 0x40)  // sea round completion
        };

        internal static bool IsCandidateId(string id)
        {
            return String.Equals(id, TradeLogisticsId, StringComparison.Ordinal);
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
            else throw new ArgumentOutOfRangeException("family");

            ExecutablePatchVariant twice = CreateVariant(2, containerRva, containerRaw);
            ExecutablePatchVariant fourTimes = CreateVariant(4, containerRva, containerRaw);
            ExecutablePatchVariant oldThreeTimes = CreateVariant(3, containerRva, containerRaw);
            // Exact old 3x bytes remain readable, with 4x as their upgrade target.
            // Historical layouts are never emitted by current writers.
            ExecutablePatchVariant historical = ExecutablePatchVariant.Create("4",
                "旧3倍（升级至4倍）", oldThreeTimes.Ranges.ToArray());
            return new[]
            {
                ExecutablePatchDefinition.CreateVariantComposite(TradeLogisticsId,
                    "贸易物流单次运输量", false, "2", Original(twice), twice, fourTimes)
                    .WithLegacyRecognition(historical)
            };
        }

        private static ExecutablePatchVariant CreateVariant(int multiplier, uint containerRva, uint containerRaw)
        {
            List<ExecutablePatchRange> ranges = new List<ExecutablePatchRange>();
            foreach (BudgetOperand operand in Budgets)
            {
                byte[] original = PatchCode.Hex(operand.OriginalInstruction);
                if (operand.ImmediateOffset < 0 || operand.ImmediateOffset >= original.Length ||
                    original[operand.ImmediateOffset] != operand.LandBase)
                    throw new InvalidOperationException("贸易额度比较锚与原始指令不匹配：" + operand.FileOffset.ToString("X"));
                byte[] patched = (byte[])original.Clone();
                patched[operand.ImmediateOffset] = checked((byte)(operand.LandBase * multiplier));
                ranges.Add(ExecutablePatchRange.Create(operand.FileOffset, original, patched));
            }

            byte[] codeImage = new byte[CodeEnd - CodeStart];
            AddLandLoop(ranges, codeImage, containerRva, containerRaw, multiplier);
            AddSeaLoop(ranges, codeImage, containerRva, containerRaw, multiplier);

            if (containerRva == 0 || containerRaw == 0 || CodeStart != Slots[0].Offset ||
                Slots.Max(slot => slot.Offset + slot.Length) > CodeEnd || CodeEnd > 0x4000)
                throw new InvalidOperationException("贸易物流代码区登记无效。");
            ranges.Add(ExecutablePatchRange.Create(checked((int)containerRaw + CodeStart),
                new byte[CodeEnd - CodeStart], codeImage));

            return ExecutablePatchVariant.Create(multiplier.ToString(), multiplier + " 倍", ranges.ToArray());
        }

        private static void AddLandLoop(List<ExecutablePatchRange> ranges, byte[] codeImage, uint containerRva,
            uint containerRaw, int multiplier)
        {
            // The original three arguments are captured before the first qualification call.
            // Repeat qualification restores those inputs while reading current stocks and quotas.
            var c = new PatchCode(containerRva + (uint)Slots[0].Offset);
            c.Emit("83 EC 10 89 44 24 0C 89 4C 24 08 89 54 24 04 C7 04 24 00 00 00 00");
            c.Emit("50 51 52"); c.Call(0x001B9610); c.Emit("83 C4 0C 85 C0"); c.Jump(0x000B4C8E);
            Hook(ranges, 0x000B4C81, "50 51 52 E8 87 49 10 00 83 C4 0C 85 C0",
                Slots[0], c, codeImage, containerRva);

            c = new PatchCode(containerRva + (uint)Slots[1].Offset);
            c.Emit("8B 44 24 0C 8B 4C 24 08 8B 54 24 04 50 51 52");
            c.Call(0x001B9610); c.Emit("83 C4 0C 85 C0"); c.NearBranch(0x84, "failed");
            c.Jump(0x000B4C94); c.Label("failed"); c.Jump(0x000B4D20);
            AddRoutine(Slots[1], c, codeImage, containerRva);

            c = new PatchCode(containerRva + (uint)Slots[2].Offset);
            c.Emit("FE C2 88 11 FF 04 24 83 3C 24"); c.Byte(multiplier);
            c.NearBranch(0x83, "complete"); c.Jump(containerRva + (uint)Slots[1].Offset);
            c.Label("complete"); c.Emit("C7 04 24 00 00 00 00"); c.Jump(0x000B4D2A);
            Hook(ranges, 0x000B4D1A, "FE C2 88 11 EB 0A", Slots[2], c, codeImage, containerRva);

            c = new PatchCode(containerRva + (uint)Slots[3].Offset);
            c.Emit("83 3C 24 00"); c.Branch(0x75, "alreadyTraded"); c.Emit("BE 01 00 00 00");
            c.Label("alreadyTraded"); c.Emit("C7 04 24 00 00 00 00"); c.Jump(0x000B4D2A);
            Hook(ranges, 0x000B4D25, "BE 01 00 00 00", Slots[3], c, codeImage, containerRva);

            c = new PatchCode(containerRva + (uint)Slots[4].Offset);
            c.Emit("8D 0C 40 33 D2 C1 E1 05 03 C8"); c.Jump(0x000B4D34);
            Hook(ranges, 0x000B4D2A, "8D 0C 40 33 D2 C1 E1 05 03 C8",
                Slots[4], c, codeImage, containerRva);

            c = new PatchCode(containerRva + (uint)Slots[5].Offset);
            // The WORD counter was incremented by the intact original instruction at 4B4DD0.
            // EAX is overwritten on either original completion branch, so this original LEA
            // is replayed only to retain exact machine-state semantics before requalification.
            c.Emit("8D 04 85 FC D7 DB 00 FF 04 24 83 3C 24"); c.Byte(multiplier);
            c.Branch(0x72, "again"); c.Jump(0x000B4DE8);
            c.Label("again"); c.Emit("A1 EC 57 EF 00"); c.Jump(0x000B4D2A);
            Hook(ranges, 0x000B4DD8, "8D 04 85 FC D7 DB 00 EB 07",
                Slots[5], c, codeImage, containerRva);

            c = new PatchCode(containerRva + (uint)Slots[6].Offset);
            c.Emit("8B 15 EC 57 EF 00 83 3C 24 00"); c.Branch(0x75, "alreadyTraded"); c.Emit("46");
            c.Label("alreadyTraded"); c.Jump(0x000B4DE8);
            Hook(ranges, 0x000B4DE1, "8B 15 EC 57 EF 00 46", Slots[6], c, codeImage, containerRva);

            c = new PatchCode(containerRva + (uint)Slots[7].Offset);
            c.Emit("83 FE 02"); c.Branch(0x75, "notBothFailed");
            c.Emit("8D 64 24 10"); c.Jump(0x000B4DED);
            c.Label("notBothFailed"); c.Emit("8D 64 24 10"); c.Jump(0x000B4E22);
            Hook(ranges, 0x000B4DE8, "83 FE 02 75 35", Slots[7], c, codeImage, containerRva);
        }

        private static void AddSeaLoop(List<ExecutablePatchRange> ranges, byte[] codeImage, uint containerRva,
            uint containerRaw, int multiplier)
        {
            // Preserve the three original 5B9610 arguments across repeated transactions.
            var c = new PatchCode(containerRva + (uint)Slots[8].Offset);
            c.Emit("83 EC 10 89 54 24 04 89 7C 24 08 89 4C 24 0C C7 04 24 00 00 00 00");
            c.Emit("33 ED 52 57 51"); c.Call(0x001B9610); c.Emit("83 C4 0C 85 C0"); c.Jump(0x000B5336);
            Hook(ranges, 0x000B5327, "33 ED 52 57 51 E8 DF 42 10 00 83 C4 0C 85 C0",
                Slots[8], c, codeImage, containerRva);

            c = new PatchCode(containerRva + (uint)Slots[9].Offset);
            c.Emit("8B 54 24 04 8B 7C 24 08 8B 4C 24 0C 52 57 51");
            c.Call(0x001B9610); c.Emit("83 C4 0C 85 C0"); c.NearBranch(0x84, "failed");
            c.Jump(0x000B533C); c.Label("failed"); c.Jump(0x000B53D8);
            AddRoutine(Slots[9], c, codeImage, containerRva);

            c = new PatchCode(containerRva + (uint)Slots[10].Offset);
            c.Emit("FE C2 33 DB 88 11 FF 04 24 83 3C 24"); c.Byte(multiplier);
            c.NearBranch(0x83, "complete"); c.Jump(containerRva + (uint)Slots[9].Offset);
            c.Label("complete"); c.Emit("C7 04 24 00 00 00 00"); c.Jump(0x000B53E2);
            Hook(ranges, 0x000B53D0, "FE C2 33 DB 88 11 EB 0A", Slots[10], c, codeImage, containerRva);

            c = new PatchCode(containerRva + (uint)Slots[11].Offset);
            c.Emit("83 3C 24 00"); c.Branch(0x75, "alreadyTraded"); c.Emit("BD 01 00 00 00");
            c.Label("alreadyTraded"); c.Emit("C7 04 24 00 00 00 00"); c.Jump(0x000B53E2);
            Hook(ranges, 0x000B53DD, "BD 01 00 00 00", Slots[11], c, codeImage, containerRva);

            c = new PatchCode(containerRva + (uint)Slots[12].Offset);
            c.Emit("8D 14 40 33 C9 C1 E2 05 03 D0"); c.Jump(0x000B53EC);
            Hook(ranges, 0x000B53E2, "8D 14 40 33 C9 C1 E2 05 03 D0",
                Slots[12], c, codeImage, containerRva);

            c = new PatchCode(containerRva + (uint)Slots[13].Offset);
            // These two original operations maintain the imported-visit WORD exactly once.
            c.Emit("66 FF 04 85 FC D7 DB 00 8D 04 85 FC D7 DB 00 FF 04 24 83 3C 24");
            c.Byte(multiplier); c.Branch(0x72, "again"); c.Jump(0x000B549F);
            c.Label("again"); c.Emit("A1 EC 57 EF 00 8B 7C 24 08"); c.Jump(0x000B53E2);
            Hook(ranges, 0x000B5487, "66 FF 04 85 FC D7 DB 00 8D 04 85 FC D7 DB 00 EB 07",
                Slots[13], c, codeImage, containerRva);

            c = new PatchCode(containerRva + (uint)Slots[14].Offset);
            c.Emit("8B 0D EC 57 EF 00 83 3C 24 00"); c.Branch(0x75, "alreadyTraded"); c.Emit("45");
            c.Label("alreadyTraded"); c.Jump(0x000B549F);
            Hook(ranges, 0x000B5498, "8B 0D EC 57 EF 00 45", Slots[14], c, codeImage, containerRva);

            c = new PatchCode(containerRva + (uint)Slots[15].Offset);
            c.Emit("83 FD 02"); c.Branch(0x75, "notBothFailed");
            c.Emit("8D 64 24 10"); c.Jump(0x000B54A4);
            c.Label("notBothFailed"); c.Emit("8D 64 24 10"); c.Jump(0x000B54E1);
            Hook(ranges, 0x000B549F, "83 FD 02 75 3D", Slots[15], c, codeImage, containerRva);
        }

        private static void AddRoutine(Slot slot, PatchCode code, byte[] image, uint containerRva)
        {
            byte[] body = code.Finish(slot.Length);
            int offset = slot.Offset - CodeStart;
            if (offset < 0 || offset + body.Length > image.Length || code.Length > slot.Length)
                throw new InvalidOperationException("贸易物流槽超出登记区域：" + (containerRva + (uint)slot.Offset).ToString("X"));
            Buffer.BlockCopy(body, 0, image, offset, body.Length);
        }

        private static void Hook(List<ExecutablePatchRange> ranges, int offset, string original,
            Slot slot, PatchCode code, byte[] codeImage, uint containerRva)
        {
            byte[] before = PatchCode.Hex(original);
            ranges.Add(ExecutablePatchRange.Create(offset, before,
                PeSectionService.JumpWithPadding((uint)offset, containerRva + (uint)slot.Offset, before.Length)));
            AddRoutine(slot, code, codeImage, containerRva);
        }

        private static ExecutablePatchVariant Original(ExecutablePatchVariant variant)
        {
            return ExecutablePatchVariant.Create("original", "原版", variant.Ranges.Select(range =>
                ExecutablePatchRange.Create(range.FileOffset, range.OriginalBytes, range.OriginalBytes)).ToArray());
        }
    }
}
