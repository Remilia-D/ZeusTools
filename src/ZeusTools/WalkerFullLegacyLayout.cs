using System;
using System.Collections.Generic;
using System.Linq;

namespace ZeusTweaker
{
    internal static class WalkerFullLegacyLayout
    {
        internal const string Id = "walker-speed-maximum";
        internal const int CodeStart = 0x6000, CodeEnd = 0x7400;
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
            f.Call(rva+0x6C00);f.Emit("33 D2");f.Jump(0xD74D4);
            Write(code,0x6900,f.Finish(0x100));
            byte[] core=PatchCode.Hex("53 55 8B 6C 24 0C 56 57 8D 74 6D 00 C1 E6 05 03 F5 C1 E6 02 66 8B 86 9C D7 DB 00 66 3B 86 B4 D7 DB 00 75 17 66 8B 8E 9E D7 DB 00 66 3B 8E B6 D7 DB 00 75 07 C6 86 ED D7 DB 00 01 8B 44 24 18 8B 4C 24 20 8B F8 90 90 90 90 90 90 90 90 90 0F BE 87 C1 D7 DB 00 2B C1 79 02 04 0F 8A 4C 24 24 88 86 C1 D7 DB 00 32 D2 33 C0 3A CA 0F 95 C0 40 89 44 24 18 8A 86 C1 D7 DB 00 3C 08 74 15 33 DB 3A CA 0F 95 C3 0F BE C8 83 C3 08 3B CB 0F 85 C4 00 00 00 66 8B 86 9C D7 DB 00 66 3B 87 9C D7 DB 00 75 14 66 8B 8E 9E D7 DB 00 66 3B 8F 9E D7 DB 00 0F 84 A0 00 00 00 55 E8 74 56 00 00 66 8B 87 9C D7 DB 00 0F BF 96 9C D7 DB 00 0F BF 8E 9E D7 DB 00 66 89 86 9C D7 DB 00 66 8B 87 9E D7 DB 00 66 89 86 9E D7 DB 00 89 54 24 28 0F BF C0 0F BF 9E 9C D7 DB 00 8D 14 C0 8D 04 50 8D 14 40 A1 80 2F DA 00 8B E8 03 EB 8B 5C 24 18 53 8D 54 95 00 89 96 A8 D7 DB 00 66 8B 54 24 2C 66 89 96 A0 D7 DB 00 66 89 8E A2 D7 DB 00 0F BF C9 8D 14 C9 8D 0C 51 0F BF 96 A0 D7 DB 00 8D 0C 49 03 C2 8D 04 88 89 86 A4 D8 DB 00 E8 D5 53 00 00 53 E8 EF 00 00 00 83 C4 0C 32 D2 0F BE 8E C1 D7 DB 00 3B 4C 24 18 7D 31 8A 86 99 D7 DB 00 88 86 9A D7 DB 00 0F BE 87 99 D7 DB 00 83 F8 08 7C 13 0F BE 87 9A D7 DB 00 83 F8 08 7C 07 0F BE 86 99 D7 DB 00 88 86 99 D7 DB 00 5F 5E 5D 5B C3");
            references.Add(new KeyValuePair<int,uint>(0x6A00+23,20));
            references.Add(new KeyValuePair<int,uint>(0x6A00+30,44));
            references.Add(new KeyValuePair<int,uint>(0x6A00+39,22));
            references.Add(new KeyValuePair<int,uint>(0x6A00+46,46));
            references.Add(new KeyValuePair<int,uint>(0x6A00+54,101));
            references.Add(new KeyValuePair<int,uint>(0x6A00+81,57));
            references.Add(new KeyValuePair<int,uint>(0x6A00+97,57));
            references.Add(new KeyValuePair<int,uint>(0x6A00+117,57));
            references.Add(new KeyValuePair<int,uint>(0x6A00+149,20));
            references.Add(new KeyValuePair<int,uint>(0x6A00+156,20));
            references.Add(new KeyValuePair<int,uint>(0x6A00+165,22));
            references.Add(new KeyValuePair<int,uint>(0x6A00+172,22));
            references.Add(new KeyValuePair<int,uint>(0x6A00+191,20));
            references.Add(new KeyValuePair<int,uint>(0x6A00+198,20));
            references.Add(new KeyValuePair<int,uint>(0x6A00+205,22));
            references.Add(new KeyValuePair<int,uint>(0x6A00+212,20));
            references.Add(new KeyValuePair<int,uint>(0x6A00+219,22));
            references.Add(new KeyValuePair<int,uint>(0x6A00+226,22));
            references.Add(new KeyValuePair<int,uint>(0x6A00+240,20));
            references.Add(new KeyValuePair<int,uint>(0x6A00+273,32));
            references.Add(new KeyValuePair<int,uint>(0x6A00+285,24));
            references.Add(new KeyValuePair<int,uint>(0x6A00+292,26));
            references.Add(new KeyValuePair<int,uint>(0x6A00+308,24));
            references.Add(new KeyValuePair<int,uint>(0x6A00+322,284));
            references.Add(new KeyValuePair<int,uint>(0x6A00+345,57));
            references.Add(new KeyValuePair<int,uint>(0x6A00+357,17));
            references.Add(new KeyValuePair<int,uint>(0x6A00+363,18));
            references.Add(new KeyValuePair<int,uint>(0x6A00+370,17));
            references.Add(new KeyValuePair<int,uint>(0x6A00+382,18));
            references.Add(new KeyValuePair<int,uint>(0x6A00+394,17));
            references.Add(new KeyValuePair<int,uint>(0x6A00+400,17));
            Buffer.BlockCopy(PeSectionService.NearCall(rva+0x6A00+183,0xDCA70),0,core,183,5);
            Buffer.BlockCopy(PeSectionService.NearCall(rva+0x6A00+326,0xDC860),0,core,326,5);
            Buffer.BlockCopy(PeSectionService.NearCall(rva+0x6A00+332,0xD7580),0,core,332,5);
            Write(code,0x6A00,core.Concat(Enumerable.Repeat((byte)0x90,0x200-core.Length)).ToArray());
            BuildReplay(code,rva,references);
            refs=references;return code;
        }


