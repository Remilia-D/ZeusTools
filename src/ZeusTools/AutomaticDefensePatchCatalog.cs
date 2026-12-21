using System;
using System.Collections.Generic;
using System.Linq;

namespace ZeusTweaker
{
    // Only the automatic-muster call is redirected. Manual orders and the
    // native offensive/defensive executors retain their original entry points.
    internal static class AutomaticDefensePatchCatalog
    {
        internal const string Id = "auto-defense-tactics";
        internal const string Name = "自动防御战术修正";
        internal const int EntrySlot = 0x2C00;
        internal const int CombatSlot = 0x2E00;
        internal const int SlotLength = 0x100;

        internal static bool IsCandidateId(string id) { return id == Id; }

        internal static IEnumerable<ExecutablePatchDefinition> CreateDefinitions(GameVersionFamily family)
        {
            uint rva, raw;
            if (family == GameVersionFamily.EngGog)
            { rva = PeSectionService.EngGogContainerRva; raw = PeSectionService.EngGogContainerFileOffset; }
            else if (family == GameVersionFamily.ChineseCompact)
            { rva = PeSectionService.ChineseCompactContainerRva; raw = PeSectionService.ChineseCompactContainerFileOffset; }
            else throw new ArgumentOutOfRangeException("family");
            List<KeyValuePair<int, uint>> refs;
            byte[] combat = BuildCombatCode(rva, out refs);
            var enabled = ExecutablePatchVariant.Create("enabled", "已开启",
                ExecutablePatchRange.Create(0x168F2C, PatchCode.Hex("E8 CF 91 F7 FF"),
                    PeSectionService.NearCall(0x168F2C, rva + EntrySlot)),
                ExecutablePatchRange.Create(checked((int)raw + EntrySlot), new byte[SlotLength], BuildEntryCode(rva)),
                ExecutablePatchRange.Create(checked((int)raw + CombatSlot), new byte[SlotLength], combat));
            var original = ExecutablePatchVariant.Create("original", "原版", enabled.Ranges.Select(range =>
                ExecutablePatchRange.Create(range.FileOffset, range.OriginalBytes, range.OriginalBytes)).ToArray());
            return new[] { ExecutablePatchDefinition.CreateVariantComposite(Id, Name, false, "enabled", original, enabled) };
        }

        internal static byte[] BuildEntryCode(uint containerRva)
        {
            var c = new PatchCode(containerRva + EntrySlot);
            c.Emit("8B 44 24 04 83 F8 01"); c.Branch(0x7C, "original");
            c.Emit("83 F8 1E"); c.Branch(0x77, "original");
            c.Emit("69 C8 9C 00 00 00 80 B9 40 7B DB 00 01"); c.Branch(0x75, "original");
            c.Emit("0F B7 91 44 7B DB 00 83 FA 0C"); c.Branch(0x74, "melee");
            c.Emit("83 FA 0D"); c.Branch(0x74, "melee");
            c.Emit("83 FA 0B"); c.Branch(0x75, "original");
            c.Emit("C6 81 D1 7B DB 00 00 BA 0A 00 00 00 68 00 21 4E 00");
            c.Branch(0xEB, "synchronize");
            c.Label("melee");
            c.Emit("C6 81 D1 7B DB 00 01 BA 11 00 00 00 68 10 22 4E 00");
            c.Label("synchronize");
            // EAX=company ID, ECX=company offset, EDX=desired state. The
            // pushed native helper becomes a tail-call target after sync RET.
            // Its stack is exactly [original return, company], with cdecl cleanup
            // still owned by 00568F2C's caller. No RET 4 and no caller ESI loss.
            c.Call(containerRva + CombatSlot); c.Emit("C3");
            c.Label("original"); c.Jump(0xE2100);
            return c.Finish(SlotLength);
        }

        internal static byte[] BuildCombatCode(uint containerRva, out List<KeyValuePair<int, uint>> references)
        {
            var c = new PatchCode(containerRva + CombatSlot);
            var refs = new List<KeyValuePair<int, uint>>();
            Action<string, uint> entity = (opcode, field) =>
            {
                c.Emit(opcode); refs.Add(new KeyValuePair<int, uint>(CombatSlot + c.Length, field));
                c.Dword(0xDBD788U + field);
            };
            c.Emit("53 55 56 57 8B E8 8B DA 8D B9 48 7B DB 00 FF B1 44 7B DB 00 6A 08");
            // Preserve company ID (EBP), desired state (EBX), slot pointer
            // (EDI) and entity offset (ESI) across the native eligibility call.
            // Locals are the eight-slot counter and company type word.
            c.Label("member");
            c.Emit("0F BF 07 85 C0"); c.NearBranch(0x8E, "next");
            c.Emit("3B 05 38 B8 DB 00"); c.NearBranch(0x87, "next");
            c.Emit("69 F0 84 01 00 00");
            entity("80 BE", 0x0E); c.Byte(1); c.NearBranch(0x85, "next");
            entity("66 39 AE", 0x60); c.NearBranch(0x85, "next");
            entity("0F B6 8E", 0x0A); c.Emit("3A 4C 24 04"); c.NearBranch(0x85, "next");
            entity("80 BE", 0x38); c.Byte(5); c.NearBranch(0x85, "next");
            c.Emit("50"); c.Call(0xDD0F0); c.Emit("83 C4 04 84 C0"); c.Branch(0x74, "next");
            // Combat itself remains state 5. Change only known native return
            // states; combat->march9 keeps 9 and updates the movement return.
            entity("8A 86", 0x10);
            c.Emit("3C 09"); c.Branch(0x74, "movement");
            c.Emit("3C 0A"); c.Branch(0x74, "combatReturn");
            c.Emit("3C 0B"); c.Branch(0x74, "combatReturn");
            c.Emit("3C 11"); c.Branch(0x75, "next");
            c.Label("combatReturn"); entity("88 9E", 0x10); c.Branch(0xEB, "next");
            c.Label("movement"); entity("8B 86", 0x164);
            c.Emit("83 F8 0A"); c.Branch(0x74, "movementReturn");
            c.Emit("83 F8 0B"); c.Branch(0x74, "movementReturn");
            c.Emit("83 F8 11"); c.Branch(0x75, "next");
            c.Label("movementReturn"); entity("89 9E", 0x164);
            c.Label("next"); c.Emit("83 C7 02 FF 0C 24"); c.NearBranch(0x85, "member");
            c.Emit("83 C4 08 5F 5E 5D 5B C3");
            references = refs;
            return c.Finish(SlotLength);
        }
    }
}
