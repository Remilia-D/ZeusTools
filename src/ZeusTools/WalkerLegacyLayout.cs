using System;
using System.Collections.Generic;
using System.Linq;

namespace ZeusTweaker
{
    internal static class WalkerLegacyLayout
    {
        internal const string Id = "walker-speed-maximum";
        internal const int CodeStart = 0x6000, CodeEnd = 0x6C00;
        internal static readonly int[] Types = {1,2,3,4,5,7,8,9,15,16,17,18,19,20,21,25,26,30,31,32,33,36,37,38,44,47,53,55,56,58,60,61,62,65,72,73,74,75,77};
        internal static readonly uint[][] Hooks = {
            new uint[]{0xE1FE4,0x6000,7}, new uint[]{0xE1EB3,0x6300,7},
            new uint[]{0xE1FA4,0x6600,7}, new uint[]{0xD738E,0x6900,13},
            new uint[]{0xD73B3,0x6B00,31}, new uint[]{0xD7496,0x6B40,13}
        };
        internal static bool IsCandidateId(string id) { return id == Id; }

        // Operand offsets and targets are recorded while emitting the actual recipe,
        // so entity expansion and the recipe cannot drift into separate address lists.
        internal static byte[] BuildCode(uint rva, out List<KeyValuePair<int,uint>> refs)
        {
            var references = new List<KeyValuePair<int,uint>>();
            byte[] code = new byte[CodeEnd-CodeStart];
            for(int k=0;k<3;k++)
            {
                int slot=0x6000+k*0x300;
                var c=new PatchCode(rva+(uint)slot);
                c.Emit(k==0 ? "8B 34 95 68 60 78 00" : k==1 ? "8B 34 85 68 60 78 00" : "8B 04 CD 88 60 78 00");
                // These reads sit between CMP and Jcc. Restore the incoming flags
                // and every register except the original MOV's destination.
                c.Emit("9C 60 83 FD 08"); c.NearBranch(0x85,"done");
                Entity(c,slot,references,"0F B6 87",10);
                foreach(int type in Types) { c.Emit("3C");c.Byte(type);c.NearBranch(0x84,"target"); }
                c.JumpLabel("done");c.Label("target");
                int saved=k==2 ? 28 : 4;
                c.Emit("83 7C 24");c.Byte(saved);c.Byte(0);c.Branch(0x7E,"done");
                c.Emit("83 7C 24");c.Byte(saved);c.Byte(18);c.Branch(0x7D,"done");
                c.Emit("C7 44 24");c.Byte(saved);c.Dword(18);
                c.Label("done");c.Emit("61 9D");c.Jump(Hooks[k][0]+7);
                Write(code,slot,c.Finish(0x300));
            }

            var f=new PatchCode(rva+0x6900);
            Entity(f,0x6900,references,"0F BE 87",57);
            f.Emit("2B C1");f.Branch(0x79,"phase");f.Emit("04 0F");f.Label("phase");
            // The native wrap adds to AL only; EAX's upper bits can still be
            // negative. Compare the signed byte that the callee actually stores.
            f.Emit("60 0F BE C0"); Entity(f,0x6900,references,"0F BE 9E",57);
            f.Emit("33 D2 83 F8 08");f.Branch(0x74,"tileExact");
            f.Emit("80 7C 24 44 00");f.Branch(0x74,"directionExact");
            f.Emit("83 F8 09");f.Branch(0x75,"directionExact");
            f.Label("tileExact");f.Emit("83 CA 01");
            f.Label("directionExact");f.Emit("BD 01 00 00 00 80 7C 24 44 00");f.Branch(0x74,"minimum");f.Emit("45");
            f.Label("minimum");f.Emit("3B C5");f.Branch(0x7D,"cross");f.Emit("83 CA 02");
            // Only a genuine forward 1..3-substep transition gets additional
            // crossing events. Startup/invalid phases and larger discontinuities
            // fall back to the original equality gates, without forcing a teleport.
            f.Label("cross");f.Emit("83 FB 0E");f.NearBranch(0x87,"finish");
            f.Emit("83 F8 0E");f.NearBranch(0x87,"finish");
            f.Emit("8B C8 2B CB");f.Branch(0x79,"delta");f.Emit("83 C1 0F");
            f.Label("delta");f.Emit("83 F9 03");f.NearBranch(0x87,"finish");
            f.Emit("85 C9");f.NearBranch(0x84,"finish");
            f.Emit("3B D8");f.Branch(0x76,"tileCross");f.Emit("83 CA 02");
            f.Label("tileCross");f.Emit("BD 08 00 00 00 2B EB");f.Branch(0x7F,"distance8");f.Emit("83 C5 0F");
            f.Label("distance8");f.Emit("3B E9");f.Branch(0x7F,"wideCross");f.Emit("83 CA 01");
            f.Label("wideCross");f.Emit("80 7C 24 44 00");f.Branch(0x74,"finish");
            f.Emit("BD 09 00 00 00 2B EB");f.Branch(0x7F,"distance9");f.Emit("83 C5 0F");
            f.Label("distance9");f.Emit("3B E9");f.Branch(0x7F,"finish");f.Emit("83 CA 01");
            // Original function already uses caller argument slots as scratch.
            // Argument 3 is unused by its six registered callers and this callee;
            // use it only for this invocation, leaving no state in entity records.
            f.Label("finish");f.Emit("89 54 24 3C 61");f.Jump(0xD739B);
            Write(code,0x6900,f.Finish(0x200));
            f=new PatchCode(rva+0x6B00);f.Emit("F7 44 24 1C 01 00 00 00");f.Branch(0x74,"skip");f.Jump(0xD73D2);f.Label("skip");f.Jump(0xD7496);
            Write(code,0x6B00,f.Finish(0x40));
            f=new PatchCode(rva+0x6B40);f.Emit("F7 44 24 1C 02 00 00 00");f.Branch(0x74,"skip");f.Jump(0xD74A3);f.Label("skip");f.Jump(0xD74D4);
            Write(code,0x6B40,f.Finish(0x40));
            refs=references;return code;
        }

