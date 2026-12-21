using System;
using System.Collections.Generic;
using System.Linq;

namespace ZeusTweaker
{
    // Independent invasion recipes recovered in T197; rebuilt in unused slots.
    // The old 0.8 +7500..7AFF layout conflicts with the current walker component
    // and is deliberately not a generic recognition variant.
    internal static class EnemyInvasionPatchCatalog
    {
        internal const string SizeId = "enemy-invasion-size";
        internal const string FrequencyId = "enemy-invasion-frequency";
        internal const string SizeName = "敌军进攻兵力";
        internal const string FrequencyName = "敌军进攻频率";

        private const int EntrySlot = 0x2800;
        private const int LandSlot = 0x2880;
        private const int SeaSlot = 0x2900;
        private const int NormalizeSlot = 0x2980;
        private const int MessageDxSlot = 0x2B00;
        private const int MessageAxSlot = 0x2B80;
        private const int FrequencySlot = 0x3E00;
        private const int SmallCodeLength = 0x80;

        internal static bool IsCandidateId(string id)
        {
            return id == SizeId || id == FrequencyId;
        }

        internal static IEnumerable<ExecutablePatchDefinition> CreateDefinitions(GameVersionFamily family)
        {
            uint rva, raw;
            if (family == GameVersionFamily.EngGog)
            { rva = PeSectionService.EngGogContainerRva; raw = PeSectionService.EngGogContainerFileOffset; }
            else if (family == GameVersionFamily.ChineseCompact)
            { rva = PeSectionService.ChineseCompactContainerRva; raw = PeSectionService.ChineseCompactContainerFileOffset; }
            else throw new ArgumentOutOfRangeException("family");

            ExecutablePatchVariant size = SizeVariant(64, rva, raw);
            ExecutablePatchVariant frequency = FrequencyVariant(2, rva, raw);
            return new[]
            {
                ExecutablePatchDefinition.CreateVariantComposite(SizeId, SizeName, false, "64",
                    Original(size), size, SizeVariant(128, rva, raw), SizeVariant(256, rva, raw)),
                ExecutablePatchDefinition.CreateVariantComposite(FrequencyId, FrequencyName, false, "2",
                    Original(frequency), frequency, FrequencyVariant(3, rva, raw))
            };
        }

        private static ExecutablePatchVariant Original(ExecutablePatchVariant enabled)
        {
            return ExecutablePatchVariant.Create("original", "原版", enabled.Ranges.Select(range =>
                ExecutablePatchRange.Create(range.FileOffset, range.OriginalBytes, range.OriginalBytes)).ToArray());
        }

        private static ExecutablePatchRange Hook(int offset, string original, uint targetRva)
        {
            byte[] bytes = PatchCode.Hex(original);
            return ExecutablePatchRange.Create(offset, bytes,
                PeSectionService.JumpWithPadding(checked((uint)offset), targetRva, bytes.Length));
        }

        private static ExecutablePatchRange Code(uint raw, int slot, byte[] bytes)
        {
            return ExecutablePatchRange.Create(checked((int)raw + slot), new byte[bytes.Length], bytes);
        }

        private static ExecutablePatchVariant SizeVariant(int count, uint rva, uint raw)
        {
            return ExecutablePatchVariant.Create(count.ToString(), count + " 人",
                Hook(0x104600, "8B 44 24 0C 83 F8 09", rva + EntrySlot),
                Hook(0x1045E8, "56 57 53 50 E8 5F 00 00 00", rva + LandSlot),
                Hook(0x1042EC, "89 54 24 50 8B 54 24 60", rva + SeaSlot),
                Hook(0x74520, "66 8B 57 0C 66 89 56 18", rva + MessageDxSlot),
                Hook(0x745A0, "66 8B 47 0C 66 89 46 08", rva + MessageAxSlot),
                Code(raw, EntrySlot, EntryCode(rva + EntrySlot, count)),
                Code(raw, LandSlot, LandCode(rva + LandSlot, rva + NormalizeSlot)),
                Code(raw, SeaSlot, SeaCode(rva + SeaSlot, rva + NormalizeSlot)),
                Code(raw, NormalizeSlot, NormalizeCode(rva + NormalizeSlot)),
                Code(raw, MessageDxSlot, MessageCode(rva + MessageDxSlot, count, false)),
                Code(raw, MessageAxSlot, MessageCode(rva + MessageAxSlot, count, true)));
        }

        private static byte[] EntryCode(uint rva, int count)
        {
            var c = new PatchCode(rva);
            // Incoming zero (including diplomatic autocomplete) remains zero.
            c.Emit("83 7C 24 08 00"); c.Branch(0x7E, "original");
            c.Emit("C7 44 24 08"); c.Dword(count);
            c.Label("original"); c.Emit("8B 44 24 0C 83 F8 09");
            c.Jump(0x104607);
            return c.Finish(SmallCodeLength);
        }

        private static byte[] LandCode(uint rva, uint normalizeRva)
        {
            var c = new PatchCode(rva);
            // PUSH EAX moves the native total at [ESP+38] to [ESP+3C].
            c.Emit("50 8B 44 24 3C"); c.Call(normalizeRva); c.Emit("58");
            c.Emit("56 57 53 50"); c.Call(0x104650); c.Jump(0x1045F1);
            return c.Finish(SmallCodeLength);
        }