        private static void BuildReplay(byte[] code,uint rva,List<KeyValuePair<int,uint>> refs)
        {
            const int slot=0x6C00;
            var c=new PatchCode(rva+slot);
            // Caller has the native ESI/EDI offsets and EBP follower id. No
            // persistent state: snapshot and replay cursor live on this stack.
            c.Emit("60 83 EC 70");
            Entity(c,slot,refs,"8D 9F",0); // EBX real leader pointer
            Entity(c,slot,refs,"8D AE",0); // EBP real follower pointer
            for(int i=0;i<60;i+=4) { c.Emit("8B 43");c.Byte(i);c.Emit("89 44 24");c.Byte(i); }
            c.Emit("8B 84 24 B4 00 00 00 89 44 24 58 8B 84 24 B8 00 00 00 89 44 24 5C"); // native offset / wide
            c.Emit("C7 44 24 3C 01 00 00 00 C7 44 24 60 00 00 00 00"); // count1, replay disabled
            c.Emit("0F BE 43 39 2B 44 24 58");c.Branch(0x79,"normalized");c.Emit("83 C0 0F");c.Label("normalized");
            c.Emit("0F BE 4D 39 83 F9 0E");c.NearBranch(0x87,"single");
            c.Emit("83 F8 0E");c.NearBranch(0x87,"single");
            c.Emit("2B C1");c.Branch(0x79,"delta");c.Emit("83 C0 0F");c.Label("delta");
            c.Emit("83 F8 02");c.NearBranch(0x82,"single");c.Emit("83 F8 03");c.NearBranch(0x87,"single");
            c.Emit("89 44 24 3C 0F BE 4B 39 83 F9 0E");c.NearBranch(0x87,"single");
            c.Emit("2B C8");c.Branch(0x79,"start");c.Emit("83 C1 0F");c.Label("start");
            c.Emit("89 4C 24 40 89 4C 24 64"); // virtual leader start
            // A previous direction is only needed when this update spans wrap.
            c.Emit("B9 0F 00 00 00 2B 4C 24 64 3B 4C 24 3C");c.NearBranch(0x87,"directionReady");
            // Before-wrap direction is determined by the actual last tile step,
            // because the native leader overwrites last_direction at the wrap.
            c.Emit("0F BF 43 14 0F BF 53 18 2B C2 40 83 F8 02");c.NearBranch(0x87,"single");
            c.Emit("0F BF 4B 16 0F BF 53 1A 2B CA 41 83 F9 02");c.NearBranch(0x87,"single");
            c.Emit("8D 04 48"); // (dy+1)*2 + dx+1; add dy+1 -> 3x3 index
            c.Emit("03 C1");
            int[] dirs={7,0,1,6,-1,2,5,4,3};
            for(int i=0;i<dirs.Length;i++) {
                if(dirs[i]<0) continue;
                c.Emit("83 F8");c.Byte(i);c.Branch(0x75,"directionNext"+i);
                c.Emit("C7 44 24 48");c.Dword(dirs[i]);c.JumpLabel("directionReady");c.Label("directionNext"+i);
            }
            c.JumpLabel("single");c.Label("directionReady");c.Emit("C7 44 24 60 01 00 00 00");
            c.JumpLabel("begin");
            c.Label("single");c.Emit("C7 44 24 3C 01 00 00 00 C7 44 24 60 00 00 00 00");
            c.Label("begin");c.Emit("C7 44 24 50 01 00 00 00"); // substep cursor
            c.Label("loop");c.Emit("83 7C 24 60 00");c.NearBranch(0x84,"invoke");
            c.Emit("8B 44 24 40 40 83 F8 0F");c.Branch(0x72,"virtualPhase");c.Emit("83 E8 0F");
            c.Label("virtualPhase");c.Emit("89 44 24 40 88 44 24 39");
            // Rebuild each view from the final original leader, then select the
            // previous coordinates only before its last crossing at phase8.
            c.Emit("8B 43 14 89 44 24 14 66 8B 43 11 66 89 44 24 11");
            c.Emit("B9 08 00 00 00 2B 4C 24 64");c.Branch(0x7F,"gridDistance");c.Emit("83 C1 0F");
            c.Label("gridDistance");c.Emit("3B 4C 24 3C");c.Branch(0x77,"directionView");
            c.Emit("3B 4C 24 50");c.Branch(0x76,"directionView");
            c.Emit("8B 43 18 89 44 24 14");
            c.Label("directionView");c.Emit("B9 0F 00 00 00 2B 4C 24 64 3B 4C 24 3C");c.Branch(0x77,"invoke");
            c.Emit("3B 4C 24 50");c.Branch(0x76,"invoke");
            c.Emit("8B 44 24 48 88 44 24 11 88 44 24 12");
            c.Label("invoke");c.Emit("8B FC");Entity(c,slot,refs,"B8",0);c.Emit("2B F8");
            c.Emit("FF 74 24 5C FF 74 24 5C 6A 01 57 FF B4 24 88 00 00 00"); // wide, offset, unused, view-offset, saved EBP follower
            c.Call(rva+0x6A00);c.Emit("83 C4 14 FF 44 24 50 8B 44 24 50 3B 44 24 3C");c.NearBranch(0x86,"loop");
            c.Emit("83 C4 70 61 C3");Write(code,slot,c.Finish(0x800));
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
            for(int i=0;i<Hooks.Length;i++) ranges.Add(ExecutablePatchRange.Create((int)Hooks[i][0],PatchCode.Hex(originals[i]),i>=4 ? PatchCode.Hex(originals[i]) : PeSectionService.JumpWithPadding(Hooks[i][0],rva+Hooks[i][1],(int)Hooks[i][2])));
            List<KeyValuePair<int,uint>> refs;
            byte[] code=BuildCode(rva,out refs);
            ranges.Add(ExecutablePatchRange.Create((int)raw+CodeStart,new byte[code.Length],code));
            List<KeyValuePair<int,uint>> oldRefs;
            byte[] historical=WalkerLegacyLayout.BuildCode(rva,out oldRefs).Concat(new byte[CodeEnd-WalkerLegacyLayout.CodeEnd]).ToArray();
            var oldRanges=new List<ExecutablePatchRange>();
            for(int i=0;i<Hooks.Length;i++) oldRanges.Add(ExecutablePatchRange.Create((int)Hooks[i][0],PatchCode.Hex(originals[i]),PeSectionService.JumpWithPadding(Hooks[i][0],rva+Hooks[i][1],(int)Hooks[i][2])));
            oldRanges.Add(ExecutablePatchRange.Create((int)raw+CodeStart,new byte[historical.Length],historical));
            return new[]{ExecutablePatchDefinition.CreateVariantComposite(Id,"行人移速最大",false,"enabled",
                ExecutablePatchVariant.Create("original","原版",ranges.Select(x=>ExecutablePatchRange.Create(x.FileOffset,x.OriginalBytes,x.OriginalBytes)).ToArray()),
                ExecutablePatchVariant.Create("enabled","已开启",ranges.ToArray())).WithLegacyRecognition(ExecutablePatchVariant.Create("enabled","旧跟随布局（待更新）",oldRanges.ToArray()))};
        }
        private static void Entity(PatchCode c,int slot,List<KeyValuePair<int,uint>> refs,string opcode,uint target)
        { c.Emit(opcode);refs.Add(new KeyValuePair<int,uint>(slot+c.Length,target));c.Dword(0xDBD788U+target); }
        private static void Write(byte[] image,int slot,byte[] bytes) {Buffer.BlockCopy(bytes,0,image,slot-CodeStart,bytes.Length);}
    }
}