        internal static IEnumerable<ExecutablePatchDefinition> CreateDefinitions(GameVersionFamily family)
        {
            uint rva,raw;
            if(family==GameVersionFamily.EngGog) {rva=PeSectionService.EngGogContainerRva;raw=PeSectionService.EngGogContainerFileOffset;}
            else if(family==GameVersionFamily.ChineseCompact) {rva=PeSectionService.ChineseCompactContainerRva;raw=PeSectionService.ChineseCompactContainerFileOffset;}
            else throw new ArgumentOutOfRangeException("family");
            string[] originals={"8B 34 95 68 60 78 00","8B 34 85 68 60 78 00","8B 04 CD 88 60 78 00",
                "0F BE 87 C1 D7 DB 00 2B C1 79 02 04 0F",
                "8A 86 C1 D7 DB 00 3C 08 74 15 33 DB 3A CA 0F 95 C3 0F BE C8 83 C3 08 3B CB 0F 85 C4 00 00 00",
                "0F BE 8E C1 D7 DB 00 3B 4C 24 18 7D 31"};
            var ranges=new List<ExecutablePatchRange>();
            for(int i=0;i<Hooks.Length;i++) ranges.Add(ExecutablePatchRange.Create((int)Hooks[i][0],PatchCode.Hex(originals[i]),PeSectionService.JumpWithPadding(Hooks[i][0],rva+Hooks[i][1],(int)Hooks[i][2])));
            List<KeyValuePair<int,uint>> refs;
            byte[] code=BuildCode(rva,out refs);
            ranges.Add(ExecutablePatchRange.Create((int)raw+CodeStart,new byte[code.Length],code));
            return new[]{ExecutablePatchDefinition.CreateVariantComposite(Id,"行人移速最大",false,"enabled",
                ExecutablePatchVariant.Create("original","原版",ranges.Select(x=>ExecutablePatchRange.Create(x.FileOffset,x.OriginalBytes,x.OriginalBytes)).ToArray()),
                ExecutablePatchVariant.Create("enabled","已开启",ranges.ToArray()))};
        }
        private static void Entity(PatchCode c,int slot,List<KeyValuePair<int,uint>> refs,string opcode,uint target)
        { c.Emit(opcode);refs.Add(new KeyValuePair<int,uint>(slot+c.Length,target));c.Dword(0xDBD788U+target); }
        private static void Write(byte[] image,int slot,byte[] bytes) {Buffer.BlockCopy(bytes,0,image,slot-CodeStart,bytes.Length);}
    }
}