        private static byte[] SeaCode(uint rva, uint normalizeRva)
        {
            var c = new PatchCode(rva);
            c.Emit("89 54 24 50 9C 60");
            // PUSHAD saves the native total EDI at [ESP]. Count locals move
            // from +48/+4C/+50 to +6C/+70/+74; retain all caller registers.
            c.Emit("8B 04 24 8B 5C 24 6C 8B 7C 24 70 8B 74 24 74");
            c.Call(normalizeRva);
            c.Emit("89 5C 24 6C 89 7C 24 70 89 74 24 74 61 9D");
            c.Emit("8B 54 24 60"); c.Jump(0x1042F4);
            return c.Finish(SmallCodeLength);
        }

        private static byte[] NormalizeCode(uint rva)
        {
            var c = new PatchCode(rva);
            c.Emit("9C 60 89 C5"); // Preserve state; EBP = target total.
            ClampCount(c, "ebx", "85 DB", "31 DB", "81 FB", "BB");
            ClampCount(c, "edi", "85 FF", "31 FF", "81 FF", "BF");
            ClampCount(c, "esi", "85 F6", "31 F6", "81 FE", "BE");
            c.Emit("8D 0C 3B 01 F1 85 C9"); c.Branch(0x75, "scale");
            c.Emit("89 EB 31 FF 31 F6"); c.JumpLabel("save");
            c.Label("scale"); c.Emit("89 D8 0F AF C5 31 D2 F7 F1 89 C3");
            c.Emit("85 F6"); c.Branch(0x74, "no-third");
            c.Emit("89 F8 0F AF C5 31 D2 F7 F1 89 C7");
            c.Emit("89 EE 29 DE 29 FE"); c.JumpLabel("save");
            c.Label("no-third"); c.Emit("85 FF"); c.Branch(0x74, "only-first");
            c.Emit("89 EF 29 DF"); c.JumpLabel("save");
            c.Label("only-first"); c.Emit("89 EB");
            // Rounding remainder goes to the last originally present class.
            // Only the three count registers are changed in the PUSHAD frame.
            c.Label("save"); c.Emit("89 5C 24 10 89 3C 24 89 74 24 04 61 9D C3");
            return c.Finish(0x180);
        }

        private static void ClampCount(PatchCode c, string label, string test, string zero, string compare, string move)
        {
            c.Emit(test); c.Branch(0x79, label + "-positive"); c.Emit(zero);
            c.Label(label + "-positive"); c.Emit(compare); c.Dword(256);
            c.Branch(0x7E, label + "-bounded"); c.Emit(move); c.Dword(256);
            c.Label(label + "-bounded");
        }

        private static byte[] MessageCode(uint rva, int count, bool useAx)
        {
            var c = new PatchCode(rva);
            c.Emit("9C 80 7F 02 02"); c.Branch(0x75, "original");
            c.Emit("66 83 7F 0C 00"); c.Branch(0x7E, "original");
            c.Emit(useAx ? "66 B8" : "66 BA"); c.Word(count);
            c.Emit(useAx ? "66 89 46 08" : "66 89 56 18"); c.JumpLabel("finish");
            c.Label("original");
            c.Emit(useAx ? "66 8B 47 0C 66 89 46 08" : "66 8B 57 0C 66 89 56 18");
            c.Label("finish"); c.Emit("9D"); c.Jump(useAx ? 0x745A8U : 0x74528U);
            return c.Finish(SmallCodeLength);
        }

        private static ExecutablePatchVariant FrequencyVariant(int divisor, uint rva, uint raw)
        {
            return ExecutablePatchVariant.Create(divisor.ToString(), "间隔为原来的1/" + divisor,
                Hook(0x6D692, "66 8B 46 EC 66 3D 01 00", rva + FrequencySlot),
                Code(raw, FrequencySlot, FrequencyCode(rva + FrequencySlot, divisor)));
        }

        private static byte[] FrequencyCode(uint rva, int divisor)
        {
            var c = new PatchCode(rva);
            // Native repeat eligibility and random interval selection precede
            // this hook. ESI points to event+28; only invasion type 2 is scaled.
            c.Emit("9C 80 7E DA 02"); c.Branch(0x75, "original");
            c.Emit("60 0F BF 46 EC 83 F8 01"); c.Branch(0x7D, "year-valid");
            c.Emit("B8 01 00 00 00"); c.Label("year-valid");
            c.Emit("6B C0 0C 0F B6 4E DB 01 C8 2B 05 08 EC 91 00");
            c.Emit("83 C0"); c.Byte(divisor - 1); c.Emit("99 B9"); c.Dword(divisor);
            c.Emit("F7 F9 83 F8 01"); c.Branch(0x7D, "month-valid");
            c.Emit("B8 01 00 00 00"); c.Label("month-valid");
            // ceil(original remaining months/divisor), at least one month.
            c.Emit("03 05 08 EC 91 00 99 B9 0C 00 00 00 F7 F9 88 56 DB");
            // Keep the native relative scenario year and WORD date encoding.
            c.Emit("03 05 04 EC 91 00 2B 05 28 29 90 00 66 89 46 EC");
            c.Emit("61 9D"); c.Jump(0x6D6BA);
            c.Label("original"); c.Emit("9D 66 8B 46 EC 66 3D 01 00"); c.Jump(0x6D69A);
            return c.Finish(0x200);
        }
    }
}
