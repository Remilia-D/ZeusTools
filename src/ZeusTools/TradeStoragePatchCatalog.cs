using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace ZeusTweaker
{
    internal static class TradeStoragePatchCatalog
    {
        internal const string CapacityId = "trade-storage-capacity";
        internal const string CompatibilityId = "trade-storage-compatibility";
        internal const int CodeStart = 0xC00;
        internal const int CodeEnd = 0xFFE;
        private const int ImportQuerySlot = 0x2D00;
        private const int ImportQuerySlotLength = 0x80;
        private const int OrdersSlot = 0xE3A;
        private const int RemainingSpaceSlot = 0xF44;

        internal static bool IsCandidateId(string id)
        { return id == CapacityId || id == CompatibilityId; }

        internal static IEnumerable<ExecutablePatchDefinition> CreateDefinitions(GameVersionFamily family)
        {
            uint rva, raw;
            if (family == GameVersionFamily.EngGog)
            { rva = PeSectionService.EngGogContainerRva; raw = PeSectionService.EngGogContainerFileOffset; }
            else if (family == GameVersionFamily.ChineseCompact)
            { rva = PeSectionService.ChineseCompactContainerRva; raw = PeSectionService.ChineseCompactContainerFileOffset; }
            else throw new ArgumentOutOfRangeException("family");
            var twice = Capacity(2, rva, raw);
            var compatibility = Compatibility(rva, raw);
            var capacity = ExecutablePatchDefinition.CreateVariantComposite(CapacityId, "贸易设施容量", false, "2",
                Original(twice), twice, Capacity(4, rva, raw));
            capacity = capacity.WithLegacyRecognition(
                LegacyCapacity(twice, raw),
                LegacyCapacity(Capacity(4, rva, raw), raw));
            return new[]
            {
                capacity,
                // Kept when capacity is closed; only the complete managed-original reset removes it.
                ExecutablePatchDefinition.CreateVariantComposite(CompatibilityId, "贸易设施库存兼容", false, "enabled",
                    Original(compatibility), compatibility)
            };
        }

        internal static void CompleteTargets(IDictionary<string, string> targets, ExecutablePatchInspection inspection)
        {
            string capacity, compatibility;
            bool requested = targets.TryGetValue(CapacityId, out capacity);
            if (!requested && inspection.StateFor(CapacityId) == ExecutablePatchState.Applied &&
                inspection.RequiresByteLayoutUpgrade(CapacityId))
            {
                capacity = inspection.VariantFor(CapacityId);
                if (String.IsNullOrEmpty(capacity))
                    throw new InvalidDataException("无法确定旧版贸易设施容量档位，已停止自动升级。");
                targets[CapacityId] = capacity;
                requested = true;
            }
            bool needsCompatibility = requested ? capacity != "original" :
                inspection.StateFor(CapacityId) == ExecutablePatchState.Applied;
            if (!needsCompatibility) return;
            if (targets.TryGetValue(CompatibilityId, out compatibility) && compatibility != "enabled")
                throw new InvalidDataException("贸易设施扩容需要库存兼容功能；请同时关闭容量后再恢复全部修改。");
            if (requested) targets[CompatibilityId] = "enabled";
        }

        private static ExecutablePatchVariant Original(ExecutablePatchVariant variant)
        { return ExecutablePatchVariant.Create("original", "原版", variant.Ranges.Select(r =>
            ExecutablePatchRange.Create(r.FileOffset, r.OriginalBytes, r.OriginalBytes)).ToArray()); }

        private static ExecutablePatchVariant Capacity(int factor, uint rva, uint raw)
        {
            int bay = 400 * factor;
            var ranges = new List<ExecutablePatchRange>();
            ranges.Add(ExecutablePatchRange.Create(checked((int)raw + CodeStart), new byte[16],
                BitConverter.GetBytes(factor).Concat(new byte[12]).ToArray()));
            foreach (int offset in new[] { 0x896C2, 0x112712, 0x1B154C, 0x1B28BF, 0x1B29A8, 0x1B46B3 })
            {
                byte register = offset == 0x896C2 || offset == 0x112712 ? (byte)0xE1 : (byte)0xE2;
                ranges.Add(ExecutablePatchRange.Create(offset, new byte[] { 0x83, register, 7 },
                    new byte[] { 0x83, register, checked((byte)(15 * factor - 8)) }));
            }

            var c = new PatchCode(rva + 0xC10);
            // EAX is the bay offset; the original owner's argument remains on the stack.
            c.Emit("50 51 8B 44 24 20 69 C8 18 01 00 00 0F B7 89 68 E6 92 00 83 E9 3D 83 F9 01");
            c.Branch(0x77, "vanilla");
            c.Emit("59 58 66 8B 90 94 E6 92 00 66 81 FA"); c.Word(bay); c.Jump(0x8983B);
            c.Label("vanilla"); c.Emit("59 58 66 8B 90 94 E6 92 00"); c.Jump(0x89836);
            Hook(ranges, 0x8982F, "66 8B 90 94 E6 92 00", 0xC10, 0x40, c, rva, raw);

            c = new PatchCode(rva + 0xC50);
            c.Emit("66 8B 90 94 E6 92 00 50 0F B7 85 68 E6 92 00 83 E8 3D 83 F8 01");
            c.Branch(0x77, "vanilla"); c.Emit("58 66 85 D2"); c.Branch(0x7F, "resume");
            c.Emit("81 C7"); c.Dword(bay); c.Label("resume"); c.Jump(0x8A739);
            c.Label("vanilla"); c.Emit("58"); c.Jump(0x8A72E);
            Hook(ranges, 0x8A727, "66 8B 90 94 E6 92 00", 0xC50, 0x30, c, rva, raw);

            c = new PatchCode(rva + 0xC80);
            c.Emit("51 0F B7 8D 68 E6 92 00 83 E9 3D 83 F9 01"); c.Branch(0x77, "vanilla");
            c.Emit("59 3B 44 24 20"); c.ConditionalJump(0x85, 0x8A752);
            c.Emit("0F BF D2 B8"); c.Dword(bay);
            // Clamp an overfilled bay's contribution to zero; inventory itself is untouched.
            c.Emit("3B D0"); c.Branch(0x7E, "space"); c.Emit("8B D0");
            c.Label("space"); c.Jump(0x8A74E);
            c.Label("vanilla"); c.Emit("59 3B 44 24 20"); c.ConditionalJump(0x85, 0x8A752); c.Jump(0x8A746);
            Hook(ranges, 0x8A740, "3B 44 24 20 75 0C", 0xC80, 0x40, c, rva, raw);

            c = new PatchCode(rva + 0xCC0);
            c.Emit("9C 51 8B 4C 24 08 69 C9 18 01 00 00 0F B7 89 68 E6 92 00 83 E9 3D 83 F9 01 BD 90 01 00 00");
            c.Branch(0x77, "resume"); c.Emit("BD"); c.Dword(bay);
            c.Label("resume"); c.Emit("59 9D"); c.Jump(0x1B3627);
            Hook(ranges, 0x1B3622, "BD 90 01 00 00", 0xCC0, 0x30, c, rva, raw);

            c = new PatchCode(rva + 0xCF0);
            c.Emit("9C 0F B7 0C FD 68 E6 92 00 83 E9 3D 83 F9 01 B9 90 01 00 00");
            c.Branch(0x77, "resume"); c.Emit("B9"); c.Dword(bay);
            c.Label("resume"); c.Emit("9D"); c.Jump(0x1B473A);
            Hook(ranges, 0x1B4735, "B9 90 01 00 00", 0xCF0, 0x30, c, rva, raw);

            c = new PatchCode(rva + 0xD20);
            c.Emit("42 3B D6"); c.ConditionalJump(0x8C, 0x8B070);
            c.Emit("85 DB"); c.ConditionalJump(0x8F, 0x8B0A9);
            c.Emit("50 51 8B 44 24 18 69 C8 18 01 00 00 0F B7 89 68 E6 92 00 83 E9 3D 83 F9 01");
            c.Branch(0x77, "vanilla"); c.Emit("81 FF"); c.Dword(6000 * factor);
            c.Emit("59 58"); c.Jump(0x8B0B5);
            c.Label("vanilla"); c.Emit("59 58"); c.Jump(0x8B0AF);
            Hook(ranges, 0x8B0A0, "42 3B D6 7C CB", 0xD20, 0x50, c, rva, raw);

            // The import finder reuses ESI as the storage-host classifier. Only
            // IDs 3D/3E leave ESI=15; trade docks have already been normalized
            // to their attached trade-storehouse before this loop starts.
            var query = new PatchCode(rva + ImportQuerySlot);
            query.Emit("83 FE 0F"); query.Branch(0x75, "vanilla");
            query.Emit("52 8B 15"); query.Dword(0x400000 + rva + CodeStart);
            query.Emit("69 D2 90 01 00 00 66 3B CA 5A"); query.NearBranch(0x8D, "qualified");
            query.Jump(0x1B9B99);
            query.Label("vanilla"); query.Emit("66 81 F9 90 01");
            query.NearBranch(0x8D, "qualified"); query.Jump(0x1B9B99);
            query.Label("qualified"); query.Jump(0x1B9BB9);
            byte[] queryOriginal = PatchCode.Hex("66 81 F9 90 01 7D 20");
            ranges.Add(ExecutablePatchRange.Create(0x1B9B92, queryOriginal,
                PeSectionService.JumpWithPadding(0x1B9B92, rva + ImportQuerySlot, queryOriginal.Length)));
            ranges.Add(ExecutablePatchRange.Create(checked((int)raw + ImportQuerySlot),
                new byte[ImportQuerySlotLength], query.Finish(ImportQuerySlotLength)));
            return ExecutablePatchVariant.Create(factor.ToString(), factor + " 倍（总容量 " + (60 * factor) + "）", ranges.ToArray());
        }

        private static ExecutablePatchVariant LegacyCapacity(ExecutablePatchVariant current, uint raw)
        {
            int slotOffset = checked((int)raw + ImportQuerySlot);
            var ranges = current.Ranges.Select(range =>
            {
                bool queryHook = range.FileOffset == 0x1B9B92;
                bool queryCode = range.FileOffset == slotOffset;
                return ExecutablePatchRange.Create(range.FileOffset, range.OriginalBytes,
                    queryHook || queryCode ? range.OriginalBytes : range.PatchedBytes);
            }).ToArray();
            return ExecutablePatchVariant.Create(current.Id, "0.8-beta1 历史布局", ranges);
        }

        private static ExecutablePatchVariant Compatibility(uint rva, uint raw)
        {
            var ranges = new List<ExecutablePatchRange>();
            var c = new PatchCode(rva + 0xD70);
            // The withdrawal loop re-enters at 89D1B. Keep that instruction intact;
            // ESI is restored on every iteration while CX may be clobbered by drawing.
            c.Emit("66 83 3E 3D"); c.Branch(0x74, "trade");
            c.Emit("66 83 3E 3E"); c.Branch(0x75, "vanilla");
            c.Label("trade"); c.Emit("33 FF 66 83 3E 3C BA 00 80 00 00"); c.Jump(0x89D2A);
            c.Label("vanilla"); c.Emit("33 FF 66 83 3E 3C"); c.Jump(0x89D25);
            Hook(ranges, 0x89D1F, "33 FF 66 83 3E 3C", 0xD70, 0x27, c, rva, raw);

            c = new PatchCode(rva + 0xD97);
            // Valid building/resource IDs fit one byte; quantities stay signed words.
            c.Emit("51 80 B8 68 E6 92 00 3B"); c.Branch(0x75, "resume");
            c.Emit("0F B6 88 9D E6 92 00 83 E9 3D 83 F9 01"); c.Branch(0x77, "resume");
            c.Emit("83 C1 3D C1 E1 08 83 C9 3B C1 E1 10 81 E7 FF FF 00 00 0B F9");
            c.Label("resume"); c.Emit("59 66 85 FF"); c.ConditionalJump(0x8E, 0x89AB5); c.Jump(0x898E5);
            Hook(ranges, 0x898DC, "66 85 FF 0F 8E D0 01 00 00", 0xD97, 0x3C, c, rva, raw);

            c = new PatchCode(rva + 0xDD3);
            c.Emit("66 3D 13 00"); c.ConditionalJump(0x84, 0x89AC6);
            // EDI's high word is unsigned. Subtraction lies in [-15675,49860],
            // so the unsigned low-word bound still accepts only 0..256.
            c.Emit("51 8B CF C1 E9 10 81 E9 3B 3D 00 00 66 81 F9 00 01");
            c.Branch(0x77, "vanilla"); c.Emit("84 C9"); c.Branch(0x75, "vanilla");
            c.Emit("8B 0D"); c.Dword(0x400000 + rva + CodeStart);
            c.Emit("85 C9"); c.Branch(0x75, "factor"); c.Emit("41");
            c.Label("factor"); c.Emit("69 C9 C8 00 00 00 0F BF C7 3B C1"); c.Branch(0x7C, "zero");
            c.Emit("03 C9 3B C1"); c.Branch(0x7D, "three");
            c.Emit("D1 E9 6B C9 03 D1 E9 3B C1"); c.Branch(0x7C, "one");
            c.Emit("6A 02 58"); c.Branch(0xEB, "done");
            c.Label("three"); c.Emit("6A 03 58"); c.Branch(0xEB, "done");
            c.Label("one"); c.Emit("6A 01 58"); c.Branch(0xEB, "done");
            c.Label("zero"); c.Emit("33 C0"); c.Label("done"); c.Emit("59"); c.Jump(0x89AB1);
            c.Label("vanilla"); c.Emit("59"); c.Jump(0x89AA5);
            Hook(ranges, 0x89A9F, "66 3D 13 00 74 21", 0xDD3, 0x67, c, rva, raw);

            c = Orders(rva);
            ranges.Add(ExecutablePatchRange.Create(checked((int)raw + OrdersSlot), new byte[0xAE], c.Finish(0xAE)));
            // World maintenance handles every trade facility before quota early returns;
            // receiving and order/UI entries also normalize freshly built/loaded facilities.
            Wrapper(ranges, 0x1B9EE0, "83 EC 30 32 C9 32 D2", 0xEE8, 0x11, rva, raw);
            c = new PatchCode(rva + 0xEF9);
            // ECX is untouched by RemainingSpace. Incoming flags are dead: the
            // vanilla continuation clears EAX before its first conditional.
            // Callers consume only AL, then issue their own TEST.
            c.Call(rva + OrdersSlot); c.Emit("53 56 57 8B 7C 24 10 50 52");
            c.Call(rva + RemainingSpaceSlot); c.Emit("85 C0"); c.Branch(0x7E, "blocked");
            c.Emit("5A 58"); c.Jump(0x894E7);
            c.Label("blocked"); c.Emit("5A 58 5F 5E 5B B0 01 C3");
            Hook(ranges, 0x894E0, "53 56 57 8B 7C 24 10", 0xEF9, 0x26, c, rva, raw);
            Wrapper(ranges, 0x1B2880, "51 8B 0D 58 A1 FF 00", 0xF1F, 0x11, rva, raw);
            Wrapper(ranges, 0x1B1500, "8B 4C 24 04 81 EC 90 00 00 00", 0xF30, 0x14, rva, raw);

            // Sum all 15 physical bays, regardless of the requested commodity.
            // 48AFA0 sums one commodity only, so it cannot enforce the total here.
            c = new PatchCode(rva + RemainingSpaceSlot);
            c.Emit("53 56 55 69 F7 18 01 00 00 0F B7 86 68 E6 92 00 83 E8 3D 83 F8 01"); c.Branch(0x77, "skip");
            c.Emit("8B 2D"); c.Dword(0x400000 + rva + CodeStart);
            c.Emit("85 ED"); c.Branch(0x75, "factor"); c.Emit("45");
            c.Label("factor"); c.Emit("69 ED 70 17 00 00 33 C0 6A 0F 5B");
            c.Label("bay"); c.Emit("0F BF B6 92 E6 92 00 85 F6"); c.Branch(0x7E, "done");
            c.Emit("69 F6 18 01 00 00 80 BE 6A E6 92 00 00"); c.Branch(0x74, "next");
            c.Emit("0F BF 96 94 E6 92 00 03 C2");
            c.Label("next"); c.Emit("4B"); c.Branch(0x75, "bay");
            // CF is the private nontrade signal, independent of remaining space.
            c.Label("done"); c.Emit("2B E8 8B C5 F8"); c.Branch(0xEB, "return");
            c.Label("skip"); c.Emit("B8 FF FF FF 7F F9");
            c.Label("return"); c.Emit("5D 5E 5B C3");
            ranges.Add(ExecutablePatchRange.Create(checked((int)raw + RemainingSpaceSlot), new byte[0x65], c.Finish(0x65)));

            // Clamp the actual batch after vanilla order handling, before its
            // one-unit receiving loop. Returning denial alone cannot clamp it.
            c = new PatchCode(rva + 0xFA9);
            c.Emit("50 52"); c.Call(rva + RemainingSpaceSlot); c.Branch(0x72, "resume");
            c.Emit("3B C6"); c.Branch(0x7D, "quantity"); c.Emit("8B F0");
            // A statue is 400 points; both remaining space and a scaled lower
            // order limit may fall below one piece. Never create a partial piece.
            // ECX is dead here: the positive path replaces it after 49B920;
            // the zero path returns, with no caller contract for this scratch reg.
            c.Label("quantity"); c.Emit("83 7C 24 24 13"); c.Branch(0x75, "resume");
            c.Emit("8B C6 33 D2 B9 90 01 00 00 F7 F1 2B F2");
            c.Label("resume"); c.Emit("5A 58 85 F6 89 74 24 10"); c.Jump(0x8978F);
            Hook(ranges, 0x89789, "85 F6 89 74 24 10", 0xFA9, 0x30, c, rva, raw);

            // The vanilla merchant gate rejects equality only; negative remaining
            // space must reject too after shrinking or closing the feature.
            c = new PatchCode(rva + 0xFD9);
            c.Emit("8D 14 92 8D 14 92 83 F9 3D"); c.Branch(0x74, "trade");
            c.Emit("83 F9 3E"); c.Branch(0x75, "vanilla");
            c.Label("trade"); c.Emit("C1 E2 04 2B D0"); c.ConditionalJump(0x8E, 0x1B46CD); c.Jump(0x1B46D3);
            c.Label("vanilla"); c.Jump(0x1B46C6);
            Hook(ranges, 0x1B46C0, "8D 14 92 8D 14 92", 0xFD9, 0x25, c, rva, raw);
            return ExecutablePatchVariant.Create("enabled", "启用", ranges.ToArray());
        }

        private static PatchCode Orders(uint rva)
        {
            var c = new PatchCode(rva + OrdersSlot);
            c.Emit("9C 60 8B 1D"); c.Dword(0x400000 + rva + CodeStart);
            c.Emit("85 DB"); c.Branch(0x75, "factor"); c.Emit("43");
            c.Label("factor"); c.Emit("69 DB 70 17 00 00 BE 04 16 92 00 BF C7 00 00 00");
            c.Label("record"); c.Emit("80 7E 08 00"); c.Branch(0x74, "skip");
            c.Emit("0F B7 46 04 85 C0"); c.Branch(0x74, "skip");
            c.Emit("66 3D 1F 4E"); c.Branch(0x77, "skip");
            c.Emit("3B 05 F8 EB 91 00"); c.Branch(0x77, "skip");
            c.Emit("69 C0 18 01 00 00 0F B7 80 68 E6 92 00 83 E8 3D 83 F8 01"); c.Branch(0x76, "process");
            c.Label("skip"); c.JumpLabel("next");
            c.Label("process");
            // Commodity zero is unused; its initialized/saved limit records the prior
            // effective capacity. The vanilla old-save remapper visits only 1..22.
            c.Emit("0F B7 6E 34 3B EB"); c.Branch(0x74, "next");
            c.Emit("66 81 FD 70 17"); c.Branch(0x74, "scale");
            c.Emit("66 81 FD E0 2E"); c.Branch(0x74, "scale");
            c.Emit("66 81 FD C0 5D"); c.Branch(0x75, "next");
            c.Label("scale"); c.Emit("6A 01 59");
            c.Label("commodity"); c.Emit("0F BF 44 4E 34 85 C0"); c.Branch(0x78, "item");
            // Positive lower limits remain proportional, with ceiling on shrinkage.
            c.Emit("0F AF C3 8D 44 28 FF 33 D2 F7 F5 3B C3"); c.Branch(0x76, "store"); c.Emit("8B C3");
            c.Label("store"); c.Emit("66 89 44 4E 34");
            c.Label("item"); c.Emit("41 83 F9 24"); c.Branch(0x72, "commodity");
            c.Emit("66 89 5E 34"); // Publish marker only after every limit has been converted.
            c.Label("next"); c.Emit("81 C6 0C 01 00 00 4F"); c.NearBranch(0x85, "record");
            c.Emit("61 9D C3");
            return c;
        }

        private static void Wrapper(List<ExecutablePatchRange> ranges, int offset, string original,
            int slot, int length, uint rva, uint raw)
        {
            var c = new PatchCode(rva + (uint)slot);
            c.Call(rva + OrdersSlot); c.Emit(original); c.Jump((uint)(offset + Hex(original).Length));
            Hook(ranges, offset, original, slot, length, c, rva, raw);
        }

        private static void Hook(List<ExecutablePatchRange> ranges, int offset, string original,
            int slot, int length, PatchCode c, uint rva, uint raw)
        {
            byte[] before = Hex(original);
            ranges.Add(ExecutablePatchRange.Create(offset, before,
                PeSectionService.JumpWithPadding((uint)offset, rva + (uint)slot, before.Length)));
            ranges.Add(ExecutablePatchRange.Create(checked((int)raw + slot), new byte[length], c.Finish(length)));
        }

        private static byte[] Hex(string text)
        { return PatchCode.Hex(text); }

    }
}
