using System;
using System.Collections.Generic;
using System.Linq;

namespace ZeusTweaker
{
    internal static class SanctuaryPrayerPatchCatalog
    {
        internal const string PrayerId = "sanctuary-no-prayer-interval";
        internal const int CodeStart = 0x3C00;
        internal const int CodeEnd = 0x3D80;

        internal static bool IsCandidateId(string id)
        { return String.Equals(id, PrayerId, StringComparison.Ordinal); }

        internal static IEnumerable<ExecutablePatchDefinition> CreateDefinitions(GameVersionFamily family)
        {
            uint rva, raw;
            if (family == GameVersionFamily.EngGog)
            { rva=PeSectionService.EngGogContainerRva; raw=PeSectionService.EngGogContainerFileOffset; }
            else if (family == GameVersionFamily.ChineseCompact)
            { rva=PeSectionService.ChineseCompactContainerRva; raw=PeSectionService.ChineseCompactContainerFileOffset; }
            else throw new ArgumentOutOfRangeException("family");

            var ranges=new List<ExecutablePatchRange>();
            byte[] code=new byte[CodeEnd-CodeStart];
            // UI qualification returns true for an existing request/reward so the
            // original feedback flow reaches the dispatcher without saying that
            // a cooldown rejected it. The dispatcher then reports "heard" only.
            var c=new PatchCode(rva+0x3C00);
            c.Emit("80 79 20 00");c.Branch(0x75,"heard");
            c.Emit("80 79 30 00");c.Branch(0x75,"heard");
            c.Jump(rva+0x3CE0);
            c.Label("heard");c.Emit("B0 01 C3");
            Write(code,0x3C00,c.Finish(0x60));
            ranges.Add(ExecutablePatchRange.Create(0x8DD9,
                PeSectionService.NearCall(0x8DD9,0xE6610),
                PeSectionService.NearCall(0x8DD9,rva+0x3C00)));

            // Called at 4E663B, after PUSH ESI and the CALL return address:
            // [ESP+0C] is the manual BYTE. bypass!=0 never reaches this hook.
            c=new PatchCode(rva+0x3C60);
            c.Emit("80 7C 24 0C 00");c.Branch(0x74,"automatic");
            c.Emit("80 79 20 00");c.Branch(0x75,"pending");
            c.Emit("80 79 30 00");c.Branch(0x75,"pending");
            c.Jump(rva+0x3CE0);
            c.Label("automatic");c.Jump(0xE6610);
            c.Label("pending");
            c.Emit("C7 05 84 A1 FF 00 01 00 00 00 33 C0 C3");
            Write(code,0x3C60,c.Finish(0x80));
            ranges.Add(ExecutablePatchRange.Create(0xE663B,
                PeSectionService.NearCall(0xE663B,0xE6610),
                PeSectionService.NearCall(0xE663B,rva+0x3C60)));

            // Ignore only C. Keep the original associated-entity validation and
            // busy actions 15..53 through the already entity-relocated engine.
            c=new PatchCode(rva+0x3CE0);
            c.Emit("83 79 14 0D");c.Branch(0x77,"invalid");
            c.Call(0xE75E0);c.Emit("84 C0 0F 94 C0 C3");
            c.Label("invalid");c.Emit("32 C0 C3");
            Write(code,0x3CE0,c.Finish(0x60));

            // This is the shared increment producer for all 36 normal help
            // call sites. Manual retries retain their original bypass path,
            // while every manual increment is zero; automatic A is unchanged.
            c=new PatchCode(rva+0x3D40);
            c.Emit("80 7C 24 04 00");c.Branch(0x75,"manual");
            c.Emit("8B 41 14 83 F8 0D");c.Jump(0xE60B6);
            c.Label("manual");c.Emit("33 C0 C2 04 00");
            Write(code,0x3D40,c.Finish(0x40));
            byte[] increment=PatchCode.Hex("8B 41 14 83 F8 0D");
            ranges.Add(ExecutablePatchRange.Create(0xE60B0,increment,
                PeSectionService.JumpWithPadding(0xE60B0,rva+0x3D40,increment.Length)));
            ranges.Add(ExecutablePatchRange.Create(checked((int)raw+CodeStart),new byte[code.Length],code));

            var enabled=ExecutablePatchVariant.Create("enabled","已开启",ranges.ToArray());
            var original=ExecutablePatchVariant.Create("original","原版",ranges.Select(range=>
                ExecutablePatchRange.Create(range.FileOffset,range.OriginalBytes,range.OriginalBytes)).ToArray());
            return new[]{ExecutablePatchDefinition.CreateVariantComposite(PrayerId,
                "取消圣所祈祷间隔",false,"enabled",original,enabled)};
        }

        private static void Write(byte[] image,int slot,byte[] bytes)
        { Buffer.BlockCopy(bytes,0,image,slot-CodeStart,bytes.Length); }
    }
}
