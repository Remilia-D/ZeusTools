using System.Collections.Generic;

namespace ZeusTweaker
{
    // Only the ordinary market-follow CALL uses this adapter. Native movement
    // owns waiting, route geometry and animation; no extra lifecycle is run.
    internal static class MarketFollowSpeedCode
    {
        internal static byte[] Build(uint rva, out List<KeyValuePair<int, uint>> refs)
        {
            const int slot = WalkerSpeedPatchCatalog.AssistantStart;
            var map = new List<KeyValuePair<int, uint>>();
            var c = new PatchCode(rva + slot);
            // PUSHFD/PUSHAD: caller args are at +40/+44/+48. Keep all entry
            // registers/flags and the native ABI; only arg3 may be changed.
            c.Emit("9C 60 83 7C 24 30 01"); c.NearBranch(0x85, "native");
            c.Emit("8B 7C 24 28 85 FF"); c.NearBranch(0x8E, "native");
            c.Emit("81 FF FF 7F 00 00"); c.NearBranch(0x87, "native");
            c.Emit("3B 3D 38 B8 DB 00"); c.NearBranch(0x87, "native");
            c.Emit("69 DF 84 01 00 00"); Entity(c, map, "81 C3"); // EBX follower
            c.Emit("80 7B 0A 2F"); c.NearBranch(0x85, "native");
            c.Emit("80 7B 0E 01"); c.NearBranch(0x85, "native");
            c.Emit("F7 83 0C 01 00 00 00 08 00 00"); c.NearBranch(0x85, "native");
            c.Emit("0F BF 43 68 3B 44 24 2C"); c.NearBranch(0x85, "native");
            // Every link must belong to this active home building. The vendor
            // owns a stall (not necessarily an agora building itself).
            c.Emit("0F BF 53 5A 85 D2"); c.NearBranch(0x8E, "native");
            c.Emit("3B 15 F8 EB 91 00"); c.NearBranch(0x87, "native");
            c.Emit("69 D2 18 01 00 00 80 BA 58 E6 92 00 01"); c.NearBranch(0x85, "native");
            c.Emit("B9 40 00 00 00"); // bounded chain walk; cycles fall back
            c.Label("link");
            c.Emit("85 C0"); c.NearBranch(0x8E, "native");
            c.Emit("3B 05 38 B8 DB 00"); c.NearBranch(0x87, "native");
            c.Emit("3B C7"); c.NearBranch(0x84, "native");
            c.Emit("69 F0 84 01 00 00"); Entity(c, map, "81 C6");
            c.Emit("80 7E 0E 01"); c.NearBranch(0x85, "native");
            c.Emit("0F B7 53 5A 66 3B 56 5A"); c.NearBranch(0x85, "native");
            c.Emit("80 7E 38 04"); c.NearBranch(0x84, "native");
            c.Emit("80 7E 0A 25"); c.NearBranch(0x84, "vendor");
            c.Emit("80 7E 0A 2F"); c.NearBranch(0x85, "native");
            // An independently routed helper uses +89 in the native caller.
            // Ordinary followers do not: continue to their effective leader.
            c.Emit("F7 86 0C 01 00 00 00 08 00 00"); c.NearBranch(0x85, "routed");
            c.Emit("0F BF 46 68 49"); c.NearBranch(0x85, "link"); c.JumpLabel("native");
            c.Label("vendor");
            // Use the same effective Model getter as the vendor lifecycle,
            // including the current per-type speed selection and modifiers.
            c.Emit("6A 08 50"); c.Call(0xE1B20); c.Emit("83 C4 08"); c.JumpLabel("speed");
            c.Label("routed"); c.Emit("0F B6 46 59");
            c.Label("speed");
            // Native D1170 budgets: 6 => 1, 12 => 2, >=18 => 3.
            // Fractional rates use this upper bound; D7110's phase15 wait
            // limits progress to the predecessor's actual previous tile.
            // Never read/write the leader's native fractional cadence counter.
            // A stopped leader may still have followers catching up: keep the
            // budget and let native phase15 waiting stop at its previous tile.
            c.Emit("83 F8 06"); c.NearBranch(0x8E, "native");
            c.Emit("BA 02 00 00 00 83 F8 0C"); c.Branch(0x7E, "budget");
            c.Emit("42"); c.Label("budget");
            // A helper already waiting at phase15 starts only after its direct
            // predecessor crosses phase8; consume the remaining substeps only
            // if that predecessor already ran in the native ascending-ID frame.
            // A later-ID predecessor still exposes last frame's phase here.
            c.Emit("80 7B 39 0F"); c.Branch(0x75, "store");
            c.Emit("8B 44 24 2C 3B C7"); c.Branch(0x73, "store");
            c.Emit("69 C0 84 01 00 00"); Entity(c, map, "05");
            c.Emit("0F B6 40 39 83 E8 07 83 F8 01"); c.Branch(0x7C, "store");
            c.Emit("3B C2"); c.Branch(0x7D, "store"); c.Emit("8B D0");
            c.Label("store"); c.Emit("89 54 24 30");
            c.Label("native"); c.Emit("61 9D"); c.Jump(0xD7110);
            refs = map;
            return c.Finish(WalkerSpeedPatchCatalog.AssistantLength);
        }

        private static void Entity(PatchCode c, List<KeyValuePair<int, uint>> refs, string opcode)
        {
            c.Emit(opcode);
            refs.Add(new KeyValuePair<int, uint>(WalkerSpeedPatchCatalog.AssistantStart + c.Length, 0));
            c.Dword(0xDBD788U);
        }
    }
}
